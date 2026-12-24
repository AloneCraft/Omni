#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.Editor.Performance
{
    /// <summary>
    /// Profiler履歴の末尾進行とScene View再描画要求を1対1で同期します。
    /// </summary>
    /// <remarks>
    /// GardenSceneの計測中だけ使用します。Profiler indexが前進するまでは次の
    /// repaintを許可しないため、Editorのアイドル状態へ再描画ループを持ち込みません。
    /// </remarks>
    internal sealed class ProfilerCaptureFramePump
    {
        private readonly int m_TargetFrameCount;
        private readonly int m_MaximumHistoryFrameCount;
        private readonly Func<int, int> m_GetNextFrameIndex;
        private int m_FirstFrameIndex = -1;
        private int m_LastFrameIndex = -1;
        private int m_CapturedFrameCount;
        private bool m_HasHistorySnapshot;
        private bool m_HasObservedValidFrameIndex;

        /// <summary>
        /// フレーム駆動状態を初期化します。
        /// </summary>
        /// <param name="targetFrameCount">完了に必要なProfilerフレーム数です。</param>
        /// <param name="maximumHistoryFrameCount">履歴走査の安全上限です。</param>
        /// <param name="getNextFrameIndex">Profiler履歴の次indexを返す関数です。</param>
        /// <param name="startTime">Editor起動後秒で表す収集開始時刻です。</param>
        internal ProfilerCaptureFramePump(
            int targetFrameCount,
            int maximumHistoryFrameCount,
            Func<int, int> getNextFrameIndex,
            double startTime)
        {
            m_TargetFrameCount = Math.Max(1, targetFrameCount);
            m_MaximumHistoryFrameCount = Math.Max(1, maximumHistoryFrameCount);
            m_GetNextFrameIndex = getNextFrameIndex ??
                throw new ArgumentNullException(nameof(getNextFrameIndex));
            LastAdvance = startTime;
        }

        internal int CapturedFrameCount => m_CapturedFrameCount;

        internal int FirstFrameIndex => m_FirstFrameIndex;

        internal int LastFrameIndex => m_LastFrameIndex;

        internal bool RepaintInFlight { get; private set; }

        internal double LastAdvance { get; private set; }

        internal bool IsComplete => m_CapturedFrameCount >= m_TargetFrameCount;

        /// <summary>
        /// 目標に届く前に古いフレームが捨てられ、履歴がこれ以上増えない状態です。待っても完了しません。
        /// </summary>
        internal bool IsHistoryFull { get; private set; }

        /// <summary>
        /// 現在のProfiler履歴を観測し、前回末尾からの増分だけを数えます。
        /// </summary>
        /// <param name="firstFrameIndex">ProfilerDriver.firstFrameIndexです。</param>
        /// <param name="lastFrameIndex">ProfilerDriver.lastFrameIndexです。</param>
        /// <param name="now">Editor起動後秒で表す観測時刻です。</param>
        /// <returns>Profilerの末尾indexが前進した場合はtrueです。</returns>
        internal bool Observe(int firstFrameIndex, int lastFrameIndex, double now)
        {
            int previousLastFrameIndex = m_LastFrameIndex;
            bool hadObservedValidFrameIndex = m_HasObservedValidFrameIndex;

            if (firstFrameIndex < 0 || lastFrameIndex < firstFrameIndex)
            {
                // ClearAllFrames後の空履歴です。既に発行したrepaintは、新しい末尾が
                // 実際に現れるまでoutstandingのまま保持します。
                m_FirstFrameIndex = firstFrameIndex;
                m_LastFrameIndex = lastFrameIndex;
                m_CapturedFrameCount = 0;
                m_HasHistorySnapshot = false;
                m_HasObservedValidFrameIndex = false;
                return false;
            }

            bool droppedOldest = m_HasHistorySnapshot && firstFrameIndex > m_FirstFrameIndex;
            int previousCapturedFrameCount = m_CapturedFrameCount;
            bool requiresRebuild = !m_HasHistorySnapshot ||
                firstFrameIndex != m_FirstFrameIndex ||
                lastFrameIndex < m_LastFrameIndex;

            if (requiresRebuild)
            {
                if (!TryCountRange(firstFrameIndex, lastFrameIndex, out m_CapturedFrameCount))
                {
                    // 履歴が同時に更新された場合は次Tickで再構築します。推測値で完了
                    // させるとサンプル不足になるため、ここでは0へ倒します。
                    m_CapturedFrameCount = 0;
                    m_HasHistorySnapshot = false;
                }
                else
                {
                    m_HasHistorySnapshot = true;
                }
            }
            else if (lastFrameIndex != m_LastFrameIndex)
            {
                if (TryCountForward(m_LastFrameIndex, lastFrameIndex, out int addedFrameCount))
                {
                    m_CapturedFrameCount = Math.Min(
                        m_MaximumHistoryFrameCount,
                        m_CapturedFrameCount + addedFrameCount);
                }
                else if (!TryCountRange(
                             firstFrameIndex,
                             lastFrameIndex,
                             out m_CapturedFrameCount))
                {
                    m_CapturedFrameCount = 0;
                    m_HasHistorySnapshot = false;
                }
            }

            m_FirstFrameIndex = firstFrameIndex;
            m_LastFrameIndex = lastFrameIndex;
            m_HasObservedValidFrameIndex = true;
            IsHistoryFull = droppedOldest && m_HasHistorySnapshot && !IsComplete &&
                m_CapturedFrameCount <= previousCapturedFrameCount;

            bool advanced = !hadObservedValidFrameIndex ||
                lastFrameIndex != previousLastFrameIndex;
            if (advanced)
            {
                RepaintInFlight = false;
                LastAdvance = now;
            }

            return advanced;
        }

        /// <summary>
        /// 未完了かつ未発行のときだけ、対象Scene Viewの次フレームを要求します。
        /// </summary>
        /// <param name="blocked">コンパイルまたはAsset更新中ならtrueです。</param>
        /// <param name="requestRepaint">SceneView.RepaintとPlayerLoop要求を行う処理です。</param>
        /// <returns>今回新しく要求を発行した場合はtrueです。</returns>
        internal bool TryRequestRepaint(bool blocked, Action requestRepaint)
        {
            if (blocked || IsComplete || RepaintInFlight)
            {
                return false;
            }

            if (requestRepaint == null)
            {
                throw new ArgumentNullException(nameof(requestRepaint));
            }

            RepaintInFlight = true;
            try
            {
                requestRepaint();
                return true;
            }
            catch
            {
                RepaintInFlight = false;
                throw;
            }
        }

        /// <summary>
        /// terminal状態へ入る前にoutstanding repaintを破棄します。
        /// </summary>
        internal void Stop()
        {
            RepaintInFlight = false;
        }

        private bool TryCountForward(int fromFrameIndex, int toFrameIndex, out int count)
        {
            count = 0;
            int current = fromFrameIndex;
            while (current != toFrameIndex && count < m_MaximumHistoryFrameCount)
            {
                int next = m_GetNextFrameIndex(current);
                if (next <= current)
                {
                    return false;
                }

                current = next;
                count++;
            }

            return current == toFrameIndex;
        }

        private bool TryCountRange(int firstFrameIndex, int lastFrameIndex, out int count)
        {
            count = 1;
            int current = firstFrameIndex;
            while (current != lastFrameIndex && count < m_MaximumHistoryFrameCount)
            {
                int next = m_GetNextFrameIndex(current);
                if (next <= current)
                {
                    count = 0;
                    return false;
                }

                current = next;
                count++;
            }

            if (current == lastFrameIndex)
            {
                return true;
            }

            count = 0;
            return false;
        }
    }

    /// <summary>
    /// 外部自動化がProfiler収集のphase境界・停滞・terminal状態を監視するJSON契約です。
    /// sample中の周期書き込みは計測を汚すため行いません。
    /// </summary>
    [Serializable]
    internal sealed class ProfilerCaptureStatusSnapshot
    {
        public string phase;
        public int count;
        public int target;
        public int firstFrameIndex;
        public int lastFrameIndex;
        public double lastAdvance;
        public double elapsed;
        public double deadline;
        public double deadlineRemaining;
        public string sceneViewEntityId;
        public string sceneView;
        public bool repaintInFlight;
        public bool isCompiling;
        public bool isUpdating;
        public string outputPath;
        public string message;
        public string updatedUtc;
    }

    /// <summary>
    /// Profiler capture状態を同一ディレクトリ内の一時ファイルから原子的に公開します。
    /// </summary>
    internal static class ProfilerCaptureStatusFile
    {
        private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(false);

        /// <summary>
        /// JSON snapshotを一時ファイルへ書き、同一volume内で置換します。
        /// </summary>
        /// <param name="path">公開先JSONの絶対パスです。</param>
        /// <param name="snapshot">公開するcapture状態です。</param>
        internal static void WriteAtomic(string path, ProfilerCaptureStatusSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Status path is empty.", nameof(path));
            }

            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporaryPath = path + ".tmp";
            File.WriteAllText(
                temporaryPath,
                JsonUtility.ToJson(snapshot, prettyPrint: true) + Environment.NewLine,
                Utf8WithoutBom);

            if (File.Exists(path))
            {
                File.Replace(temporaryPath, path, null);
            }
            else
            {
                File.Move(temporaryPath, path);
            }
        }
    }

    /// <summary>
    /// 操作時Profiler診断中だけ、対象Scene Viewの論理カメラを微小量ずつ往復させます。
    /// </summary>
    /// <remarks>
    /// GardenSceneで実際のナビゲーションと同じ
    /// <see cref="Omni.Logical.SceneViewViewportController.TryTranslateCamera(SceneView,in Omni.Logical.Vector3)"/>
    /// を通します。適用済み差分の収支だけを保持し、中断・失敗を含む破棄時に逆差分を適用するため、
    /// Scene、Prefab、Scene Viewの回転・サイズを変更しません。
    /// </remarks>
    internal sealed class ProfilerSceneViewMotionDriver : IDisposable
    {
        private readonly SceneView m_SceneView;
        private readonly Omni.Logical.Vector3 m_PositiveStep;
        private readonly Omni.Logical.Vector3 m_NegativeStep;
        private int m_AppliedStepBalance;
        private bool m_NextStepIsPositive = true;
        private bool m_Disposed;

        internal ProfilerSceneViewMotionDriver(SceneView sceneView)
        {
            m_SceneView = sceneView != null
                ? sceneView
                : throw new ArgumentNullException(nameof(sceneView));
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(0.25f, 0.0f, 0.0f), out m_PositiveStep) ||
                !Omni.Logical.Vector3.TryNegate(m_PositiveStep, out m_NegativeStep) ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out _))
            {
                throw new InvalidOperationException(
                    "The target Scene View does not have an available logical viewport state.");
            }
        }

        /// <summary>次のProfilerフレーム用に+X/-Xを交互に1回だけ適用します。</summary>
        internal void ApplyNextStep()
        {
            if (m_Disposed)
            {
                throw new ObjectDisposedException(nameof(ProfilerSceneViewMotionDriver));
            }

            Omni.Logical.Vector3 delta = m_NextStepIsPositive
                ? m_PositiveStep
                : m_NegativeStep;
            if (!Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                    m_SceneView, delta))
            {
                throw new InvalidOperationException(
                    "Failed to apply the diagnostic logical Scene View camera motion.");
            }

            m_AppliedStepBalance += m_NextStepIsPositive ? 1 : -1;
            m_NextStepIsPositive = !m_NextStepIsPositive;
        }

        /// <summary>未相殺の診断差分だけを逆適用し、開始位置へbit一致で戻します。</summary>
        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;
            if (m_AppliedStepBalance == 0 || m_SceneView == null)
            {
                return;
            }

            Omni.Logical.Vector3 restoration = m_AppliedStepBalance > 0
                ? m_NegativeStep
                : m_PositiveStep;
            if (!Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                    m_SceneView, restoration))
            {
                throw new InvalidOperationException(
                    "Failed to restore the logical Scene View camera after diagnostic motion.");
            }

            m_AppliedStepBalance = 0;
        }
    }

    /// <summary>
    /// 起動中のUnity EditorのProfiler履歴を、指定フレーム数だけ収集して.dataへ保存します。
    /// </summary>
    /// <remarks>
    /// 収集中はEditor profilerを有効化し、既存履歴を消去します。収集完了後は開始前の
    /// profileEditor/profileGPU設定へ戻します。保存後の.data集計は
    /// <see cref="OmniProfilerCaptureExporter"/>へ委譲します。
    /// </remarks>
    [InitializeOnLoad]
    public static class OmniProfilerCaptureSession
    {
        internal const int DiagnosticWarmupFrameCount = 5;
        internal const int DiagnosticSampleFrameCount = 30;
        private const int DefaultWarmupFrameCount = 120;
        private const int DefaultSampleFrameCount = 600;
        private const int MaximumHistoryFrameCount = 4096;
        private const double CaptureTimeoutSeconds = 900.0;
        private const double StallThresholdSeconds = 30.0;
        private const int StatusQuiescenceWarmupFrameCount = 10;
        private static readonly string DefaultStatusFilePath = Path.GetFullPath(
            Path.Combine(
                Application.dataPath,
                "..",
                "Temp",
                "OmniOpenEditorAutomation",
                "profiler-capture-status.json"));
        private static bool s_Active;
        private static bool s_SaveAttempted;
        private static bool s_FinishStarted;
        private static int s_WarmupFrameCount;
        private static int s_TargetFrameCount;
        private static string s_OutputPath;
        private static Action<bool, string> s_Completion;
        private static bool s_PreviousProfileEditor;
        private static bool s_PreviousProfileGpu;
        private static bool s_PreviousEnabled;
        private static RadialWarpEnabledCaptureOverride s_TemporaryWarpOverride;
        private static ProfilerSceneViewMotionDriver s_CameraMotionDriver;
        private static bool s_PreviousHoverSuppressed;
        private static bool s_HoverOverrideApplied;
        private static ProfilerCaptureFramePump s_FramePump;
        private static SceneView s_TargetSceneView;
        private static ulong s_TargetSceneViewEntityId;
        private static string s_TargetSceneViewTitle;
        private static double s_StartTime;
        private static double s_Deadline;
        private static string s_LastStatusPhase;
        private static string s_TerminalPhaseOverride;
        private static bool s_StatusWriteWarningLogged;
        // GPU Profilerは GardenScene の D3D12 で Editor を落とすことがあるため、CPU-only採取でも
        // GPU全体の時間だけは FrameTimingManager から集めます（warmup後のフレームだけ）。
        private static readonly List<double> s_FrameTimingGpuMs = new();
        private static readonly List<double> s_FrameTimingCpuMs = new();
        private static readonly FrameTiming[] s_FrameTimingBuffer = new FrameTiming[1];
        private static ulong s_LastFrameTimingStart;

        /// <summary>
        /// EditModeテストが実プロジェクトのstatusを上書きしないための出力先差替えです。
        /// </summary>
        internal static string StatusPathOverrideForTests { get; set; }

        /// <summary>
        /// EditModeテストから、capture外に再描画要求が出ないことを観測する差替えです。
        /// </summary>
        internal static Action<SceneView> RepaintRequestOverrideForTests { get; set; }

        static OmniProfilerCaptureSession()
        {
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForAssemblyReload;
            EditorApplication.quitting += AbortForEditorQuit;
        }

        /// <summary>
        /// 収集を開始します。呼び出し元は完了callbackでIPC応答などを返します。
        /// </summary>
        public static void Begin(
            string outputPath,
            int warmupFrameCount,
            int sampleFrameCount,
            Action<bool, string> completion)
        {
            Begin(
                outputPath,
                warmupFrameCount,
                sampleFrameCount,
                profileGpu: true,
                completion);
        }

        /// <summary>
        /// GPU計測の有無を明示してProfiler収集を開始します。
        /// </summary>
        /// <param name="outputPath">保存する.dataの絶対パスです。</param>
        /// <param name="warmupFrameCount">統計対象の前に収集するwarmupフレーム数です。</param>
        /// <param name="sampleFrameCount">warmup後に収集するフレーム数です。</param>
        /// <param name="profileGpu">GPU Profilerも有効化する場合はtrueです。</param>
        /// <param name="completion">保存完了または失敗を受け取るcallbackです。</param>
        public static void Begin(
            string outputPath,
            int warmupFrameCount,
            int sampleFrameCount,
            bool profileGpu,
            Action<bool, string> completion)
        {
            BeginInternal(
                outputPath,
                warmupFrameCount,
                sampleFrameCount,
                profileGpu,
                temporaryWarpEnabled: null,
                cameraMotion: false,
                suppressHoverRefresh: false,
                completion);
        }

        private static void BeginInternal(
            string outputPath,
            int warmupFrameCount,
            int sampleFrameCount,
            bool profileGpu,
            bool? temporaryWarpEnabled,
            bool cameraMotion,
            bool suppressHoverRefresh,
            Action<bool, string> completion)
        {
            if (s_Active)
            {
                throw new InvalidOperationException(OmniL10n.Tr("A Profiler capture is already running."));
            }

            string fullOutputPath = ValidateOutputPath(outputPath);
            int warmup = Math.Max(0, warmupFrameCount);
            int sample = Math.Max(1, sampleFrameCount);
            double startTime = EditorApplication.timeSinceStartup;
            s_WarmupFrameCount = warmup;
            s_TargetFrameCount = checked(warmup + sample);
            s_OutputPath = fullOutputPath;
            s_Completion = completion;
            s_PreviousProfileEditor = ProfilerDriver.profileEditor;
            s_PreviousProfileGpu = ProfilerDriver.profileGPU;
            s_PreviousEnabled = ProfilerDriver.enabled;
            s_FramePump = new ProfilerCaptureFramePump(
                s_TargetFrameCount,
                MaximumHistoryFrameCount,
                ProfilerDriver.GetNextFrameIndex,
                startTime);
            s_StartTime = startTime;
            s_SaveAttempted = false;
            s_FinishStarted = false;
            s_LastStatusPhase = null;
            s_TerminalPhaseOverride = null;
            s_StatusWriteWarningLogged = false;
            s_FrameTimingGpuMs.Clear();
            s_FrameTimingCpuMs.Clear();
            s_LastFrameTimingStart = 0UL;
            s_Active = true;
            s_Deadline = startTime + CaptureTimeoutSeconds;

            try
            {
                if (temporaryWarpEnabled.HasValue)
                {
                    s_TemporaryWarpOverride = new RadialWarpEnabledCaptureOverride(
                        temporaryWarpEnabled.Value);
                }

                if (suppressHoverRefresh)
                {
                    s_PreviousHoverSuppressed=
                        OmniSceneHover.SetRefreshSuppressedForDiagnostics(true);
                    s_HoverOverrideApplied=true;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath));
                ProfilerDriver.ClearAllFrames();
                // GardenSceneのD3D12調査では、GPU Profilerを長時間有効化すると
                // device errorでEditorごと終了する場合があります。CPU-only計測は
                // 呼び出し側が明示し、開始前の設定は完了時に必ず復元します。
                ProfilerDriver.profileGPU = profileGpu;
                ProfilerDriver.profileEditor = true;
                ProfilerDriver.enabled = true;
                TrySelectTargetSceneView();
                if (cameraMotion)
                {
                    s_CameraMotionDriver = new ProfilerSceneViewMotionDriver(
                        s_TargetSceneView ?? throw new InvalidOperationException(
                            "A Scene View is required for camera-motion Profiler capture."));
                }
                TryWriteStatusSnapshot("Starting", string.Empty, force: true);
            }
            catch (Exception exception)
            {
                try
                {
                    RestoreCaptureSettings();
                }
                catch (Exception restorationException)
                {
                    Debug.LogException(restorationException);
                }
                finally
                {
                    s_FramePump?.Stop();
                    TryWriteStatusSnapshot("Failed", exception.ToString(), force: true);
                    ClearState();
                }

                throw;
            }
        }

        /// <summary>
        /// 標準のScene View評価条件向けの120 warmup/600 sample収集を開始します。
        /// </summary>
        public static void BeginDefault(string outputPath, Action<bool, string> completion)
        {
            Begin(outputPath, DefaultWarmupFrameCount, DefaultSampleFrameCount, completion);
        }

        /// <summary>
        /// GardenSceneなど高負荷Editor向けに、GPU Profilerを使わず標準フレーム数を収集します。
        /// </summary>
        /// <param name="outputPath">保存する.dataの絶対パスです。</param>
        /// <param name="completion">保存完了または失敗を受け取るcallbackです。</param>
        public static void BeginDefaultCpuOnly(
            string outputPath,
            Action<bool, string> completion)
        {
            Begin(
                outputPath,
                DefaultWarmupFrameCount,
                DefaultSampleFrameCount,
                profileGpu: false,
                completion);
        }

        /// <summary>
        /// Play Mode PlayerLoopをGPU Profilerなしで指定フレーム数だけ収集します。
        /// </summary>
        public static void BeginPlayModeCpuOnly(
            string outputPath,
            int warmupFrameCount,
            int sampleFrameCount,
            Action<bool, string> completion)
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("Play Mode is required.");
            Begin(
                outputPath,
                warmupFrameCount,
                sampleFrameCount,
                profileGpu: false,
                completion);
            // Beginが復元用の旧値を保存した直後にPlayer targetへ切り替えます。
            ProfilerDriver.profileEditor = false;
        }

        /// <summary>
        /// GardenSceneの比較用にWarpEnabledを一時指定し、GPU Profilerなしで
        /// 120 warmup＋600 sampleを収集します。
        /// </summary>
        /// <param name="outputPath">保存する.dataの絶対パスです。</param>
        /// <param name="warpEnabled">収集期間だけ適用するRadialワープ状態です。</param>
        /// <param name="completion">
        /// 元のワープ状態とProfiler設定を復元した後に呼ぶ完了callbackです。
        /// </param>
        public static void BeginDefaultCpuOnlyWithWarpEnabled(
            string outputPath,
            bool warpEnabled,
            Action<bool, string> completion)
        {
            BeginInternal(
                outputPath,
                DefaultWarmupFrameCount,
                DefaultSampleFrameCount,
                profileGpu: false,
                temporaryWarpEnabled: warpEnabled,
                cameraMotion: false,
                suppressHoverRefresh: false,
                completion);
        }

        /// <summary>
        /// 受け入れ性能値には使用しない短時間診断として、WarpEnabledを一時指定し、
        /// GPU Profilerなしで5 warmup＋30 sampleだけ収集します。
        /// </summary>
        public static void BeginDiagnosticCpuOnlyWithWarpEnabled(
            string outputPath,
            bool warpEnabled,
            Action<bool, string> completion)
        {
            BeginInternal(
                outputPath,
                DiagnosticWarmupFrameCount,
                DiagnosticSampleFrameCount,
                profileGpu: false,
                temporaryWarpEnabled: warpEnabled,
                cameraMotion: false,
                suppressHoverRefresh: false,
                completion);
        }

        /// <summary>
        /// 比較値には使用しない35フレーム診断として、Warp状態を固定しながら
        /// Scene View論理カメラを毎フレーム往復させます。
        /// </summary>
        public static void BeginDiagnosticCpuOnlyWithCameraMotionAndWarpEnabled(
            string outputPath,
            bool warpEnabled,
            Action<bool, string> completion)
        {
            BeginInternal(
                outputPath,
                DiagnosticWarmupFrameCount,
                DiagnosticSampleFrameCount,
                profileGpu: false,
                temporaryWarpEnabled: warpEnabled,
                cameraMotion: true,
                suppressHoverRefresh: false,
                completion);
        }

        /// <summary>
        /// 120 warmup＋600 sampleの正式なScene View移動計測を行います。
        /// hover停止はOverlayを残した因果分離セッションだけで使用します。
        /// </summary>
        public static void BeginDefaultCpuOnlyWithCameraMotionAndWarpEnabled(
            string outputPath,
            bool warpEnabled,
            bool suppressHoverRefresh,
            Action<bool, string> completion)
        {
            BeginInternal(
                outputPath,
                DefaultWarmupFrameCount,
                DefaultSampleFrameCount,
                profileGpu: false,
                temporaryWarpEnabled: warpEnabled,
                cameraMotion: true,
                suppressHoverRefresh,
                completion);
        }

        /// <summary>
        /// 実行中のProfiler captureだけを保存せず明示中断し、開始前のProfiler/Warp設定へ
        /// 復元します。capture外では安全なno-opです。
        /// </summary>
        /// <param name="message">IPCへ返す中断結果です。</param>
        /// <returns>active captureを今回中断した場合だけtrueです。</returns>
        public static bool AbortActiveCapture(out string message)
        {
            if (!s_Active || s_FinishStarted)
            {
                message = "No active Profiler capture exists; abort was a no-op.";
                return false;
            }

            message = "Profiler capture was explicitly aborted without saving output.";
            s_TerminalPhaseOverride = "Aborted";
            try
            {
                // FinishがProfiler/Warp復元、outstanding repaint停止、terminal status、
                // callback一回性を一元管理します。SaveProfileや出力path操作は通りません。
                Finish(false, message);
            }
            catch (Exception completionException)
            {
                // callback例外は復元・ClearState・terminal statusの後にだけ到達します。
                // 中断IPC自体を失敗させず、例外はConsoleへ残します。
                Debug.LogException(completionException);
            }

            return true;
        }

        private static void Tick()
        {
            if (!s_Active)
            {
                return;
            }

            try
            {
                double now = EditorApplication.timeSinceStartup;
                if (now >= s_Deadline)
                {
                    s_TerminalPhaseOverride = "TimedOut";
                    Finish(false, OmniL10n.Tr(
                        "The Profiler capture timed out. first={0}, last={1}, enabled={2}",
                        ProfilerDriver.firstFrameIndex, ProfilerDriver.lastFrameIndex, ProfilerDriver.enabled));
                    return;
                }

                s_FramePump.Observe(
                    ProfilerDriver.firstFrameIndex,
                    ProfilerDriver.lastFrameIndex,
                    now);
                if (s_FramePump.CapturedFrameCount > s_WarmupFrameCount)
                {
                    SampleFrameTiming();
                }

                if (s_FramePump.IsComplete)
                {
                    TrySaveCompletedCapture(ProfilerDriver.SaveProfile);
                    return;
                }

                if (s_FramePump.IsHistoryFull)
                {
                    s_TerminalPhaseOverride = "Failed";
                    Finish(false, OmniL10n.Tr(
                        "The Profiler keeps only {0} frames, but this capture needs {1}. Increase Frame Count in Preferences > Analysis > Profiler, then try again.",
                        s_FramePump.CapturedFrameCount, s_TargetFrameCount));
                    return;
                }

                if (s_TargetSceneViewEntityId != 0UL && s_TargetSceneView == null)
                {
                    s_TerminalPhaseOverride = "Failed";
                    Finish(
                        false,
                        "The target Scene View was destroyed during the Profiler capture.");
                    return;
                }

                TrySelectTargetSceneView();
                bool blocked = EditorApplication.isCompiling || EditorApplication.isUpdating;
                if (s_TargetSceneView != null)
                {
                    s_FramePump.TryRequestRepaint(blocked, RequestTargetSceneViewFrame);
                }

                TryWriteStatusSnapshot(null, string.Empty, force: false);
            }
            catch (Exception exception)
            {
                if (s_Active)
                {
                    s_TerminalPhaseOverride = "Failed";
                    Finish(false, exception.ToString());
                }
                else
                {
                    // completion callbackの例外で二度目のFinishを走らせません。
                    Debug.LogException(exception);
                }
            }
        }

        /// <summary>
        /// 目標フレーム到達後の保存を一度だけ実行します。
        /// </summary>
        /// <param name="saveProfile">指定pathへProfiler履歴を保存する処理です。</param>
        internal static void TrySaveCompletedCapture(Func<string, bool> saveProfile)
        {
            if (!s_Active ||
                s_FinishStarted ||
                s_SaveAttempted ||
                s_FramePump == null ||
                !s_FramePump.IsComplete)
            {
                return;
            }

            if (saveProfile == null)
            {
                throw new ArgumentNullException(nameof(saveProfile));
            }

            s_SaveAttempted = true;
            TryWriteStatusSnapshot("Saving", string.Empty, force: true);
            string outputPath = s_OutputPath;
            if (!saveProfile(outputPath))
            {
                s_TerminalPhaseOverride = "Failed";
                Finish(false, OmniL10n.Tr("Failed to save the Profiler capture: {0}", outputPath));
                return;
            }

            Finish(
                true,
                $"Profiler capture saved: {outputPath}; frames={s_FramePump.CapturedFrameCount}" +
                FormatFrameTimingSummary());
        }

        /// <summary>直近に完了したフレームのGPU/CPU時間を、同じフレームを二重に数えずに記録します。</summary>
        private static void SampleFrameTiming()
        {
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, s_FrameTimingBuffer) != 1)
            {
                return;
            }

            FrameTiming timing = s_FrameTimingBuffer[0];
            if (timing.frameStartTimestamp == s_LastFrameTimingStart)
            {
                return;
            }

            s_LastFrameTimingStart = timing.frameStartTimestamp;
            if (timing.gpuFrameTime > 0.0 && double.IsFinite(timing.gpuFrameTime))
            {
                s_FrameTimingGpuMs.Add(timing.gpuFrameTime);
            }

            if (timing.cpuFrameTime > 0.0 && double.IsFinite(timing.cpuFrameTime))
            {
                s_FrameTimingCpuMs.Add(timing.cpuFrameTime);
            }
        }

        private static string FormatFrameTimingSummary()
        {
            return FormattableString.Invariant(
                $"; frameTimingGpuSamples={s_FrameTimingGpuMs.Count}; gpuFrameMedianMs={Percentile(s_FrameTimingGpuMs, 0.5):F2}; gpuFrameP95Ms={Percentile(s_FrameTimingGpuMs, 0.95):F2}; frameTimingCpuSamples={s_FrameTimingCpuMs.Count}; cpuFrameMedianMs={Percentile(s_FrameTimingCpuMs, 0.5):F2}");
        }

        private static double Percentile(List<double> values, double percentile)
        {
            if (values.Count == 0)
            {
                return double.NaN;
            }

            var sorted = new List<double>(values);
            sorted.Sort();
            int index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
            return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
        }

        private static void RequestTargetSceneViewFrame()
        {
            SceneView target = s_TargetSceneView;
            if (target == null)
            {
                throw new InvalidOperationException(
                    "The target Scene View is unavailable for Profiler capture.");
            }

            Action<SceneView> overrideRequest = RepaintRequestOverrideForTests;
            if (overrideRequest != null)
            {
                overrideRequest(target);
                return;
            }

            s_CameraMotionDriver?.ApplyNextStep();
            target.Repaint();
            EditorApplication.QueuePlayerLoopUpdate();
        }

        private static void TrySelectTargetSceneView()
        {
            if (s_TargetSceneView != null || s_TargetSceneViewEntityId != 0UL)
            {
                return;
            }

            SceneView selected = SceneView.lastActiveSceneView;
            if (selected == null)
            {
                foreach (object sceneViewObject in SceneView.sceneViews)
                {
                    if (sceneViewObject is SceneView sceneView && sceneView != null)
                    {
                        selected = sceneView;
                        break;
                    }
                }
            }

            if (selected == null)
            {
                return;
            }

            s_TargetSceneView = selected;
            s_TargetSceneViewEntityId = EntityId.ToULong(selected.GetEntityId());
            s_TargetSceneViewTitle = selected.titleContent?.text ?? "Scene View";
        }

        private static string ResolveStatusPhase(double now)
        {
            if (s_FramePump != null &&
                !s_FramePump.IsComplete &&
                now - s_FramePump.LastAdvance >= StallThresholdSeconds)
            {
                // 停滞は外部監視へ明示しますが、全体deadlineまでは即abortしません。
                return "Stalled";
            }

            if (s_TargetSceneView == null)
            {
                return "WaitingForSceneView";
            }

            int count = s_FramePump?.CapturedFrameCount ?? 0;
            if (count < s_WarmupFrameCount)
            {
                int samplingPendingBoundary = Math.Max(
                    0,
                    s_WarmupFrameCount - StatusQuiescenceWarmupFrameCount);
                return count >= samplingPendingBoundary
                    ? "SamplingPending"
                    : "Warmup";
            }

            if (count < s_TargetFrameCount)
            {
                return "Sampling";
            }

            return "Saving";
        }

        private static void TryWriteStatusSnapshot(
            string requestedPhase,
            string message,
            bool force)
        {
            try
            {
                WriteStatusSnapshot(requestedPhase, message, force);
            }
            catch (Exception exception)
            {
                // 診断snapshotの失敗でProfiler/Warp復元とsession clearを妨げません。
                if (!s_StatusWriteWarningLogged)
                {
                    s_StatusWriteWarningLogged = true;
                    Debug.LogWarning(
                        "Failed to write Profiler capture status: " + exception);
                }
            }
        }

        private static void WriteStatusSnapshot(
            string requestedPhase,
            string message,
            bool force)
        {
            double now = EditorApplication.timeSinceStartup;
            string phase = string.IsNullOrWhiteSpace(requestedPhase)
                ? ResolveStatusPhase(now)
                : requestedPhase;
            bool phaseChanged =
                !string.Equals(phase, s_LastStatusPhase, StringComparison.Ordinal);
            if (!force && !phaseChanged)
            {
                return;
            }

            // Sampling中のJsonUtility/文字列生成/File I/Oは、Profiler自身が測る
            // EditorLoopのGC.AllocとCPU時間へ混入します。通常進行はphase境界だけを
            // 観測し、Sampling phaseはdiskへ書かず、Stalled/terminalだけ例外的に残します。
            // observed phaseは更新するため、復帰後に再度Stalledへ入った場合も新しい
            // 停滞遷移として確実にstatusを更新できます。
            s_LastStatusPhase = phase;
            if (!force && ShouldSuppressStatusWriteDuringMeasurement(
                    phase,
                    s_FramePump?.CapturedFrameCount ?? 0,
                    s_WarmupFrameCount,
                    s_TargetFrameCount))
            {
                return;
            }

            ProfilerCaptureStatusSnapshot snapshot = new ProfilerCaptureStatusSnapshot
            {
                phase = phase,
                count = s_FramePump?.CapturedFrameCount ?? 0,
                target = s_TargetFrameCount,
                firstFrameIndex = s_FramePump?.FirstFrameIndex ?? -1,
                lastFrameIndex = s_FramePump?.LastFrameIndex ?? -1,
                lastAdvance = s_FramePump?.LastAdvance ?? s_StartTime,
                elapsed = Math.Max(0.0, now - s_StartTime),
                deadline = s_Deadline,
                deadlineRemaining = Math.Max(0.0, s_Deadline - now),
                sceneViewEntityId = s_TargetSceneViewEntityId == 0UL
                    ? string.Empty
                    : s_TargetSceneViewEntityId.ToString(),
                sceneView = s_TargetSceneViewTitle ?? string.Empty,
                repaintInFlight = s_FramePump?.RepaintInFlight ?? false,
                isCompiling = EditorApplication.isCompiling,
                isUpdating = EditorApplication.isUpdating,
                outputPath = s_OutputPath ?? string.Empty,
                message = message ?? string.Empty,
                updatedUtc = DateTime.UtcNow.ToString("O")
            };

            string statusPath = string.IsNullOrWhiteSpace(StatusPathOverrideForTests)
                ? DefaultStatusFilePath
                : Path.GetFullPath(StatusPathOverrideForTests);
            ProfilerCaptureStatusFile.WriteAtomic(statusPath, snapshot);
        }

        /// <summary>
        /// 600 sampleのProfilerフレームへstatus serialize/I/Oを混ぜないため、通常の
        /// Sampling phaseだけを抑止します。Stalledとterminalは診断契約を優先します。
        /// </summary>
        internal static bool ShouldSuppressStatusWriteDuringMeasurement(
            string phase,
            int capturedFrameCount,
            int warmupFrameCount,
            int targetFrameCount)
        {
            return string.Equals(phase, "Sampling", StringComparison.Ordinal) &&
                capturedFrameCount >= Math.Max(0, warmupFrameCount) &&
                capturedFrameCount < Math.Max(1, targetFrameCount);
        }

        private static string ValidateOutputPath(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new ArgumentException(
                    OmniL10n.Tr("The Profiler capture output destination is empty."), nameof(outputPath));
            }

            string fullPath = Path.GetFullPath(outputPath.Trim());
            if (!Path.IsPathFullyQualified(fullPath))
            {
                throw new ArgumentException(
                    OmniL10n.Tr(
                        "Specify an absolute path for the Profiler capture output destination."),
                    nameof(outputPath));
            }

            if (!string.Equals(
                    Path.GetExtension(fullPath), ".data", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    OmniL10n.Tr("Specify a .data file for the Profiler capture output destination."),
                    nameof(outputPath));
            }

            return fullPath;
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Active || s_FinishStarted)
            {
                return;
            }

            s_FinishStarted = true;
            Action<bool, string> completion = s_Completion;
            try
            {
                RestoreCaptureSettings();
            }
            catch (Exception exception)
            {
                succeeded = false;
                message = message + Environment.NewLine +
                    "Profiler capture state restoration failed: " + exception;
            }

            s_FramePump?.Stop();
            string terminalPhase = s_TerminalPhaseOverride ??
                (succeeded ? "Completed" : "Failed");
            TryWriteStatusSnapshot(terminalPhase, message, force: true);
            ClearState();
            completion?.Invoke(succeeded, message);
        }

        private static void AbortForAssemblyReload()
        {
            if (s_Active)
            {
                AbortWithoutCompletion(
                    "AbortedReload",
                    "Profiler capture aborted before assembly reload.");
            }
        }

        private static void AbortForEditorQuit()
        {
            if (s_Active)
            {
                AbortWithoutCompletion(
                    "AbortedQuit",
                    "Profiler capture aborted because the Unity Editor is quitting.");
            }
        }

        private static void AbortWithoutCompletion(string phase, string message)
        {
            if (!s_Active || s_FinishStarted)
            {
                return;
            }

            s_FinishStarted = true;
            try
            {
                RestoreCaptureSettings();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                message = message + Environment.NewLine +
                    "Profiler capture state restoration failed: " + exception;
            }

            s_FramePump?.Stop();
            TryWriteStatusSnapshot(phase, message, force: true);
            ClearState();
        }

        private static void RestoreCaptureSettings()
        {
            Exception restorationFailure = null;
            try
            {
                if (s_HoverOverrideApplied)
                {
                    OmniSceneHover.SetRefreshSuppressedForDiagnostics(
                        s_PreviousHoverSuppressed);
                }
            }
            catch (Exception exception)
            {
                restorationFailure=exception;
            }
            finally
            {
                s_HoverOverrideApplied=false;
                s_PreviousHoverSuppressed=false;
            }
            try
            {
                s_CameraMotionDriver?.Dispose();
            }
            catch (Exception exception)
            {
                restorationFailure = exception;
            }
            finally
            {
                s_CameraMotionDriver = null;
            }

            try
            {
                RestoreProfilerSettings();
            }
            catch (Exception exception)
            {
                restorationFailure = exception;
            }

            try
            {
                s_TemporaryWarpOverride?.Dispose();
            }
            catch (Exception exception)
            {
                restorationFailure ??= exception;
            }
            finally
            {
                s_TemporaryWarpOverride = null;
            }

            if (restorationFailure != null)
            {
                throw new InvalidOperationException(
                    "Failed to restore one or more Profiler capture settings.",
                    restorationFailure);
            }
        }

        private static void RestoreProfilerSettings()
        {
            Exception restorationFailure = null;
            try
            {
                ProfilerDriver.profileEditor = s_PreviousProfileEditor;
            }
            catch (Exception exception)
            {
                restorationFailure = exception;
            }

            try
            {
                ProfilerDriver.profileGPU = s_PreviousProfileGpu;
            }
            catch (Exception exception)
            {
                restorationFailure ??= exception;
            }

            try
            {
                ProfilerDriver.enabled = s_PreviousEnabled;
            }
            catch (Exception exception)
            {
                restorationFailure ??= exception;
            }

            if (restorationFailure != null)
            {
                throw restorationFailure;
            }
        }

        private static void ClearState()
        {
            s_FramePump?.Stop();
            s_Active = false;
            s_SaveAttempted = false;
            s_FinishStarted = false;
            s_WarmupFrameCount = 0;
            s_TargetFrameCount = 0;
            s_OutputPath = null;
            s_Completion = null;
            s_TemporaryWarpOverride = null;
            s_CameraMotionDriver = null;
            s_HoverOverrideApplied = false;
            s_PreviousHoverSuppressed = false;
            s_FramePump = null;
            s_TargetSceneView = null;
            s_TargetSceneViewEntityId = 0UL;
            s_TargetSceneViewTitle = null;
            s_StartTime = 0.0;
            s_Deadline = 0.0;
            s_LastStatusPhase = null;
            s_TerminalPhaseOverride = null;
            s_StatusWriteWarningLogged = false;
        }
    }

    /// <summary>
    /// Gardenの比較キャプチャ中だけRadialワープ状態を差し替え、破棄時に開始前へ戻します。
    /// </summary>
    internal sealed class RadialWarpEnabledCaptureOverride : IDisposable
    {
        private readonly bool m_PreviousWarpEnabled;
        private bool m_Disposed;

        /// <summary>
        /// 指定状態を即時適用し、開始前の値を復元用に保持します。
        /// </summary>
        /// <param name="warpEnabled">CPU計測期間だけ使用するRadialワープ状態です。</param>
        internal RadialWarpEnabledCaptureOverride(bool warpEnabled)
        {
            m_PreviousWarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            try
            {
                RadialGlobalRenderSystem.WarpEnabled = warpEnabled;
            }
            catch
            {
                RadialGlobalRenderSystem.WarpEnabled = m_PreviousWarpEnabled;
                throw;
            }
        }

        /// <summary>
        /// 開始前のRadialワープ状態へ一度だけ復元します。
        /// </summary>
        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;
            RadialGlobalRenderSystem.WarpEnabled = m_PreviousWarpEnabled;
        }
    }
}
#endif
