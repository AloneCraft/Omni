using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 外部エージェントによる複数ファイル編集の間だけAuto Refreshを抑止し、
/// 1つの論理変更を1回のAsset Refreshへまとめます。
/// </summary>
internal static class OmniExternalEditBatch
{
    private const string ActiveTokenSessionStateKey =
        "OmniOpenEditorAutomation.ExternalEditBatch.ActiveToken";
    private static readonly string StatePath = Path.Combine(
        Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty,
        "Temp",
        "OmniOpenEditorAutomation",
        "external-edit-batch.json");

    [Serializable]
    private sealed class State
    {
        public string token;
        public int processId;
        public long processStartUtcTicks;
        public long startedUtcTicks;
        public bool autoRefreshHeld;
    }

    /// <summary>Editor起動またはDomain Reload後に、前回プロセスのstale状態だけを除去します。</summary>
    internal static string RecoverAfterEditorLoad()
    {
        State state = ReadState();
        if (state == null)
        {
            SessionState.SetString(ActiveTokenSessionStateKey, string.Empty);
            return string.Empty;
        }

        using Process process = Process.GetCurrentProcess();
        long currentStartTicks = process.StartTime.ToUniversalTime().Ticks;
        string sessionToken = SessionState.GetString(ActiveTokenSessionStateKey, string.Empty);
        bool sameEditorProcess = state.processId == process.Id &&
            state.processStartUtcTicks == currentStartTicks;
        if (!sameEditorProcess && IsOwnerProcessAlive(state))
        {
            // AssetImportWorkerもこのInitializeOnLoad経路を実行します。主Editorが
            // 生きている間は、そのWorkerから別プロセス所有のbatch stateを削除しません。
            return string.Empty;
        }

        bool sameLiveBatch = sameEditorProcess &&
            state.autoRefreshHeld &&
            string.Equals(sessionToken, state.token, StringComparison.Ordinal);
        if (sameLiveBatch)
        {
            return string.Empty;
        }

        // 同一Editor内でSessionStateだけ失われた場合は、取得済みロックを必ず解放します。
        // 別プロセスのstateではUnity側のロックは既に消えているため、余分にAllowしません。
        if (sameEditorProcess && state.autoRefreshHeld)
        {
            AssetDatabase.AllowAutoRefresh();
        }

        DeleteStateFile();
        SessionState.SetString(ActiveTokenSessionStateKey, string.Empty);
        return $"Removed stale external edit batch: token={state.token}, " +
            $"processId={state.processId}.";
    }

    private static bool IsOwnerProcessAlive(State state)
    {
        if (state.processId <= 0 || state.processStartUtcTicks <= 0)
        {
            return false;
        }

        try
        {
            using Process owner = Process.GetProcessById(state.processId);
            return !owner.HasExited &&
                owner.StartTime.ToUniversalTime().Ticks == state.processStartUtcTicks;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>安全条件を満たす場合だけAuto Refreshを取得し、外部編集tokenを返します。</summary>
    internal static bool TryBegin(out string token, out string reason)
    {
        token = string.Empty;
        reason = string.Empty;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            reason = "External edit batch cannot start during Play Mode transition.";
            return false;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            reason = "External edit batch cannot start while Unity is compiling or updating.";
            return false;
        }
        if (ReadState() != null ||
            !string.IsNullOrEmpty(SessionState.GetString(ActiveTokenSessionStateKey, string.Empty)))
        {
            reason = "Another external edit batch is already active.";
            return false;
        }

        using Process process = Process.GetCurrentProcess();
        token = Guid.NewGuid().ToString("N");
        var state = new State
        {
            token = token,
            processId = process.Id,
            processStartUtcTicks = process.StartTime.ToUniversalTime().Ticks,
            startedUtcTicks = DateTime.UtcNow.Ticks,
            autoRefreshHeld = true,
        };

        AssetDatabase.DisallowAutoRefresh();
        try
        {
            WriteState(state);
            SessionState.SetString(ActiveTokenSessionStateKey, token);
            reason = $"External edit batch started: token={token}.";
            return true;
        }
        catch
        {
            AssetDatabase.AllowAutoRefresh();
            DeleteStateFile();
            SessionState.SetString(ActiveTokenSessionStateKey, string.Empty);
            throw;
        }
    }

    /// <summary>token所有者だけがAuto Refreshを解放できるよう検証します。</summary>
    internal static bool TryRelease(
        string token,
        bool aborted,
        Action refreshWhileHeld,
        out string reason)
    {
        reason = string.Empty;
        if (!IsValidToken(token))
        {
            reason = "External edit batch token must be a 32-character lowercase hexadecimal GUID.";
            return false;
        }

        State state = ReadState();
        string sessionToken = SessionState.GetString(ActiveTokenSessionStateKey, string.Empty);
        if (state == null || !state.autoRefreshHeld ||
            !string.Equals(state.token, token, StringComparison.Ordinal) ||
            !string.Equals(sessionToken, token, StringComparison.Ordinal))
        {
            reason = "External edit batch token does not own the active Auto Refresh lock.";
            return false;
        }

        try
        {
            // 手動Refreshをロック保持中に1回だけ行い、Allow時の追加Auto Refreshを防ぎます。
            refreshWhileHeld?.Invoke();
        }
        catch
        {
            ReleaseOwnedLock(state);
            throw;
        }

        ReleaseOwnedLock(state);
        reason = aborted
            ? $"External edit batch aborted and Auto Refresh released: token={token}."
            : $"External edit batch ended and Auto Refresh released: token={token}.";
        return true;
    }

    private static void ReleaseOwnedLock(State state)
    {
        // state更新に失敗しても、このサービスが取得したAuto Refreshを永久に保持しません。
        Exception stateWriteFailure=null;
        state.autoRefreshHeld=false;
        try
        {
            WriteState(state);
        }
        catch(Exception exception)
        {
            stateWriteFailure=exception;
        }
        finally
        {
            AssetDatabase.AllowAutoRefresh();
            SessionState.SetString(ActiveTokenSessionStateKey,string.Empty);
            DeleteStateFile();
        }

        if(stateWriteFailure!=null)
        {
            throw new IOException(
                "Auto Refresh was released, but external edit batch state could not be finalized.",
                stateWriteFailure);
        }
    }

    /// <summary>Editor終了時に、このサービス自身が取得したAuto Refreshだけを解放します。</summary>
    internal static void ReleaseForEditorQuit()
    {
        State state = ReadState();
        if (state == null || !state.autoRefreshHeld)
        {
            DeleteStateFile();
            SessionState.SetString(ActiveTokenSessionStateKey, string.Empty);
            return;
        }

        string sessionToken = SessionState.GetString(ActiveTokenSessionStateKey, string.Empty);
        if (string.Equals(sessionToken, state.token, StringComparison.Ordinal))
        {
            AssetDatabase.AllowAutoRefresh();
        }
        DeleteStateFile();
        SessionState.SetString(ActiveTokenSessionStateKey, string.Empty);
    }

    /// <summary>コマンド引数として許可するtoken形式を副作用なしで検証します。</summary>
    internal static bool IsValidToken(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length != 32)
        {
            return false;
        }
        foreach (char character in token)
        {
            bool digit = character >= '0' && character <= '9';
            bool lowerHex = character >= 'a' && character <= 'f';
            if (!digit && !lowerHex)
            {
                return false;
            }
        }
        return true;
    }

    private static State ReadState()
    {
        if (!File.Exists(StatePath))
        {
            return null;
        }
        try
        {
            return JsonUtility.FromJson<State>(File.ReadAllText(StatePath, Encoding.UTF8));
        }
        catch (Exception exception)
        {
            UnityEngine.Debug.LogWarning(
                "Failed to read external edit batch state; treating it as stale. " + exception.Message);
            return null;
        }
    }

    private static void WriteState(State state)
    {
        string directory = Path.GetDirectoryName(StatePath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new IOException("External edit batch state directory could not be resolved.");
        }
        Directory.CreateDirectory(directory);
        string temporaryPath = StatePath + ".tmp";
        File.WriteAllText(
            temporaryPath,
            JsonUtility.ToJson(state, true) + Environment.NewLine,
            new UTF8Encoding(false));
        if (File.Exists(StatePath))
        {
            File.Replace(temporaryPath, StatePath, null);
        }
        else
        {
            File.Move(temporaryPath, StatePath);
        }
    }

    private static void DeleteStateFile()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                File.Delete(StatePath);
            }
            string temporaryPath = StatePath + ".tmp";
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
        catch (IOException exception)
        {
            UnityEngine.Debug.LogWarning(
                "Could not delete stale external edit batch state: " + exception.Message);
        }
    }
}
