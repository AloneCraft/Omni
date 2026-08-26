using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using Omni.Editor.Diagnostics;
using Omni.Editor.Manager;
using Omni.Editor.Performance;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

/// <summary>
/// 既に開いているUnity Editorへ、プロジェクト内ファイル経由で限定コマンドを渡します。
/// </summary>
[InitializeOnLoad]
public static class OmniOpenEditorAutomation
{
    private static readonly string DirectoryPath;
    private static readonly string RequestPath;
    private static readonly string ResponsePath;
    private static readonly string PendingTestRequestPath;
    private static readonly string TestResultsPath;
    private static readonly string ProjectTestResultsPath;
    private static readonly string ProfilerExportDirectoryPath;
    private const string ActiveTestRequestIdSessionStateKey =
        "OmniOpenEditorAutomation.ActiveTestRequestId";
    private const string ExportProfilerCommandName = "export-profiler";
    private const string ExportProfilerCommandPrefix = ExportProfilerCommandName + ":";
    private const string BuildPerformanceCommandName = "build-performance";
    private const string BuildPerformanceCommandPrefix = BuildPerformanceCommandName + ":";
    private static double s_NextPoll;
    private static string s_ActiveTestRequestId;
    private static TestRunnerApi s_TestRunnerApi;
    private static EditModeTestCallbacks s_TestCallbacks;

    static OmniOpenEditorAutomation()
    {
        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        DirectoryPath = Path.Combine(projectRoot, "Temp", "OmniOpenEditorAutomation");
        RequestPath = Path.Combine(DirectoryPath, "request.txt");
        ResponsePath = Path.Combine(DirectoryPath, "response.txt");
        PendingTestRequestPath = Path.Combine(DirectoryPath, "active-test-request.txt");
        TestResultsPath = Path.Combine(DirectoryPath, "TestResults.xml");
        ProjectTestResultsPath = Path.Combine(projectRoot, "TestResults.xml");
        ProfilerExportDirectoryPath = Path.Combine(projectRoot, "Temp", "OmniPerformance");
        Directory.CreateDirectory(DirectoryPath);
        ReleaseExternallyClearedPendingTestRequest();
        RestorePendingTestRunAfterDomainReload();
        EditorApplication.update += Poll;
    }

    /// <summary>
    /// 外部復旧で一時要求ファイルだけを消した場合、domain reload後に残る
    /// SessionStateのIDでTest Runnerを永久待機しないよう解放します。
    /// 通常の実行中テストは必ず一時要求ファイルを保持するため影響しません。
    /// </summary>
    private static void ReleaseExternallyClearedPendingTestRequest()
    {
        if (File.Exists(PendingTestRequestPath))
        {
            return;
        }

        s_ActiveTestRequestId = null;
        SessionState.SetString(ActiveTestRequestIdSessionStateKey, string.Empty);
    }

    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < s_NextPoll)
        {
            return;
        }

        s_NextPoll = EditorApplication.timeSinceStartup + 0.25;
        TryCompleteEditModeTestsFromResultFile();
        if (!File.Exists(RequestPath) || EditorApplication.isCompiling)
        {
            return;
        }

        string request;
        try
        {
            request = File.ReadAllText(RequestPath, Encoding.UTF8).Trim();
        }
        catch (IOException)
        {
            return;
        }

        string[] parts = request.Split(new[] { '|' }, 2);
        string id = parts.Length > 0 ? parts[0] : "unknown";
        string command = parts.Length > 1 ? parts[1] : string.Empty;

        // 更新処理中は資産変更を伴う要求を受理しない一方、状態照会だけは残します。
        // これにより Test Runner や AssetDatabase が長時間更新中になった場合でも、
        // 外部自動化側が原因を切り分けられます。
        if (EditorApplication.isUpdating && command != "editor-state")
        {
            return;
        }

        try
        {
            File.Delete(RequestPath);
        }
        catch (IOException)
        {
            return;
        }
        try
        {
            if (command == ExportProfilerCommandName ||
                command.StartsWith(ExportProfilerCommandPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, ExportProfilerCapture(command));
                return;
            }
            if (command == BuildPerformanceCommandName ||
                command.StartsWith(BuildPerformanceCommandPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, BuildPerformancePlayer(command));
                return;
            }

            if (command == "run-editmode-tests")
            {
                StartEditModeTests(id, new[] { "Omni.Manager.Tests" });
                return;
            }

            if (command == "run-galaxy-tests")
            {
                StartEditModeTests(id, new[] { "Omni.Galaxy.Tests" });
                return;
            }

            if (command.StartsWith("verify-sceneview", StringComparison.Ordinal))
            {
                StartSceneViewVerification(id, command);
                return;
            }

            if (command.StartsWith("play-galaxy", StringComparison.Ordinal))
            {
                WriteResponse(id, true, BeginGalaxyPlayCapture(command));
                return;
            }

            if (command.StartsWith("verify-galaxy", StringComparison.Ordinal))
            {
                WriteResponse(id, true, CaptureGalaxyStills(command));
                return;
            }

            string result = command switch
            {
                "refresh" => Refresh(),
                "sync-csharp-project" => SyncCSharpProject(),
                "generate-radial-shaders" => GenerateRadialShaders(),
                "check-generated-shader-errors" => CheckGeneratedShaderErrors(),
                "build-galaxy-scene" => BuildGalaxyScene(),
                "rebuild-galaxy-spheres" => RebuildGalaxySpheres(),
                "rebuild-galaxy-shows" => RebuildGalaxyShows(),
                "rebake-logical-radial" => RadialBaker.RebakeLogicalRadialData(),
            "exit-playmode" => ExitPlayMode(),
            "editor-state" => ReportEditorState(),
            "galaxy-diagnose" => Omni.Galaxy.Editor.GalaxyDiagnostics.Describe(),
            "galaxy-scale-probe" => Omni.Galaxy.Editor.GalaxyScaleProbe.Begin(),
                _ => throw new InvalidOperationException($"Unknown command: {command}"),
            };
            WriteResponse(id, true, result);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            WriteResponse(id, false, exception.ToString());
        }
    }

    private static string Refresh()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);

        // Refresh だけでは、変更したスクリプトが再コンパイルされないことがあります
        // （Auto Refresh の設定やフォーカス状態によって、コンパイルが後回しにされます）。
        // 自動化からは「Refresh が返った＝新しいコードで動く」を保証したいので、
        // 明示的にコンパイルを要求します。
        UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation();
        return "AssetDatabase.Refresh completed (script compilation requested).";
    }

    /// <summary>
    /// Unity自身のCode Editor同期APIで生成済みC#プロジェクトを更新します。
    /// 削除済みスクリプトがcsprojに残る状態を、生成物の手編集なしで解消します。
    /// </summary>
    private static string SyncCSharpProject()
    {
        var syncMethod = typeof(EditorWindow).Assembly
            .GetType("UnityEditor.CodeEditorProjectSync")?
            .GetMethod(
                "SyncEditorProject",
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static);
        if (syncMethod == null)
        {
            throw new InvalidOperationException("UnityのC#プロジェクト同期APIが見つかりません。");
        }

        syncMethod.Invoke(null, null);
        return "C# project synchronization completed.";
    }

    private static string GenerateRadialShaders()
    {
        (int generated, int skipped, System.Collections.Generic.List<string> failed) =
            OmniSrpShaderBatchGenerator.GenerateAll();
        if (failed.Count > 0)
        {
            throw new InvalidOperationException(
                $"Radial shader generation failed={failed.Count}:" +
                Environment.NewLine + string.Join(Environment.NewLine, failed));
        }

        return $"Radial shaders: generated={generated}, skipped={skipped}, failed=0";
    }
    private static string CheckGeneratedShaderErrors()
    {
        System.Collections.Generic.List<OmniShaderErrorChecker.ShaderError> errors =
            OmniShaderErrorChecker.CollectErrors();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Generated shader compile errors={errors.Count}:" +
                Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return "Generated shader compile errors=0";
    }

    /// <summary>
    /// 起動中Editor IPCからProfiler .dataを読み取り専用で集計し、プロジェクト固有の
    /// Temp/OmniPerformanceへJSON/CSVを出力します。
    /// </summary>
    private static string ExportProfilerCapture(string command)
    {
        string capturePath = GetProfilerCapturePath(command);
        string summaryPath = OmniProfilerCaptureExporter.ExportCapture(
            capturePath, ProfilerExportDirectoryPath);
        return $"Profiler capture exported: {summaryPath}";
    }

    /// <summary>
    /// コロンを先頭の命令区切りとして一度だけ消費します。WindowsのG:などのドライブ区切りは
    /// 文字列分割しないため、絶対パスをそのままProfiler exporterへ渡せます。
    /// </summary>
    /// <param name="command">export-profiler:&lt;絶対dataパス&gt;形式のIPCコマンド。</param>
    /// <returns>存在を確認済みの.data絶対パス。</returns>
    private static string GetProfilerCapturePath(string command)
    {
        if (!command.StartsWith(ExportProfilerCommandPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "export-profilerには export-profiler:<.dataの絶対パス> を指定してください。",
                nameof(command));
        }

        string capturePath = command.Substring(ExportProfilerCommandPrefix.Length).Trim();
        if (string.IsNullOrWhiteSpace(capturePath))
        {
            throw new ArgumentException(
                "export-profilerには読み込む.dataの絶対パスを指定してください。",
                nameof(command));
        }

        if (!IsAbsoluteProfilerCapturePath(capturePath))
        {
            throw new ArgumentException(
                "export-profilerには読み込む.dataの絶対パスを指定してください。",
                nameof(command));
        }

        if (!string.Equals(
            Path.GetExtension(capturePath), ".data", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "export-profilerにはUnity Profilerの.dataを指定してください。",
                nameof(command));
        }

        string fullCapturePath = Path.GetFullPath(capturePath);
        if (!File.Exists(fullCapturePath))
        {
            throw new FileNotFoundException(
                "Profiler captureが見つかりません。", fullCapturePath);
        }

        return fullCapturePath;
    }

    /// <summary>
    /// Build Settingsを変更せず、許可済みのGalaxyまたはScaleだけで性能計測Playerを生成します。
    /// Builderが返すIL2CPP未導入などの例外は、IPC応答へそのまま返します。
    /// </summary>
    /// <param name="command">build-performance:Galaxyまたはbuild-performance:Scale。</param>
    /// <returns>生成済み実行ファイルの絶対パス。</returns>
    private static string BuildPerformancePlayer(string command)
    {
        string sceneName = GetPerformanceBenchmarkSceneName(command);
        return Omni.Editor.Performance.OmniPerformancePlayerBuilder.BuildForScene(
            sceneName, null);
    }

    /// <summary>
    /// 性能計測Playerに許可するシーン名を厳密に解決し、不正入力をビルド開始前に拒否します。
    /// </summary>
    /// <param name="command">IPCから渡された完全な性能計測コマンド。</param>
    /// <returns>Builderへ渡す正規化済みのGalaxyまたはScale。</returns>
    private static string GetPerformanceBenchmarkSceneName(string command)
    {
        if (!command.StartsWith(BuildPerformanceCommandPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "build-performanceにはGalaxyまたはScaleを指定してください。",
                nameof(command));
        }

        string sceneName = command.Substring(BuildPerformanceCommandPrefix.Length);
        if (string.Equals(sceneName, "Galaxy", StringComparison.Ordinal))
        {
            return "Galaxy";
        }

        if (string.Equals(sceneName, "Scale", StringComparison.Ordinal))
        {
            return "Scale";
        }

        throw new ArgumentException(
            "build-performanceにはGalaxyまたはScaleを指定してください。",
            nameof(command));
    }

    /// <summary>
    /// Windowsで相対パスやドライブ相対のC:を拒否し、ドライブ完全修飾またはUNCだけを通します。
    /// </summary>
    private static bool IsAbsoluteProfilerCapturePath(string path)
    {
        if (path.Length >= 3 &&
            IsAsciiLetter(path[0]) &&
            path[1] == ':' &&
            IsDirectorySeparator(path[2]))
        {
            return true;
        }

        return path.Length >= 2 &&
            IsDirectorySeparator(path[0]) &&
            IsDirectorySeparator(path[1]);
    }

    private static bool IsAsciiLetter(char value)
    {
        return value >= 'A' && value <= 'Z' ||
            value >= 'a' && value <= 'z';
    }

    private static bool IsDirectorySeparator(char value)
    {
        return value == '\\' || value == '/';
    }

    /// <summary>
    /// 生きているScene Viewを駆動して、ナビゲーションの不変条件を検証します。
    /// 書式: verify-sceneview[:シナリオ名]（既定は all）。
    /// </summary>
    private static void StartSceneViewVerification(string requestId, string command)
    {
        string scenario = "all";
        int separator = command.IndexOf(':');
        if (separator >= 0 && separator + 1 < command.Length)
        {
            scenario = command.Substring(separator + 1).Trim();
        }

        OmniSceneViewVerification.Run(
            scenario, (succeeded, body) => WriteResponse(requestId, succeeded, body));
    }

    /// <summary>
    /// Playモードに入ったままのエディタを編集モードへ戻します。
    /// 自動化が途中で失敗したあとの復旧用です。
    /// </summary>
    private static string ExitPlayMode()
    {
        if (!EditorApplication.isPlaying)
        {
            return "Editor is not in play mode.";
        }

        EditorApplication.ExitPlaymode();
        return "Requested exit from play mode.";
    }

    /// <summary>
    /// エディタの現在状態を返します。自動化が固まったときの切り分け用です。
    /// </summary>
    private static string ReportEditorState()
    {
        return $"isPlaying={EditorApplication.isPlaying}, " +
            $"isCompiling={EditorApplication.isCompiling}, " +
            $"isUpdating={EditorApplication.isUpdating}, " +
            $"scene={UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path}";
    }

    /// <summary>
    /// Galaxyデモシーンを再生成します。メッシュ・マテリアル・ショー定義も併せて作り直します。
    /// </summary>
    private static string BuildGalaxyScene()
    {
        string path = Omni.Galaxy.Editor.GalaxySceneBuilder.Build();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return $"Galaxy scene built: {path}";
    }

    /// <summary>
    /// Galaxy共有球メッシュだけを再保存します。Scene・環・Material・Show定義は変更しません。
    /// </summary>
    private static string RebuildGalaxySpheres()
    {
        const string menuPath = "Tools/Omni/Galaxy/Rebuild Sphere Meshes";
        if (!EditorApplication.ExecuteMenuItem(menuPath))
        {
            throw new InvalidOperationException($"Galaxy sphere mesh menu was not found: {menuPath}");
        }

        return "Galaxy shared sphere meshes rebuilt.";
    }

    /// <summary>
    /// Galaxy Show定義3資産だけを再保存します。Scene・Mesh・Material・Shaderは変更しません。
    /// </summary>
    private static string RebuildGalaxyShows()
    {
        const string menuPath = "Tools/Omni/Galaxy/Rebuild Shows";
        if (!EditorApplication.ExecuteMenuItem(menuPath))
        {
            throw new InvalidOperationException($"Galaxy show menu was not found: {menuPath}");
        }

        return "Galaxy show assets rebuilt.";
    }

    /// <summary>
    /// Galaxyデモの指定時刻の絵を編集モードのまま撮影します。
    /// 書式: verify-galaxy[:プリセット[:時刻,時刻,...]]（既定は standard の各カット中央）。
    /// </summary>
    /// <summary>
    /// GalaxyデモのPlayモード撮影を開始します。すぐ返るので、完了は
    /// Temp/GalaxyVerification/result.txt の出現で判断してください。
    /// 書式: play-galaxy[:プリセット[:時刻,時刻,...]]。
    /// </summary>
    private static string BeginGalaxyPlayCapture(string command)
    {
        string arguments = string.Empty;
        int separator = command.IndexOf(':');
        if (separator >= 0 && separator + 1 < command.Length)
        {
            arguments = command.Substring(separator + 1).Trim();
        }

        return Omni.Galaxy.Editor.GalaxyPlayModeCapture.Begin(arguments);
    }

    private static string CaptureGalaxyStills(string command)
    {
        string arguments = string.Empty;
        int separator = command.IndexOf(':');
        if (separator >= 0 && separator + 1 < command.Length)
        {
            arguments = command.Substring(separator + 1).Trim();
        }

        return Omni.Galaxy.Editor.GalaxyStillCapture.Capture(arguments);
    }

    /// <summary>
    /// EditModeテストを実行します。
    /// </summary>
    /// <param name="requestId">応答を書き戻すためのリクエストID。</param>
    /// <param name="assemblyNames">実行対象のテストアセンブリ名。</param>
    private static void StartEditModeTests(string requestId, string[] assemblyNames)
    {
        if (!string.IsNullOrEmpty(s_ActiveTestRequestId))
        {
            throw new InvalidOperationException(
                $"EditMode tests are already running for {s_ActiveTestRequestId}.");
        }

        DisposeTestCallbacks();
        DeletePreviousTestResults();
        SetActiveTestRequestId(requestId);
        EnsureTestCallbacksRegistered();
        try
        {
            s_TestRunnerApi.Execute(new ExecutionSettings(new Filter
            {
                testMode = TestMode.EditMode,
                assemblyNames = assemblyNames,
            }));
        }
        catch
        {
            ReleaseTestRunner();
            throw;
        }
    }

    private static bool CompleteEditModeTests(
        ITestResultAdaptor result, string failureDetails)
    {
        if (!TryTakeActiveTestRequestId(out string requestId))
        {
            return false;
        }

        bool succeeded = result.FailCount == 0;
        string body =
            $"EditMode tests: passed={result.PassCount}, failed={result.FailCount}, " +
            $"skipped={result.SkipCount}, inconclusive={result.InconclusiveCount}, " +
            $"duration={result.Duration:F3}s";
        if (!string.IsNullOrWhiteSpace(failureDetails))
        {
            body += Environment.NewLine + failureDetails.TrimEnd();
        }

        ReleaseTestRunner();
        WriteResponse(requestId, succeeded, body);
        return true;
    }
    private static void ReleaseTestRunner()
    {
        DisposeTestCallbacks();
        ClearActiveTestRequestId();
    }

    private static void DisposeTestCallbacks()
    {
        if (s_TestRunnerApi != null && s_TestCallbacks != null)
        {
            s_TestRunnerApi.UnregisterCallbacks(s_TestCallbacks);
        }

        if (s_TestRunnerApi != null)
        {
            UnityEngine.Object.DestroyImmediate(s_TestRunnerApi);
        }

        s_TestRunnerApi = null;
        s_TestCallbacks = null;
    }

    /// <summary>
    /// domain reload 後に残るテスト要求を復元します。TestRunner の callback holder 自体は
    /// シリアライズされないため、進行中なら再登録し、既に完了済みなら TestResults.xml を
    /// 先に読み取って PowerShell 側へ正しい要求IDで応答します。
    /// </summary>
    private static void RestorePendingTestRunAfterDomainReload()
    {
        if (!HasPendingTestRequest())
        {
            return;
        }

        if (!TryCompleteEditModeTestsFromResultFile())
        {
            EnsureTestCallbacksRegistered();
        }
    }

    private static void EnsureTestCallbacksRegistered()
    {
        if (s_TestRunnerApi != null)
        {
            return;
        }

        s_TestRunnerApi = ScriptableObject.CreateInstance<TestRunnerApi>();
        s_TestCallbacks = new EditModeTestCallbacks();
        s_TestRunnerApi.RegisterCallbacks(s_TestCallbacks);
    }

    private static void DeletePreviousTestResults()
    {
        if (File.Exists(TestResultsPath))
        {
            File.Delete(TestResultsPath);
        }
    }

    /// <summary>
    /// callback が reload で失われた場合でも、完全に書き終えた NUnit XML から結果を返します。
    /// XML が途中までしか書かれていない間は解析に失敗して次の Poll で再試行します。
    /// </summary>
    private static bool TryCompleteEditModeTestsFromResultFile()
    {
        if (!HasPendingTestRequest() ||
            !TryReadTestResultResponse(out bool succeeded, out string body) ||
            !TryTakeActiveTestRequestId(out string requestId))
        {
            return false;
        }

        ReleaseTestRunner();
        WriteResponse(requestId, succeeded, body);
        return true;
    }

    private static bool TryReadTestResultResponse(out bool succeeded, out string body)
    {
        succeeded = false;
        body = string.Empty;
        return TryReadTestResultResponse(TestResultsPath, out succeeded, out body) ||
            TryReadTestResultResponse(ProjectTestResultsPath, out succeeded, out body);
    }

    private static bool TryReadTestResultResponse(
        string path, out bool succeeded, out string body)
    {
        succeeded = false;
        body = string.Empty;
        try
        {
            if (!File.Exists(path) || !IsCurrentTestResultFile(path))
            {
                return false;
            }

            return TryBuildTestResultResponse(
                File.ReadAllText(path, Encoding.UTF8), out succeeded, out body);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsCurrentTestResultFile(string path)
    {
        if (!TryReadPersistedTestStartTimeUtc(out DateTime startedUtc))
        {
            // 旧実装が残した SessionState だけの要求は時刻を持たないため、
            // 完了済み XML を一度だけ回収して stale 要求を解放します。
            return true;
        }

        return File.GetLastWriteTimeUtc(path) >= startedUtc;
    }

    /// <summary>
    /// 完全な NUnit test-run XML だけを、PowerShell 応答に必要な集計値へ変換します。
    /// </summary>
    private static bool TryBuildTestResultResponse(
        string xml, out bool succeeded, out string body)
    {
        succeeded = false;
        body = string.Empty;
        try
        {
            var document = new XmlDocument { XmlResolver = null };
            document.LoadXml(xml);
            XmlElement root = document.DocumentElement;
            if (root == null || root.Name != "test-run" ||
                string.IsNullOrEmpty(root.GetAttribute("result")) ||
                !TryReadTestResultInt(root, "passed", out int passed) ||
                !TryReadTestResultInt(root, "failed", out int failed) ||
                !TryReadTestResultInt(root, "skipped", out int skipped) ||
                !TryReadTestResultInt(root, "inconclusive", out int inconclusive) ||
                !double.TryParse(root.GetAttribute("duration"), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double duration))
            {
                return false;
            }

            succeeded = failed == 0;
            body =
                $"EditMode tests: passed={passed}, failed={failed}, " +
                $"skipped={skipped}, inconclusive={inconclusive}, " +
                $"duration={duration.ToString("F3", CultureInfo.InvariantCulture)}s" +
                Environment.NewLine +
                "Recovered from TestResults.xml after a domain reload.";
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static bool TryReadTestResultInt(
        XmlElement element, string attributeName, out int value)
    {
        return int.TryParse(element.GetAttribute(attributeName), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out value);
    }
    /// <summary>
    /// 実行中のテスト要求IDを、domain reload をまたいで復元します。
    /// Unity Test Runner は実行中にアセンブリを再読み込みできるため、静的フィールドだけでは
    /// PowerShell 側が待機する応答先を失います。SessionState はEditor起動中の再読み込み後も
    /// 保持されるため、テスト完了時の応答にだけこの短命な値を使います。
    /// </summary>
    private static string GetActiveTestRequestId()
    {
        if (string.IsNullOrEmpty(s_ActiveTestRequestId))
        {
            s_ActiveTestRequestId = ReadPersistedTestRequestId();
            if (string.IsNullOrEmpty(s_ActiveTestRequestId))
            {
                s_ActiveTestRequestId = SessionState.GetString(
                    ActiveTestRequestIdSessionStateKey, string.Empty);
            }
        }

        return s_ActiveTestRequestId;
    }

    private static bool HasPendingTestRequest()
    {
        return !string.IsNullOrEmpty(s_ActiveTestRequestId) ||
            !string.IsNullOrEmpty(ReadPersistedTestRequestId()) ||
            !string.IsNullOrEmpty(SessionState.GetString(
                ActiveTestRequestIdSessionStateKey, string.Empty));
    }

    /// <summary>
    /// 新しいテスト要求IDを静的キャッシュとdomain reload耐性のある一時領域へ同時に保存します。
    /// </summary>
    private static void SetActiveTestRequestId(string requestId)
    {
        s_ActiveTestRequestId = requestId ?? string.Empty;
        SessionState.SetString(ActiveTestRequestIdSessionStateKey, s_ActiveTestRequestId);
        File.WriteAllText(
            PendingTestRequestPath,
            s_ActiveTestRequestId + "|" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture),
            new UTF8Encoding(false));
    }

    /// <summary>
    /// テスト完了または開始失敗後に、次の自動化要求を妨げないよう一時IDを消去します。
    /// </summary>
    private static void ClearActiveTestRequestId()
    {
        s_ActiveTestRequestId = null;
        SessionState.SetString(ActiveTestRequestIdSessionStateKey, string.Empty);
        try
        {
            if (File.Exists(PendingTestRequestPath))
            {
                File.Delete(PendingTestRequestPath);
            }
        }
        catch (IOException)
        {
        }
    }

    private static string ReadPersistedTestRequestId()
    {
        return TryReadPersistedTestRequest(out string requestId, out _)
            ? requestId
            : string.Empty;
    }

    private static bool TryReadPersistedTestStartTimeUtc(out DateTime startedUtc)
    {
        return TryReadPersistedTestRequest(out _, out startedUtc);
    }

    private static bool TryReadPersistedTestRequest(
        out string requestId, out DateTime startedUtc)
    {
        requestId = string.Empty;
        startedUtc = default;
        try
        {
            if (!File.Exists(PendingTestRequestPath))
            {
                return false;
            }

            string[] values = File.ReadAllText(PendingTestRequestPath, Encoding.UTF8)
                .Trim()
                .Split(new[] { '|' }, 2);
            requestId = values.Length > 0 ? values[0] : string.Empty;
            if (string.IsNullOrEmpty(requestId) || values.Length != 2 ||
                !long.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out long ticks))
            {
                return false;
            }

            startedUtc = new DateTime(ticks, DateTimeKind.Utc);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryTakeActiveTestRequestId(out string requestId)
    {
        requestId = GetActiveTestRequestId();
        if (string.IsNullOrEmpty(requestId))
        {
            return false;
        }

        ClearActiveTestRequestId();
        return true;
    }
    private sealed class EditModeTestCallbacks : ICallbacks
    {
        private const int MaxReportedFailures = 25;
        private readonly StringBuilder m_Failures = new StringBuilder();
        private int m_ReportedFailures;

        public void RunStarted(ITestAdaptor testsToRun)
        {
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            if (!HasPendingTestRequest())
            {
                return;
            }

            TestRunnerApi.SaveResultToFile(result, TestResultsPath);
            string failures = m_Failures.ToString();
            EditorApplication.delayCall += () =>
            {
                CompleteEditModeTests(result, failures);
            };
        }

        public void TestStarted(ITestAdaptor test)
        {
        }

        public void TestFinished(ITestResultAdaptor result)
        {
            if (!HasPendingTestRequest() || result.HasChildren || result.FailCount == 0 ||
                m_ReportedFailures >= MaxReportedFailures)
            {
                return;
            }

            m_ReportedFailures++;
            m_Failures.AppendLine($"FAIL {result.FullName}: {result.Message}");
            if (!string.IsNullOrWhiteSpace(result.StackTrace))
            {
                m_Failures.AppendLine(result.StackTrace);
            }
        }
    }

    private static void WriteResponse(string id, bool succeeded, string body)
    {
        string status = succeeded ? "OK" : "ERROR";
        File.WriteAllText(
            ResponsePath,
            $"{id}|{status}\n{body}",
            new UTF8Encoding(false));
    }
}
