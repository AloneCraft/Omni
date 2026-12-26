using Omni.Editor.Viewport;
using System;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Xml;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Converter;
using Omni.Editor.Diagnostics;
using Omni.Editor.Manager;
using Omni.Editor.Performance;
using Omni.Editor.BatchRendering;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using TMPro;
using UnityEditor;
using CompilationPipeline = UnityEditor.Compilation.CompilationPipeline;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 既に開いているUnity Editorへ、プロジェクト内ファイル経由で限定コマンドを渡します。
/// </summary>
[InitializeOnLoad]
public static class OmniOpenEditorAutomation
{
    private static readonly string DirectoryPath;
    private static readonly string RequestPath;
    private static readonly string ResponsePath;
    // 複数のセッションが同じEditorを使うと、単一の request.txt / response.txt では要求と応答が上書きし合います。
    // 要求ごとのファイル（requests/<id>.txt、responses/<id>.txt）を足し、従来の単一ファイルも残します。
    // 外部ランナーは、protocol-v2.txt があるときだけ要求ごとのファイルを使います。
    private static readonly string RequestsDirectoryPath;
    private static readonly string ResponsesDirectoryPath;
    private static readonly string ProtocolMarkerPath;
    private static readonly string PendingTestRequestPath;
    private static readonly string ActiveTestFiltersPath;
    private static readonly string TestResultsPath;
    private static readonly string ProjectTestResultsPath;
    private static readonly string ProfilerExportDirectoryPath;
    private const string ActiveTestRequestIdSessionStateKey =
        "OmniOpenEditorAutomation.ActiveTestRequestId";
    private const string ActiveTestSuiteKeySessionStateKey =
        "OmniOpenEditorAutomation.ActiveTestSuiteKey";
    private const string ActiveTestFiltersSessionStateKey =
        "OmniOpenEditorAutomation.ActiveTestFilters";
    private const string DomainReloadGenerationSessionStateKey =
        "OmniOpenEditorAutomation.DomainReloadGeneration";
    private const string RequestedDomainReloadGenerationSessionStateKey =
        "OmniOpenEditorAutomation.RequestedDomainReloadGeneration";
    private const string PendingRefreshRequestIdSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.RequestId";
    private const string PendingRefreshLabelSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.Label";
    private const string PendingRefreshStartedUtcTicksSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.StartedUtcTicks";
    private const string PendingRefreshGenerationSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.StartGeneration";
    private const string PendingRefreshCompilationStartedSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.CompilationStarted";
    private const string PendingRefreshCompilationFinishedSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.CompilationFinished";
    private const string PendingRefreshStableUpdatesSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.StableUpdates";
    private const string PendingRefreshAssetRefreshCountSessionStateKey =
        "OmniOpenEditorAutomation.Refresh.AssetRefreshCount";
    private const double PendingRefreshCompletionTimeoutSeconds = 180d;
    private const string BeginExternalEditBatchCommandName = "begin-external-edit-batch";
    private const string EndExternalEditBatchCommandPrefix = "end-external-edit-batch:";
    private const string AbortExternalEditBatchCommandPrefix = "abort-external-edit-batch:";
    private const string DiagnosticForceCompilationCommandName =
        "diagnostic-force-script-compilation";
    private const string RenderingRegressionRequestIdSessionStateKey =
        "OmniOpenEditorAutomation.RenderingRegression.RequestId";
    private const string RenderingRegressionCommandSessionStateKey =
        "OmniOpenEditorAutomation.RenderingRegression.Command";
    private const string RenderingRegressionPhaseSessionStateKey =
        "OmniOpenEditorAutomation.RenderingRegression.Phase";
    private const string RenderingRegressionResultSessionStateKey =
        "OmniOpenEditorAutomation.RenderingRegression.Result";
    private const string RenderingRegressionErrorSessionStateKey =
        "OmniOpenEditorAutomation.RenderingRegression.Error";
    private const string RenderingRegressionPreviousStartSceneSessionStateKey =
        "OmniOpenEditorAutomation.RenderingRegression.PreviousStartScene";
    // testNames は完全一致なので、試験を分けたら列挙もここで揃えます。
    private static readonly string[] DecalBrgExplicitRebuildTests =
    {
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin_NoRead",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin_ReadResident",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgReturnsToSameImageAfterShaderChange",
    };
    private static readonly string[] DecalSurfaceInputTests =
    {
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_Forward_Native",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_ForwardPlus_Native",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_Forward_TerminalNative",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_ForwardPlus_TerminalNative",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_ForwardPlus_Brg",
        "Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceInputs_ForwardPlus_TerminalBrg",
    };
    private const string ManagerEditModeSuiteKey = "manager-editmode";
    private const string GalaxyEditModeSuiteKey = "galaxy-editmode";
    private const string LegacyEditModeSuiteKey = "legacy-editmode";
    private const string ExportProfilerCommandName = "export-profiler";
    private const string ExportProfilerCommandPrefix = ExportProfilerCommandName + ":";
    private const string CaptureProfilerCommandName = "capture-sceneview-profiler";
    private const string CaptureProfilerCommandPrefix = CaptureProfilerCommandName + ":";
    private const string CaptureProfilerCpuCommandName = "capture-sceneview-profiler-cpu";
    private const string CaptureProfilerCpuCommandPrefix = CaptureProfilerCpuCommandName + ":";
    private const string CapturePlayBrgProfilerCommandName =
        "capture-playmode-brg-profiler";
    private const string CapturePlayBrgProfilerCommandPrefix =
        CapturePlayBrgProfilerCommandName + ":";
    private const string CaptureProfilerCpuRadialCommandName =
        "capture-sceneview-profiler-cpu-radial";
    private const string CaptureProfilerCpuRadialCommandPrefix =
        CaptureProfilerCpuRadialCommandName + ":";
    private const string CaptureProfilerCpuDiagnosticRadialCommandName =
        "capture-sceneview-profiler-cpu-diagnostic-radial";
    private const string CaptureProfilerCpuDiagnosticRadialCommandPrefix =
        CaptureProfilerCpuDiagnosticRadialCommandName + ":";
    private const string CaptureProfilerCpuDiagnosticMotionRadialCommandName =
        "capture-sceneview-profiler-cpu-diagnostic-motion-radial";
    private const string CaptureProfilerCpuDiagnosticMotionRadialCommandPrefix =
        CaptureProfilerCpuDiagnosticMotionRadialCommandName + ":";
    private const string CaptureTerminalSceneViewProfilerCommandName =
        "capture-terminal-sceneview-profiler";
    private const string CaptureTerminalSceneViewProfilerCommandPrefix =
        CaptureTerminalSceneViewProfilerCommandName + ":";
    private const string AbortProfilerCaptureCommandName = "abort-profiler-capture";
    private const string CaptureSceneViewCommandName = "capture-sceneview";
    private const string CaptureSceneViewCommandPrefix = CaptureSceneViewCommandName + ":";
    private const string CompareSceneViewCommandName = "compare-sceneview";
    private const string CompareSceneViewCommandPrefix = CompareSceneViewCommandName + ":";
    private const string BuildPerformanceCommandName = "build-performance";
    private const string BuildPerformanceCommandPrefix = BuildPerformanceCommandName + ":";
    private const string ValidateGalaxyBenchmarkCommandName = "validate-galaxy-benchmark";
    private const string ValidateGalaxyBenchmarkCommandPrefix =
        ValidateGalaxyBenchmarkCommandName + ":";
    private const string AbortActiveTestRequestCommandName = "abort-active-test-request";
    private const string AbortActiveTestRequestCommandPrefix =
        AbortActiveTestRequestCommandName + ":";
    private static double s_NextPoll;
    private static string s_ActiveTestRequestId;
    private static string s_ActiveTestSuiteKey;
    private static TestRunnerApi s_TestRunnerApi;
    private static EditModeTestCallbacks s_TestCallbacks;
    private static readonly int s_DomainReloadGeneration;
    private static bool s_TerminalWPressed;
    private static bool s_TerminalMoveObserved;
    private static bool s_TerminalLookObserved;
    private static bool s_TerminalMouseMoved;
    private static bool s_TerminalLeftPressed;
    private static Vector2 s_TerminalLastMove;
    private static Vector2 s_TerminalLastLook;
    private static Vector2 s_TerminalLastMouseDelta;
    private static int s_TerminalInputSampleCount;
    private static StarterAssets.StarterAssetsInputs s_TerminalInputs;

    static OmniOpenEditorAutomation()
    {
        int previousDomainReloadGeneration = SessionState.GetInt(
            DomainReloadGenerationSessionStateKey,
            0);
        s_DomainReloadGeneration = GetNextDomainReloadGeneration(
            previousDomainReloadGeneration);
        SessionState.SetInt(
            DomainReloadGenerationSessionStateKey,
            s_DomainReloadGeneration);
        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        DirectoryPath = Path.Combine(projectRoot, "Temp", "OmniOpenEditorAutomation");
        RequestPath = Path.Combine(DirectoryPath, "request.txt");
        ResponsePath = Path.Combine(DirectoryPath, "response.txt");
        RequestsDirectoryPath = Path.Combine(DirectoryPath, "requests");
        ResponsesDirectoryPath = Path.Combine(DirectoryPath, "responses");
        ProtocolMarkerPath = Path.Combine(DirectoryPath, "protocol-v2.txt");
        PendingTestRequestPath = Path.Combine(DirectoryPath, "active-test-request.txt");
        ActiveTestFiltersPath = Path.Combine(DirectoryPath, "active-test-filters.txt");
        TestResultsPath = Path.Combine(DirectoryPath, "TestResults.xml");
        ProjectTestResultsPath = Path.Combine(projectRoot, "TestResults.xml");
        ProfilerExportDirectoryPath = Path.Combine(projectRoot, "Temp", "OmniPerformance");
        Directory.CreateDirectory(DirectoryPath);
        PreparePerRequestFiles();
        string staleBatchReport = OmniExternalEditBatch.RecoverAfterEditorLoad();
        if (!string.IsNullOrEmpty(staleBatchReport))
        {
            Debug.LogWarning(staleBatchReport);
        }
        ReleaseExternallyClearedPendingTestRequest();
        RestorePendingTestRunAfterDomainReload();
        RestorePendingRenderingRegressionSuite();
        EditorApplication.playModeStateChanged -= OnRenderingRegressionPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnRenderingRegressionPlayModeStateChanged;
        EditorApplication.playModeStateChanged -= OnTerminalInputPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnTerminalInputPlayModeStateChanged;
        UnityEngine.InputSystem.InputSystem.onAfterUpdate -= CaptureTerminalInputAfterUpdate;
        UnityEngine.InputSystem.InputSystem.onAfterUpdate += CaptureTerminalInputAfterUpdate;
        CompilationPipeline.compilationStarted += OnRefreshCompilationStarted;
        CompilationPipeline.compilationFinished += OnRefreshCompilationFinished;
        EditorApplication.quitting -= OmniExternalEditBatch.ReleaseForEditorQuit;
        EditorApplication.quitting += OmniExternalEditBatch.ReleaseForEditorQuit;
        EditorApplication.update += Poll;
    }

    /// <summary>要求ごとのファイルの置き場を作り、古い残りを消してから、対応していることを示す印を書きます。</summary>
    private static void PreparePerRequestFiles()
    {
        try
        {
            Directory.CreateDirectory(RequestsDirectoryPath);
            Directory.CreateDirectory(ResponsesDirectoryPath);
            DateTime now = DateTime.UtcNow;
            foreach (string path in Directory.GetFiles(RequestsDirectoryPath, "*.txt"))
            {
                if (now - File.GetLastWriteTimeUtc(path) > TimeSpan.FromMinutes(10)) File.Delete(path);
            }

            foreach (string path in Directory.GetFiles(ResponsesDirectoryPath, "*.txt"))
            {
                if (now - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1)) File.Delete(path);
            }

            File.WriteAllText(ProtocolMarkerPath, "2", new UTF8Encoding(false));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>次に処理する要求ファイルを返します。従来の request.txt を先に、なければ要求ごとのファイルの古いものから。無ければ null。</summary>
    private static string FindRequestPath()
    {
        if (File.Exists(RequestPath))
        {
            return RequestPath;
        }

        try
        {
            if (!Directory.Exists(RequestsDirectoryPath))
            {
                return null;
            }

            string oldest = null;
            DateTime oldestTime = DateTime.MaxValue;
            foreach (string path in Directory.GetFiles(RequestsDirectoryPath, "*.txt"))
            {
                DateTime time = File.GetLastWriteTimeUtc(path);
                if (time < oldestTime)
                {
                    oldestTime = time;
                    oldest = path;
                }
            }

            return oldest;
        }
        catch (IOException)
        {
            return null;
        }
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
        s_ActiveTestSuiteKey = null;
        SessionState.SetString(ActiveTestRequestIdSessionStateKey, string.Empty);
        SessionState.SetString(ActiveTestSuiteKeySessionStateKey, string.Empty);
    }

    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < s_NextPoll)
        {
            return;
        }

        s_NextPoll = EditorApplication.timeSinceStartup + 0.25;
        NotePointerLogTestRun();
        TryCompleteEditModeTestsFromResultFile();
        ContinuePendingRefreshRequest();
        if (HasPendingRefreshRequest())
        {
            TryRespondToEditorStateDuringPendingRefresh();
            return;
        }
        if (!string.IsNullOrEmpty(SessionState.GetString(
                RenderingRegressionRequestIdSessionStateKey, string.Empty)))
        {
            ContinuePendingRenderingRegressionSuite();
        }
        string requestPath = FindRequestPath();
        if (requestPath == null)
        {
            return;
        }

        string request;
        try
        {
            request = File.ReadAllText(requestPath, Encoding.UTF8).Trim();
        }
        catch (IOException)
        {
            return;
        }

        string[] parts = request.Split(new[] { '|' }, 2);
        string id = parts.Length > 0 ? parts[0] : "unknown";
        string command = parts.Length > 1 ? parts[1] : string.Empty;
        bool isAbortActiveTestRequestCommand =
            IsAbortActiveTestRequestCommand(command);
        bool isAbortProfilerCaptureCommand =
            IsAbortProfilerCaptureCommand(command);
        bool isAbortExternalEditBatchCommand = command.StartsWith(
            AbortExternalEditBatchCommandPrefix,
            StringComparison.Ordinal);
        bool isRecoveryCommand =
            isAbortActiveTestRequestCommand || isAbortProfilerCaptureCommand ||
            isAbortExternalEditBatchCommand;
        // 観測の前提の照会は読み取りだけなので、コンパイル中・更新中も答えます（結果は Unavailable）。
        bool isObservationPreconditionsCommand = IsObservationPreconditionsCommand(command);
        // 入力到達ログの読み取りと停止もメモリ上の記録を読む、または購読を外すだけです。コンパイル中に受理しないと、
        // 外部ランナーが read を送れず、停止できないセッションが寿命の上限まで残ります。
        bool isPointerLogReadOrStopCommand = IsPointerLogReadOrStopCommand(command);
        if (EditorApplication.isCompiling && !isRecoveryCommand &&
            !isObservationPreconditionsCommand && !isPointerLogReadOrStopCommand)
        {
            return;
        }


        // 更新処理中は資産変更を伴う要求を受理しない一方、状態照会だけは残します。
        // これにより Test Runner や AssetDatabase が長時間更新中になった場合でも、
        // 外部自動化側が原因を切り分けられます。
        if (EditorApplication.isUpdating && command != "editor-state" &&
            !isRecoveryCommand && !isObservationPreconditionsCommand &&
            !isPointerLogReadOrStopCommand)
        {
            return;
        }

        try
        {
            File.Delete(requestPath);
        }
        catch (IOException)
        {
            return;
        }
        try
        {
            if (isObservationPreconditionsCommand)
            {
                RespondToObservationPreconditions(id, command, refreshPending: false);
                return;
            }
            NotePointerLogOtherRequest(command);
            if (IsPointerLogCommand(command))
            {
                HandlePointerLogCommand(id, command);
                return;
            }
            if (command == "export-omni-core-signed" || command == "export-omni-package-signed" ||
                command == "export-omni-asset-store-signed" || command == "export-omni-asset-store-core-signed" ||
                command == "sign-omni-experimental")
            {
                if (!Guid.TryParseExact(id, "N", out Guid requestId))
                {
                    throw new InvalidOperationException("署名要求には GUID の要求 ID が必要です。");
                }
                OmniDistributionPackageBuilder.ExportSignedForAutomation(
                    requestId, command == "export-omni-package-signed" || command == "export-omni-asset-store-signed",
                    (ok, message) => WriteResponse(id, ok, message),
                    assetStore: command == "export-omni-asset-store-signed" || command == "export-omni-asset-store-core-signed",
                    experimental: command == "sign-omni-experimental");
                return;
            }
            if (command == "capture-terminal-natural-gameview" ||
                command == "capture-terminal-natural-shadow-control" ||
                command == "capture-terminal-natural-floor-proof")
            {
                TerminalGameViewOctaveCapture.Begin((ok, message) => WriteResponse(id, ok, message),
                    shadowControl: command == "capture-terminal-natural-shadow-control",
                    floorProof: command == "capture-terminal-natural-floor-proof");
                return;
            }
            if (command.StartsWith("scene-noise:", StringComparison.Ordinal))
            {
                OmniSceneNoiseProbe.Begin(command.Substring("scene-noise:".Length), (ok, message) => WriteResponse(id, ok, message));
                return;
            }
            const string urpCandidatePrefix = "build-urp-profile-candidate:";
            if (command.StartsWith(urpCandidatePrefix, StringComparison.Ordinal))
            {
                string output = Path.GetFullPath(command.Substring(urpCandidatePrefix.Length));
                Omni.Development.ShaderManufacturing.OmniUrpProfileCandidateBuilder.Build(output);
                WriteResponse(id, true, output);
                return;
            }

            if (command.StartsWith("smallscale-live:", StringComparison.Ordinal))
            {
                OmniSmallScaleLiveProbe.Begin(command, (ok, message) => WriteResponse(id, ok, message));
                return;
            }
            if (isAbortActiveTestRequestCommand)
            {
                string abortResult = AbortActiveTestRequest(command, out bool aborted);
                WriteResponse(id, aborted, abortResult);
                return;
            }

            if (isAbortProfilerCaptureCommand)
            {
                OmniProfilerCaptureSession.AbortActiveCapture(out string abortResult);
                // inactiveも契約どおり成功したno-opとして返します。
                WriteResponse(id, true, abortResult);
                return;
            }

            if (command == BeginExternalEditBatchCommandName)
            {
                bool began = OmniExternalEditBatch.TryBegin(out string token, out string reason);
                WriteResponse(id, began, reason);
                return;
            }

            if (command.StartsWith(EndExternalEditBatchCommandPrefix, StringComparison.Ordinal) ||
                command.StartsWith(AbortExternalEditBatchCommandPrefix, StringComparison.Ordinal))
            {
                bool aborted = command.StartsWith(
                    AbortExternalEditBatchCommandPrefix,
                    StringComparison.Ordinal);
                string prefix = aborted
                    ? AbortExternalEditBatchCommandPrefix
                    : EndExternalEditBatchCommandPrefix;
                string token = command.Substring(prefix.Length).Trim();
                BeginPendingRefresh(
                    id,
                    aborted ? "external-edit-abort" : "external-edit-end",
                    1);
                try
                {
                    if (!OmniExternalEditBatch.TryRelease(
                            token,
                            aborted,
                            RefreshAssetsOnce,
                            out string releaseReason))
                    {
                        ClearPendingRefreshRequest();
                        WriteResponse(id, false, releaseReason);
                        return;
                    }
                }
                catch
                {
                    ClearPendingRefreshRequest();
                    throw;
                }
                return;
            }

            if (command == "refresh")
            {
                BeginRefreshRequest(id, "refresh");
                return;
            }

            if (command == DiagnosticForceCompilationCommandName)
            {
                BeginForcedCompilationRequest(id);
                return;
            }

            if (command == ExportProfilerCommandName ||
                command.StartsWith(ExportProfilerCommandPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, ExportProfilerCapture(command));
                return;
            }
            if (command == CaptureProfilerCommandName ||
                command.StartsWith(CaptureProfilerCommandPrefix, StringComparison.Ordinal))
            {
                BeginProfilerCapture(id, command, cpuOnly: false);
                return;
            }
            if (command == CapturePlayBrgProfilerCommandName ||
                command.StartsWith(
                    CapturePlayBrgProfilerCommandPrefix, StringComparison.Ordinal))
            {
                BeginPlayBrgProfilerCapture(id, command);
                return;
            }
            if (command == CaptureProfilerCpuRadialCommandName ||
                command.StartsWith(
                    CaptureProfilerCpuRadialCommandPrefix,
                    StringComparison.Ordinal))
            {
                BeginRadialProfilerCapture(id, command);
                return;
            }
            if (command == CaptureProfilerCpuDiagnosticRadialCommandName ||
                command.StartsWith(
                    CaptureProfilerCpuDiagnosticRadialCommandPrefix,
                    StringComparison.Ordinal))
            {
                BeginDiagnosticRadialProfilerCapture(id, command);
                return;
            }
            if (command == CaptureProfilerCpuDiagnosticMotionRadialCommandName ||
                command.StartsWith(
                    CaptureProfilerCpuDiagnosticMotionRadialCommandPrefix,
                    StringComparison.Ordinal))
            {
                BeginDiagnosticMotionRadialProfilerCapture(id, command);
                return;
            }
            if (command == CaptureProfilerCpuCommandName ||
                command.StartsWith(CaptureProfilerCpuCommandPrefix, StringComparison.Ordinal))
            {
                BeginProfilerCapture(id, command, cpuOnly: true);
                return;
            }
            // 窓の撮影(利用者が見ているとおり。比較表示の重ね描きも写る)。部品は Omni.Development.WindowCapture.OmniWindowCapture。
            const string captureGameViewWindowPrefix = "capture-gameview-window:";
            if (command.StartsWith(captureGameViewWindowPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, Omni.Development.WindowCapture.OmniWindowCapture.SaveGameView(
                    Path.GetFullPath(command.Substring(captureGameViewWindowPrefix.Length).Trim())));
                return;
            }
            // 利用者向け文書の実画面(Omni Manager・Inspector・Package Manager など)を開いて撮る。部品は OmniDocsScreenCapture。
            if (command.StartsWith(OmniDocsScreenCapture.Prefix, StringComparison.Ordinal))
            {
                OmniDocsScreenCapture.Begin(command, (succeeded, body) => WriteResponse(id, succeeded, body));
                return;
            }
            const string captureSceneViewWindowPrefix = "capture-sceneview-window:";
            if (command.StartsWith(captureSceneViewWindowPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, Omni.Development.WindowCapture.OmniWindowCapture.SaveSceneView(
                    Path.GetFullPath(command.Substring(captureSceneViewWindowPrefix.Length).Trim())));
                return;
            }
            if (command == CaptureSceneViewCommandName ||
                command.StartsWith(CaptureSceneViewCommandPrefix, StringComparison.Ordinal))
            {
                BeginSceneViewCapture(id, command);
                return;
            }
            if (command == CompareSceneViewCommandName ||
                command.StartsWith(CompareSceneViewCommandPrefix, StringComparison.Ordinal))
            {
                RespondToCompareSceneView(id, command);
                return;
            }
            if (command == BuildPerformanceCommandName ||
                command.StartsWith(BuildPerformanceCommandPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, BuildPerformancePlayer(command));
                return;
            }
            if (command.StartsWith("restore-acceptance-state:", StringComparison.Ordinal) ||
                command.StartsWith("restore-comparison-editor-state:", StringComparison.Ordinal))
            {
                WriteResponse(id, true, RestoreAcceptanceState(command));
                return;
            }

            const string restoreNaturalLightPrefix = "restore-terminal-natural-light-dirty:";
            if (command.StartsWith(restoreNaturalLightPrefix, StringComparison.Ordinal))
            {
                string reportPath = Path.GetFullPath(command.Substring(restoreNaturalLightPrefix.Length));
                string proofRoot = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(),
                    "TestResults", "TerminalNaturalGameView")) + Path.DirectorySeparatorChar;
                if (!reportPath.StartsWith(proofRoot, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Path.GetFileName(reportPath), "capture-report.json", StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(reportPath))
                    throw new InvalidOperationException("Light-dirty recovery requires a saved Terminal natural capture report.");
                WriteResponse(id, true, TerminalGameViewOctaveCapture.RestoreOwnedLightDirty(reportPath));
                return;
            }


            if (command.StartsWith(
                    ValidateGalaxyBenchmarkCommandPrefix,
                    StringComparison.Ordinal))
            {
                string comparisonResultJson = ValidateGalaxyBenchmarkComparison(
                    command,
                    out bool succeeded);
                WriteResponse(id, succeeded, comparisonResultJson);
                return;
            }
            if (command == "run-overlay-brg-regression-tests")
            {
                // オーバーレイ切替の関連fixtureだけを実行し、ShaderGraph生成などは含めません。
                StartTests(id, "overlay-brg-regression", new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode, new[]
                    {
                        "Omni.Logical.SceneViewRenderContextCacheTests",
                        "Omni.Editor.Manager.Tests.OmniEditorSpatialBoundaryTests",
                        "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests",
                        "Omni.Logical.LinearReferenceMeshRendererBrgTargetsTests",
                        "Omni.Editor.Manager.Tests.OmniComparisonTargetCatalogTests",
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests",
                        "Omni.Editor.Manager.Tests.RadialForwardPhysicalBoundsTests",
                        "Omni.Editor.Manager.Tests.OmniWindowCaptureTests",
                        "Omni.Editor.Manager.Tests.OmniCameraInsideDetectorTests",
                        "Omni.Editor.Manager.Tests.OmniSlowFlightHintTests",
                        "Omni.Editor.Manager.Tests.OmniConnectionSamplingTests",
                        "Omni.Editor.Manager.Tests.OmniLogicalMarqueeTests",
                        "Omni.Editor.Manager.Tests.OmniMarqueeBackgroundTests",
                        "Omni.Editor.Manager.Tests.OmniWireColorTests",
                        "Omni.Editor.Manager.Tests.OmniSelectionRingTests",
                    });
                return;
            }

            if (command == "run-comparison-brg-target-tests")
            {
                StartTests(id, "comparison-brg-targets", new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode, new[]
                    {
                        "Omni.Logical.LinearReferenceMeshRendererBrgTargetsTests",
                        "Omni.Editor.Manager.Tests.OmniComparisonTargetCatalogTests",
                    });
                return;
            }
            if (command == "verify-comparison-connection")
            {
                Omni.Editor.Diagnostics.OmniComparisonDisplayProbe.BeginConnectionVerification(
                    (success, message) => WriteResponse(id, success, message));
                return;
            }
            if (command == "verify-comparison-matrix")
            {
                Omni.Editor.Diagnostics.OmniComparisonDisplayProbe.BeginMatrixVerification(
                    (success, message) => WriteResponse(id, success, message));
                return;
            }
            if (command == "picking-diagnostic")
            {
                // 利用者が実際に行った、押す・ドラッグ・離す、矩形か、適用したかの記録を返す(読み取りだけ)。
                WriteResponse(id, true, Omni.Editor.Diagnostics.OmniComparisonDisplayProbe.PickingDiagnostic());
                return;
            }
            const string marqueeDiagnosePrefix = "marquee-diagnose:";
            if (command.StartsWith(marqueeDiagnosePrefix, StringComparison.Ordinal))
            {
                // 矩形選択と同じ判定を、選択を変えずに行い、経路ごとの当たりと失敗の段階を返す(x,y,幅,高さ。Scene View の点)。
                string[] marqueeParts = command.Substring(marqueeDiagnosePrefix.Length).Split(',');
                if (marqueeParts.Length != 4 ||
                    !float.TryParse(marqueeParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float rx) ||
                    !float.TryParse(marqueeParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ry) ||
                    !float.TryParse(marqueeParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float rw) ||
                    !float.TryParse(marqueeParts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float rh))
                {
                    throw new ArgumentException("marquee-diagnose:<x>,<y>,<幅>,<高さ>");
                }

                WriteResponse(id, true, Omni.Editor.Diagnostics.OmniComparisonDisplayProbe.DiagnoseMarquee(
                    new Rect(rx, ry, rw, rh)));
                return;
            }
            if (command == "planet-pump")
            {
                // Edit Mode の Player Loop を 1 回進めて Scene View を描き直す（GPU 生成の readback などが frame を要するかの切り分け用）。
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                UnityEditor.SceneView.RepaintAll();
                WriteResponse(id, true, "planet-pump: queued frame=" + Time.frameCount);
                return;
            }
            if (command == "planet-status")
            {
                // 惑星の地表（PlanetLayerSource）の状態を、型の公開値から読むだけの診断（アセンブリの参照を増やさない）。収集の進み具合も出す。
                var report = new System.Text.StringBuilder("planet-status: frame=" + Time.frameCount + " realtime=" + Time.realtimeSinceStartup.ToString("F1") + " focused=" + UnityEditorInternal.InternalEditorUtility.isApplicationActive + ";");
                foreach (MonoBehaviour behaviour in UnityEngine.Object.FindObjectsByType<MonoBehaviour>())
                {
                    for (System.Type type = behaviour != null ? behaviour.GetType() : null; type != null; type = type.BaseType)
                    {
                        if (type.Name != "PlanetLayerSource")
                        {
                            continue;
                        }

                        report.Append(" [").Append(behaviour.name).Append(" enabled=").Append(behaviour.isActiveAndEnabled);
                        foreach (string member in new[] { "LastNotReadyCells", "LastDrawnCells", "StarvedRequests", "DrawError", "LastCollectStage", "LastCollectedStage" })
                        {
                            System.Reflection.PropertyInfo property = type.GetProperty(member);
                            report.Append(' ').Append(member).Append('=').Append(property?.GetValue(behaviour) ?? "null");
                        }

                        report.Append(']');
                        break;
                    }
                }

                WriteResponse(id, true, report.ToString());
                return;
            }
            if (command == "comparison-status")
            {
                WriteResponse(id, true, Omni.Editor.Diagnostics.OmniComparisonDisplayProbe.Status());
                return;
            }
            if (command.StartsWith("comparison-set:", StringComparison.Ordinal))
            {
                WriteResponse(id, true, Omni.Editor.Diagnostics.OmniComparisonDisplayProbe.Apply(
                    command.Substring("comparison-set:".Length)));
                return;
            }
            if (command == "verify-comparison-brg")
            {
                Omni.Editor.Diagnostics.OmniOverlayBrgRegression.BeginComparisonDisplay(
                    (success, message) => WriteResponse(id, success, message));
                return;
            }
            if (command == "verify-overlay-brg")
            {
                Omni.Editor.Diagnostics.OmniOverlayBrgRegression.Begin(
                    (success, message) => WriteResponse(id, success, message));
                return;
            }

            if (command == "verify-demo-cameras-outside")
            {
                // 案 3: 全デモの保存済みの Scene を 1 つずつ開き、有効なカメラが物の内側にないかを確かめる(内側だと何も写らない)。
                string report = VerifyDemoCamerasOutside(out bool passed);
                WriteResponse(id, passed, report);
                return;
            }

            if (command == "build-comparison-scale-scene")
            {
                // 比較表示の大きさの切り分け用の小さな Scene を作って開く(ComparisonScaleSceneBuilder)。
                WriteResponse(id, true, Omni.Editor.ComparisonScaleSceneBuilder.Build());
                return;
            }

            if (command == "build-log-depth-verification")
            {
                WriteResponse(id, true, Omni.Editor.LogDepthVerificationBuilder.Build());
                return;
            }
            if (command == "run-radial-depth-unification-tests")
            {
                // 所有RT・変換器・深度契約のGate。実OS入力runnerを必要とするScene View操作は別Gate。
                StartTests(id, "radial-depth-unification", new[] { "Omni.Manager.Tests", "Omni.Demo.Tests", "Omni.Asteria.Tests" }, TestMode.EditMode,
                    new[] { "Omni.Editor.Manager.Tests.LogDepthRegressionTests", "Omni.Editor.Manager.Tests.LogDepthGpuTests",
                        "Omni.Editor.Manager.Tests.RadialD24StencilWindowTests",
                        "Omni.Editor.Manager.Tests.DepthResolutionTests",
                        "Omni.Editor.Manager.Tests.OmniSelfCenteredRadialGpuPickerTests",
                        "Omni.Logical.LinearReferenceMeshRendererSelfCenteredPickingTests", "Omni.Logical.RenderPoseTests",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests", "Omni.Editor.Manager.Tests.VersionedShaderConverterTests", "Omni.Editor.Manager.Tests.HandwrittenRadialVaryingGpuTests",
                        "Omni.Editor.Manager.Tests.GraphRadialContractTests", "Omni.Editor.Manager.Tests.UpstreamContractTests",
                        "Omni.Editor.Manager.Tests.RadialDepthTargetTests", "Omni.Editor.Manager.Tests.RadialInlineDepthTests",
                        "Omni.Editor.Manager.Tests.RadialInlineDepthGpuTests", "Omni.SolarSystem.Tests.SolarSystemShadingTests",
                        "Omni.CosmicScale.Tests.CosmicScaleShaderTests", "Omni.Asteria.Tests.AsteriaStreetDepthGateTests" });
                return;
            }
            if (command == "run-log-depth-tests")
            {
                // コンパイル失敗は StartTests の開始の前提が Unavailable（ScriptCompilationFailed）として返します。
                StartTests(id, "log-depth-regression", new[] { "Omni.Manager.Tests" }, TestMode.EditMode,
                    new[] { "Omni.Editor.Manager.Tests.LogDepthRegressionTests", "Omni.Editor.Manager.Tests.LogDepthGpuTests", "Omni.Editor.Manager.Tests.LogDepthSceneViewTests",
                        "Omni.Editor.Manager.Tests.RadialD24StencilWindowTests",
                        "Omni.Editor.Manager.Tests.DepthResolutionTests",
                        "Omni.Editor.Manager.Tests.WarpCameraSelectionTests",
                        "Omni.Editor.Manager.Tests.OmniSelfCenteredRadialGpuPickerTests",
                        "Omni.Logical.LinearReferenceMeshRendererSelfCenteredPickingTests",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests",
                        "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests",
                        "Omni.Logical.RenderPoseTests",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests",
                        "Omni.Editor.Manager.Tests.HandwrittenRadialVaryingGpuTests",
                        "Omni.Editor.Manager.Tests.GraphRadialContractTests",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests" });
                return;
            }

            if (command == "run-editmode-tests")
            {
                StartEditModeTests(id, ManagerEditModeSuiteKey, new[] { "Omni.Manager.Tests" });
                return;
            }

            if (command == "build-decal-verification")
            {
                WriteResponse(id, true, Omni.Verification.Editor.DecalVerificationSceneBuilder.Build());
                return;
            }

            if (command == "build-decal-fragment-coverage")
            {
                WriteResponse(id, true, Omni.Verification.Editor.DecalVerificationSceneBuilder.BuildFragmentCoverage());
                return;
            }

            if (command == "build-sixway-verification")
            {
                WriteResponse(id, true, Omni.Verification.Editor.SixWayVerificationSceneBuilder.Build());
                return;
            }

            if (command == "run-decal-brg-rebuild-test")
            {
                StartTests(id, "decal-brg-rebuild-editmode",
                    new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    DecalBrgExplicitRebuildTests);
                return;
            }

            if (command == "run-decal-verification-tests")
            {
                StartTests(id, "decal-verification-editmode",
                    new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    new[] { "Omni.Verification.Tests.DecalVerificationSceneTests" });
                return;
            }

            if (command == "run-decal-display-matrix-tests")
            {
                // Decal が 3 状態（変換前／変換後の標準表示／変換後の対数表示）× 3 ビュー（変形前／変形後／標準カメラ）で出ることの実描画。
                StartTests(id, "decal-display-matrix-editmode", new[] { "Omni.Manager.Tests" }, TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.DecalMatrixTests",
                        "Omni.Editor.Manager.Tests.DecalComparisonSceneViewTests",
                    });
                return;
            }

            if (command == "run-decal-input-only-tests")
            {
                StartTests(id, "decal-input-only-editmode",
                    new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    DecalSurfaceInputTests);
                return;
            }

            if (command == "run-decal-surface-input-sequence" || command == "run-decal-checker-input-sequence")
            {
                string predecessor = command == "run-decal-surface-input-sequence"
                    ? "SurfaceChecker_RemainsFixedAcrossOctaveSteps"
                    : "Checker_RemainsAttachedWhenOctaveStepChanges";
                var sequence = new List<string> { "Omni.Verification.Tests.DecalVerificationSceneTests." + predecessor };
                sequence.AddRange(DecalSurfaceInputTests);
                StartTests(id, command, new[] { "OmniVerification.Tests" }, TestMode.EditMode, sequence.ToArray());
                return;
            }

            if (command == "run-decal-preinput-without-demo" ||
                command == "run-decal-preinput-with-persistent-demo" ||
                command == "run-decal-preinput-with-legacy-demo")
            {
                const string prefix = "Omni.Verification.Tests.DecalVerificationSceneTests.";
                var cases = new List<string>
                {
                    prefix + "Build_PreservesDirtySceneAndLightmapBindings",
                    prefix + "Checker_RemainsAttachedWhenOctaveStepChanges",
                    prefix + "Scene_HasOpaquePointFilteredChecker",
                    prefix + "SurfaceChecker_RemainsFixedAcrossOctaveSteps"
                };
                cases.AddRange(DecalBrgExplicitRebuildTests);
                cases.AddRange(DecalSurfaceInputTests);
                if (command == "run-decal-preinput-with-persistent-demo")
                {
                    cases.Add(prefix + "FloorUvDemo_PersistentReferencesSurviveSaveReload");
                    cases.Add(prefix + "FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend");
                }
                if (command == "run-decal-preinput-with-legacy-demo")
                {
                    cases.Add(prefix + "LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed");
                    cases.Add(prefix + "LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation");
                }
                StartTests(id, command, new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    cases.ToArray());
                return;
            }

            if (command == "run-decal-flooruv-input-sequence")
            {
                const string prefix = "Omni.Verification.Tests.DecalVerificationSceneTests.";
                var floorUvSequence = new List<string>
                {
                    prefix + "FloorUvDemo_PersistentReferencesSurviveSaveReload",
                    prefix + "FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend",
                    prefix + "LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed",
                    prefix + "LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation",
                };
                floorUvSequence.AddRange(DecalSurfaceInputTests);
                StartTests(id, command, new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    floorUvSequence.ToArray());
                return;
            }

            if (command == "build-legacy-floor-uv-demo" || command == "build-floor-uv-demo-scene")
            {
                var builder = typeof(Omni.Verification.Editor.DecalVerificationSceneBuilder).Assembly
                    .GetType("Omni.Verification.Editor.LegacyFloorUvDemoBuilder", throwOnError: true);
                string method = command == "build-floor-uv-demo-scene" ? "BuildScene" : "Build";
                var build = builder.GetMethod(method, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                if (build == null) throw new MissingMethodException(builder.FullName, method);
                WriteResponse(id, true, (string)build.Invoke(null, null));
                return;
            }

            if (command == "run-legacy-floor-uv-demo-tests")
            {
                StartTests(id, "legacy-floor-uv-demo", new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    new[] { "Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation",
                        "Omni.Verification.Tests.DecalVerificationSceneTests.LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed",
                        "Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentReferencesSurviveSaveReload",
                        "Omni.Verification.Tests.DecalVerificationSceneTests.FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend" });
                return;
            }

            if (command == "run-decal-demo-tests")
            {
                StartTests(id, "decal-demo-editmode", new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    new[] { "Omni.Verification.Tests.DecalVerificationSceneTests.Build_PreservesDirtySceneAndLightmapBindings",
                        "Omni.Verification.Tests.DecalVerificationSceneTests.TerminalGraphChecker_HasOpaqueCoarseColorsAndOriginalGraphConversion",
                        "Omni.Verification.Tests.DecalVerificationSceneTests.TerminalGraphChecker_RemainsFixed_WithUnconvertedNegativeControl_ForwardPlusBrgTerminal" });
                return;
            }

            if (command == "run-functions-verification-tests")
            {
                StartTests(id, "functions-verification-editmode",
                    new[] { "OmniVerification.Tests" }, TestMode.EditMode,
                    new[] { "Omni.Verification.Tests.FunctionsVerificationLauncherBuilderTests",
                        "Omni.Verification.Tests.OmniVerificationSceneControlsTests",
                        "Omni.Verification.Tests.OmniVerificationSceneActionsTests",
                        "Omni.Verification.Tests.OmniVerificationFlyCameraTests" });
                return;
            }

            if (command == "open-decal-octave-demo")
            {
                Omni.Verification.Editor.DecalOctaveDemoWindow.OpenWindow();
                WriteResponse(id, true, "Opened Decal Octave Demo");
                return;
            }

            if (command == "run-rendering-regression-contract-tests")
            {
                StartEditModeTests(
                    id,
                    "rendering-regression-editmode",
                    new[] { "OmniVerification.Tests" });
                return;
            }

            if (command == "build-rendering-regression")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.RenderingRegressionSceneBuilder.BuildAll());
                return;
            }

            if (command == "set-scene-brg-legacy")
            {
                RadialSceneBatchRendererService.SetMode(
                    RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                WriteResponse(id, true, "Scene BRG mode=Legacy; active=" +
                    RadialSceneBatchRendererService.IsActive + "; residents=" +
                    RadialSceneBatchRendererService.ResidentInstanceCount);
                return;
            }

            if (command == "set-scene-brg-active")
            {
                RadialSceneBatchRendererService.SetMode(
                    RadialSceneBatchBackendMode.BatchRendererGroup);
                string state = Omni.Editor.BatchRendering
                    .RadialSceneBrgEditorIntegration
                    .PrepareLoadedSceneSidecarsForAutomation();
                WriteResponse(id, true, state);
                return;
            }
            if (command == "build-lighting-verification")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.BuildAll());
                return;
            }

            if (command == "build-lighting-shadows")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .BuildRealtimeShadows());
                return;
            }

            if (command == "build-lighting-terminal-shadow-isolation")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .BuildTerminalShadowIsolation());
                return;
            }

            if (command == "build-lighting-terminal-regression")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .BuildTerminalLightingRegression());
                return;
            }
            if (command == "open-lighting-reflection")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.OpenReflectionProbes());
                return;
            }

            if (command == "open-lighting-shadows")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .OpenRealtimeShadows());
                return;
            }

            if (command == "open-lighting-terminal-shadow-isolation")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .OpenTerminalShadowIsolation());
                return;
            }

            if (command == "open-lighting-terminal-regression")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .OpenTerminalLightingRegression());
                return;
            }
            if (command == "open-lighting-apv")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.OpenAdaptiveProbeVolumes());
                return;
            }
            if (command == "install-moving-apv-witness")
            {
                WriteResponse(id, true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .InstallSharedAdaptiveProbeFixture());
                return;
            }
            if (command == "capture-moving-apv-comparison")
            {
                WriteResponse(id, true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .CaptureSharedAdaptiveAndLegacyProbes());
                return;
            }

            if (command == "open-lighting-lightmap")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.OpenLightmaps());
                return;
            }

            if (command == "bake-lighting-lightmap")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.BakeLightmaps());
                return;
            }

            if (command == "bake-lighting-apv")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.BeginBakeAdaptiveProbeVolumes());
                return;
            }

            if (command == "run-lighting-verification-tests")
            {
                StartTests(
                    id,
                    "lighting-verification-editmode",
                    new[] { "OmniVerification.Tests", "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Verification.Tests.LightingVerificationSceneTests",
                        "Omni.Verification.Tests.LightingVerificationShadowParityTests",
                        "Omni.Verification.Tests.LightingVerificationGpuIdEvidenceTests",
                        "Omni.Verification.Tests.HubScaleDistanceInspectionTests",
                        "Omni.Editor.Manager.Tests.RadialSsaoCompatibilityTests",
                        "Omni.Editor.Manager.Tests.RadialSsaoPositionReconstructionTests",
                        "Omni.Editor.Manager.Tests.OwnedHiddenSceneViewRenderRequestTests",
                        "Omni.Editor.Manager.Tests.OwnedHiddenSceneViewSsaoGpuTests",
                    });
                return;
            }

            if (command == "restore-pc-high-pipeline")
            {
                const string pipelinePath = "Assets/Settings/PC/PC_High.asset";
                UnityEngine.Rendering.RenderPipelineAsset pipeline =
                    AssetDatabase.LoadAssetAtPath<
                        UnityEngine.Rendering.RenderPipelineAsset>(pipelinePath);
                if (pipeline == null)
                {
                    throw new FileNotFoundException(
                        "PC High pipeline asset was not found.",
                        pipelinePath);
                }

                QualitySettings.renderPipeline = pipeline;
                WriteResponse(
                    id,
                    true,
                    $"Restored current quality pipeline: {pipeline.name} ({pipelinePath}).");
                return;
            }

            if (command == "capture-terminal-lighting-comparison-prepare-native")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .PrepareTerminalLightingComparisonNative());
                return;
            }
            if (command == CaptureTerminalSceneViewProfilerCommandName ||
                command.StartsWith(
                    CaptureTerminalSceneViewProfilerCommandPrefix,
                    StringComparison.Ordinal))
            {
                BeginTerminalSceneViewProfilerCapture(id, command);
                return;
            }
            if (command == "capture-terminal-lighting-comparison-finish-brg")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .FinishTerminalLightingComparisonBrg());
                return;
            }
            if (command == "capture-terminal-lighting-comparison")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .CaptureTerminalLightingComparison());
                return;
            }
            if (command == "install-terminal-light-probe-space")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .InstallTerminalLightProbeSpace());
                return;
            }
            if (command == "capture-terminal-ssao-comparison" ||
                command == "capture-terminal-ssao-comparison-standard" ||
                command == "capture-terminal-ssao-comparison-radial-one" ||
                command == "capture-terminal-ssao-comparison-ball-reduction" ||
                command == "capture-terminal-ssao-comparison-legacy")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .CaptureTerminalSsaoComparison(command == "capture-terminal-ssao-comparison"
                            ? "current" : command.Substring("capture-terminal-ssao-comparison-".Length)));
                return;
            }
            if (command == "capture-terminal-reflection-probe-isolation")
            {
                WriteResponse(id, true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .CaptureTerminalReflectionProbeIsolation());
                return;
            }
            if (command == "build-terminal-ball-isolation-scene")
            {
                WriteResponse(id, true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .BuildTerminalBallIsolationScene());
                return;
            }
            if (command == "capture-terminal-lighting-inputs")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .CaptureTerminalLightingInputs());
                return;
            }
            if (command == "capture-lighting-apv")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .CaptureAdaptiveProbeVolumes());
                return;
            }

            if (command == "capture-lighting-lightmap")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.CaptureLightmaps());
                return;
            }

            if (command == "bake-lighting-reflection")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.BakeReflectionProbes());
                return;
            }

            if (command == "capture-lighting-reflection")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.CaptureReflectionProbes());
                return;
            }

            if (command == "bake-lighting-verification")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.LightingVerificationSceneBuilder.BakeAll());
                return;
            }

            if (command == "build-rendering-regression-windows")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.RenderingRegressionPlayerBuilder.BuildWindowsD3D12());
                return;
            }

            if (command == "report-shader-keywords")
            {
                WriteResponse(id, true, OmniShaderKeywordReport.Run());
                return;
            }

            if (command == "report-shader-closure")
            {
                WriteResponse(id, true, OmniShaderClosureReport.Run());
                return;
            }

            if (command == "report-last-build-steps")
            {
                WriteResponse(id, true, OmniBuildStepReport.Run());
                return;
            }

            if (command == "build-earthtomoon-windows" || command == "build-earthtomoon-windows-baseline")
            {
                WriteResponse(id, true, RunDemoWindowsBuild(
                    "EarthToMoon", command.EndsWith("-baseline", StringComparison.Ordinal),
                    Omni.EarthToMoon.Editor.EarthToMoonPlayerBuilder.BuildWindows));
                return;
            }

            if (command == "build-solarsystem-windows" || command == "build-solarsystem-windows-baseline")
            {
                WriteResponse(id, true, RunDemoWindowsBuild(
                    "SolarSystem", command.EndsWith("-baseline", StringComparison.Ordinal),
                    Omni.SolarSystem.Editor.SolarSystemPlayerBuilder.BuildWindows));
                return;
            }

            // 手続きの木を見本と同じ描き方で撮る(TestResults/ProceduralTree)。参照を増やさないよう、名前で呼ぶ。
            // 引数: なし = 既定の値(トウヒ)、"all" = 全部の木の既定の値、"preset:名前"、または資産のパス。
            if (command == "capture-procedural-tree" || command.StartsWith("capture-procedural-tree:", StringComparison.Ordinal))
            {
                string speciesPath = command.Length > "capture-procedural-tree:".Length ? command.Substring("capture-procedural-tree:".Length) : string.Empty;
                Type capture = Type.GetType("Omni.ProceduralTree.Editor.ProceduralTreeCapture, Omni.ProceduralTree.Editor");
                if (capture == null)
                {
                    WriteResponse(id, false, "capture-procedural-tree: ProceduralTreeCapture が見つかりません。");
                    return;
                }
                object treeReport = capture.GetMethod("Capture").Invoke(null, new object[] { speciesPath });
                WriteResponse(id, true, "capture-procedural-tree: " + treeReport);
                return;
            }

            if (command == "repaint-all-views")
            {
                // Game View は変更のあとに自動では描き直されないことがある。実画面の撮影の前に描画を確定させる。
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                EditorApplication.QueuePlayerLoopUpdate();
                WriteResponse(id, true, "repaint-all-views: requested");
                return;
            }

            const string probeShaderVariantsPrefix = "probe-shader-variants:";
            if (command.StartsWith(probeShaderVariantsPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, OmniShaderVariantProbe.Run(command.Substring(probeShaderVariantsPrefix.Length).Trim()));
                return;
            }

            if (command == "probe-shader-variants")
            {
                WriteResponse(id, true, OmniShaderVariantProbe.Run());
                return;
            }

            if (command == "build-rendering-regression-webgpu")
            {
                WriteResponse(
                    id,
                    true,
                    Omni.Verification.Editor.RenderingRegressionPlayerBuilder.BuildWebGpu());
                return;
            }

            if (command == "run-pcgwfc-tests")
            {
                // 手続き生成の基盤 PcgWfc(PcgWfc.Tests)。Experimental/Development/Tests/PcgWfc。
                StartTests(
                    id,
                    "pcgwfc-editmode",
                    new[] { "PcgWfc.Tests" },
                    TestMode.EditMode,
                    new[] { "PcgWfc.Tests" });
                return;
            }

            if (command == "run-virtual-object-tests")
            {
                // VO層の契約（Omni.VirtualObject.Tests）。Development/VirtualGeometry/Tests/VirtualObject。
                StartTests(
                    id,
                    "virtual-object-editmode",
                    new[] { "Omni.Development.VirtualGeometry.Tests" },
                    TestMode.EditMode,
                    new[] { "Omni.VirtualObject.Tests" });
                return;
            }

            const string solarGenerationProfilePrefix="capture-solar-generation-profiler:";
            if(command.StartsWith(solarGenerationProfilePrefix,StringComparison.Ordinal)){
                string arguments=command.Substring(solarGenerationProfilePrefix.Length);int separator=arguments.IndexOf(':');
                if(separator<1)throw new ArgumentException("Solar profiler requires owner id and absolute output path");
                string owner=arguments.Substring(0,separator);if(!Guid.TryParseExact(owner,"N",out _))throw new ArgumentException("Invalid Solar profiler owner");
                string project=Directory.GetParent(Application.dataPath).FullName,active=Path.Combine(project,"Temp/SolarLive/active.json");
                var match=System.Text.RegularExpressions.Regex.Match(File.ReadAllText(active),"\"id\"\\s*:\\s*\"([a-f0-9]{32})\"");
                if(!EditorApplication.isPlaying||!match.Success||match.Groups[1].Value!=owner||SceneManager.GetActiveScene().path!="Assets/Omni/Demos/SolarSystem/SolarSystem.unity")throw new InvalidOperationException("Solar profiler owner or scene mismatch");
                string path=ValidateProfilerCaptureOutputPath(arguments.Substring(separator+1),"Solar generation profiler");
                if(!path.StartsWith(Path.GetFullPath(Path.Combine(project,"TestResults/SolarSystem"))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||File.Exists(path))throw new InvalidOperationException("Solar profiler requires a new SolarSystem evidence path");
                OmniProfilerCaptureSession.BeginPlayModeCpuOnly(path,5,60,(succeeded,message)=>WriteResponse(id,succeeded,message+"; diagnosticOnly=true; owner="+owner));return;
            }
            if(command=="run-terrain-jobs-regression-tests"){
                StartTests(id,"terrain-jobs",new[]{"Omni.Development.VirtualGeometry.Tests","Omni.Development.VirtualGeometry.Streaming.Tests"},TestMode.EditMode,new[]{
                    "VirtualGeometry.Omni.Tests.PlanetCellJobsTests","VirtualGeometry.Omni.Tests.PlanetCellMeshBuilderHeightsTests",
                    "VirtualGeometry.Omni.Tests.PlanetTerrainContactTests","VirtualGeometry.World.Tests.GeometrySourceContractTests",
                    "VirtualGeometry.World.Tests.PreparedBoundaryPublicationTests","VirtualGeometry.World.Tests.ConnectedPlanetMeshTests",
                    "VirtualGeometry.World.Tests.PlanetGpuHeightTerrainSourceTests","VirtualGeometry.World.Tests.PlanetRequiredPredictionTests","VirtualGeometry.Omni.Tests.PlanetHeightBoundsTests","VirtualGeometry.Streaming.Tests.StreamedHeightBoundsTests","VirtualGeometry.Streaming.Tests.CellAlbedoStreamingTests"});return;
            }

            if (command == "run-virtual-geometry-tests")
            {
                // VGのEditModeテスト全体（VO層、Cellの選択・座標、月・平面の精度シーンの配置と測定）。
                StartTests(
                    id,
                    "virtual-geometry-editmode",
                    new[] { "Omni.Development.VirtualGeometry.Tests" },
                    TestMode.EditMode);
                return;
            }

            const string filteredVirtualGeometryPrefix = "run-virtual-geometry-tests:";
            if (command.StartsWith(filteredVirtualGeometryPrefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredVirtualGeometryPrefix.Length).Trim();
                if (!testName.StartsWith("VirtualGeometry.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid VirtualGeometry EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "virtual-geometry-editmode-filtered",
                    new[] { "Omni.Development.VirtualGeometry.Tests" },
                    TestMode.EditMode,
                    new[] { testName });
                return;
            }

            if (command == "run-moon-tests")
            {
                StartTests(id, "moon-editmode", new[] { "Omni.Moon.Tests" }, TestMode.EditMode);
                return;
            }

            // Moon のテストを名前（クラスかメソッドの完全修飾名）で絞る。[Explicit] の測定もこの入口で名前を指定して動かす。
            const string filteredMoonPrefix = "run-moon-tests:";
            if (command.StartsWith(filteredMoonPrefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredMoonPrefix.Length).Trim();
                if (!testName.StartsWith("Omni.Moon.Tests.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid Moon EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "moon-editmode-filtered",
                    new[] { "Omni.Moon.Tests" },
                    TestMode.EditMode,
                    new[] { testName });
                return;
            }

            if (command == "run-earth-tests")
            {
                // 地球の森が使う手続きの木(Omni.ProceduralTree)のテストも一緒に回す
                StartTests(id, "earth-editmode", new[] { "Omni.Earth.Tests", "Omni.ProceduralTree.Tests" }, TestMode.EditMode);
                return;
            }

            // Earth のテストを名前（クラスかメソッドの完全修飾名）で絞る。
            const string filteredEarthPrefix = "run-earth-tests:";
            if (command.StartsWith(filteredEarthPrefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredEarthPrefix.Length).Trim();
                if (!testName.StartsWith("Omni.Earth.Tests.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid Earth EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "earth-editmode-filtered",
                    new[] { "Omni.Earth.Tests" },
                    TestMode.EditMode,
                    new[] { testName });
                return;
            }

            if (command == "run-streaming-tests")
            {
                // ストリーミングのランタイム（Omni.Streaming.Tests）、VG との接続（Omni.Development.VirtualGeometry.Streaming.Tests）、Moon デモ（Omni.Moon.Tests）。
                StartTests(
                    id,
                    "streaming-editmode",
                    new[] { "Omni.Streaming.Tests", "Omni.Development.VirtualGeometry.Streaming.Tests", "Omni.Moon.Tests" },
                    TestMode.EditMode);
                return;
            }

            if (command == "run-parallax-measure-tests")
            {
                // 視差の測定（Development/ParallaxMeasure）のEditModeテスト。式のCPU検算・集計・GPUでの実描画。
                StartTests(
                    id,
                    "parallax-measure-editmode",
                    new[] { "Omni.Development.ParallaxMeasure.Tests" },
                    TestMode.EditMode);
                return;
            }

            // 地球の撮影(Demos/Shared/Earth)。
            // capture-earth-erosion:<出力フォルダー>[|名前=値;...] は降りる場所の浸食を計算して陰影図などを書く(Scene は変えない。終わるまで待つ)。
            // capture-earth:<出力フォルダー>|<姿勢>|<太陽>|<雲>|<play 0/1> は Earth.unity を開いて撮る(すぐ返る。終わりは report.txt の exit= の行)。
            const string earthErosionPrefix = "capture-earth-erosion:";
            const string earthCapturePrefix = "capture-earth:";
            if (command.StartsWith(earthErosionPrefix, StringComparison.Ordinal) || command.StartsWith(earthCapturePrefix, StringComparison.Ordinal))
            {
                bool erosion = command.StartsWith(earthErosionPrefix, StringComparison.Ordinal);
                string[] earthArgs = command.Substring(erosion ? earthErosionPrefix.Length : earthCapturePrefix.Length).Split('|');
                System.Type earthType = System.Type.GetType(
                    erosion ? "Omni.Earth.Editor.EarthErosionCapture, Omni.Earth.Editor" : "Omni.Earth.Editor.EarthCapture, Omni.Developer.DemoTools");
                try
                {
                    object earthReport = erosion
                        ? earthType.GetMethod("CaptureInEditor").Invoke(null, new object[] { earthArgs[0], earthArgs.Length > 1 ? earthArgs[1] : string.Empty })
                        : earthType.GetMethod("StartInEditor").Invoke(null, new object[] {
                            earthArgs[0], earthArgs.Length > 1 ? earthArgs[1] : string.Empty, earthArgs.Length > 2 ? earthArgs[2] : string.Empty,
                            earthArgs.Length > 3 ? earthArgs[3] : string.Empty, earthArgs.Length > 4 && earthArgs[4] == "1" });
                    WriteResponse(id, true, (erosion ? "capture-earth-erosion: " : "capture-earth: ") + earthReport);
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            if (command == "wire-solarsystem-earth")
            {
                // SolarSystem の地球の高さを、デモ共通の地球(アルプスの実在の標高)にする資産の配線(SolarSharedEarthWiring.Wire)。
                // SolarSystem.unity を開いて保存し、前に開いていた Scene を開き直す。保存していない Scene があれば始めない(Wire の中で調べる)。
                System.Type wiring = System.Type.GetType("Omni.SolarSystem.Editor.SolarSharedEarthWiring, Omni.SolarSystem.Editor");
                System.Reflection.MethodInfo wire = wiring?.GetMethod("Wire", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (wire == null)
                {
                    WriteResponse(id, false, "wire-solarsystem-earth: SolarSharedEarthWiring.Wire が見つかりません。");
                    return;
                }

                try
                {
                    WriteResponse(id, true, "wire-solarsystem-earth: " + wire.Invoke(null, null));
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            if (command == "build-earth-scene")
            {
                // 地球の Prefab と Earth.unity を作り直す(EarthSceneBuilder.Build)。Build は新しい Scene を開くので、
                // 保存していない Scene があれば始めない。作り終えたら、前に開いていた Scene を開き直す。
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene loaded = SceneManager.GetSceneAt(i);
                    if (loaded.isDirty)
                    {
                        WriteResponse(id, false, "build-earth-scene: 保存していない Scene があるので始めません: " + loaded.path);
                        return;
                    }
                }
                string[] previous = Enumerable.Range(0, SceneManager.sceneCount)
                    .Select(i => SceneManager.GetSceneAt(i).path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                System.Type earthBuilder = System.Type.GetType("Omni.Earth.Editor.EarthSceneBuilder, Omni.Earth.Editor");
                System.Reflection.MethodInfo earthBuild = earthBuilder?.GetMethod(
                    "Build", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (earthBuild == null)
                {
                    WriteResponse(id, false, "build-earth-scene: EarthSceneBuilder.Build が見つかりません。");
                    return;
                }

                string earthResult;
                bool earthOk;
                try
                {
                    earthBuild.Invoke(null, null);
                    earthOk = true;
                    earthResult = "built Assets/Omni/Demos/Shared/Earth/Earth.prefab and Assets/Developer/Prototypes/Earth/Earth.unity";
                }
                catch (System.Exception error)
                {
                    earthOk = false;
                    earthResult = (error.InnerException ?? error).ToString();
                }

                for (int i = 0; i < previous.Length; i++)
                {
                    EditorSceneManager.OpenScene(previous[i], i == 0 ? OpenSceneMode.Single : OpenSceneMode.Additive);
                }

                WriteResponse(id, earthOk, earthResult + " (reopened " + string.Join(",", previous) + ")");
                return;
            }

            // Earth2(DevelopmentDocs/Plans/0.2.0/Earth2Design.md)の場面を作る・試験を回す・撮る。
            if (command == "build-earth2-scene")
            {
                // Earth2.unity と材質を作り直す(Earth2SceneBuilder.Build)。保存していない Scene があれば始めない。作り終えたら前の Scene を開き直す。
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene loaded = SceneManager.GetSceneAt(i);
                    if (loaded.isDirty)
                    {
                        WriteResponse(id, false, "build-earth2-scene: 保存していない Scene があるので始めません: " + loaded.path);
                        return;
                    }
                }
                string[] previousEarth2 = Enumerable.Range(0, SceneManager.sceneCount)
                    .Select(i => SceneManager.GetSceneAt(i).path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                System.Reflection.MethodInfo earth2Build = System.Type.GetType("Omni.Earth2.Editor.Earth2SceneBuilder, Omni.Earth2.Editor")?.GetMethod(
                    "Build", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (earth2Build == null)
                {
                    WriteResponse(id, false, "build-earth2-scene: Earth2SceneBuilder.Build が見つかりません。");
                    return;
                }

                string earth2Result;
                bool earth2Ok;
                try
                {
                    earth2Build.Invoke(null, null);
                    earth2Ok = true;
                    earth2Result = "built Assets/Omni/Demos/Earth2/Earth2.unity";
                }
                catch (System.Exception error)
                {
                    earth2Ok = false;
                    earth2Result = (error.InnerException ?? error).ToString();
                }

                for (int i = 0; i < previousEarth2.Length; i++)
                {
                    EditorSceneManager.OpenScene(previousEarth2[i], i == 0 ? OpenSceneMode.Single : OpenSceneMode.Additive);
                }

                WriteResponse(id, earth2Ok, earth2Result + " (reopened " + string.Join(",", previousEarth2) + ")");
                return;
            }

            if (command == "build-earth2-windows")
            {
                // Earth2.unity だけの Windows の Player を作る(Earth2PlayerBuilder。速さの測定用。数十分かかる)。
                System.Reflection.MethodInfo earth2Player = System.Type.GetType("Omni.Earth2.Editor.Earth2PlayerBuilder, Omni.Earth2.Editor")?.GetMethod(
                    "BuildWindows", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (earth2Player == null)
                {
                    WriteResponse(id, false, "build-earth2-windows: Earth2PlayerBuilder.BuildWindows が見つかりません。");
                    return;
                }

                try
                {
                    WriteResponse(id, true, RunDemoWindowsBuild("Earth2", false, () => (string)earth2Player.Invoke(null, null)));
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            if (command == "author-earth2-vfx")
            {
                // Earth2 の天候の VFX(雨・しぶき・稲妻)を、コードで VFX Graph として作る(Earth2VfxAuthoring)。
                System.Reflection.MethodInfo earth2Vfx = System.Type.GetType("Omni.Earth2.Editor.Earth2VfxAuthoring, Omni.Developer.DemoTools")?.GetMethod(
                    "AuthorAll", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (earth2Vfx == null)
                {
                    WriteResponse(id, false, "author-earth2-vfx: Earth2VfxAuthoring.AuthorAll が見つかりません。");
                    return;
                }

                try
                {
                    WriteResponse(id, true, "author-earth2-vfx: " + earth2Vfx.Invoke(null, null));
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            if (command == "run-earth2-tests")
            {
                StartTests(id, "earth2-editmode", new[] { "Omni.Earth2.Tests" }, TestMode.EditMode);
                return;
            }

            // Earth2 のテストを名前(クラスかメソッドの完全修飾名)で絞る。飛行の測定(Explicit)はこれで動かす。
            const string filteredEarth2Prefix = "run-earth2-tests:";
            if (command.StartsWith(filteredEarth2Prefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredEarth2Prefix.Length).Trim();
                if (!testName.StartsWith("Omni.Earth2.Tests.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid Earth2 EditMode test name.");
                    return;
                }

                StartTests(id, "earth2-editmode-filtered", new[] { "Omni.Earth2.Tests" }, TestMode.EditMode, new[] { testName });
                return;
            }

            // capture-earth2:<出力フォルダー>|<姿勢>|<太陽>|<選択 mode=normal|tiles|gaps;size=WxH> は Earth2.unity を開いて撮る(すぐ返る。終わりは report.txt の exit= の行)。
            const string earth2CapturePrefix = "capture-earth2:";
            if (command.StartsWith(earth2CapturePrefix, StringComparison.Ordinal))
            {
                string[] earth2Args = command.Substring(earth2CapturePrefix.Length).Split('|');
                try
                {
                    object earth2Report = System.Type.GetType("Omni.Earth2.Editor.Earth2Capture, Omni.Developer.DemoTools").GetMethod("StartInEditor").Invoke(null, new object[] {
                        earth2Args[0], earth2Args.Length > 1 ? earth2Args[1] : string.Empty, earth2Args.Length > 2 ? earth2Args[2] : string.Empty,
                        earth2Args.Length > 3 ? earth2Args[3] : string.Empty });
                    WriteResponse(id, true, "capture-earth2: " + earth2Report);
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            if (command == "build-parallax-measure-scene")
            {
                // 視差の測定 Scene（Development/ParallaxMeasure/ParallaxMeasure.unity）を作る。開いている Scene は閉じない。
                System.Type builder = System.Type.GetType(
                    "ParallaxMeasure.Editor.ParallaxMeasureSceneBuilder, Omni.Development.ParallaxMeasure.Editor");
                System.Reflection.MethodInfo build = builder?.GetMethod(
                    "BuildScene", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (build == null)
                {
                    WriteResponse(id, false, "ParallaxMeasureSceneBuilder.BuildScene was not found.");
                    return;
                }

                try
                {
                    build.Invoke(null, null);
                    WriteResponse(id, true, "built Assets/Developer/Prototypes/ParallaxMeasure/ParallaxMeasure.unity");
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            const string parallaxMeasurePrefix = "parallax-measure:";
            if (command.StartsWith(parallaxMeasurePrefix, StringComparison.Ordinal))
            {
                // 視差の測定を Edit Mode で同期実行する（parallax-measure:sweep / parallax-measure:quick）。
                // 結果は TestResults/ParallaxMeasure/<実行ID>/ （report.txt・result.json・画像）。そのEditor asmdefは自動参照ではないので反射で呼ぶ。
                System.Type checks = System.Type.GetType(
                    "ParallaxMeasure.Editor.ParallaxMeasureChecks, Omni.Development.ParallaxMeasure.Editor");
                System.Reflection.MethodInfo run = checks?.GetMethod(
                    "Run", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                    null, new[] { typeof(string) }, null);
                if (run == null)
                {
                    WriteResponse(id, false, "ParallaxMeasureChecks.Run was not found.");
                    return;
                }

                try
                {
                    WriteResponse(id, true, (string)run.Invoke(
                        null, new object[] { command.Substring(parallaxMeasurePrefix.Length) }));
                }
                catch (System.Exception error)
                {
                    WriteResponse(id, false, (error.InnerException ?? error).ToString());
                }

                return;
            }

            const string precisionCheckPrefix = "precision-check:";
            if (command.StartsWith(precisionCheckPrefix, StringComparison.Ordinal))
            {
                // 月の接触・平面の精度シーン（Development/VirtualGeometry）のPlay確認。そのEditor asmdefは自動参照ではないので反射で呼ぶ。
                // Play開始でドメインが再読み込みされるため、応答は「開始した」だけで、結果は TestResults/VirtualGeometry/PrecisionScenes/<名前>/result.txt。
                System.Type checks = System.Type.GetType(
                    "VirtualGeometry.Omni.Editor.PrecisionSceneChecks, Omni.Development.VirtualGeometry.Editor");
                System.Reflection.MethodInfo start = checks?.GetMethod(
                    "Start", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                    null, new[] { typeof(string) }, null);
                if (start == null)
                {
                    WriteResponse(id, false, "PrecisionSceneChecks.Start was not found.");
                    return;
                }

                WriteResponse(id, true, (string)start.Invoke(
                    null, new object[] { command.Substring(precisionCheckPrefix.Length) }));
                return;
            }

            if (command == "run-earthtomoon-tests")
            {
                StartTests(
                    id,
                    "earthtomoon-editmode",
                    new[] { "Omni.Demo.Tests" },
                    TestMode.EditMode,
                    new[] { "Omni.EarthToMoon.Tests" });
                return;
            }

            // デモのテスト（Omni.Demo.Tests）を名前空間・クラス・メソッドの完全修飾名で絞る。
            const string filteredDemoPrefix = "run-demo-tests:";
            if (command.StartsWith(filteredDemoPrefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredDemoPrefix.Length).Trim();
                if (!testName.StartsWith("Omni.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid demo EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "demo-editmode-filtered",
                    new[] { "Omni.Demo.Tests" },
                    TestMode.EditMode,
                    new[] { testName });
                return;
            }

            const string vfxShaderStatePrefix = "vfx-shader-state:";
            if (command == vfxShaderStatePrefix + "terrain-sand-sources")
            {
                WriteResponse(id, true, ExportTerrainSandSources());
                return;
            }
            if (command == vfxShaderStatePrefix + "terrain-sand-particles")
            {
                string output = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.DevelopmentSceneComparisonBuilder.CaptureTerrainSandParticles(
                    result => output = result), () => output);
                return;
            }
            if (command.StartsWith(vfxShaderStatePrefix + "fresh:", StringComparison.Ordinal))
            {
                string freshResult = null;
                string freshPath = command.Substring((vfxShaderStatePrefix + "fresh:").Length).Trim();
                StartEditorCoroutine(id, ProbeFreshVfxRoutine(freshPath, text => freshResult = text),
                    () => freshResult ?? "fresh probe finished without a result.");
                return;
            }

            if (command.StartsWith(vfxShaderStatePrefix + "play:", StringComparison.Ordinal))
            {
                VfxPlayProbe.Request(command.Substring((vfxShaderStatePrefix + "play:").Length).Trim());
                WriteResponse(id, true, "play probe requested; read Temp/VfxProbe/play.txt");
                return;
            }

            if (command.StartsWith(vfxShaderStatePrefix + "reimport:", StringComparison.Ordinal))
            {
                string reimportPath = command.Substring((vfxShaderStatePrefix + "reimport:").Length).Trim();
                AssetDatabase.ImportAsset(reimportPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                WriteResponse(id, true, "reimported " + reimportPath);
                return;
            }

            if (command.StartsWith(vfxShaderStatePrefix, StringComparison.Ordinal))
            {
                try
                {
                    WriteResponse(id, true, DescribeVfxShaderState(command.Substring(vfxShaderStatePrefix.Length).Trim()));
                }
                catch (Exception exception)
                {
                    WriteResponse(id, false, exception.ToString());
                }
                return;
            }

            const string vfxModulePrefix = "run-vfx-module-verification:";
            if (command.StartsWith(vfxModulePrefix, StringComparison.Ordinal))
            {
                string module = command.Substring(vfxModulePrefix.Length).Trim();
                string summary = null;
                // "play" / "play:<Module>": Module ごとに Play Mode に入って採点する（Edit Mode で VFX が更新されない環境の対策）。
                bool inPlayMode = module == "play" || module.StartsWith("play:", StringComparison.Ordinal);
                if (inPlayMode) module = module.Length > 5 ? module.Substring(5) : null;
                StartEditorCoroutine(id,
                    inPlayMode
                        ? Omni.Verification.Editor.VfxModuleVerification.RunPlayRoutine(module, text => summary = text)
                        : Omni.Verification.Editor.VfxModuleVerification.RunRoutine(module, text => summary = text),
                    () => summary ?? "VFX module verification finished without a summary.");
                return;
            }

            if (command == "run-vfx-module-verification")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.VfxModuleVerification.RunRoutine(null, text => summary = text),
                    () => summary ?? "VFX module verification finished without a summary.");
                return;
            }

            if (command == "run-shader-graph-module-verification")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.ShaderGraphModuleVerification.RunRoutine(text => summary = text),
                    () => summary ?? "Shader Graph module verification finished without a summary.");
                return;
            }

            // "update-conversion-guarantees[:urp|graph|urp,graph|vfx]": 変換保証表の行を作り直す（開発専用、6000.6.4f1 だけ）。
            // 既定は urp,graph。VFX は Module ごとに Play Mode をまたぐので、別に1回流す。
            const string conversionGuaranteeCommand = "update-conversion-guarantees";
            if (command == conversionGuaranteeCommand ||
                command.StartsWith(conversionGuaranteeCommand + ":", StringComparison.Ordinal))
            {
                string families = command.Length > conversionGuaranteeCommand.Length
                    ? command.Substring(conversionGuaranteeCommand.Length + 1).Trim()
                    : OmniConversionGuaranteeUpdater.DefaultFamilies;
                string summary = null;
                StartEditorCoroutine(id, OmniConversionGuaranteeUpdater.Run(families, text => summary = text),
                    () => summary ?? "Conversion guarantee update finished without a summary.");
                return;
            }

            // Scene BRG は、Shader が使えるようになった直後は Editor が更新するまで描かないので、撮影の前に Editor の更新を進める
            // ルーチンで流す（同期版の Build() だと、Domain Reload の直後などに BRG が引き受ける列が 0 画素になる）。
            if (command == "build-standard-urp-verification")
            {
                string summary = null;
                StartEditorCoroutine(id, OmniStandardUrpShaderVerificationBuilder.BuildRoutine(text => summary = text),
                    () => summary ?? "Standard URP verification build finished without a summary.");
                return;
            }

            if (command == "report-conversion-verdicts")
            {
                WriteResponse(id, true, OmniConversionGuaranteeUpdater.ReportVerdicts());
                return;
            }

            if (command == "build-forward-lighting-paths")
            {
                WriteResponse(id, true, Omni.Verification.Editor.ForwardLightingPathsVerification.Build());
                return;
            }

            if (command == "build-distance-comparison")
            {
                WriteResponse(id, true, Omni.Verification.Editor.DistanceComparisonSceneBuilder.Build());
                return;
            }

            if (command == "capture-nested-position-sync")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.DistanceComparisonSceneBuilder.CaptureNestedPositionSync(text => summary = text),
                    () => summary ?? "Nested position sync capture completed without a summary.");
                return;
            }

            if (command == "capture-distance-aligned-sceneview")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.DistanceComparisonSceneBuilder.CaptureAlignedSceneView(text => summary = text),
                    () => summary ?? "Aligned Scene View capture completed without a summary.");
                return;
            }

            if (command == "build-comparison-axes")
            {
                WriteResponse(id, true, Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.Build());
                return;
            }

            if (command == "build-comparison-axis-apv")
            {
                WriteResponse(id, true, Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.BuildApv());
                return;
            }

            if (command == "run-comparison-axis-apv")
            {
                Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunApv(
                    path => WriteComparisonAxisResponse(id, path), error => WriteResponse(id, false, error.ToString()));
                return;
            }

            if (command == "run-comparison-axis-apv-placement")
            {
                Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunApvPlacement(
                    path => WriteComparisonAxisResponse(id, path), error => WriteResponse(id, false, error.ToString()));
                return;
            }

            if (command == "run-comparison-axis-shadow-method")
            {
                Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunShadowMethod(
                    path => WriteComparisonAxisResponse(id, path), error => WriteResponse(id, false, error.ToString()));
                return;
            }

            if (command == "run-comparison-axis-motion")
            {
                Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunMotion(
                    path => WriteComparisonAxisResponse(id, path), error => WriteResponse(id, false, error.ToString()));
                return;
            }

            if (command is "run-comparison-axis-apv-motion" or "run-comparison-axis-decal-motion" or "run-comparison-axis-shadow-motion")
            {
                string feature = command.Split('-')[3];
                Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunFeatureMotion(
                    feature,
                    path => WriteComparisonAxisResponse(id, path), error => WriteResponse(id, false, error.ToString()));
                return;
            }

            if (command == "run-comparison-axis-smoke" || command == "run-comparison-axis-pairwise")
            {
                void Completed(string path) => WriteComparisonAxisResponse(id, path);
                void Failed(Exception error) => WriteResponse(id, false, error.ToString());
                if (command == "run-comparison-axis-smoke")
                    Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunSmoke(Completed, Failed);
                else
                    Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunPairwise(Completed, Failed);
                return;
            }

            if (command is "run-comparison-axis-three-way" or "run-comparison-axis-four-way")
            {
                Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunHigherOrder(
                    command == "run-comparison-axis-four-way",
                    path => WriteComparisonAxisResponse(id, path), error => WriteResponse(id, false, error.ToString()));
                return;
            }

            const string comparisonFailuresPrefix = "run-comparison-axis-failures:";
            const string comparisonReplayPrefix = "run-comparison-axis-replay:";
            bool replayComparison = command.StartsWith(comparisonReplayPrefix, StringComparison.Ordinal);
            if (replayComparison || command.StartsWith(comparisonFailuresPrefix, StringComparison.Ordinal))
            {
                string root = Path.GetFullPath(Path.Combine("TestResults", "ComparisonAxes")) + Path.DirectorySeparatorChar;
                string prefix = replayComparison ? comparisonReplayPrefix : comparisonFailuresPrefix;
                string path = Path.GetFullPath(command.Substring(prefix.Length));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path) != "results.json")
                    throw new ArgumentException("TestResults/ComparisonAxes の results.json を指定してください。");
                void Completed(string summary) => WriteComparisonAxisResponse(id, summary);
                void Failed(Exception error) => WriteResponse(id, false, error.ToString());
                if (replayComparison) Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunReplay(path, Completed, Failed);
                else Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunFailures(path, Completed, Failed);
                return;
            }

            const string migrationExamplePrefix = "build-migration-example:";
            if (command.StartsWith(migrationExamplePrefix, StringComparison.Ordinal))
            {
                string name = command.Substring(migrationExamplePrefix.Length);
                WriteResponse(id, true, Omni.Verification.Editor.VerificationMigrationExampleBuilder.Build(name));
                return;
            }

            if (command == "migrate-comparison-shared-depth")
            {
                WriteResponse(id, true, Omni.Verification.Editor.DistanceComparisonSceneBuilder.MigrateSharedDepth());
                return;
            }

            if (command is "build-terrain-examples" or "build-terrain-vegetation-example")
            {
                WriteResponse(id, true, Omni.Verification.Editor.ShaderComparisonExampleBuilder.BuildTerrainExamples(
                    vegetationOnly: command == "build-terrain-vegetation-example"));
                return;
            }

            if (command == "build-billboard-example")
            {
                WriteResponse(id, true, Omni.Verification.Editor.ShaderComparisonExampleBuilder.BuildBillboardExample());
                return;
            }

            if (command == "build-particle-examples")
            {
                WriteResponse(id, true, Omni.Verification.Editor.ShaderComparisonExampleBuilder.BuildParticleExamples());
                return;
            }

            if (command == "build-shader-examples" || command == "build-wireframe-example")
            {
                WriteResponse(id, true, Omni.Verification.Editor.ShaderComparisonExampleBuilder.Build(
                    wireframeOnly: command == "build-wireframe-example"));
                return;
            }

            const string buildGraphExamplePrefix = "build-shader-graph-example:";
            if (command.StartsWith(buildGraphExamplePrefix, StringComparison.Ordinal))
            {
                string graph = command.Substring(buildGraphExamplePrefix.Length);
                WriteResponse(id, true, Omni.Verification.Editor.ShaderComparisonExampleBuilder.BuildGraphExample(graph));
                return;
            }

            if (command == "build-geometry-examples")
            {
                WriteResponse(id, true, Omni.Verification.Editor.GeometryComparisonExampleBuilder.Build());
                return;
            }

            if (command == "build-terrain-sand-examples")
            {
                WriteResponse(id, true, Omni.Verification.Editor.DevelopmentSceneComparisonBuilder.BuildTerrainSand());
                return;
            }

            if (command == "rebuild-terrain-sand-fixtures")
            {
                WriteResponse(id, true, Omni.Verification.Editor.TerrainSandOnlySceneBuilder.Rebuild());
                return;
            }

            if (command == "capture-solar-dust-scale")
            {
                string output = "TestResults/SolarSystem/DustScale/" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                WriteResponse(id, true, Omni.SolarSystem.Editor.SolarDustScaleCapture.Start(output));
                return;
            }

            const string rebuildVfxModulePrefix = "rebuild-vfx-module-fixture:";
            if (command == "rebuild-vfx-unlit-quad-fixture" || command.StartsWith(rebuildVfxModulePrefix, StringComparison.Ordinal))
            {
                string module = command == "rebuild-vfx-unlit-quad-fixture"
                    ? "01_UnlitQuad"
                    : command.Substring(rebuildVfxModulePrefix.Length);
                WriteResponse(id, true, Omni.Verification.Editor.VfxModuleFixtureAuthoring.RebuildFixture(module));
                return;
            }

            if (command == "build-terminal-comparison-examples")
            {
                WriteResponse(id, true, Omni.Verification.Editor.TerminalComparisonExampleBuilder.Build());
                return;
            }

            const string buildVfxExamplePrefix = "build-vfx-examples:";
            if (command == "build-vfx-examples" || command.StartsWith(buildVfxExamplePrefix, StringComparison.Ordinal))
            {
                string module = command == "build-vfx-examples" ? null : command.Substring(buildVfxExamplePrefix.Length);
                WriteResponse(id, true, Omni.Verification.Editor.VfxComparisonExampleBuilder.Build(module));
                return;
            }

            if (command == "build-decal-examples")
            {
                WriteResponse(id, true, Omni.Verification.Editor.DecalComparisonExampleBuilder.Build());
                return;
            }

            if (command is "build-lighting-examples" or "build-lightmap-example" or "build-reflection-example")
            {
                WriteResponse(id, true, Omni.Verification.Editor.LightingComparisonExampleBuilder.Build(
                    lightmapOnly: command == "build-lightmap-example",
                    reflectionOnly: command == "build-reflection-example"));
                return;
            }

            if (command == "build-realtime-lighting-examples")
            {
                WriteResponse(id, true, Omni.Verification.Editor.LightingComparisonExampleBuilder.BuildRealtime());
                return;
            }

            if (command is "capture-comparison-motion-vectors" or "capture-comparison-gpu-timing")
            {
                void Completed(string path, OmniObservationOutcome outcome)
                {
                    string response = path;
                    if (outcome == OmniObservationOutcome.Unavailable)
                        response = OmniObservationReport.Create(command, outcome,
                            new[] { OmniObservationReason.IncompleteComparisonCases }, path).ToMarkerLine() + "\n" + path;
                    WriteResponse(id, outcome == OmniObservationOutcome.Passed, response);
                }
                var routine = command == "capture-comparison-motion-vectors"
                    ? Omni.Verification.Editor.AxisTests.ComparisonMotionVectorCapture.Run(Completed)
                    : Omni.Verification.Editor.AxisTests.ComparisonGpuTiming.Run(Completed);
                Omni.Verification.Editor.OmniVerificationEditorRoutine.Start(routine,
                    error => WriteResponse(id, false, error.ToString()));
                return;
            }

            if (command is "preview-radial-overhead-doc" or "capture-radial-overhead-doc")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.LightingVerificationSceneBuilder
                    .CaptureRadialOverheadDocumentation(command == "preview-radial-overhead-doc", value => summary = value),
                    () => summary ?? "Overhead capture did not produce a summary.");
                return;
            }

            if (command is "capture-radial-motion-doc" or "preview-radial-motion-doc" or "capture-radial-motion-doc-hd")
            {
                WriteResponse(id, true, Omni.Verification.Editor.LightingVerificationSceneBuilder
                    .CaptureRadialMotionDocumentation(command == "preview-radial-motion-doc",
                        command == "capture-radial-motion-doc-hd"));
                return;
            }

            if (command is "capture-distance-comparison" or "capture-comparison-example" or "capture-comparison-lighting-controls")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.DistanceComparisonSceneBuilder.CaptureLoaded(text => summary = text,
                    lightingControls: command == "capture-comparison-lighting-controls"),
                    () => summary ?? "Distance comparison finished without a summary.");
                return;
            }

            // Omni の基礎を標準の Unity と並べて見せる Scene(Fixtures/Basics)を作る。"build-basics:<名前>" か "build-basics:all"。
            const string basicsBuildPrefix = "build-basics:";
            if (command.StartsWith(basicsBuildPrefix, StringComparison.Ordinal))
            {
                string name = command.Substring(basicsBuildPrefix.Length).Trim();
                if (name is "examples" or "baked-examples" or "realtime-lighting-examples" or "depth-example" or
                    "specular-example" or "baked-room-example" or "baked-room-trial")
                {
                    bool isolatedBake = name == "baked-room-trial";
                    bool bakeLighting = isolatedBake || name is "baked-examples" or "specular-example" or "baked-room-example";
                    string sourceName = name switch
                    {
                        "realtime-lighting-examples" => "L01_FarRealtimeLights",
                        "depth-example" => "B03_DepthFighting",
                        "specular-example" => "L03_SpecularReflections",
                        "baked-room-example" or "baked-room-trial" => "L02_BakedLights",
                        _ => null,
                    };
                    string summary = null;
                    StartEditorCoroutine(id, Omni.Verification.Editor.BasicsComparisonSceneBuilder.BuildExamples(
                        text => summary = text, bakeLighting, sourceName, isolatedBake), () => summary);
                }
                else
                {
                    WriteResponse(id, true, name == "all"
                        ? Omni.Verification.Editor.BasicsComparisonSceneBuilder.BuildAll()
                        : Omni.Verification.Editor.BasicsComparisonSceneBuilder.Build(name));
                }
                return;
            }

            // "capture-basics:<Scene>[|名前|x|y|z|pitch|yaw]": Logs/OmniBasics/<Scene>-<名前>.png に保存する。
            const string basicsCapturePrefix = "capture-basics:";
            if (command.StartsWith(basicsCapturePrefix, StringComparison.Ordinal))
            {
                string summary = null;
                StartEditorCoroutine(id,
                    Omni.Verification.Editor.BasicsComparisonSceneBuilder.CaptureRoutine(
                        command.Substring(basicsCapturePrefix.Length), text => summary = text),
                    () => summary ?? "basics capture finished without a summary.");
                return;
            }

            // 地形(URP 標準の Terrain Lit と Terrain Lit Graph)の検証 Scene を作る。
            if (command == "build-terrain-coverage")
            {
                WriteResponse(id, true, Omni.Verification.Editor.TerrainCoverageSceneBuilder.Build());
                return;
            }

            // "capture-terrain-coverage:<名前>[|pitch|yaw|r|g|b|far|point]": 地形の Scene を Edit Mode で描き、Logs/OmniTerrainCoverage/<名前>.png に保存する。
            const string terrainCapturePrefix = "capture-terrain-coverage:";
            if (command.StartsWith(terrainCapturePrefix, StringComparison.Ordinal))
            {
                string summary = null;
                StartEditorCoroutine(id,
                    Omni.Verification.Editor.TerrainCoverageCapture.CaptureRoutine(
                        command.Substring(terrainCapturePrefix.Length), text => summary = text),
                    () => summary ?? "terrain coverage capture finished without a summary.");
                return;
            }

            // 新方式(面と視線の交点)の精度の限界を見せる Scene(Depth/D06)を作り直す。
            if (command == "build-face-plane-precision-limit")
            {
                WriteResponse(id, true, Omni.Verification.Editor.FacePlanePrecisionLimitSceneBuilder.Build());
                return;
            }

            // "capture-face-plane-precision-limit:<名前>[|x|y|z|pitch|yaw]": D06 の 2 台の Camera を Edit Mode で描き、
            // Logs/OmniFacePlanePrecisionLimit/<名前>.png に保存する。
            const string facePlaneLimitCapturePrefix = "capture-face-plane-precision-limit:";
            if (command.StartsWith(facePlaneLimitCapturePrefix, StringComparison.Ordinal))
            {
                string summary = null;
                StartEditorCoroutine(id,
                    Omni.Verification.Editor.FacePlanePrecisionLimitSceneBuilder.CaptureRoutine(
                        command.Substring(facePlaneLimitCapturePrefix.Length), text => summary = text),
                    () => summary ?? "face plane precision limit capture finished without a summary.");
                return;
            }

            // 長い三角形の奥行きを、現方式と新方式(面と視線の交点、検証用)で BRG で比べる Scene(Depth/D05)を作り直す。
            if (command == "build-long-triangle-depth")
            {
                WriteResponse(id, true, Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder.Build());
                return;
            }

            // "capture-long-triangle-depth:<名前>": D05 を開いて主 Camera を Edit Mode で描き、Logs/OmniLongTriangleDepth/<名前>.png に保存する。
            const string longTriangleCapturePrefix = "capture-long-triangle-depth:";
            if (command.StartsWith(longTriangleCapturePrefix, StringComparison.Ordinal))
            {
                string summary = null;
                StartEditorCoroutine(id,
                    Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder.CaptureRoutine(
                        command.Substring(longTriangleCapturePrefix.Length), text => summary = text),
                    () => summary ?? "long triangle depth capture finished without a summary.");
                return;
            }

            if (command == "capture-forward-lighting-paths")
            {
                string summary = null;
                UnityEngine.SceneManagement.Scene scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                    Omni.Verification.Editor.ForwardLightingPathsVerification.ScenePath,
                    UnityEditor.SceneManagement.OpenSceneMode.Single);
                StartEditorCoroutine(
                    id,
                    Omni.Verification.Editor.ForwardLightingPathsVerification.CaptureRoutine(
                        scene,
                        System.DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture),
                        result => summary = (result.valid ? "VALID" : "INVALID") + " " + result.runId + "\n" +
                            string.Join("\n", result.summary)),
                    () => summary ?? "Forward lighting paths capture finished without a summary.");
                return;
            }

            if (command == "capture-shader-graph-samples")
            {
                string summary = null;
                StartEditorCoroutine(id, Omni.Verification.Editor.GraphSampleCapture.CaptureAllRoutine(text => summary = text),
                    () => summary ?? "Shader Graph sample capture finished without a summary.");
                return;
            }

            if (command == "run-celestial-core-tests")
            {
                StartTests(
                    id,
                    "celestial-core-editmode",
                    new[] { "Omni.Runtime.Tests" },
                    TestMode.EditMode,
                    new[] { "Omni.Celestial.Tests", "Omni.Units.Tests" });
                return;
            }

            if(command=="run-solar-ring-scene-safe-tests"){
                StartTests(id,"solar-ring-scene-safe",new[]{"Omni.Demo.Tests"},TestMode.EditMode,
                    new[]{"Omni.SolarSystem.Tests.SaturnSceneViewCandidateTests.SceneFrameDrivesIndependentRingPathAt24Meters","Omni.SolarSystem.Tests.SaturnSceneViewCandidateTests.SceneRendererRejectsMissingOwnerBeforeAllocatingLease"});
                return;
            }

            if(command=="run-saturn-gas-tests"){
                StartTests(id,"saturn-gas",new[]{"Omni.Demo.Tests"},TestMode.EditMode,
                    new[]{"Omni.SolarSystem.Tests.SaturnRingCandidateTests.GasAdvectionPreservesPlanetFixedCoordinatesOnGpu","Omni.SolarSystem.Tests.SaturnRingCandidateTests.DeepGasContinuesBelowTheBillowLayerOnGpu"});
                return;
            }

            if(command=="run-solar-prewarm-tests"){StartTests(id,"solar-prewarm",new[]{"Omni.Demo.Tests"},TestMode.EditMode,new[]{"Omni.SolarSystem.Tests.SolarSurfacePrewarmTests"});return;}
            // Logical 座標の Timeline の Core 部品(経路の再生器、再生位置の時計、Timeline の殻)。
            if(command=="run-logical-timeline-tests"){StartTests(id,"logical-timeline",new[]{"Omni.Demo.Tests"},TestMode.EditMode,new[]{"Omni.Sequencer.Tests.LogicalPathPlayerTests","Omni.Sequencer.Tests.LogicalTimelineClockTests","Omni.Sequencer.Tests.LogicalTimelineTrackTests","Omni.Sequencer.Tests.LogicalKeyframeTests","Omni.Sequencer.Tests.LogicalTimelinePreviewTests","Omni.CosmicScale.Tests.CosmicScaleTimelineTests","Omni.CosmicScale.Tests.CosmicEventsTests.PlaybackRestartsAfterEndingHold","Omni.CosmicScale.Tests.CosmicEventsTests.TimelineClipsFollowTheScriptAndGiveTheSamePosition","Omni.CosmicScale.Tests.CosmicHierarchyTimelineTests","Omni.CosmicScale.Tests.CosmicTimelineAssetTests","Omni.SolarSystem.Tests.SolarSurfacePathTests","Omni.SolarSystem.Tests.SolarWaitTiltTests"});return;}
            if(command=="run-solarsystem-interaction-tests"){
                StartTests(id,"solarsystem-interaction",new[]{"Omni.Demo.Tests"},TestMode.EditMode,
                    new[]{"Omni.SolarSystem.Tests.SaturnRingDistanceTests","Omni.SolarSystem.Tests.SaturnRingReflectionGpuTests","Omni.SolarSystem.Tests.SaturnRingFreeCameraGpuTests","Omni.SolarSystem.Tests.SolarGameViewEditNavigatorTests","Omni.SolarSystem.Tests.SolarSurfacePredictionTests","Omni.SolarSystem.Tests.SolarSurfaceMotionIntegrationTests","Omni.SolarSystem.Tests.SolarRequiredMotionTests","Omni.SolarSystem.Tests.SolarExplorationProfileTests","Omni.SolarSystem.Tests.SolarLandingProfileTests","Omni.Sequencer.Tests.LogicalPathPlayerTests","Omni.SolarSystem.Tests.SolarSurfacePathTests","Omni.SolarSystem.Tests.SolarSystemHudEditModeTests","Omni.SolarSystem.Tests.ExplorationSessionTests","Omni.SolarSystem.Tests.SolarCatalogSessionTests","Omni.SolarSystem.Tests.SolarInteractionTests","Omni.SolarSystem.Tests.SaturnRingCandidateTests","Omni.SolarSystem.Tests.SaturnRingParticleCandidateTests","Omni.SolarSystem.Tests.SaturnSceneViewCandidateTests","Omni.SolarSystem.Tests.SolarMinorBodyTests","Omni.SolarSystem.Tests.SolarMinorNavigationTests","Omni.SolarSystem.Tests.SolarSystemInteractionTests","Omni.SolarSystem.Tests.SolarCatalogHierarchyTests","Omni.SolarSystem.Tests.SolarTourRecordingInputTests","Omni.SolarSystem.Tests.SolarTourFinaleTests","Omni.SolarSystem.Tests.SolarExistingSphereMapFallbackTests","Omni.SolarSystem.Tests.SolarSkyTests","Omni.SolarSystem.Tests.SolarSurfaceTests.OnlyBodiesWithAFinishedDefinitionCanBeLandedOn","SolarSurfaceVisibilityTests","SolarSurfaceContributionTests","Omni.SolarSystem.Tests.SolarSystemHudFontSaveGuardTests"});
                return;
            }

            const string filteredEditModePrefix = "run-editmode-tests:";
            if (command.StartsWith(filteredEditModePrefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredEditModePrefix.Length).Trim();
                if (!testName.StartsWith("Omni.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "manager-editmode-filtered",
                    new[] { "Omni.Manager.Tests", "Omni.Development.Lighting.Tests" },
                    TestMode.EditMode,
                    new[] { testName });
                return;
            }

            // OmniVerification.Tests の試験は、上の Omni.Manager.Tests の絞り込みでは見つからない（0件で成功と区別できない）。
            const string verificationEditModePrefix = "run-verification-editmode-tests:";
            if (command.StartsWith(verificationEditModePrefix, StringComparison.Ordinal))
            {
                string verificationTestName = command.Substring(verificationEditModePrefix.Length).Trim();
                if (!verificationTestName.StartsWith("Omni.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(verificationTestName))
                {
                    WriteResponse(id, false, "Invalid EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "verification-editmode-filtered",
                    new[] { "OmniVerification.Tests" },
                    TestMode.EditMode,
                    new[] { verificationTestName });
                return;
            }

            // 描画回帰Panelと同じ入口でCaseと粒子数を選ぶ（Playで期待どおりに見えるかを確かめる）。
            const string regressionCasePrefix = "rendering-regression-case:";
            if (command.StartsWith(regressionCasePrefix, StringComparison.Ordinal))
            {
                try
                {
                    WriteResponse(id, true, SetRenderingRegressionCase(
                        command.Substring(regressionCasePrefix.Length).Trim()));
                }
                catch (Exception exception)
                {
                    WriteResponse(id, false, exception.Message);
                }

                return;
            }

            const string regressionParticlesPrefix = "rendering-regression-particles:";
            if (command.StartsWith(regressionParticlesPrefix, StringComparison.Ordinal))
            {
                try
                {
                    WriteResponse(id, true, SetRenderingRegressionParticleCount(
                        int.Parse(command.Substring(regressionParticlesPrefix.Length).Trim(),
                            System.Globalization.CultureInfo.InvariantCulture)));
                }
                catch (Exception exception)
                {
                    WriteResponse(id, false, exception.Message);
                }

                return;
            }

            const string filteredVerificationPrefix = "run-verification-tests:";
            if (command.StartsWith(filteredVerificationPrefix, StringComparison.Ordinal))
            {
                string testName = command.Substring(filteredVerificationPrefix.Length).Trim();
                if (!testName.StartsWith("Omni.", StringComparison.Ordinal) ||
                    !IsValidAbortActiveTestRequestId(testName))
                {
                    WriteResponse(id, false, "Invalid EditMode test name.");
                    return;
                }

                StartTests(
                    id,
                    "verification-editmode-filtered",
                    new[] { "OmniVerification.Tests" },
                    TestMode.EditMode,
                    new[] { testName });
                return;
            }

            if (command == "run-galaxy-acceptance-contract-tests")
            {
                StartTests(
                    id,
                    "galaxy-acceptance-contracts",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.OmniGpuImageMetricsTests",
                    });
                return;
            }

            if (command == "build-interaction-test-scenes")
            {
                WriteResponse(
                    id, true, Omni.Editor.OmniInteractionTestSceneBuilder.BuildAll());
                return;
            }

            if (command == "run-interaction-stage-tests")
            {
                StartTests(
                    id,
                    "interaction-stage-editmode",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests",
                        "Omni.Editor.Manager.Tests.OmniSceneViewSceneRecoveryTests",
                        "Omni.Editor.Manager.Tests.OmniSettingsOverlayTests." +
                        "NavigationSection_ChangingLookRotationBasisDropdownUpdatesProjectSetting",
                        "Omni.Editor.Manager.Tests.OmniSettingsOverlayTests." +
                        "ShownViewRelease_ClosesHostBeforeDestroyingOwnedCamera",
                        "Omni.Editor.Manager.Tests.RadialStandardCullingRegressionTests." +
                        "DriverlessIdentity_AdditionalSceneViewRequirementExtendsFarWithoutRendererBounds",
                        "Omni.Editor.Manager.Tests.RadialStandardCullingRegressionTests." +
                        "DriverlessIdentity_HugeSceneView_CullingRemainsValidDuringFarOverride",
                        "Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests." +
                        "GalaxyFullAcceptance_UsesOneRunIdAndRestoresWorkspaceOnFailure",
                    });
                return;
            }

            if (command == "run-logical-projection-regression-test")
            {
                StartTests(
                    id,
                    "logical-projection-regression",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Logical.NearClipCameraStateTests",
                        "Omni.Editor.Manager.Tests.RadialCameraViewScaleTests",
                        "Omni.Editor.Manager.Tests.RadialStandardCullingRegressionTests",
                        "Omni.Editor.Manager.Tests.RadialViewScaleFeedbackTests",
                        "Omni.Editor.Manager.Tests.OmniNavigationSelectionTargetRegistryTests",
                        "Omni.Editor.Manager.Tests.OmniHierarchySelectionSyncTests",
                        "Omni.Editor.Manager.Tests.OmniSelectionOutlineTests",
                        "Omni.Editor.Manager.Tests.OmniSceneViewNativePickingPriorityRegistryTests",
                        "Omni.Logical.SceneViewViewportControllerTests",
                        "Omni.Logical.SceneViewViewportVetoTests." +
                        "AdditionalSharedCameraPacketTargets_ComposeAndDisposeRequirementsIndependently",
                        "Omni.Logical.SceneViewViewportVetoTests." +
                        "TryGetViewportVeto_GlobalOnlyTargetDoesNotClaimSceneViewContent",
                    });
                return;
            }

            if (command == "run-camera-combination-regression-tests")
            {
                StartTests(
                    id,
                    "camera-combination-regressions",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.RadialLodGroupPresentationTests",
                        "Omni.Editor.Manager.Tests.RadialCameraPhysicalOriginTests",
                        "Omni.Editor.Manager.Tests.RadialSplitProjectionTests",
                        "Omni.Editor.Manager.Tests.RadialGlobalRenderSystemTests",
                        "Omni.Editor.Manager.Tests.OmniDecalProjectorListTests",
                        "Omni.Editor.Manager.Tests.OmniDecalRegistrationTests",
                        "Omni.Editor.Manager.Tests.OmniHiddenMaterialShadersTests",
                        "Omni.Editor.Manager.Tests.OmniCameraStackDepthTests",
                        "Omni.Editor.Manager.Tests.Matrix3x3ProductTests",
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests." +
                        "CameraLayerMask_RejectsUnrelatedRendererBeforePreciseWork",
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests." +
                        "HlslFastPath_UsesNativeObjectMatrixAndExplicitCameraGate",
                        "Omni.Logical.TransformOwnershipTests.ChangeDetection_GpuFixedDifference",
                        "Omni.Logical.TransformOwnershipTests.ChangeDetection_GpuHierarchy",
                        "Omni.Logical.TransformOwnershipTests.ChangeDetection_GpuResidentChildren",
                        "Omni.Logical.TransformOwnershipTests.ChangeDetection_GpuWorldCache",
                        "Omni.Editor.Manager.Tests.FacePlaneEyeObjectTests.Gpu_PreparedEyeMatchesProductBits",
                        "Omni.Logical.TransformOwnershipTests.ChangeDetection_StaticHierarchy",
                        "Omni.Logical.TransformOwnershipTests.ChangeDetection_EditorWrites",
                        "Omni.Logical.TransformOwnershipTests." +
                        "RadialTransform_NonUniformBasis_NormalRowsMatchRenderedFiniteBasis",
                        "Omni.Logical.TransformOwnershipTests." +
                        "RadialTransform_HugePositionAndSmallerHugeScale_KeepIndependentExponents",
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests." +
                        "PreciseBasisResident_ReusesAcrossCamerasAndRefreshesAfterBasisChange",
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests." +
                        "PreciseBasisResident_DebugDisabled_DoesNotRetainRendererEntry",
                        "Omni.Logical.RenderProxyRegistryTests." +
                        "PrepareKnownSafe_RestoresPriorProxyAndPublishesSafeResult",
                        "Omni.Editor.Manager.Tests.ProductSceneInteractionSmokeTests",
                        "Omni.Editor.Manager.Tests.SceneViewRotationContractTests",
                        "Omni.Logical.SceneViewRenderContextCacheTests.NativeRightLook_PreservesRawEyeDespiteRoundedPhysicalPivot",
                        "Omni.Logical.SceneViewRenderContextCacheTests.FlightStep_AccumulatesBelowFloatResolutionWithoutDoubleAbsorption",
                        "Omni.Editor.Manager.Tests.OmniFlightInputTests",
                    });
                return;
            }

            if (command == "run-precise-basis-resident-tests")
            {
                StartTests(
                    id,
                    "precise-basis-resident-regressions",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests." +
                        "PreciseBasisResident_ReusesAcrossCamerasAndRefreshesAfterBasisChange",
                        "Omni.Editor.Manager.Tests.RadialSharedUnityTransformFastPathTests." +
                        "PreciseBasisResident_DebugDisabled_DoesNotRetainRendererEntry",
                    });
                return;
            }

            if (command == "run-brg-material-resolver-test")
            {
                StartTests(
                    id,
                    "brg-material-resolver-regression",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "ResolveBrgShader_GalaxySourceUsesGeneratedRadialShader",
                        "Omni.Editor.Manager.Tests.OmniTmpUrpMaterialMigrationTests",
                        // 標準のMaterialからRadial Materialの写しを作らずにsidecarを作り、生成の失敗を繰り返さないこと。
                        "Omni.Editor.Manager.Tests.RadialSceneBrgStandardBaseTests",
                    });
                return;
            }

            if (command == "run-brg-resident-regression-tests")
            {
                StartTests(
                    id,
                    "brg-resident-regressions",
                    new[]
                    {
                        "Omni.Runtime.Tests",
                        "Omni.Manager.Tests",
                    },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.BatchRendering.Tests.OmniLightProbeSpaceTests",
                        "Omni.BatchRendering.Tests.RadialBrgDirectDrawTests",
                        "Omni.BatchRendering.Tests.RadialBrgSceneManifestTests",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests.ProcessPendingChanges_EmptyBuildManifest_ReportsOnlyAnUnverifiedScene",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests.DirectDraw_MixedSlotsRetainNativeAcrossReactivation",
                        "Omni.Editor.Manager.Tests.RadialBrgCompileDecisionTests",
                        "Omni.Editor.Manager.Tests.RadialBrgWarmUpPassTypeTests",
                        "Omni.Editor.Manager.Tests.OmniBrgDirectDrawShaderPolicyTests",
                        "Omni.Editor.Manager.Tests.OmniLightProbeSpaceValidatorTests",
                        "Omni.Editor.Manager.Tests.OmniAdaptiveProbeVolumeSpaceTests",
                        "Omni.BatchRendering.Tests.RadialSceneResidentStateIndexTests",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests.BatchKey_CompareEqualKeys_DoesNotAllocate",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests.BatchKey_EnumOrdering_PreservesNumericOrder",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "NegativeScaleDeterminant_通常Transformと宇宙スケールLogical基底の符号を判定する",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "RadialInject_DotsPreciseLogicalTransformRequiresEnabledCameraPacket",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "CullingView_LightはRadial変形をせず候補をFailOpenする",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "CullingDiagnosticMode_Defaultは通常規則を保つ",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "GlobalCullingProxyBoundsはCamera近傍の有限範囲を使う",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "GlobalCullingProxyBoundsは非有限Camera位置を有限値へ倒す",
                        "Omni.BatchRendering.Tests.RadialSceneBatchCoreTests." +
                        "LightmapMaterialCache_DotsLightmapArray契約を構築する",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "UpdateResidentData_WindingChanges_RepartitionsTheDrawBatch",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "BackendReplacement_SameRenderer_PreservesStableResidentHandle",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "LightProbeSpaceChange_QueuesOneDedicatedRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MeshVertexData_RefreshesBoundsWithoutBackendRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MeshBinding_RebindsAlternateMeshWithoutBackendRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "HierarchyChange_UnrelatedBranch_ResolvesZeroExistingResidents",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "HierarchyChange_Reparent_RefreshesOnlyAffectedDependencies",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "HierarchyChange_ReparentAncestor_RefreshesDescendantResidentOnly",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraRelativeUpload_PreservesPrecisionAndUpdatedBasis",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraResidentDelta_UpdatesOnlyChangedTargetsForAllActiveCameras",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraPacketPublish_LateLogicalPoseChange_CommitsBeforeCameraRelativeEncoding",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraResidentDelta_MembershipAdditionRemovalAndReusePreserveExistingData",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraResidentDelta_StaleCameraAndChangedOriginRequireFullRefresh",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraResidentDelta_GpuRangesMatchEveryCameraAndUnchangedGap",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraResidentDelta_MixedCapacityBoundaryAndRebuildMatchIndependentReference",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "CameraResidentDelta_SparseLogicalAmongNativeMatchesIndependentReference",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "UpdateResidentData_PositionOnlyMove_KeepsBasisIdenticalToFreshEncoding",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MaterialBuildScope_SharedSubmeshesResolveOncePerBuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MaterialBuildScope_RuntimeCloneRenameReevaluatesNextPatch",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "RuntimeDetail_PreservesAtlasInDrawReference",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MaterialBuildScope_AuthoringFallbackRemainsRendererSpecific",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MaterialBuildScope_MaterialListsDoNotLeakBetweenRenderers",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "MaterialBuildScope_FailedPatchDoesNotRetainResolvedMaterial",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "RegisteredMembershipDelta_AdditionEvaluatesOnlyAddedRenderer",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "RegisteredMembershipDelta_RemovalEvaluatesNoSurvivingRenderer",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "RegisteredMembershipDelta_AddThenRemoveBeforeTickCoalescesToNoChange",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "RegisteredMembershipDelta_FullPageReplacementReusesRemovedSlot",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "FullDiscoveryPatch_UnknownChangeReevaluatesAllResidents",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ExclusionCheck_MissingMarker_DoesNotAllocate",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_ExclusionToggle_MovesRendererOwnership",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_ExplicitRegistration_OverridesExclusionMarker",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_RendererEnabled_SwitchesVisibilityAndKeepsResident",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_LastResident_ReturnsToNativeWithoutFailure",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_BatchSetting_ReturnsOnlyThatRendererToNative",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_ExternalPropertyBlock_StaysNativeAcrossRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_RegisteredRenderer_KeepsResidentUntilOwnerNotifies",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_SharedMaterialValue_ReachesDrawMaterialWithoutWritingSidecar",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_SharedMaterialIdentity_ReturnsItsRenderersToNative",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_UnpreparedMaterialAtRuntime_StaysNativeWithoutStoppingBrg",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_MoreMaterialsThanSubmeshes_StaysNative",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_FewerMaterialsThanSubmeshes_DrawsOnlyAssignedSubmeshes",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "SourceChange_ExtraMaterial_StaysNativeAcrossRebuildUntilRemoved",
                        "Omni.Editor.Manager.Tests.RadialRuntimeMaterialCopiesTests",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_ConcurrentLogicalChange_IsCommittedWithoutRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "Rotation_UpdatesOneStableResidentAndOneGpuSlotWithoutRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "NativeTransformChange_UpdatesOneStableResidentAndOneGpuSlotWithoutRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "NativeTransformChange_IndependentRootsUploadOnlyFinalMatrices",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests.UpdateResidentData_TinyLogicalChangeReachesGpu",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "UpdateResidentData_StaticChildrenTrackParentAndSparseWrites",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_AddWithinResidentPage_PreservesExistingHandleWithoutRebuild",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_PageOverflow_AtomicallyRebuildsAndPreservesExistingHandle",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_RepeatedPageOverflow_ReservesGeometricGrowthCapacity",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_DestroyedRenderer_ReleasesOnlyRemovedSlot",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "VisibilityChange_InactiveAndRendererDisabled_PreservesResidentHandle",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_RegisterInitiallyInactiveAndDisabled_ReusesResidentOnShow",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ExplicitUnregister_LiveRenderer_RemainsExcludedUntilReregister",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "StableResidentCacheDebugMode_Disabled_UsesFullBackendRebuild",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "BrgPropertyChange_TransformAndPose_DoNotRequestFullRebuild",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "BrgPropertyChange_RendererCompatibilityAndGameObjectState_RequestRebuild",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "StableResidentCache_ProductDefaultStaysEnabledAndDiagnosticsRemainAutomatable",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "EditorRefreshBoundary_DrainsBrgRequestWithoutExecuteAlwaysUpdate",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "NormalizeMaterialSources_RegisteredRendererRuntimeCloneUsesBackendRule",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "RuntimeMaterialCache_SyncPropertiesCopiesLaterSourceValues",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "RuntimeMaterialCache_WarmBindingAgreesWithFreshResolution",
                        // 標準のPlayer（manifestを埋め込まない）では、manifestが無いことをErrorにしない（Boat Attackの受入）。
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_MissingManifest_RemainsFailure",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_MissingManifest_StandardPlayerRuntime_StaysQuiet",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ProcessPendingChanges_MissingManifest_StandardPlayerRuntime_ReportsOnceRadialCameraIsEnabled",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "ShouldReportMissingManifest_Truth",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "TryCreateMerged_WithoutEntries_FlagsNoEntries",
                    });
                return;
            }

            if (command == "run-tmp-brg-regression-tests")
            {
                StartTests(
                    id,
                    "tmp-brg-regressions",
                    new[]
                    {
                        "Omni.Manager.Tests",
                        "Omni.Runtime.Tests",
                    },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.SphereLabelRigidAnchorTests",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_RegisterInitiallyInactiveAndDisabled_ReusesResidentOnShow",
                        "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests." +
                        "DynamicPatch_DestroyedRenderer_ReleasesOnlyRemovedSlot",
                    });
                return;
            }

            if (command == "run-shader-pipeline-validator-tests")
            {
                StartTests(
                    id,
                    "shader-pipeline-validator",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.OmniShaderPipelineValidatorTests",
                        "Omni.Editor.Manager.Tests.OmniRadialNamingContractTests",
                        "Omni.Editor.Manager.Tests.ShaderPatcherCorpusTests",
                        "Omni.Editor.Manager.Tests.OmniDecalFragmentPortTests",
                        "Omni.Editor.Manager.Tests.OmniVfxCopyBlockContractTests",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ShaderAnnotations_KeepOriginalReplacementAndAreIdempotent",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ShaderAnnotations_KeepMacroContinuationAndIgnoreStrings",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "MaterializeRadialLighting_RewritesLitForwardPassWithPhysicalInputs",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "MaterializeRadialLighting_PreservesPhysicalSurfaceUvInterpolation",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "SurfaceUvHomogeneousInterpolation_IsIndependentOfMappedClipW",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "SurfaceUvRewrite_RejectsPartialLightmapCorrection",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "LitShader_RadialPatch_PreservesUniversalForwardAndDisablesDeferredGBuffer",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "StandardForwardFamily_MaterializesRadialDepthAndLighting",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "UnlitShader_UntaggedForwardPass_AllowsGBufferToBeDisabled",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "GeneratedUserPackagePath_ResolvesBackToPackageSource",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ParticleInput_MaterializesAllDepthVaryings",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ParticleForwardFamily_MaterializesPhysicalFragmentContract",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ParticleDepthFamily_MaterializesPhysicalDepthContract",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ParticleInput_RedirectsSharedVaryingsToSidecar",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ParticleEditorPass_MaterializesEntitySelectionId_FromInstalledUrp",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "ParticleEditorPass_UnknownSelectionIdShapeFailsClosed",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "SpeedTreeFamily_MaterializesPhysicalLightingAndDepthContract",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "SpeedTree7Common_MaterializesFragmentLightingAndDepthContract",
                        "Omni.Editor.Manager.Tests.TerrainBillboardGeneratorTests",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "TerrainLitPasses_MaterializesPhysicalLightingAndDepthContract",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "SpatialMapping_ZWritePassReceivesRadialFragmentDepth",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "MaterializeRadialSsao_ReconstructsPhysicalDepthAndReprojectsSamples",
                        "Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests." +
                        "RadialSsaoRewrite_UnknownUrpShapeFailsClosed",
                        "Omni.Editor.Manager.Tests.OmniTerrainShaderClosureGeneratorTests",
                        "Omni.Editor.Manager.Tests.OmniForwardRenderingPathValidatorTests",
                        "Omni.Editor.Manager.Tests." +
                        "OmniRenderObjectsBrgCompatibilityValidatorTests",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialGlobalLit_SeparatesRasterAndPhysicalLightingSpaces",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialVertexHooks_UsesCameraRelativeWarpContract",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialPickingPass_UsesTheSameNonlinearFragmentDepthAsVisibleRendering",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "LitForwardPass_RadialRewrite_SeparatesRasterAndPhysicalLightingData",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialInject_ViewDirectionUsesSurfaceToCameraSign",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialVertexHooks_UsesPhysicalViewInFragmentAndTransformMacros",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialLightingRewrite_RejectsPartiallyTransformedSidecar",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialObjectMotionVectors_ReconstructsCurrentAndPreviousRadialPositions",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "RadialCameraMotionVectors_UnmapsDepthAndRemapsPreviousCameraPacket",
                        "Omni.Editor.Manager.Tests.UpstreamContractTests." +
                        "UrpParticleShaders_DoNotInventUnsupportedMotionVectorPasses",
                        // 変換保証表（指紋・規約・判定・門・表・表示・Build の準備・更新器）。
                        "Omni.Editor.Manager.Tests.OmniFingerprintTests",
                        "Omni.Editor.Manager.Tests.OmniShaderLabClosureTests",
                        "Omni.Editor.Manager.Tests.OmniConversionRuleRegistryTests",
                        "Omni.Editor.Manager.Tests.OmniConversionEvaluateTests",
                        "Omni.Editor.Manager.Tests.OmniConversionGateTests",
                        "Omni.Editor.Manager.Tests.OmniConversionGuaranteeTableTests",
                        "Omni.Editor.Manager.Tests.OmniConversionNoticeTests",
                        "Omni.Editor.Manager.Tests.OmniRadialBuildPreparationTests",
                        // 対数の判定と、標準 Player で Scene BRG を選択した場合の準備と復元。
                        "Omni.Editor.Manager.Tests.OmniBuildRadialScopeTests",
                        "Omni.Editor.Manager.Tests.OmniBrgShaderStrippingScopeTests",
                        "Omni.Editor.Manager.Tests.RadialSceneBrgPlayManifestTests",
                        "Omni.Editor.Manager.Tests.OmniConversionGuaranteeUpdaterTests",
                        // 変換保証の文面（ja.po の追加分）と通知パネルの回帰（統合仕様 I 節の「既存（回帰）」）。
                        "Omni.Editor.Manager.Tests.OmniL10nTests." +
                        "Tr_SourceLiteralsHaveJapaneseCatalogEntries",
                        "Omni.Editor.Manager.Tests.OmniManagerNoticeLayoutTests",
                        // 自動でパッチを当てる「使う VFX」の集合と、Manager のパッチの無い VFX の数え方（IMPORT-SPEED-001 の案C）。
                        "Omni.Editor.Manager.Tests.RadialVfxUsageTests",
                        // 利用者向けの文言と分類（固定機能の Pass、変換エラーの件数の単位）。
                        "Omni.Editor.Manager.Tests.OmniManagerSceneRefreshTests." +
                        "UnsupportedMaterialSharedByRenderers_CountsMaterialsAndSlotsSeparately",
                        "Omni.Editor.Manager.Tests.OmniManagerSceneRefreshTests." +
                        "DescribeConversionErrors_SeparatesMaterialsAndSlots",
                    });
                return;
            }

            if (command == "run-galaxy-interaction-regression-tests")
            {
                StartTests(
                    id,
                    "galaxy-interaction-regressions",
                    new[] { "Omni.Manager.Tests" },
                    TestMode.EditMode,
                    new[]
                    {
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "ResolveBrgShader_GalaxySourceUsesGeneratedRadialShader",
                        "Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests." +
                        "GalaxyMaskedTargetEvidence_LargeTargetUsesIdMaskInsteadOfInnerAnnulus",
                        "Omni.Logical." +
                         "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                         "LayoutPromotion_OverridesStableRendererControlButPreservesGizmo",
                         "Omni.Logical." +
                         "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                         "LayoutPromotionDistance_StrictlyBeatsRendererZeroDistance",
                         "Omni.Logical." +
                         "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                         "PanelPointerCapture_OwnsOnlySceneCanvasWhenSelfControlIsNearest",
                         "Omni.Logical." +
                         "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                         "ResolvePanelPointerNearest_UsesLastEligibleLayoutAfterUnityClearsCurrent",
                         "Omni.Logical." +
                         "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                         "CapturedClick_PersistsWhenUnityClearsHotControlBeforeMouseUp",
                        "Omni.Logical." +
                        "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                        "CapturedClick_IntermediateSpuriousDragDoesNotOverrideSamePositionMouseUp",
                        "Omni.Logical." +
                        "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                        "IsJointPickingEmpty_RequiresGpuAndUnityPickingToBothMiss",
                        "Omni.Logical." +
                        "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                        "IsSelfCenteredRadialCpuTarget_BrgOwnedRenderer_ReturnsTrue",
                        "Omni.Logical." +
                        "LinearReferenceMeshRendererSelfCenteredPickingTests." +
                        "TryResolveDelta_NonlinearForwardReverse_RestoresPosition",
                         "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                         "ExternalInputHandshakePath_IsAnchoredToUnityProjectRoot",
                         "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                         "ValidateRequest_InputPayload_EnforcesKindSpecificContract",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                          "ValidateRequest_RightDragEndOutsideSceneView_AllowsCapturedDrag",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                          "ValidateRequest_LeftDragEndOutsideSceneView_RejectsRequest",
                         "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                         "CameraGuiToScreen_IncludesSceneViewCameraRectOffset",
                         "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                         "CompletionCallbackThrows_ReleasesPendingAndPropagates",
                         "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                          "SceneCanvasHit_RejectsOverlayAndAcceptsCameraRectDescendant",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                           "RightDragScript_ReleasesStaleClutchAndSettlesCursorBeforeMeasuredDown",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                           "PointerScript_RetriesOneBoundedClutchReleaseBeforeInfrastructureFailure",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                           "ExternalResponsePolling_ConsumesMatchingResponseBeforeElapsedDeadline",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                           "ExternalResponsePolling_DoesNotTimeoutBeforeRequestPublication",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                           "ExternalInputOwners_PumpPublishedResponseBeforeOverallTimeout",
                           "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                            "RightDragScript_PacesThreeMeaningfulSegmentsForSlowSceneView",
                           "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                            "RightDragScript_PressesAndReleasesRequestedKeyBeforeMouseDrag",
                           "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                            "U08Acceptance_ExercisesForwardThenLookInThreeAcceptanceScenes",
                           "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                            "LeftDragScript_SettlesCursorAndSendsCompleteButtonGesture",
                          "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                          "PointerScript_UsesSharedPostFocusPreparationWithHierarchyException",
                         "Omni.Editor.Manager.Tests.OmniExternalInputBridgeTests." +
                           "PointerScript_MouseUpReleasesWithoutRepositionOrRefocus",
                          "Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests." +
                           "SuccessfulRunFailureDetails_DropsStaleFailureAndKeepsCurrentFailureOnly",
                           "Omni.Editor.Manager.Tests.OmniSceneViewCaptureTests." +
                           "Source_UsesUrpRenderRequest_AndHasNoBackbufferOrOsFallback",
                          "Omni.Editor.Manager.Tests.OmniSceneViewCaptureTests." +
                           "CompletionCallbackThrows_CaptureOwnershipWasAlreadyReleased",
                          "Omni.Editor.Manager.Tests.OmniSceneViewCaptureTests." +
                           "Source_MarksSuccessfulSynchronousRenderRequestAsComplete",
                          "Omni.Logical.SceneViewViewportVetoTests." +
                        "TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene",
                        "Omni.Editor.Manager.Tests.OmniGridDepthRendererTests." +
                        "DepthUnavailableWarning_IsNotLoggedSynchronously",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "Record_FirstViolation_DefersConsoleLogOutsideCurrentGuiEvent",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "ViewFrameHistory_IsolatedBySceneViewAndResetBySceneGeneration",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "NativeInputRevision_OnlyAdvancesAfterEstablishedBaseline",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "CameraConvergence_RequiresTwoStableSamplesAndFailsAtHardLimit",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "CameraConvergenceGate_SettlesWithoutHidingTimeout",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "CameraConvergenceOwnership_LifecycleYieldsToInputButFocusKeepsApplyFrame",
                        "Omni.Editor.Manager.Tests.OmniInvariantMonitorTests." +
                        "EvaluateCameraMoveBoundedValues",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "FocusSelection_UsesChildBoundsAndRootChildSelectionTogglesFarAndNear",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "FocusCycle_MatrixPreservesFarNearFarAcrossOverlayCameraAndInput",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "CameraDistanceSafeCeilingOverrideForTesting_OnlyTightensProductLimit",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "RadialCameraDistanceProxy_UsesFixedSmoothProxy",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "CameraDistanceClamp_MovesPivotByRemovedOffsetAndPreservesEye",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_HorizontalUsesCameraLocalUpFromBottomView",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_VerticalUsesYawedCameraLocalRight",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_SegmentedEventsConvergeToSameRotation",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_AppliesConfiguredInversionExactlyOnce",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_RejectsNonFiniteInput",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_WorldHorizontalUsesWorldUpFromRolledView",
                        "Omni.Editor.Manager.Tests.OmniSettingsOverlayTests." +
                        "NavigationSection_ChangingLookRotationBasisDropdownUpdatesProjectSetting",
                        "Omni.Editor.Manager.Tests.OmniSettingsOverlayTests." +
                        "ShownViewRelease_ClosesHostBeforeDestroyingOwnedCamera",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "ResolveSpaceLookRotation_ZeroDeltaPreservesStartForBothBases",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "ResolveSpaceLookRotation_BothBasesRemainFiniteAtTopAndBottomViews",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "ResolveSpaceLookRotation_WorldHorizontalAtTopAndBottomIsScreenYawNotRoll",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "ResolveSpaceLookRotation_WorldYawAxisTransitionsContinuouslyNearPole",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "SpaceLookScenarioMatrix_ContainsFifteenResolvableCells",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "SpaceLookScenarioRotationBasis_IsExplicit",
                        "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                        "SpaceLookScenarioOrientations_AreDeterministic",
                          "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                          "SpaceLookWithForwardScenario_ResolvesPreDragWChord",
                          "Omni.Editor.Manager.Tests.OmniFreeFlightDriverTests." +
                          "HeldFlightDirection_UsesCameraLocalAxesAndCancelsOpposingKeys",
                          "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                          "SpaceLookEligibility_Rejects2DAndRotationLock",
                           "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                           "SpaceLookDragOwnership_LatchedMouseDownDoesNotWaitForUnityFpsTool",
                           "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                           "SpaceLookInput_ObservesMouseDownThenAppliesEveryMouseDragImmediately",
                           "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                           "SpaceLookAndFreeFlight_ComposeTranslationBeforeRotationApplication",
                           "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                           "SpaceLookTranslationRebase_PreservesExactDisplacement",
                           "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                          "SpaceLookPointerOwnership_UsesCurrentSceneGuiViewportNotMouseOverCache",
                          "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                          "SpaceLookLatchedGesture_KeepsOwnershipOutsideViewportUntilRelease",
                          "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                          "SpaceLookIgnoreTermination_ContinuesWhileApplicationActive",
                         "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "RmbModeScenarioMatrix_ContainsNineResolvableCells",
                         "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "RmbTargetEvidence_SelectsGpuIdProjectionWithoutColourFallback",
                         "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "RmbTargetEvidence_DoesNotMutateAuthoringMaterialForVerification",
                         "Omni.Editor.Manager.Tests.OmniNavigationMathTests." +
                         "RmbGpuVerification_RecordsOnlyAfterPostGestureSettleWindow",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "NearFrameDistance_StaysOutsideTargetSurface",
                        "Omni.Editor.Manager.Tests.OmniApproachDriverTests." +
                        "ApplyApproachStep_NormalDistanceKeepsPivotOnFocus",
                        "Omni.Logical.SceneViewRenderContextCacheTests." +
                        "TryMoveCamera_UpdatesPivotInBothViewportModes",
                         "Omni.Logical.TransformSyncTests." +
                         "DisabledTransform_OnValidate_DoesNotRewriteNativeProxy",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "GizmoGpuVerifier_RequiresPhysicalBidirectionalMoveRotateScaleAndGpuEvidence",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "GizmoGpuVerifier_SeparateScaleReverseUsesMultiplicativeInverseDistance",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "GizmoGpuVerifier_InvalidScaleRatioDoesNotInventReverseGesture",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "GizmoGpuVerifier_UsesActuallyChangedScaleAxis_NotProjectedCandidateLabel",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "GizmoGpuVerifier_ScaleCorrection_UsesMeasuredPhysicalResponse",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "GizmoGpuVerifier_MoveCorrection_UsesMeasuredGpuResponse",
                          "Omni.Editor.Manager.Tests.OmniInteractionTestSceneContractTests." +
                          "SceneViewVerification_DispatchesPhysicalGizmoScenario",
                          "Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests." +
                          "SceneCullingDiagnostics_TogglesSharedStateAndReportsIt",
                          "Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests." +
                          "DomainReloadGeneration_AdvancesWithoutZero",
                          "Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests." +
                          "GalaxyLegacyWheelScenario_SeparatesOnlyBrgOwnershipChecks",
                          "Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests." +
                          "GalaxyFullAcceptance_UsesOneRunIdAndRestoresWorkspaceOnFailure",
                    });
                return;
            }

            if (command == "run-scene-brg-editmode-tests")
            {
                StartTests(
                    id,
                    "scene-brg-editmode",
                    new[] { "Omni.Runtime.Tests" },
                    TestMode.EditMode,
                    new[] { "Omni.BatchRendering.Tests" });
                return;
            }

            if (command == "run-dots-radial-sample-tests")
            {
                StartTests(id, "dots-radial-sample-editmode",
                    new[] { "Omni.DotsRadial.Sample.Tests" }, TestMode.EditMode);
                return;
            }

            const string openSceneSinglePrefix = "open-scene-single:";
            const string openSceneAdditivePrefix = "open-scene-additive:";
            if (command.StartsWith(openSceneSinglePrefix, StringComparison.Ordinal) ||
                command.StartsWith(openSceneAdditivePrefix, StringComparison.Ordinal))
            {
                bool additive =
                    command.StartsWith(openSceneAdditivePrefix, StringComparison.Ordinal);
                string scenePath = command.Substring(openSceneSinglePrefix.Length);
                if (additive)
                {
                    scenePath = command.Substring(openSceneAdditivePrefix.Length);
                }
                WriteResponse(id, true, OpenSceneForVerification(scenePath, additive));
                return;
            }

            const string cullingDiagnosticPrefix = "set-brg-culling-diagnostic:";
            if (command.StartsWith(cullingDiagnosticPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, SetBrgCullingDiagnostic(
                    command.Substring(cullingDiagnosticPrefix.Length).Trim()));
                return;
            }

            const string assertionDiagnosticPrefix = "diagnose-assertions:";
            if (command.StartsWith(assertionDiagnosticPrefix, StringComparison.Ordinal))
            {
                string summary = string.Empty;
                StartEditorCoroutine(
                    id,
                    OmniModuleRenderDiagnostics.CountAssertions(
                        command.Substring(assertionDiagnosticPrefix.Length), value => summary = value),
                    () => summary);
                return;
            }

            // Play 中の Game View を PNG に保存します（Logs の下だけ）。書き込みはフレームの終わりなので、呼び出し側はファイルの出現を待ちます。
            const string captureGameViewPrefix = "capture-game-view:";
            if (command.StartsWith(captureGameViewPrefix, StringComparison.Ordinal))
            {
                string relative = command.Substring(captureGameViewPrefix.Length).Trim().Replace('\\', '/');
                string full = Path.GetFullPath(relative);
                string logs = Path.GetFullPath("Logs") + Path.DirectorySeparatorChar;
                if (!EditorApplication.isPlaying)
                {
                    WriteResponse(id, false, "capture-game-view は Play 中だけ使えます。");
                    return;
                }
                if (!full.StartsWith(logs, StringComparison.OrdinalIgnoreCase) ||
                    !full.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    WriteResponse(id, false, "capture-game-view の保存先は Logs の下の .png にしてください: " + relative);
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                if (File.Exists(full)) File.Delete(full);
                ScreenCapture.CaptureScreenshot(full);
                WriteResponse(id, true, "capture requested: " + full);
                return;
            }

            const string resaveAssetPrefix = "resave-asset:";
            if (command.StartsWith(resaveAssetPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, OmniSceneReferenceDiagnostics.ResaveAsset(
                    command.Substring(resaveAssetPrefix.Length)));
                return;
            }

            const string removeRootsPrefix = "remove-active-scene-roots:";
            if (command.StartsWith(removeRootsPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, OmniSceneReferenceDiagnostics.RemoveRootObjects(
                    command.Substring(removeRootsPrefix.Length)));
                return;
            }

            const string shadowDiagnosticPrefix = "diagnose-shadow:";
            if (command.StartsWith(shadowDiagnosticPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, OmniModuleRenderDiagnostics.DiagnoseShadowOffset(
                    command.Substring(shadowDiagnosticPrefix.Length)));
                return;
            }

            const string brgResidentBufferPrefix = "brg-resident-buffer:";
            if (command.StartsWith(brgResidentBufferPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, ReportBrgResidentBuffer(
                    command.Substring(brgResidentBufferPrefix.Length)));
                return;
            }

            const string rendererProbeAnchorPrefix = "renderer-probes-anchor-self:";
            if (command.StartsWith(rendererProbeAnchorPrefix, StringComparison.Ordinal))
            {
                string filter = command.Substring(rendererProbeAnchorPrefix.Length);
                foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
                {
                    if (renderer != null && renderer.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        renderer.probeAnchor = renderer.probeAnchor == null ? renderer.transform : null;
                    }
                }

                WriteResponse(id, true, ReportRendererProbes(filter));
                return;
            }

            const string rendererProbesPrefix = "renderer-probes:";
            if (command.StartsWith(rendererProbesPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, ReportRendererProbes(
                    command.Substring(rendererProbesPrefix.Length)));
                return;
            }

            const string moduleDiagnosticPrefix = "diagnose-module:";
            if (command.StartsWith(moduleDiagnosticPrefix, StringComparison.Ordinal))
            {
                WriteResponse(id, true, OmniModuleRenderDiagnostics.DiagnoseModule(
                    command.Substring(moduleDiagnosticPrefix.Length)));
                return;
            }

            const string dotsRadialComparisonCapturePrefix = "capture-dots-radial-comparison:";
            if (command.StartsWith(dotsRadialComparisonCapturePrefix, StringComparison.Ordinal))
            {
                Omni.Development.DotsRadial.Editor.DotsRadialRouteComparisonCapture.Begin(
                    command.Substring(dotsRadialComparisonCapturePrefix.Length),
                    (succeeded, message) => WriteResponse(id, succeeded, message));
                return;
            }

            if (command == "capture-dots-radial-sample")
            {
                Omni.Development.DotsRadial.Editor.DotsRadialSampleGpuCapture.Begin(
                    (succeeded, message) => WriteResponse(id, succeeded, message));
                return;
            }

            if (command.StartsWith("verify-sceneview", StringComparison.Ordinal))
            {
                StartSceneViewVerification(id, command);
                return;
            }

            if (command == "capture-rendering-regression")
            {
                StartRenderingRegressionCapture(id);
                return;
            }

            if (command == "capture-brg-motion-vectors")
            {
                string summary = string.Empty;
                StartEditorCoroutine(
                    id,
                    OmniBrgMotionVectorVerification.Capture(value => summary = value),
                    () => summary);
                return;
            }

            if (command == "reset-rendering-regression-automation")
            {
                WriteResponse(id, true, ResetRenderingRegressionAutomationState());
                return;
            }

            if (command.StartsWith("run-rendering-regression-", StringComparison.Ordinal))
            {
                StartRenderingRegressionSuite(id, command);
                return;
            }

            string result = command switch
            {

                "pause-playmode" => PausePlayMode(),
                "resume-playmode" => ResumePlayMode(),
                "sync-csharp-project" => SyncCSharpProject(),
                "generate-radial-shaders" => GenerateRadialShaders(),
                "build-dots-radial-sample" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder.Build(),
                "validate-dots-radial-sample" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder.Validate(),
                "dots-radial-state" =>
                    "DOTS Radial sample state: " +
                    Omni.Development.DotsRadial.Editor.DotsRadialSampleState.GetState(),
                "build-dots-radial-comparison" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder.BuildComparison(),
                "open-dots-radial-comparison" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder
                        .OpenComparisonAndReport(),
                "open-dots-radial-sample" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder
                        .OpenThreeDimensionalAndReport(),
                "dots-radial-sceneview-reported-pose" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSceneViewDiagnostics
                        .ApplyReportedPose(),
                "dots-radial-runtime-state" =>
                    Omni.Development.DotsRadial.Editor.DotsRadialSceneViewDiagnostics
                        .DescribeRuntimeState(),
                "dots-radial-outline-on" =>
                    SetNativeSelectionOutlineForProbe(true),
                "dots-radial-outline-off" =>
                    SetNativeSelectionOutlineForProbe(false),
                "capture-unsupported-shader-verification" =>
                    OmniStandardUrpShaderVerificationBuilder.CaptureUnsupportedModule(),
                "export-omni-package" => OmniDistributionPackageBuilder.Export(),
                "build-package-sample-scenes" => Omni.Development.OmniPackageSampleBuilder.Build(),
                "generate-stale-radial-shaders" => GenerateStaleRadialShaders(),
                "generate-radial-lit-sidecar" => GenerateRadialLitSidecar(),
                "generate-radial-user-lit-sidecar" => GenerateRadialLitSidecar(userProfile: true),
                "capture-radial-shader-goldens" => CaptureRadialShaderGoldens(),
                "migrate-active-scene-tmp-urp" =>
                    Omni.Editor.Manager.OmniTmpUrpMaterialMigration.MigrateActiveScene(),
                "apply-tmp-diagnostic-unlit" => ApplyTmpDiagnosticGraph(
                    "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph",
                    "Unlit", true),
                "apply-tmp-diagnostic-unlit-source" => ApplyTmpDiagnosticGraph(
                    "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph",
                    "Unlit", false),
                "apply-tmp-diagnostic-lit" => ApplyTmpDiagnosticGraph(
                    "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph",
                    "Lit", true),
                "generate-scene-brg-sidecars" => GenerateSceneBrgSidecars(),
                "prepare-loaded-scene-brg-sidecars" =>
                    Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation(),
                "diagnostic-disable-mercury-picking" =>
                    DisableMercuryPickingForDiagnostics(),
                "diagnostic-disable-mercury-renderer" =>
                    DisableMercuryRendererForDiagnostics(),
                "diagnostic-disable-mercury-shader-picking" =>
                    DisableMercuryShaderPickingForDiagnostics(),
                "diagnostic-safe-mercury-native-transform" =>
                    UseSafeMercuryNativeTransformForDiagnostics(),
                "diagnostic-clear-mercury-mesh" =>
                    ClearMercuryMeshForDiagnostics(),
                "diagnostic-use-triangle-mercury-mesh" =>
                    UseTriangleMercuryMeshForDiagnostics(),
                "diagnostic-use-builtin-sphere-mercury-mesh" =>
                    UseBuiltinSphereMercuryMeshForDiagnostics(),
                "diagnostic-disable-mercury-colliders" =>
                    DisableMercuryCollidersForDiagnostics(),
                "diagnostic-reload-active-scene" =>
                    ReloadActiveSceneForDiagnostics(),
                "diagnostic-exclude-tmp-labels" =>
                    ExcludeTextMeshProLabelsForDiagnostics(),
                "diagnostic-domain-reload" =>
                    RequestDomainReloadForDiagnostics(),
                "diagnostic-domain-reload-state" =>
                    ReportDomainReloadState(),
                "save-active-scene-copy" => SaveActiveSceneCopyForDiagnostics(),
                "save-active-scene" => SaveActiveScene(),
                "report-scene-references" => OmniSceneReferenceDiagnostics.ReportLoadedSceneReferences(),
                "report-rendering-switch-state" => OmniSceneReferenceDiagnostics.ReportRenderingSwitchState(),
                "report-radial-orphan-sweep" => ReportRadialOrphanSweep(),
                "discard-active-scene-changes" => OmniSceneReferenceDiagnostics.DiscardActiveSceneChanges(),
                "open-empty-scene" => OmniSceneReferenceDiagnostics.OpenEmptyScene(false),
                "discard-scenes-open-empty" => OmniSceneReferenceDiagnostics.OpenEmptyScene(true),
                "loaded-scenes" => ReportLoadedScenes(),
                "subdivide-floor-planes" => SubdivideFloorPlanes(),
                "save-camera-combination-scene" => SaveCameraCombinationScene(),
                "scene-culling-state" => ReportSceneCullingState(),
                "scene-culling-on" => SetSceneCullingForDiagnostics(true),
                "scene-culling-off" => SetSceneCullingForDiagnostics(false),
                "precise-basis-resident-state" => ReportPreciseBasisResidentState(),
                "precise-basis-resident-on" => SetPreciseBasisResidentState(true),
                "precise-basis-resident-off" => SetPreciseBasisResidentState(false),
                "scene-brg-state" => ReportSceneBrgState(),
                "scene-brg-failure" => ReportSceneBrgFailure(),
                "scene-brg-preparation-status" => ReportSceneBrgPreparationStatus(),
                "guide-highlight-logarithmic" => ShowLogarithmicGuideHighlight(),
                "play-attach-radial-camera-toggle" => AttachRadialCameraToggleInPlayMode(),
                "play-add-radial-camera" => AddRadialCameraInPlayMode(),
                "radial-camera-toggle-state" => ReportRadialCameraToggleState(),
                "scene-brg-legacy" => SetSceneBrgMode(RadialSceneBatchBackendMode.Legacy),
                "scene-brg-batch" => SetSceneBrgMode(RadialSceneBatchBackendMode.BatchRendererGroup),
                "switch-rendering-standard" => SwitchRenderingMode(
                    RadialRenderingSwitch.RenderingMode.Standard),
                "switch-rendering-radial" => SwitchRenderingMode(
                    RadialRenderingSwitch.RenderingMode.Logarithmic),
                "report-vfx-state" => ReportVfxState(),
                "switch-project-rendering-standard" => SwitchProjectRenderingMode(
                    RadialRenderingSwitch.RenderingMode.Standard),
                "switch-project-rendering-radial" => SwitchProjectRenderingMode(
                    RadialRenderingSwitch.RenderingMode.Logarithmic),
                "build-functions-verification-list" =>
                    Omni.Verification.Editor.FunctionsVerificationLauncherBuilder.Build(),
                "open-functions-verification" => OpenProductSceneForVerification(
                    "open-functions-verification",
                    Omni.Verification.Editor.FunctionsVerificationLauncherBuilder.EntryScenePath),
                "install-verification-scene-controls" => InstallVerificationSceneControls(),
                "verification-fly-camera-state" => ReportVerificationFlyCameraState(),
                "hub-inspection-state" => ReportHubInspectionState(),
                "hub-inspection-1" => SelectHubInspectionPattern(0),
                "hub-inspection-2" => SelectHubInspectionPattern(1),
                "hub-inspection-3" => SelectHubInspectionPattern(2),
                "hub-inspection-4" => SelectHubInspectionPattern(3),
                "capture-hub-inspection" => CaptureHubInspection(),
                "focus-verification-game-view" => FocusVerificationGameView(),
                "terminal-input-state" => ReportTerminalInputState(),
                "terminal-input-trace-reset" => ResetTerminalInputTrace(),
                "terminal-shadow-state" => ReportTerminalShadowState(),
                "terminal-brg-blocker-state" => ReportTerminalBrgBlockerState(),
                "terminal-shadow-route-data-state" =>
                    ReportTerminalShadowRouteDataState(),
                "terminal-shadow-ball-buffer-state" =>
                    ReportTerminalShadowBallBufferState(),
                "terminal-shadow-focus-ball" => FocusTerminalShadowBall(),
                "terminal-shadow-native-proxy-caster-on" =>
                    EnableTerminalShadowNativeProxyCaster(),
                "terminal-shadow-native-proxy-receiver-on" =>
                    EnableTerminalShadowNativeProxyReceiver(),
                "terminal-shadow-native-proxy-state" =>
                    ReportTerminalShadowNativeProxyState(),
                "capture-lighting-shadows" =>
                    CaptureRealtimeShadowVerification(),
                "capture-lighting-terminal-shadow-isolation" =>
                    CaptureTerminalShadowIsolationVerification(),
                "capture-lighting-terminal-shadow-multiview" =>
                    TerminalShadowMultiViewAutomation.Capture(),
                "lighting-shadow-standard-only" =>
                    SetRealtimeShadowCasterRoute("Standard Native"),
                "lighting-shadow-omni-native-only" =>
                    SetRealtimeShadowCasterRoute("Omni Native"),
                "lighting-shadow-omni-brg-only" =>
                    SetRealtimeShadowCasterRoute("Omni Scene BRG"),
                "lighting-shadow-all-casters" =>
                    SetRealtimeShadowCasterRoute(null),
                "lighting-shadow-brg-residents-off" =>
                    SetRealtimeShadowBrgResidentCasting(false),
                "lighting-shadow-brg-residents-on" =>
                    SetRealtimeShadowBrgResidentCasting(true),
                "capture-lighting-shadow-frame" =>
                    CaptureRealtimeShadowFrame(false),
                "capture-lighting-shadow-standard-frame" =>
                    CaptureRealtimeShadowFrame(true),
                "capture-terminal-shadow-verification" =>
                    CaptureTerminalShadowVerification(),
                "capture-terminal-ball-shadow" =>
                    CaptureTerminalBallShadowVerification(
                        useStandardReceiver: false,
                        useStandardCaster: false),
                "capture-terminal-ball-shadow-standard-receiver" =>
                    CaptureTerminalBallShadowVerification(
                        useStandardReceiver: true,
                        useStandardCaster: false),
                "capture-terminal-ball-shadow-standard-route" =>
                    CaptureTerminalBallShadowVerification(
                        useStandardReceiver: true,
                        useStandardCaster: true),
                "capture-terminal-ball-shadow-standard-route-isolated" =>
                    CaptureTerminalBallShadowVerification(
                        useStandardReceiver: true,
                        useStandardCaster: true,
                        isolateOtherCasters: true),
                "capture-terminal-shadow-global-bounds-comparison" =>
                    CaptureTerminalShadowGlobalBoundsComparison(),
                "capture-terminal-shadow-light-view-comparison" =>
                    CaptureTerminalShadowLightViewComparison(),
                "capture-terminal-shadow-native-proxy" =>
                    CaptureTerminalShadowNativeProxyComparison(),
                "capture-terminal-shadow-octave-comparison" =>
                    CaptureTerminalShadowOctaveComparison(),
                "capture-terminal-decal-octave-isolation" =>
                    CaptureTerminalDecalOctaveIsolation(),
                "capture-terminal-decal-inputs" => TerminalDecalInputCapture.Run(),
                "capture-terminal-lit-floor-calibration" => TerminalDecalInputCapture.RunLitFloorCalibration(),
                "capture-terminal-decal-decomposition" => TerminalDecalInputCapture.RunSceneDecomposition(),
                "capture-terminal-lighting-inputs-current-backend" =>
                    CaptureTerminalLightingInputsCurrentBackend(),
                "generate-radial-vfx" => GenerateRadialVfx(),
                "author-rendering-regression-vfx-fixtures" =>
                    Omni.Verification.Editor.RenderingRegressionVfxFixtureAuthoring.AuthorAll(),
                "author-accretion-disk-vfx" =>
                    Omni.Verification.Editor.AccretionDiskVfxAuthoring.Author(),
                "build-far-logical-vfx-verification" =>
                    Omni.Verification.Editor.FarLogicalVfxVerificationSceneBuilder.Build(),
                "author-vfx-module-fixtures" =>
                    Omni.Verification.Editor.VfxModuleFixtureAuthoring.AuthorAll(),
                "build-vfx-module-verification" =>
                    Omni.Verification.Editor.VfxModuleVerificationSceneBuilder.Build(),
                "build-shader-graph-module-verification" =>
                    Omni.Verification.Editor.ShaderGraphModuleVerification.Build(),
                "author-shader-graph-samples" =>
                    Omni.Verification.Editor.GraphSampleAuthoring.AuthorAll(),
                "author-shader-graph-black-hole" =>
                    Omni.Verification.Editor.GraphSampleAuthoring.AuthorBlackHole(),
                "author-cosmic-demo-graphs" =>
                    Omni.Verification.Editor.CosmicDemoGraphAuthoring.AuthorAll(),
                "author-solar-motion-blur-graph" =>
                    Omni.Verification.Editor.SolarMotionBlurGraphAuthoring.AuthorAll(),
                "build-shader-graph-sample-scenes" =>
                    Omni.Verification.Editor.GraphSampleSceneBuilder.Build(),
                "build-shader-graph-samples-document" =>
                    Omni.Verification.Editor.GraphSampleDocument.Build(),

                "accretion-disk-state" => ReportAccretionDiskState(),
                "verification-radial-on" => SetVerificationSceneRadial(true),
                "verification-radial-off" => SetVerificationSceneRadial(false),
                "generate-rendering-regression-vfx" => GenerateRenderingRegressionVfx(),
                "generate-build-radial-vfx" => GenerateBuildRadialVfx(),
                "check-generated-shader-errors" => CheckGeneratedShaderErrors(),
                "rebuild-camera-combination-spheres" =>
                    CameraCombinationVerificationSphereRebuildAutomation.Execute(),
                "rebake-logical-radial" => RadialBaker.RebakeRadialData(),
                "rebake-garden-radial" => RadialBaker.RebakeGardenRadialData(),
                "bake-oasis-radial" => BakeProductSceneRadial(
                    "bake-oasis-radial",
                    "Assets/Scenes/Oasis/OasisScene.unity"),
                "open-galaxy-scene" => OpenGalaxySceneForVerification(),
                "open-earth-to-moon-scene" => OpenProductSceneForVerification(
                    "open-earth-to-moon-scene",
                    "Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity"),
                "open-garden-scene" => OpenGardenSceneForVerification(),
                "open-camera-combination-scene" => OpenProductSceneForVerification(
                    "open-camera-combination-scene",
                    "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity"),
                "open-rendering-regression" => OpenProductSceneForVerification(
                    "open-rendering-regression",
                    "Assets/Developer/Verification/Core/Hub.unity"),
                "open-rendering-regression-vfx-decal-test" => OpenProductSceneForVerification(
                    "open-rendering-regression-vfx-decal-test",
                    Omni.Verification.Editor.RenderingRegressionSceneBuilder.VfxDecalIsolationScene),
                "open-rendering-regression-scale-test" => OpenProductSceneForVerification(
                    "open-rendering-regression-scale-test",
                    Omni.Verification.Editor.RenderingRegressionSceneBuilder.ScaleProjectionIsolationScene),
                "open-rendering-regression-buffer-test" => OpenProductSceneForVerification(
                    "open-rendering-regression-buffer-test",
                    Omni.Verification.Editor.RenderingRegressionSceneBuilder.RenderBuffersIsolationScene),
                "open-rendering-regression-ecs-vfx-test" => OpenProductSceneForVerification(
                    "open-rendering-regression-ecs-vfx-test",
                    Omni.Verification.Editor.RenderingRegressionSceneBuilder.EcsVfxHistoryIsolationScene),
                "rendering-regression-state" => ReportRenderingRegressionState(),
                "rendering-regression-overview" => ConfigureRenderingRegressionOverview(),
                "rendering-regression-case-vfx-012" => SetRenderingRegressionCase("VFX-012"),
                "rendering-regression-renderer-forward" => SetRenderingRegressionRendererMode(
                    Omni.Verification.RenderingRegressionRenderingMode.Forward),
                "rendering-regression-renderer-forward-plus" => SetRenderingRegressionRendererMode(
                    Omni.Verification.RenderingRegressionRenderingMode.ForwardPlus),
                "rendering-regression-mask-all" => ConfigureRenderingRegressionMask(
                    Omni.Verification.RenderingRegressionMaskPreset.AllEnabled,
                    Omni.Verification.RenderingRegressionFeature.Geometry),
                "rendering-regression-mask-disable-geometry" => ConfigureRenderingRegressionMask(
                    Omni.Verification.RenderingRegressionMaskPreset.DisableOnlySelected,
                    Omni.Verification.RenderingRegressionFeature.Geometry),
                "rendering-regression-vfx-output-on" => SetActiveRenderingRegressionVfxOutput(true),
                "rendering-regression-vfx-output-off" => SetActiveRenderingRegressionVfxOutput(false),
                "report-missing-scripts" => ReportMissingScripts(),
                "rendering-regression-path-gameobject" => SetRenderingRegressionPath(
                    Omni.Verification.RenderingRegressionExecutionPath.GameObjectMonoBehaviour),
                "rendering-regression-path-ecs" => SetRenderingRegressionPath(
                    Omni.Verification.RenderingRegressionExecutionPath.EcsOmniBrg),
                "rendering-regression-path-vfx" => SetRenderingRegressionPath(
                    Omni.Verification.RenderingRegressionExecutionPath.VfxMonoBehaviour),
                "rendering-regression-path-vfx-hybrid" => SetRenderingRegressionPath(
                    Omni.Verification.RenderingRegressionExecutionPath.EcsVfxHybrid),
                "rendering-regression-path-entities-graphics" => SetRenderingRegressionPath(
                    Omni.Verification.RenderingRegressionExecutionPath.EntitiesGraphics),
                "rendering-regression-play" => ControlRenderingRegressionTimeline("play"),
                "rendering-regression-pause" => ControlRenderingRegressionTimeline("pause"),
                "rendering-regression-rewind" => ControlRenderingRegressionTimeline("rewind"),
                "rendering-regression-step" => ControlRenderingRegressionTimeline("step"),
                "build-tmp-radial-diagnostic-scenes" =>
                    BuildTmpRadialDiagnosticScenes(),
                "build-tmp-radial-single-diagnostic-scene" =>
                    BuildTmpRadialSingleDiagnosticScene(),
                "open-tmp-radial-spheres-500" => OpenProductSceneForVerification(
                    "open-tmp-radial-spheres-500",
                    "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics/TMP00_SpheresOnly_500.unity"),
                "open-tmp-radial-labels-125" => OpenTmpRadialDiagnosticScene(
                    "open-tmp-radial-labels-125",
                    "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics/TMP01_RadialLabelsOnly_125.unity"),
                "open-tmp-radial-labels-250" => OpenTmpRadialDiagnosticScene(
                    "open-tmp-radial-labels-250",
                    "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics/TMP02_RadialLabelsOnly_250.unity"),
                "open-tmp-radial-labels-500" => OpenTmpRadialDiagnosticScene(
                    "open-tmp-radial-labels-500",
                    "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics/TMP03_RadialLabelsOnly_500.unity"),
                "open-tmp-radial-labels-1000" => OpenTmpRadialDiagnosticScene(
                    "open-tmp-radial-labels-1000",
                    "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics/TMP04_RadialLabelsOnly_1000.unity"),
                "open-tmp-radial-label-1" => OpenTmpRadialDiagnosticScene(
                    "open-tmp-radial-label-1",
                    "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics/TMP05_RadialLabelOnly_1.unity"),
                "open-cockpit-scene" => OpenProductSceneForVerification(
                    "open-cockpit-scene",
                    "Assets/Scenes/Cockpit/CockpitScene.unity"),
                "open-ship-setup-scene" => OpenProductSceneForVerification(
                    "open-ship-setup-scene",
                    "Assets/Scenes/Cockpit/Scenes/ShipSetup.unity"),
                "open-demo-scene" => OpenProductSceneForVerification(
                    "open-demo-scene",
                    "Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity"),
                "open-scale-probe-scene" => OpenProductSceneForVerification(
                    "open-scale-probe-scene",
                    "Assets/Developer/Legacy/Galaxy/ScaleProbe.unity"),
                "open-logical-original-transform-scene" => OpenProductSceneForVerification(
                    "open-logical-original-transform-scene",
                    "Assets/Developer/Verification/Integration/Fixtures/Geometry/Logical/OriginalTransform/LogicalOriginalTransform.unity"),
                "open-logical-radial-transform-scene" => OpenProductSceneForVerification(
                    "open-logical-radial-transform-scene",
                    "Assets/Developer/Verification/Integration/Fixtures/Geometry/Rendering/Radial/Transform/RadialTransformVerification.unity"),
                "open-logical-transform-scene" => OpenProductSceneForVerification(
                    "open-logical-transform-scene",
                    "Assets/Developer/Verification/Integration/Fixtures/Geometry/Logical/Transform/LogicalTransform.unity"),
                "open-oasis-scene" => OpenProductSceneForVerification(
                    "open-oasis-scene",
                    "Assets/Scenes/Oasis/OasisScene.unity"),
                "open-scale-scene" => OpenProductSceneForVerification(
                    "open-scale-scene",
                    "Assets/Developer/Verification/Integration/Fixtures/Geometry/Scale/Scale.unity"),
                "open-terminal-scene" => OpenProductSceneForVerification(
                    "open-terminal-scene",
                    "Assets/Scenes/Terminal/TerminalScene.unity"),
                "open-interaction-stage-s00" => OpenInteractionStageForVerification(
                    "S00_StandardPrimitive.unity"),
                "open-interaction-stage-s01" => OpenInteractionStageForVerification(
                    "S01_LogicalNear.unity"),
                "open-interaction-stage-s02" => OpenInteractionStageForVerification(
                    "S02_LogicalFarRadial.unity"),
                "open-interaction-stage-s03" => OpenInteractionStageForVerification(
                    "S03_BoundaryComposition.unity"),
                "open-interaction-stage-s04" => OpenInteractionStageForVerification(
                    "S04_CachedPopulation.unity"),
                "open-interaction-stage-s05" => OpenInteractionStageForVerification(
                    "S05_GalaxyRepresentativeBrg.unity"),
                "open-galaxy-stage-s06" => OpenGalaxyIntermediateForVerification(
                    "S06_ActualGalaxyAssets.unity"),
                "open-galaxy-stage-s07" => OpenGalaxyIntermediateForVerification(
                    "S07_DuplicateNameIslands.unity"),
                "open-galaxy-stage-s08a" => OpenGalaxyIntermediateForVerification(
                    "S08A_TransparentRingsOnly.unity"),
                "open-galaxy-stage-s08b" => OpenGalaxyIntermediateForVerification(
                    "S08B_AmbientFlatBaseline.unity"),
                "open-galaxy-stage-s08c" => OpenGalaxyIntermediateForVerification(
                    "S08C_GalaxySkyboxMaterialFlat.unity"),
                "open-galaxy-stage-s08x" => OpenGalaxyIntermediateForVerification(
                    "S08X_GalaxySkyboxAmbientCoupled.unity"),
                "open-galaxy-stage-s08y" => OpenGalaxyIntermediateForVerification(
                    "S08Y_GalaxyKeyLightFlat.unity"),
                "open-galaxy-stage-s08z" => OpenGalaxyIntermediateForVerification(
                    "S08Z_GalaxyKeyLightSkyboxFlat.unity"),
                "open-galaxy-stage-s08" => OpenGalaxyIntermediateForVerification(
                    "S08_TransparentRingAndSkybox.unity"),
                "open-galaxy-stage-s08d" => OpenGalaxyIntermediateForVerification(
                    "S08D_ExactGalaxyLineup.unity"),
                "open-galaxy-stage-s08e" => OpenGalaxyIntermediateForVerification(
                    "S08E_ExactGalaxyUniverse.unity"),
                "open-galaxy-stage-s08f" => OpenGalaxyIntermediateForVerification(
                    "S08F_GalaxyShellSyntheticUniverse.unity"),
                "open-galaxy-stage-s08g" => OpenGalaxyIntermediateForVerification(
                    "S08G_ExactGalaxyMoonOnly.unity"),
                "open-galaxy-stage-s08h" => OpenGalaxyIntermediateForVerification(
                    "S08H_ExactGalaxyLineupWithoutMoon.unity"),
                "open-galaxy-stage-s08j" => OpenGalaxyIntermediateForVerification(
                    "S08J_SyntheticLineupOnly.unity"),
                "open-galaxy-stage-s08k" => OpenGalaxyIntermediateForVerification(
                    "S08K_ExactMoonInnerHalf.unity"),
                "open-galaxy-stage-s08l" => OpenGalaxyIntermediateForVerification(
                    "S08L_ExactMoonOuterHalf.unity"),
                "open-galaxy-stage-s08m" => OpenGalaxyIntermediateForVerification(
                    "S08M_ExactMoonMercuryMars.unity"),
                "open-galaxy-stage-s08n" => OpenGalaxyIntermediateForVerification(
                    "S08N_ExactMoonVenusEarth.unity"),
                "open-galaxy-stage-s08o" => OpenGalaxyIntermediateForVerification(
                    "S08O_ExactMoonMercury.unity"),
                "open-galaxy-stage-s08p" => OpenGalaxyIntermediateForVerification(
                    "S08P_ExactMoonMars.unity"),
                "open-galaxy-stage-s08q" => OpenGalaxyIntermediateForVerification(
                    "S08Q_ExactMercurySpatialMarsRendering.unity"),
                "open-galaxy-stage-s08r" => OpenGalaxyIntermediateForVerification(
                    "S08R_SyntheticMercurySpatialExactRendering.unity"),
                "open-galaxy-stage-s08s" => OpenGalaxyIntermediateForVerification(
                    "S08S_ExactMercuryPoseWithCollider.unity"),
                "open-galaxy-stage-s08t" => OpenGalaxyIntermediateForVerification(
                    "S08T_SyntheticMercuryPoseWithoutCollider.unity"),
                "open-galaxy-stage-s08u" => OpenGalaxyIntermediateForVerification(
                    "S08U_ExactMercuryPosition.unity"),
                "open-galaxy-stage-s08v" => OpenGalaxyIntermediateForVerification(
                    "S08V_ExactMercuryRotationScale.unity"),
                "open-galaxy-stage-s08w" => OpenGalaxyIntermediateForVerification(
                    "S08W_ExactMercuryPositionRotation.unity"),
                "open-galaxy-stage-s08x1" => OpenGalaxyIntermediateForVerification(
                    "S08X1_ExactMercuryPositionScale.unity"),
                "open-galaxy-stage-s08y1" => OpenGalaxyIntermediateForVerification(
                    "S08Y1_LogicalExactNativeSynthetic.unity"),
                "open-galaxy-stage-s08z1" => OpenGalaxyIntermediateForVerification(
                    "S08Z1_LogicalSyntheticNativeExact.unity"),
                "open-galaxy-stage-s09a" => OpenGalaxyIntermediateForVerification(
                    "S09A_GalaxyLineupOnly.unity"),
                "open-galaxy-stage-s09b" => OpenGalaxyIntermediateForVerification(
                    "S09B_GalaxyAllIslands.unity"),
                "open-galaxy-stage-s09c" => OpenGalaxyIntermediateForVerification(
                    "S09C_GalaxyCameraVolume.unity"),
                "open-galaxy-stage-s09d" => OpenGalaxyIntermediateForVerification(
                    "S09D_GalaxyCaptionCanvas.unity"),
                "open-galaxy-stage-s09" => OpenGalaxyIntermediateForVerification(
                    "S09_GalaxyHierarchyDirectorDisabled.unity"),
                "open-galaxy-stage-s10" => OpenGalaxyIntermediateForVerification(
                    "S10_GalaxyCloneDirectorEnabled.unity"),
                "open-galaxy-stage-s10a" => OpenGalaxyIntermediateForVerification(
                    "S10A_GalaxyDirectorCaptionNeverActivated.unity"),
                "enter-playmode" => EnterPlayMode(),
                "exit-playmode" => ExitPlayMode(),
                "repair-terminal-control-panel-brg-exclusions" =>
                    RepairTerminalControlPanelBrgExclusions(),
                "editor-state" => ReportEditorState(),
                "project-clean-report" => ReportProjectClean(),
                "project-clean-execute" => ExecuteProjectClean(),
                "lighting-apv-state" =>
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .DescribeAdaptiveProbeVolumeBakeState(),
                "lighting-lightmap-state" =>
                    Omni.Verification.Editor.LightingVerificationSceneBuilder
                        .DescribeLightmapBakeState(),
                "acceptance-state" => ReportAcceptanceState(),
                "describe-active-scene-bisection" => DescribeActiveSceneForBisection(),
                "scene-navigation-state" =>
                    OmniSceneViewVerification.DescribeNavigationState(),
                "describe-radial-warp-state" =>
                    OmniSceneViewVerification.DescribeRadialWarpState(),
                "sceneview-radial-explore" =>
                    OmniSceneViewVerification.ConfigureRadialModeForVerification(true),
                "sceneview-radial-observe" =>
                    OmniSceneViewVerification.ConfigureRadialModeForVerification(false),
                "sceneview-align-source-camera" =>
                    OmniSceneViewVerification.RequestViewSyncToRadialSourceForVerification(),
                "sceneview-reflection-comparison-overview" =>
                    OmniSceneViewVerification.ConfigureReflectionComparisonOverviewForVerification(),
                "sceneview-comparison-wireframe" =>
                    ConfigureSceneViewComparisonShading(
                        OmniMeshDisplayMode.Wireframe,
                        OmniMeshDisplayMode.Wireframe,
                        true),
                "sceneview-comparison-shading" =>
                    ConfigureSceneViewComparisonShading(
                        OmniMeshDisplayMode.Shading,
                        OmniMeshDisplayMode.Shading,
                        true),
                "sceneview-comparison-standard-shading" =>
                    ConfigureSceneViewComparisonShading(
                        OmniMeshDisplayMode.Shading,
                        OmniMeshDisplayMode.None,
                        false),
                "sceneview-comparison-radial-shading" =>
                    ConfigureSceneViewComparisonShading(
                        OmniMeshDisplayMode.None,
                        OmniMeshDisplayMode.Shading,
                        false),
                "sceneview-frame-hub-selection" =>
                    FrameSceneViewOnHubSelection(),
                "sceneview-radial-clear" =>
                    OmniSceneViewVerification.ClearRadialSourceForVerification(),
                "grid-submission-state" =>
                    OmniSceneViewVerification.DescribeGridSubmissionState(),
                "boundary-face-state" =>
                    OmniSceneViewVerification.DescribeBoundaryFaceState(),
                "boundary-edge-state" =>
                    OmniSceneViewVerification.DescribeBoundaryEdgeState(),
                "boundary-debug-edges-off" =>
                    OmniSceneViewVerification.ConfigureBoundaryDebug("edges-off"),
                "boundary-debug-edges-on" =>
                    OmniSceneViewVerification.ConfigureBoundaryDebug("edges-on"),
                "boundary-debug-faces-off" =>
                    OmniSceneViewVerification.ConfigureBoundaryDebug("faces-off"),
                "boundary-debug-faces-on" =>
                    OmniSceneViewVerification.ConfigureBoundaryDebug("faces-on"),
                "boundary-debug-face-next" =>
                    OmniSceneViewVerification.ConfigureBoundaryDebug("face-next"),
                "boundary-debug-reset" =>
                    OmniSceneViewVerification.ConfigureBoundaryDebug("reset"),
                "grid-planes-on" =>
                    OmniSceneViewVerification.ConfigureGridPlanesForVerification(true),
                "grid-planes-off" =>
                    OmniSceneViewVerification.ConfigureGridPlanesForVerification(false),
                "sceneview-animation-state" =>
                    OmniSceneViewVerification.DescribeSceneViewAnimationState(),
                "navigator-overlay-on" =>
                    OmniSceneViewVerification.SetNavigatorOverlayVisibleForAutomation(true),
                "navigator-overlay-off" =>
                    OmniSceneViewVerification.SetNavigatorOverlayVisibleForAutomation(false),
                "clear-console-buffer" => ClearConsoleBuffer(),
                "console-buffer-state" => ReportConsoleBufferState(),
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

    private static string DescribeActiveSceneForBisection()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            return "active scene is not valid or loaded";
        }

        var builder = new StringBuilder();
        GameObject[] roots = scene.GetRootGameObjects();
        builder.Append("scene=").Append(scene.path)
            .Append(", roots=").Append(roots.Length);
        builder.Append(", ")
            .Append(OmniSceneViewVerification.DescribeNavigationState());

        for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
        {
            GameObject root = roots[rootIndex];
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            MeshRenderer[] meshRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
            Camera[] cameras = root.GetComponentsInChildren<Camera>(true);
            Omni.Logical.Transform[] logicalTransforms =
                root.GetComponentsInChildren<Omni.Logical.Transform>(true);
            MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            int activeRenderers = 0;
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                Renderer renderer = renderers[rendererIndex];
                if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                {
                    activeRenderers++;
                }
            }

            builder.AppendLine()
                .Append(rootIndex.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(root.name).Append('|')
                .Append("active=").Append(root.activeSelf ? "1" : "0").Append('|')
                .Append("children=").Append(root.transform.childCount).Append('|')
                .Append("go=").Append(transforms.Length).Append('|')
                .Append("renderer=").Append(renderers.Length).Append('|')
                .Append("activeRenderer=").Append(activeRenderers).Append('|')
                .Append("meshRenderer=").Append(meshRenderers.Length).Append('|')
                .Append("camera=").Append(cameras.Length).Append('|')
                .Append("logical=").Append(logicalTransforms.Length).Append('|')
                .Append("behaviour=").Append(behaviours.Length);
        }

        return builder.ToString();
    }

    private static GameObject FindRootByName(Scene scene, string name)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
        {
            if (string.Equals(roots[rootIndex].name, name, StringComparison.Ordinal))
            {
                return roots[rootIndex];
            }
        }
        return null;
    }

    /// <summary>
    /// TMP05へ公式URP TMP GraphまたはそのRadial生成物を一時適用します。
    /// 生成MaterialはAssets/Radial配下だけに置き、Sceneは保存しません。
    /// </summary>
    private static string ApplyTmpDiagnosticGraph(
        string sourceGraphPath,
        string variantName,
        bool useRadialGraph)
    {
        const string sourceMaterialPath =
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
            "TMP_SDF_URP_Lit_LiberationSans.mat";
        const string generatedFolder = "Assets/Radial/Diagnostics";
        string generatedMaterialPath =
            $"{generatedFolder}/TMP_SDF_URP_{variantName}_LiberationSans_Radial.mat";

        string generatedGraphPath = OmniShaderGenerator.Generate(sourceGraphPath);
        string selectedGraphPath = useRadialGraph ? generatedGraphPath : sourceGraphPath;
        Shader generatedShader = AssetDatabase.LoadAssetAtPath<Shader>(selectedGraphPath);
        Material sourceMaterial = AssetDatabase.LoadAssetAtPath<Material>(sourceMaterialPath);
        if (generatedShader == null || sourceMaterial == null)
            throw new InvalidOperationException($"TMP {variantName} diagnostic inputs are missing.");

        if (!AssetDatabase.IsValidFolder(generatedFolder))
            AssetDatabase.CreateFolder("Assets/Radial", "Diagnostics");

        Material generatedMaterial =
            AssetDatabase.LoadAssetAtPath<Material>(generatedMaterialPath);
        if (generatedMaterial == null)
        {
            generatedMaterial = new Material(generatedShader)
            {
                name = $"TMP_SDF_URP_{variantName}_LiberationSans_Radial",
            };
            AssetDatabase.CreateAsset(generatedMaterial, generatedMaterialPath);
        }
        else
        {
            generatedMaterial.shader = generatedShader;
        }
        generatedMaterial.CopyPropertiesFromMaterial(sourceMaterial);
        generatedMaterial.renderQueue = sourceMaterial.renderQueue;
        EditorUtility.SetDirty(generatedMaterial);
        AssetDatabase.SaveAssetIfDirty(generatedMaterial);

        Scene scene = SceneManager.GetActiveScene();
        int changed = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (TextMeshPro text in root.GetComponentsInChildren<TextMeshPro>(true))
            {
                text.fontSharedMaterial = generatedMaterial;
                text.ForceMeshUpdate(true, true);
                MeshRenderer renderer = text.GetComponent<MeshRenderer>();
                if (renderer != null && renderer.sharedMaterial != generatedMaterial)
                    renderer.sharedMaterial = generatedMaterial;
                changed++;
            }
        }

        Omni.RadialGlobalRenderSystem.MarkDirty();
        RadialSceneBatchRendererService.RequestRebuild();
        RadialSceneBatchRendererService.ProcessPendingChanges();
        SceneView.RepaintAll();
        return $"TMP {variantName} diagnostic applied: tmp={changed}, graph={selectedGraphPath}";
    }

    private static string BuildTmpRadialDiagnosticScenes()
    {
        const string sourcePath =
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity";
        const string outputFolder = "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics";
        const string dominantRootName = "0_Origin+Logical+Radial:Orange";
        string[] outputPaths =
        {
            outputFolder + "/TMP00_SpheresOnly_500.unity",
            outputFolder + "/TMP01_RadialLabelsOnly_125.unity",
            outputFolder + "/TMP02_RadialLabelsOnly_250.unity",
            outputFolder + "/TMP03_RadialLabelsOnly_500.unity",
            outputFolder + "/TMP04_RadialLabelsOnly_1000.unity",
        };
        int[] counts = { 500, 125, 250, 500, 1000 };
        bool[] labelsOnly = { false, true, true, true, true };

        if (Application.isPlaying)
        {
            return "build-tmp-radial-diagnostic-scenes skipped: Play Mode is active.";
        }
        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return "build-tmp-radial-diagnostic-scenes skipped: a loaded Scene has unsaved changes.";
            }
        }
        if (!AssetDatabase.IsValidFolder(outputFolder))
        {
            AssetDatabase.CreateFolder(
                "Assets/Developer/Tests/Fixtures", "TmpRadialDiagnostics");
        }

        try
        {
            for (int index = 0; index < outputPaths.Length; index++)
            {
                AssetDatabase.DeleteAsset(outputPaths[index]);
                if (!AssetDatabase.CopyAsset(sourcePath, outputPaths[index]))
                {
                    throw new InvalidOperationException(
                        "Could not copy CameraCombinationVerification for TMP diagnostics: " +
                        outputPaths[index]);
                }

                Scene diagnostic = EditorSceneManager.OpenScene(
                    outputPaths[index], OpenSceneMode.Single);
                KeepOnlyRoot(diagnostic, dominantRootName);
                PrepareTmpRadialDiagnosticScene(
                    diagnostic, dominantRootName, counts[index], labelsOnly[index]);
                EditorSceneManager.SaveScene(diagnostic);
            }
        }
        finally
        {
            EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
        }

        AssetDatabase.SaveAssets();
        return
            "built TMP Radial diagnostic Scenes: spheres=500, labels=125/250/500/1000";
    }

    /// <summary>
    /// URP入力MaterialからRadial生成までを、ワールドTMP一個だけで確認する最小Sceneを作ります。
    /// 大量TMP Sceneを開く前のfail-fast境界として使用します。
    /// </summary>
    private static string BuildTmpRadialSingleDiagnosticScene()
    {
        const string sourcePath =
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity";
        const string outputFolder = "Assets/Developer/Tests/Fixtures/TmpRadialDiagnostics";
        const string outputPath = outputFolder + "/TMP05_RadialLabelOnly_1.unity";
        const string dominantRootName = "0_Origin+Logical+Radial:Orange";

        if (Application.isPlaying)
            return "build-tmp-radial-single-diagnostic-scene skipped: Play Mode is active.";
        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return
                    "build-tmp-radial-single-diagnostic-scene skipped: " +
                    "a loaded Scene has unsaved changes.";
            }
        }
        if (!AssetDatabase.IsValidFolder(outputFolder))
            AssetDatabase.CreateFolder(
                "Assets/Developer/Tests/Fixtures", "TmpRadialDiagnostics");

        try
        {
            AssetDatabase.DeleteAsset(outputPath);
            if (!AssetDatabase.CopyAsset(sourcePath, outputPath))
            {
                throw new InvalidOperationException(
                    "Could not copy CameraCombinationVerification for one-TMP diagnostics.");
            }

            Scene diagnostic = EditorSceneManager.OpenScene(outputPath, OpenSceneMode.Single);
            KeepOnlyRoot(diagnostic, dominantRootName);
            PrepareTmpRadialDiagnosticScene(diagnostic, dominantRootName, 1, labelsOnly: true);
            EditorSceneManager.SaveScene(diagnostic);
        }
        finally
        {
            EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
        }

        AssetDatabase.SaveAssets();
        return "built TMP Radial diagnostic Scene: labels=1";
    }

    private static void PrepareTmpRadialDiagnosticScene(
        Scene scene,
        string dominantRootName,
        int count,
        bool labelsOnly)
    {
        GameObject dominant = FindRootByName(scene, dominantRootName) ??
            throw new InvalidOperationException(
                $"Dominant root '{dominantRootName}' was not found.");
        Transform container = null;
        int largestChildCount = 0;
        foreach (Transform candidate in dominant.GetComponentsInChildren<Transform>(true))
        {
            if (candidate == dominant.transform || candidate.childCount <= largestChildCount)
            {
                continue;
            }

            largestChildCount = candidate.childCount;
            container = candidate;
        }
        if (container == null)
        {
            throw new InvalidOperationException("The dominant sphere container was not found.");
        }

        MonoBehaviour generator = null;
        foreach (MonoBehaviour behaviour in container.GetComponents<MonoBehaviour>())
        {
            if (behaviour == null)
            {
                continue;
            }

            string typeName = behaviour.GetType().Name;
            if (string.Equals(typeName, "CreateShpere", StringComparison.Ordinal) ||
                string.Equals(typeName, "LogicalCreateSphere", StringComparison.Ordinal) ||
                string.Equals(typeName, "FloatCreateSphere", StringComparison.Ordinal))
            {
                generator = behaviour;
                break;
            }
        }
        if (generator == null)
        {
            throw new InvalidOperationException(
                "The dominant sphere container has no sphere generator.");
        }

        Type generatorType = generator.GetType();
        const BindingFlags instancePrivate =
            BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo countField = generatorType.GetField("Count", instancePrivate) ??
            throw new MissingFieldException(generatorType.FullName, "Count");
        countField.SetValue(generator, count);
        MethodInfo regenerate = generatorType.BaseType?.GetMethod(
            "Regenerate", instancePrivate) ??
            throw new MissingMethodException(generatorType.FullName, "Regenerate");
        regenerate.Invoke(generator, null);

        for (int childIndex = container.childCount - 1; childIndex >= 0; childIndex--)
        {
            Transform sphere = container.GetChild(childIndex);
            GameObject labelObject = FindTextMeshProObject(sphere);
            if (labelsOnly)
            {
                if (labelObject == null)
                {
                    throw new InvalidOperationException(
                        $"Sphere '{sphere.name}' has no TextMeshPro label.");
                }

                ClearDontSaveFlags(labelObject);
                MeshRenderer sphereRenderer = sphere.GetComponent<MeshRenderer>();
                MeshFilter sphereFilter = sphere.GetComponent<MeshFilter>();
                Collider sphereCollider = sphere.GetComponent<Collider>();
                if (sphereRenderer != null)
                {
                    UnityEngine.Object.DestroyImmediate(sphereRenderer);
                }
                if (sphereFilter != null)
                {
                    UnityEngine.Object.DestroyImmediate(sphereFilter);
                }
                if (sphereCollider != null)
                {
                    UnityEngine.Object.DestroyImmediate(sphereCollider);
                }
            }
            else if (labelObject != null)
            {
                UnityEngine.Object.DestroyImmediate(labelObject);
            }
        }

        // 派生Sceneでは生成結果を固定する。再読込時にDontSaveラベルを複製し直さない。
        UnityEngine.Object.DestroyImmediate(generator);
        if (labelsOnly)
        {
            TmpRadialDiagnosticBootstrap bootstrap =
                dominant.AddComponent<TmpRadialDiagnosticBootstrap>();
            bootstrap.ArmOnSceneLoad();
            EditorUtility.SetDirty(bootstrap);
        }
        EditorSceneManager.MarkSceneDirty(scene);
    }

    private static GameObject FindTextMeshProObject(Transform root)
    {
        MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
        for (int index = 0; index < behaviours.Length; index++)
        {
            MonoBehaviour behaviour = behaviours[index];
            if (behaviour != null &&
                string.Equals(
                    behaviour.GetType().FullName,
                    "TMPro.TextMeshPro",
                    StringComparison.Ordinal))
            {
                return behaviour.gameObject;
            }
        }

        return null;
    }

    private static void ClearDontSaveFlags(GameObject root)
    {
        Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < transforms.Length; index++)
        {
            GameObject current = transforms[index].gameObject;
            current.hideFlags = HideFlags.None;
            Component[] components = current.GetComponents<Component>();
            for (int componentIndex = 0; componentIndex < components.Length; componentIndex++)
            {
                Component component = components[componentIndex];
                if (component != null)
                {
                    component.hideFlags = HideFlags.None;
                }
            }
        }
    }

    private static void KeepOnlyRoot(Scene scene, string includedRootName)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int rootIndex = roots.Length - 1; rootIndex >= 0; rootIndex--)
        {
            string name = roots[rootIndex].name;
            if (!string.Equals(name, includedRootName, StringComparison.Ordinal) &&
                !string.Equals(name, "Directional Light", StringComparison.Ordinal))
            {
                UnityEngine.Object.DestroyImmediate(roots[rootIndex]);
            }
        }
    }

    private static int KeepDominantContainerHalf(
        Scene scene,
        string dominantRootName,
        bool keepFirst)
    {
        GameObject dominant = FindRootByName(scene, dominantRootName) ??
            throw new InvalidOperationException(
                $"Dominant root '{dominantRootName}' was not found.");
        Transform container = null;
        int largestChildCount = 0;
        foreach (Transform candidate in dominant.GetComponentsInChildren<Transform>(true))
        {
            if (candidate == dominant.transform || candidate.childCount <= largestChildCount)
            {
                continue;
            }

            largestChildCount = candidate.childCount;
            container = candidate;
        }
        if (container == null || container.childCount < 2)
        {
            throw new InvalidOperationException(
                "A renderer-unit container with at least two children was not found.");
        }

        int originalCount = container.childCount;
        int split = originalCount / 2;
        MonoBehaviour generator = null;
        foreach (MonoBehaviour behaviour in container.GetComponents<MonoBehaviour>())
        {
            if (behaviour == null)
            {
                continue;
            }

            string typeName = behaviour.GetType().Name;
            if (string.Equals(typeName, "CreateShpere", StringComparison.Ordinal) ||
                string.Equals(typeName, "LogicalCreateSphere", StringComparison.Ordinal) ||
                string.Equals(typeName, "FloatCreateSphere", StringComparison.Ordinal))
            {
                generator = behaviour;
                break;
            }
        }
        if (generator == null)
        {
            throw new InvalidOperationException(
                "The dominant renderer-unit container has no sphere generator.");
        }

        Type generatorType = generator.GetType();
        const BindingFlags instancePrivate =
            BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo countField = generatorType.GetField("Count", instancePrivate) ??
            throw new MissingFieldException(generatorType.FullName, "Count");

        if (!keepFirst)
        {
            Transform firstRetained = container.GetChild(split);
            Omni.Logical.Transform logical =
                firstRetained.GetComponent<Omni.Logical.Transform>();
            if (logical != null)
            {
                FieldInfo diameterField =
                    generatorType.GetField("InitialDiameter", instancePrivate) ??
                    throw new MissingFieldException(generatorType.FullName, "InitialDiameter");
                FieldInfo distanceField =
                    generatorType.GetField("InitialDistance", instancePrivate) ??
                    throw new MissingFieldException(generatorType.FullName, "InitialDistance");
                diameterField.SetValue(
                    generator,
                    (Omni.Logical.ScalarField)logical.LocalScale.X);
                distanceField.SetValue(
                    generator,
                    (Omni.Logical.ScalarField)logical.LocalPosition.Z);
            }
            else
            {
                FieldInfo diameterField =
                    generatorType.GetField("InitialDiameter", instancePrivate) ??
                    throw new MissingFieldException(generatorType.FullName, "InitialDiameter");
                FieldInfo distanceField =
                    generatorType.GetField("InitialDistance", instancePrivate) ??
                    throw new MissingFieldException(generatorType.FullName, "InitialDistance");
                diameterField.SetValue(generator, firstRetained.localScale.x);
                distanceField.SetValue(generator, firstRetained.localPosition.z);
            }
        }

        countField.SetValue(generator, originalCount - split);
        MethodInfo regenerate = generatorType.BaseType?.GetMethod(
            "Regenerate", instancePrivate) ??
            throw new MissingMethodException(generatorType.FullName, "Regenerate");
        regenerate.Invoke(generator, null);
        EditorUtility.SetDirty(generator);
        return container.childCount;
    }

    private static string OpenGardenSceneForVerification()
    {
        if (Application.isPlaying)
        {
            return "open-garden-scene skipped: Play Mode is active.";
        }

        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return "open-garden-scene skipped: a loaded Scene has unsaved changes.";
            }
        }

        const string gardenScenePath = "Assets/Scenes/Garden/GardenScene.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(gardenScenePath) == null)
        {
            return "open-garden-scene skipped: Garden Scene is missing.";
        }

        Scene scene = EditorSceneManager.OpenScene(gardenScenePath, OpenSceneMode.Single);
        SceneView.RepaintAll();
        return "open-garden-scene: " + scene.path;
    }

    private static string OpenProductSceneForVerification(string command, string scenePath)
    {
        if (Application.isPlaying)
        {
            return command + " skipped: Play Mode is active.";
        }

        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return command + " skipped: a loaded Scene has unsaved changes.";
            }
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
        {
            return command + " skipped: Scene is missing: " + scenePath;
        }

        // Unity may reload the same path without raising sceneClosing. Release
        // the current native BRG before OpenScene so an already queued culling
        // callback cannot outlive the Scene objects it references.
        RadialSceneBatchRendererService.PrepareForEditorSceneTransition();
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        SceneView.RepaintAll();
        return command + ": " + scene.path;
    }

    // Manager の Bake と同じ RadialBaker.BakeScene を、Scene の現在状態のまま実行します。
    private static string BakeProductSceneRadial(string command, string scenePath)
    {
        string opened = OpenProductSceneForVerification(command, scenePath);
        if (opened != command + ": " + scenePath)
        {
            return opened;
        }

        Scene scene = SceneManager.GetSceneByPath(scenePath);
        Omni.RadialCamera driver = null;
        var allRadialCameras = new System.Collections.Generic.List<Omni.RadialCamera>();
        Omni.RadialCamera.FindAll(allRadialCameras);
        foreach (Omni.RadialCamera candidate in allRadialCameras)
        {
            if (candidate != null && candidate.isActiveAndEnabled && candidate.gameObject.scene == scene)
            {
                driver = candidate;
                break;
            }
        }

        Omni.Rendering.Radial.BakeData data = RadialBaker.BakeScene(scene);
        if (data == null)
        {
            return command + " failed: BakeScene returned null (no active RadialCamera?).";
        }

        bool sceneSaved = !scene.isDirty || EditorSceneManager.SaveScene(scene);
        int staticEntries = 0;
        foreach (Omni.Rendering.Radial.BakeEntry entry in data.Entries)
        {
            if (entry.IsStatic)
            {
                staticEntries++;
            }
        }

        int sceneRenderers = 0;
        foreach (Renderer renderer in UnityEngine.Object.FindObjectsByType<Renderer>())
        {
            if (renderer != null && renderer.gameObject.scene == scene)
            {
                sceneRenderers++;
            }
        }

        return command + ": asset=" + AssetDatabase.GetAssetPath(data) +
            "; driver=" + (driver != null ? driver.name : "none") +
            "; radialScale=" + Omni.RadialSettings.RadialScale +
            "; log2ViewScale=" + data.BakedSettings.Log2ViewScale +
            "; entries=" + data.Entries.Length +
            "; staticEntries=" + staticEntries +
            "; sceneRenderers=" + sceneRenderers +
            "; sceneSaved=" + sceneSaved;
    }

    private static string ReportMissingScripts()
    {
        var entries = new List<string>();
        int total = 0;
        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene scene = SceneManager.GetSceneAt(sceneIndex);
            if (!scene.isLoaded)
            {
                continue;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                {
                    int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(
                        transform.gameObject);
                    if (count <= 0)
                    {
                        continue;
                    }

                    total += count;
                    string path = transform.name;
                    for (Transform parent = transform.parent;
                         parent != null;
                         parent = parent.parent)
                    {
                        path = parent.name + "/" + path;
                    }

                    entries.Add(scene.path + ":" + path + "=" + count);
                }
            }
        }

        return "missingScriptCount=" + total +
            (entries.Count == 0 ? string.Empty : ", objects=[" + string.Join("; ", entries) + "]");
    }

    private static string ReportRenderingRegressionState()
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        Omni.Verification.Ecs.RenderingRegressionEcsBrgDriver driver =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.Ecs.RenderingRegressionEcsBrgDriver>(FindObjectsInactive.Include);
        Omni.Verification.Vfx.RenderingRegressionEcsVfxBridge hybrid =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.Vfx.RenderingRegressionEcsVfxBridge>(FindObjectsInactive.Include);
        Omni.Verification.RenderingRegressionSuiteRunner runner =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionSuiteRunner>(FindObjectsInactive.Include);
        UnityEngine.VFX.VisualEffect[] effects =
            UnityEngine.Object.FindObjectsByType<UnityEngine.VFX.VisualEffect>(FindObjectsInactive.Include);
        int assignedVfx = 0;
        int aliveVfx = 0;
        var activeVfx = new List<string>();
        for (int index = 0; index < effects.Length; index++)
        {
            if (effects[index] != null && effects[index].visualEffectAsset != null)
            {
                assignedVfx++;
                if (effects[index].gameObject.activeInHierarchy)
                {
                    aliveVfx += effects[index].aliveParticleCount;
                    Renderer effectRenderer = effects[index].GetComponent<Renderer>();
                    activeVfx.Add(effects[index].name +
                        "(alive=" + effects[index].aliveParticleCount +
                        ",paused=" + effects[index].pause +
                        ",position=" + effects[index].transform.position +
                        ",scale=" + effects[index].transform.lossyScale +
                        ",rendererEnabled=" + (effectRenderer != null && effectRenderer.enabled) +
                        ",rendererVisible=" + (effectRenderer != null && effectRenderer.isVisible) +
                        ",bounds=" + (effectRenderer != null
                            ? effectRenderer.bounds.ToString()
                            : "<none>") + ")");
                }
            }
        }

        SkinnedMeshRenderer decalReceiver = GameObject
            .Find("VFX Lit Decal Skinned Receiver")
            ?.GetComponent<SkinnedMeshRenderer>();
        Camera regressionCamera = controller?.CaptureCamera;

        return $"scene={SceneManager.GetActiveScene().path}, " +
               $"isPlaying={Application.isPlaying}, controller={controller != null}, " +
               $"case={controller?.SelectedCaseId ?? "<none>"}, " +
               $"preset={controller?.SelectedPresetId ?? "<none>"}, " +
               $"executionPath={controller?.ExecutionPath.ToString() ?? "<none>"}, " +
               $"ecsEntities={driver?.EntityCount ?? 0}, " +
                $"ecsBackend={driver?.BackendState.ToString() ?? "<none>"}, " +
                $"ecsStep={driver?.LastStepIndex ?? 0}, " +
                $"ecsViews={driver?.RegisteredViewCount ?? 0}, " +
                $"ecsCulls={driver?.RuntimeCounters.CullingCallbackCount ?? 0}, " +
                $"ecsDraws={driver?.RuntimeCounters.DrawCommandCount ?? 0}, " +
                $"ecsLastDirect={driver?.GetLastDirectDrawCommandCount() ?? -1}, " +
                $"ecsFailOpen={driver?.RuntimeCounters.FailOpenCount ?? 0}, " +
                $"ecsStale={driver?.RuntimeCounters.StaleViewCount ?? 0}, " +
                $"ecsUnregistered={driver?.RuntimeCounters.UnregisteredViewCount ?? 0}, " +
               $"hybridReady={hybrid?.IsReady ?? false}, " +
               $"hybridEntities={hybrid?.EntityCount ?? 0}, " +
               $"hybridStep={hybrid?.LastStepIndex ?? 0}, " +
               $"runnerRunning={runner?.IsRunning ?? false}, " +
               $"runnerPath={runner?.LastRunPath ?? "<none>"}, " +
                $"vfxAssigned={assignedVfx}/{effects.Length}, " +
                $"vfxAlive={aliveVfx}, " +
                $"decalReceiverActive={decalReceiver != null && decalReceiver.gameObject.activeInHierarchy}, " +
                $"decalReceiverEnabled={decalReceiver != null && decalReceiver.enabled}, " +
                $"decalReceiverVisible={decalReceiver != null && decalReceiver.isVisible}, " +
                $"decalReceiverBounds={(decalReceiver != null ? decalReceiver.bounds.ToString() : "<none>")}, " +
                $"cameraPosition={(regressionCamera != null ? regressionCamera.transform.position.ToString() : "<none>")}, " +
                $"cameraForward={(regressionCamera != null ? regressionCamera.transform.forward.ToString() : "<none>")}, " +
                $"activeVfx=[{string.Join("; ", activeVfx)}]";
    }

    private static void StartRenderingRegressionCapture(string requestId)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }

        string path = string.Empty;
        StartEditorCoroutine(
            requestId,
            controller.CaptureCurrentAsync(value => path = value),
            () => string.IsNullOrEmpty(path)
                ? "Rendering regression capture completed without a result path."
                : path);
    }

    private static void StartRenderingRegressionSuite(string requestId, string command)
    {
        const string scenePath =
            "Assets/Developer/Verification/Core/Hub.unity";
        if (EditorApplication.isPlaying)
        {
            Omni.Verification.RenderingRegressionSuiteRunner activeRunner =
                UnityEngine.Object.FindAnyObjectByType<
                    Omni.Verification.RenderingRegressionSuiteRunner>(FindObjectsInactive.Include);
            if (activeRunner == null)
            {
                throw new InvalidOperationException(
                    "Rendering regression suite runner was not found in Play Mode.");
            }
            Omni.Verification.RenderingRegressionSuite activeSuite =
                ResolveRenderingRegressionSuite(command);
            if (!activeRunner.RunSuite(activeSuite))
            {
                throw new InvalidOperationException(
                    "Rendering regression suite runner rejected the request because it is already running or has no controller.");
            }
            WaitForRuntimeRenderingRegressionSuite(requestId, activeRunner);
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException(
                "Rendering regression suite requires Edit Mode before it enters Play Mode.");
        }
        if (!string.IsNullOrEmpty(SessionState.GetString(
                RenderingRegressionRequestIdSessionStateKey, string.Empty)))
        {
            throw new InvalidOperationException("A rendering regression suite is already pending.");
        }
        SceneAsset scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
        if (scene == null)
        {
            throw new FileNotFoundException("Rendering regression Scene is missing.", scenePath);
        }

        // playModeStartScene is loaded only after ExitingEditMode. Scene BRG performs its
        // fail-closed validation during ExitingEditMode, so prepare the target Scene's
        // materials first even when another (or an untitled) Scene is currently open.
        PrepareRenderingRegressionSceneBrgSidecars(scenePath);
        string previousStartScene = AssetDatabase.GetAssetPath(
            EditorSceneManager.playModeStartScene);
        SessionState.SetString(RenderingRegressionRequestIdSessionStateKey, requestId);
        SessionState.SetString(RenderingRegressionCommandSessionStateKey, command);
        SessionState.SetString(RenderingRegressionPhaseSessionStateKey, "entering");
        SessionState.SetString(RenderingRegressionResultSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionErrorSessionStateKey, string.Empty);
        SessionState.SetString(
            RenderingRegressionPreviousStartSceneSessionStateKey,
            previousStartScene ?? string.Empty);
        EditorSceneManager.playModeStartScene = scene;
        EditorApplication.EnterPlaymode();
    }

    private static void PrepareRenderingRegressionSceneBrgSidecars(string scenePath)
    {
        Scene target = SceneManager.GetSceneByPath(scenePath);
        bool openedForPreparation = !target.IsValid() || !target.isLoaded;
        if (openedForPreparation)
        {
            target = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        }

        try
        {
            RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
        }
        finally
        {
            if (openedForPreparation && target.IsValid() && target.isLoaded)
            {
                EditorSceneManager.CloseScene(target, removeScene: true);
            }
        }
    }

    private static void RestorePendingRenderingRegressionSuite()
    {
        if (string.IsNullOrEmpty(SessionState.GetString(
                RenderingRegressionRequestIdSessionStateKey, string.Empty)))
        {
            return;
        }
        EditorApplication.delayCall += ContinuePendingRenderingRegressionSuite;
    }

    private static void WaitForRuntimeRenderingRegressionSuite(
        string requestId,
        Omni.Verification.RenderingRegressionSuiteRunner runner)
    {
        EditorApplication.CallbackFunction poll = null;
        poll = () =>
        {
            if (runner != null && runner.IsRunning)
            {
                return;
            }
            EditorApplication.update -= poll;
            if (runner == null)
            {
                WriteResponse(requestId, false,
                    "Rendering regression suite runner was destroyed before completion.");
                return;
            }
            WriteResponse(requestId, !string.IsNullOrEmpty(runner.LastRunPath),
                string.IsNullOrEmpty(runner.LastRunPath)
                    ? "Rendering regression suite completed without a result path."
                    : runner.LastRunPath);
        };
        EditorApplication.update += poll;
    }

    private static void OnRenderingRegressionPlayModeStateChanged(
        PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode &&
            state != PlayModeStateChange.EnteredEditMode)
        {
            return;
        }
        if (!string.IsNullOrEmpty(SessionState.GetString(
                RenderingRegressionRequestIdSessionStateKey, string.Empty)))
        {
            EditorApplication.delayCall += ContinuePendingRenderingRegressionSuite;
        }
    }

    private static void ContinuePendingRenderingRegressionSuite()
    {
        string requestId = SessionState.GetString(
            RenderingRegressionRequestIdSessionStateKey, string.Empty);
        if (string.IsNullOrEmpty(requestId))
        {
            return;
        }
        string phase = SessionState.GetString(
            RenderingRegressionPhaseSessionStateKey, "entering");
        if (phase == "exiting" && !EditorApplication.isPlaying &&
            !EditorApplication.isPlayingOrWillChangePlaymode)
        {
            CompletePendingRenderingRegressionSuite(requestId);
            return;
        }
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.delayCall += ContinuePendingRenderingRegressionSuite;
            return;
        }
        if (phase == "running")
        {
            return;
        }

        string command = SessionState.GetString(
            RenderingRegressionCommandSessionStateKey, string.Empty);
        Omni.Verification.RenderingRegressionSuite suite = ResolveRenderingRegressionSuite(command);
        Omni.Verification.RenderingRegressionSuiteRunner runner =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionSuiteRunner>(FindObjectsInactive.Include);
        if (runner == null)
        {
            SessionState.SetString(
                RenderingRegressionErrorSessionStateKey,
                "Rendering regression suite runner was not found after entering Play Mode.");
            SessionState.SetString(RenderingRegressionPhaseSessionStateKey, "exiting");
            EditorApplication.ExitPlaymode();
            return;
        }
        SessionState.SetString(RenderingRegressionPhaseSessionStateKey, "running");
        StartEditorCoroutine(
            requestId,
            RunRenderingRegressionSuiteInPlayMode(runner, suite),
            () => string.Empty,
            writeResponse: false);
    }

    private static Omni.Verification.RenderingRegressionSuite ResolveRenderingRegressionSuite(
        string command) => command switch
    {
        "run-rendering-regression-smoke" =>
            Omni.Verification.RenderingRegressionSuite.Smoke,
        "run-rendering-regression-regression" =>
            Omni.Verification.RenderingRegressionSuite.Regression,
        "run-rendering-regression-extended" =>
            Omni.Verification.RenderingRegressionSuite.Extended,
        "run-rendering-regression-performance" =>
            Omni.Verification.RenderingRegressionSuite.Performance,
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
    };

    private static System.Collections.IEnumerator RunRenderingRegressionSuiteInPlayMode(
        Omni.Verification.RenderingRegressionSuiteRunner runner,
        Omni.Verification.RenderingRegressionSuite suite)
    {
        string error = string.Empty;
        System.Collections.IEnumerator routine = runner.Run(suite);
        while (true)
        {
            bool moved;
            object current = null;
            try
            {
                moved = routine.MoveNext();
                if (moved)
                {
                    current = routine.Current;
                }
            }
            catch (Exception exception)
            {
                error = exception.ToString();
                break;
            }
            if (!moved)
            {
                break;
            }
            yield return current;
        }
        SessionState.SetString(
            RenderingRegressionResultSessionStateKey,
            runner != null ? runner.LastRunPath : string.Empty);
        SessionState.SetString(RenderingRegressionErrorSessionStateKey, error);
        SessionState.SetString(RenderingRegressionPhaseSessionStateKey, "exiting");
        EditorApplication.ExitPlaymode();
    }

    private static void CompletePendingRenderingRegressionSuite(string requestId)
    {
        string previousStartScene = SessionState.GetString(
            RenderingRegressionPreviousStartSceneSessionStateKey, string.Empty);
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previousStartScene)
            ? null
            : AssetDatabase.LoadAssetAtPath<SceneAsset>(previousStartScene);
        string result = SessionState.GetString(
            RenderingRegressionResultSessionStateKey, string.Empty);
        string error = SessionState.GetString(
            RenderingRegressionErrorSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionRequestIdSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionCommandSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionPhaseSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionResultSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionErrorSessionStateKey, string.Empty);
        SessionState.SetString(
            RenderingRegressionPreviousStartSceneSessionStateKey, string.Empty);
        WriteResponse(requestId, string.IsNullOrEmpty(error),
            string.IsNullOrEmpty(error) ? result : error);
    }

    private static string ResetRenderingRegressionAutomationState()
    {
        string previousStartScene = SessionState.GetString(
            RenderingRegressionPreviousStartSceneSessionStateKey, string.Empty);
        if (!string.IsNullOrEmpty(previousStartScene))
        {
            EditorSceneManager.playModeStartScene =
                AssetDatabase.LoadAssetAtPath<SceneAsset>(previousStartScene);
        }
        SessionState.SetString(RenderingRegressionRequestIdSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionCommandSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionPhaseSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionResultSessionStateKey, string.Empty);
        SessionState.SetString(RenderingRegressionErrorSessionStateKey, string.Empty);
        SessionState.SetString(
            RenderingRegressionPreviousStartSceneSessionStateKey, string.Empty);
        return "Rendering regression automation state cleared.";
    }

    private static void StartEditorCoroutine(
        string requestId,
        System.Collections.IEnumerator routine,
        Func<string> completedMessage,
        bool writeResponse = true)
    {
        if (routine == null)
        {
            throw new ArgumentNullException(nameof(routine));
        }

        var stack = new Stack<System.Collections.IEnumerator>();
        stack.Push(routine);
        EditorApplication.CallbackFunction poll = null;
        poll = () =>
        {
            try
            {
                while (stack.Count > 0)
                {
                    System.Collections.IEnumerator current = stack.Peek();
                    if (!current.MoveNext())
                    {
                        stack.Pop();
                        continue;
                    }
                    if (current.Current is System.Collections.IEnumerator nested)
                    {
                        stack.Push(nested);
                        continue;
                    }
                    return;
                }

                EditorApplication.update -= poll;
                if (writeResponse)
                {
                    WriteResponse(requestId, true, completedMessage?.Invoke() ?? string.Empty);
                }
            }
            catch (Exception exception)
            {
                EditorApplication.update -= poll;
                Debug.LogException(exception);
                // 例外を投げたのは積んだ最も内側のイテレータで、外側は止まったまま。外側の using と finally（SSAO の接続の戻し、
                // Scene の復元など）を走らせるため、内側から順に Dispose する。
                while (stack.Count > 0)
                {
                    try { (stack.Pop() as System.IDisposable)?.Dispose(); }
                    catch (Exception disposeException) { Debug.LogException(disposeException); }
                }
                if (writeResponse)
                {
                    WriteResponse(requestId, false, exception.ToString());
                }
            }
        };
        EditorApplication.update += poll;
    }

    private static string SetRenderingRegressionPath(
        Omni.Verification.RenderingRegressionExecutionPath path)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }
        controller.SelectExecutionPath(path);
        return "executionPath=" + controller.ExecutionPath + ", renderingPath=" +
               controller.RenderingPath;
    }

    private static string SetRenderingRegressionRendererMode(
        Omni.Verification.RenderingRegressionRenderingMode mode)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }
        controller.SelectRenderingMode(mode);
        Omni.Verification.RenderingRegressionRendererModeObservation observation =
            Omni.Verification.RenderingRegressionRendererModeValidator.Inspect(
                controller.CaptureCamera, mode);
        return "requested=" + observation.RequestedModeName +
               ", actual=" + observation.ActualModeName +
               ", verified=" + observation.Verified +
               ", reason=" + observation.Reason;
    }

    /// <summary>
    /// Verification Hub の診断対象Caseを、Runtime Controllerと同じ入口から選択する。
    /// </summary>
    /// <param name="caseId">Case登録済みのID。未登録IDは診断失敗として例外にする。</param>
    private static string SetRenderingRegressionParticleCount(int count)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }
        bool applied = controller.SetParticleCount(count, out string reason);
        controller.ResetTimeline();
        return "particles=" + controller.ConfiguredParticleCount + ", applied=" + applied +
               (string.IsNullOrEmpty(reason) ? string.Empty : ", reason=" + reason);
    }

    private static string SetRenderingRegressionCase(string caseId)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }
        if (!controller.SelectCase(caseId))
        {
            throw new InvalidOperationException("Rendering regression Case was not found: " + caseId);
        }
        return "case=" + controller.SelectedCaseId + ", preset=" +
               controller.SelectedPresetId + ", executionPath=" + controller.ExecutionPath +
               ", particles=" + controller.ConfiguredParticleCount +
               ", expectation=" + controller.SelectedCaseExpectation;
    }

    /// <summary>
    /// Runtime Controllerと同じ診断Mask経路を使ってA/B条件を適用する。
    /// Caseの描画状態を直接改変せず、要求Maskと実効Maskの診断証跡を維持する。
    /// </summary>
    private static string ConfigureRenderingRegressionMask(
        Omni.Verification.RenderingRegressionMaskPreset preset,
        Omni.Verification.RenderingRegressionFeature selectedFeature)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }

        controller.ConfigureMask(
            true,
            preset,
            selectedFeature,
            Omni.Verification.RenderingRegressionFeature.All);
        return "maskPreset=" + preset + ", selectedFeature=" + selectedFeature;
    }

    /// <summary>
    /// 選択済みVFX FixtureのOutput寄与を、同じ受け面・Camera・時刻の画像と比較するための
    /// 診断切替です。Omni Maskの合否判定には使用せず、対象描画の存在証拠だけに使います。
    /// </summary>
    private static string SetActiveRenderingRegressionVfxOutput(bool enabled)
    {
        UnityEngine.VFX.VisualEffect[] effects =
            UnityEngine.Object.FindObjectsByType<UnityEngine.VFX.VisualEffect>(FindObjectsInactive.Include);
        int changed = 0;
        foreach (UnityEngine.VFX.VisualEffect effect in effects)
        {
            if (effect == null || !effect.gameObject.activeInHierarchy)
            {
                continue;
            }
            effect.enabled = enabled;
            changed++;
        }
        if (changed == 0)
        {
            throw new InvalidOperationException(
                "No active rendering regression VFX output was found.");
        }
        return "vfxOutputEnabled=" + enabled + ", changed=" + changed;
    }

    /// <summary>Verification Hubの全体像をScene Viewへ決定的に表示する。</summary>
    private static string ConfigureRenderingRegressionOverview()
    {
        if (Application.isPlaying)
        {
            throw new InvalidOperationException(
                "Rendering regression overview requires Edit Mode.");
        }
        GameObject harness = GameObject.Find("Integrated Regression Harness");
        if (harness == null)
        {
            throw new InvalidOperationException(
                "Integrated Regression Harness was not found in the loaded Scene.");
        }
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null)
        {
            throw new InvalidOperationException(
                "Rendering regression overview requires an active Scene View.");
        }

        Selection.activeGameObject = harness;
        sceneView.in2DMode = false;
        sceneView.orthographic = false;
        Quaternion rotation = Quaternion.Euler(12f, 0f, 0f);
        sceneView.LookAt(new Vector3(0f, 2f, 10f), rotation, 14f, false, true);
        sceneView.Repaint();
        return "Rendering regression overview framed in Scene View.";
    }

    private static string ControlRenderingRegressionTimeline(string operation)
    {
        Omni.Verification.RenderingRegressionRuntimeController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.RenderingRegressionRuntimeController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Rendering regression controller was not found in the loaded Scene.");
        }

        switch (operation)
        {
            case "play": controller.PlayTimeline(); break;
            case "pause": controller.PauseTimeline(); break;
            case "rewind": controller.ResetTimeline(); break;
            case "step": controller.StepTimeline(); break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        return $"timeline={operation}, t={controller.Clock.TimeSeconds:F6}, " +
               $"step={controller.Clock.StepIndex}";
    }

    private static string OpenTmpRadialDiagnosticScene(string command, string scenePath)
    {
        string result = OpenProductSceneForVerification(command, scenePath);
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() ||
            !string.Equals(scene.path, scenePath, StringComparison.Ordinal))
        {
            return result;
        }

        TmpRadialDiagnosticBootstrap bootstrap =
            UnityEngine.Object.FindAnyObjectByType<TmpRadialDiagnosticBootstrap>(
                FindObjectsInactive.Include);
        if (bootstrap == null)
        {
            throw new InvalidOperationException(
                "TMP Radial diagnostic bootstrap was not found: " + scenePath);
        }

        bootstrap.ApplyNow();
        RadialSceneBatchRendererService.RequestRebuild();
        RadialSceneBatchRendererService.ProcessPendingChanges();
        GameObject labelObject = FindTextMeshProObject(bootstrap.transform);
        if (labelObject == null)
        {
            throw new InvalidOperationException(
                "TMP Radial diagnostic label was not found: " + scenePath);
        }

        ConfigureTmpRadialDiagnosticSceneView(scenePath, labelObject.transform);
        SceneView.RepaintAll();
        return result + " (TMP state applied; Scene View reset)";
    }

    /// <summary>
    /// TMP個数勾配Sceneを、直前に開いていた製品Sceneや失敗テストのScene View状態から隔離します。
    /// Scene資産や製品Cameraは変更せず、診断用Scene Viewの論理Pivotだけを決定値へ戻します。
    /// </summary>
    private static void ConfigureTmpRadialDiagnosticSceneView(
        string scenePath,
        Transform diagnosticTarget)
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null || sceneView.camera == null || diagnosticTarget == null)
        {
            throw new InvalidOperationException(
                "Could not initialize the TMP diagnostic Scene View: " + scenePath);
        }

        // 診断対象そのものを正本にする。従来の固定Z=250は、1ラベルSceneでは
        // 対象(z=1)をカメラ背面へ置き、Shader不具合と同じ空画面を作っていた。
        Vector3 logicalCenter = diagnosticTarget.position;
        Vector3 logicalForward = diagnosticTarget.TransformDirection(Vector3.forward).normalized;
        Quaternion rotation = Quaternion.LookRotation(
            logicalForward,
            Vector3.up);
        if (!OmniSceneViewVerification.TryConfigureViewForAutomation(
                sceneView, logicalCenter, 2f, rotation, out string failure))
        {
            throw new InvalidOperationException(
                "Could not recenter the TMP diagnostic Scene View: " +
                scenePath + "; " + failure);
        }
    }

    /// <summary>
    /// 利用者の未保存状態を変えずに、アクティブSceneのメモリ上の内容をTempへ複製保存します。
    /// </summary>
    /// <remarks>
    /// 通常操作だけでSceneがdirtyになった原因を、ディスク上のSceneとの差分で特定するためのQA入口です。
    /// 元Sceneは保存せず、dirtyフラグも変更しません。
    /// </remarks>
    private static string SaveActiveSceneCopyForDiagnostics()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
        {
            return "save-active-scene-copy skipped: active Scene has no asset path.";
        }

        string copyPath = "Temp/OmniSceneCopy/" + Path.GetFileName(scene.path);
        Directory.CreateDirectory(Path.GetDirectoryName(copyPath));
        bool saved = EditorSceneManager.SaveScene(scene, copyPath, true);
        return "save-active-scene-copy: saved=" + saved + ", dirty=" + scene.isDirty +
            ", source=" + scene.path + ", copy=" + copyPath;
    }

    /// <summary>ユーザーが保存を承認したアクティブSceneだけを、Play停止中に保存します。</summary>
    private static string SaveActiveScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            !scene.IsValid() || !scene.isLoaded ||
            string.IsNullOrEmpty(scene.path) ||
            !scene.path.StartsWith("Assets/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The active persistent Scene is not available for saving in Edit Mode.");
        }

        if (!EditorSceneManager.SaveScene(scene))
        {
            throw new InvalidOperationException("Saving the active Scene failed: " + scene.path);
        }

        return $"Saved {scene.path}; sceneDirty={scene.isDirty}";
    }

    private static string OpenGalaxySceneForVerification()
    {
        if (Application.isPlaying)
        {
            return "open-galaxy-scene skipped: Play Mode is active.";
        }

        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return "open-galaxy-scene skipped: a loaded Scene has unsaved changes.";
            }
        }

        const string galaxyScenePath = "Assets/Developer/Legacy/Galaxy/Galaxy.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(galaxyScenePath) == null)
        {
            return "open-galaxy-scene skipped: Galaxy Scene is missing.";
        }

        Scene scene = EditorSceneManager.OpenScene(galaxyScenePath, OpenSceneMode.Single);
        SceneView.RepaintAll();
        return "open-galaxy-scene: " + scene.path;
    }

    /// <summary>
    /// Galaxy本体へ進む前に、単純化した恒久fixtureを単独で開きます。
    /// 未保存Sceneを暗黙破棄しない契約はGarden/Galaxyの実機検証入口と同一です。
    /// </summary>
    private static string OpenInteractionStageForVerification(string fileName)
    {
        const string command = "open-interaction-stage";
        if (Application.isPlaying)
        {
            return command + " skipped: Play Mode is active.";
        }

        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return command + " skipped: a loaded Scene has unsaved changes.";
            }
        }

        string path = Omni.Editor.OmniInteractionTestSceneBuilder.SceneDirectory + "/" + fileName;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
        {
            return command + " skipped: interaction Stage Scene is missing: " + path;
        }

        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        SceneView.RepaintAll();
        return command + ": " + scene.path;
    }

    private static string OpenGalaxyIntermediateForVerification(string fileName)
    {
        const string command = "open-galaxy-intermediate";
        if (Application.isPlaying)
        {
            return command + " skipped: Play Mode is active.";
        }

        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (loadedScene.isLoaded && loadedScene.isDirty)
            {
                return command + " skipped: a loaded Scene has unsaved changes.";
            }
        }

        // 生成Sceneの置き場。Galaxy本体の削除（2026-10-13）で中間Sceneも削除したため、通常は存在せず
        // 下の確認で「missing」を返します。
        string path =
            "Assets/Developer/Tests/Fixtures/OmniInteractionStages/Scenes/GalaxyIntermediate" +
            "/" + fileName;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
        {
            return command + " skipped: generated Scene is missing: " + path;
        }

        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        SceneView.RepaintAll();
        return command + ": " + scene.path;
    }

    /// <summary>
    /// S08X1でUnity native pickingが停止要因かだけを切り分ける一時診断です。
    /// Scene資産は変更せず、EditorのSceneVisibility picking状態だけを変更します。
    /// </summary>
    private static string DisableMercuryPickingForDiagnostics()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        int disabled = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            foreach (Transform current in transforms)
            {
                if (current.GetComponent<MeshRenderer>() == null ||
                    current.GetComponent<Omni.Logical.Transform>() == null)
                {
                    continue;
                }

                SceneVisibilityManager.instance.Show(
                    current.gameObject, includeDescendants: true);
                SceneVisibilityManager.instance.EnablePicking(
                    current.gameObject, includeDescendants: true);
                SceneVisibilityManager.instance.DisablePicking(
                    current.gameObject, includeDescendants: true);
                disabled++;
            }
        }

        SceneView.RepaintAll();
        return $"Disabled only Unity Scene picking for {disabled} logical MeshRenderers.";
    }

    private static string DisableMercuryRendererForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        MeshRenderer renderer = mercury.GetComponent<MeshRenderer>();
        if (renderer == null)
        {
            throw new InvalidOperationException("Lineup/Mercury MeshRenderer was not found.");
        }

        renderer.enabled = false;
        SceneView.RepaintAll();
        return "Disabled MeshRenderer for: " + mercury.name;
    }

    /// <summary>
    /// Source Rendererを有効なまま保ち、Unity native Scene picking用Passだけを
    /// 非永続Material clone上で無効にする一時診断です。元Material資産は変更しません。
    /// </summary>
    private static string DisableMercuryShaderPickingForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        MeshRenderer renderer = mercury.GetComponent<MeshRenderer>();
        if (renderer == null)
        {
            throw new InvalidOperationException("Lineup/Mercury MeshRenderer was not found.");
        }

        Material[] sourceMaterials = renderer.sharedMaterials;
        var diagnosticMaterials = new Material[sourceMaterials.Length];
        for (int index = 0; index < sourceMaterials.Length; index++)
        {
            Material source = sourceMaterials[index];
            if (source == null)
            {
                diagnosticMaterials[index] = null;
                continue;
            }

            var diagnostic = new Material(source)
            {
                name = source.name + " (Omni diagnostic: no Scene picking)",
                hideFlags = HideFlags.HideAndDontSave,
            };
            diagnostic.SetShaderPassEnabled("ScenePickingPass", false);
            diagnostic.SetShaderPassEnabled("SceneSelectionPass", false);
            diagnosticMaterials[index] = diagnostic;
        }

        renderer.sharedMaterials = diagnosticMaterials;
        SceneView.RepaintAll();
        return $"Disabled ScenePickingPass/SceneSelectionPass on non-persistent clones for: " +
               $"{mercury.name}, materials={diagnosticMaterials.Length}, rendererEnabled={renderer.enabled}";
    }

    /// <summary>
    /// LogicalTransformのserialized正本を保ったまま、Unity native Renderer Boundsを
    /// 小さな有限proxyへ置き換える一時診断です。Scene資産は保存しません。
    /// </summary>
    private static string UseSafeMercuryNativeTransformForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        Vector3 previousPosition = mercury.localPosition;
        Vector3 previousScale = mercury.localScale;
        mercury.localPosition = new Vector3(0.0f, 0.0f, 25.0f);
        mercury.localScale = Vector3.one;
        SceneView.RepaintAll();
        return $"Replaced native Transform proxy for: {mercury.name}, " +
               $"position={previousPosition}->{mercury.localPosition}, " +
               $"scale={previousScale}->{mercury.localScale}";
    }

    /// <summary>
    /// Renderer Componentを有効なまま保ち、native Mesh登録だけを外す一時診断です。
    /// </summary>
    private static string ClearMercuryMeshForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        MeshFilter filter = mercury.GetComponent<MeshFilter>();
        MeshRenderer renderer = mercury.GetComponent<MeshRenderer>();
        if (filter == null || renderer == null)
        {
            throw new InvalidOperationException(
                "Lineup/Mercury MeshFilter or MeshRenderer was not found.");
        }

        string meshName = filter.sharedMesh != null ? filter.sharedMesh.name : "<none>";
        filter.sharedMesh = null;
        SceneView.RepaintAll();
        return $"Cleared native Mesh for: {mercury.name}, previous={meshName}, " +
               $"rendererEnabled={renderer.enabled}";
    }

    /// <summary>
    /// exact logical poseとColliderを維持したまま、元の高密度球だけを1三角形へ
    /// 置換する一時診断です。生成Meshは非永続でScene資産を変更しません。
    /// </summary>
    private static string UseTriangleMercuryMeshForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        MeshFilter filter = mercury.GetComponent<MeshFilter>();
        MeshRenderer renderer = mercury.GetComponent<MeshRenderer>();
        if (filter == null || renderer == null)
        {
            throw new InvalidOperationException(
                "Lineup/Mercury MeshFilter or MeshRenderer was not found.");
        }

        var mesh = new Mesh
        {
            name = "Omni diagnostic triangle",
            hideFlags = HideFlags.HideAndDontSave,
        };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0.0f),
            new Vector3(0.5f, -0.5f, 0.0f),
            new Vector3(0.0f, 0.5f, 0.0f),
        };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.RecalculateBounds();
        filter.sharedMesh = mesh;
        SceneView.RepaintAll();
        return $"Replaced Mercury Mesh with one triangle; " +
               $"rendererEnabled={renderer.enabled}, colliders=" +
               $"{mercury.GetComponents<Collider>().Length}";
    }

    /// <summary>
    /// exact logical pose、球形、Colliderを維持し、高密度Galaxy Sphereだけを
    /// Unity組み込み低密度Sphereへ置換する一時診断です。
    /// </summary>
    private static string UseBuiltinSphereMercuryMeshForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        MeshFilter filter = mercury.GetComponent<MeshFilter>();
        MeshRenderer renderer = mercury.GetComponent<MeshRenderer>();
        if (filter == null || renderer == null)
        {
            throw new InvalidOperationException(
                "Lineup/Mercury MeshFilter or MeshRenderer was not found.");
        }

        GameObject temporary = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Mesh builtin = temporary.GetComponent<MeshFilter>().sharedMesh;
        Mesh diagnostic = UnityEngine.Object.Instantiate(builtin);
        diagnostic.name = "Omni diagnostic builtin sphere";
        diagnostic.hideFlags = HideFlags.HideAndDontSave;
        UnityEngine.Object.DestroyImmediate(temporary);

        filter.sharedMesh = diagnostic;
        SceneView.RepaintAll();
        return $"Replaced Mercury Mesh with builtin Sphere; " +
               $"vertices={diagnostic.vertexCount}, triangles=" +
               $"{diagnostic.GetIndexCount(0) / 3}, rendererEnabled={renderer.enabled}";
    }

    private static string DisableMercuryCollidersForDiagnostics()
    {
        Transform mercury = FindLineupBodyForDiagnostics("Mercury");
        Collider[] colliders = mercury.GetComponents<Collider>();
        for (int index = 0; index < colliders.Length; index++)
        {
            colliders[index].enabled = false;
        }

        SceneView.RepaintAll();
        return $"Disabled colliders for: {mercury.name}, count={colliders.Length}";
    }

    /// <summary>ユーザーの保存承認後に、検証シーンだけを保存します。他の未保存Sceneは変更しません。</summary>
    private static string SaveCameraCombinationScene()
    {
        const string path = "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity";
        Scene scene = EditorSceneManager.GetSceneByPath(path);
        if (EditorApplication.isPlayingOrWillChangePlaymode || !scene.IsValid() || !scene.isLoaded)
        {
            throw new InvalidOperationException("The verification Scene is not available for saving in Edit Mode.");
        }

        if (!EditorSceneManager.SaveScene(scene))
        {
            throw new InvalidOperationException("Saving the verification Scene failed.");
        }

        return $"Saved {path}; sceneDirty={scene.isDirty}";
    }

    private static string ReloadActiveSceneForDiagnostics()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
        {
            throw new InvalidOperationException("The active saved Scene is unavailable.");
        }

        string path = scene.path;
        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        // Scene visibility/picking is Editor state and survives a Scene reload.
        // Diagnostic A/B runs must therefore restore it explicitly, otherwise
        // a previous Hide/DisablePicking run contaminates the next baseline.
        Scene reloaded = EditorSceneManager.GetActiveScene();
        foreach (GameObject root in reloaded.GetRootGameObjects())
        {
            SceneVisibilityManager.instance.Show(root, includeDescendants: true);
            SceneVisibilityManager.instance.EnablePicking(
                root, includeDescendants: true);
        }
        SceneView.RepaintAll();
        return "Reloaded active Scene without saving diagnostics: " + path;
    }

    /// <summary>
    /// 現在のSceneにあるTextMeshPro MeshRendererだけをLegacyのCamera hot-pathから外します。
    /// TMPラベルがRepaint停止の支配要因かを同一Scene・同一Cameraで測るための一時診断です。
    /// Scene資産は保存せず、<c>diagnostic-reload-active-scene</c>で完全に復元できます。
    /// </summary>
    private static string ExcludeTextMeshProLabelsForDiagnostics()
    {
        Scene activeScene = EditorSceneManager.GetActiveScene();
        var targets = new List<MeshRenderer>();
        MeshRenderer[] renderers = Resources.FindObjectsOfTypeAll<MeshRenderer>();
        for (int index = 0; index < renderers.Length; index++)
        {
            MeshRenderer renderer = renderers[index];
            if (renderer == null || renderer.gameObject.scene != activeScene ||
                EditorUtility.IsPersistent(renderer) ||
                renderer.gameObject.GetComponent("TextMeshPro") == null)
            {
                continue;
            }

            targets.Add(renderer);
        }

        for (int index = 0; index < targets.Count; index++)
        {
            Omni.RadialGlobalRenderSystem.SetWarpExcluded(targets[index], true);
        }

        SceneView.RepaintAll();
        return $"Excluded TextMeshPro labels from Legacy warp hot-path: {targets.Count}";
    }

    private static Transform FindLineupBodyForDiagnostics(string bodyName)
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            foreach (Transform current in transforms)
            {
                if (current.name == bodyName && current.parent != null &&
                    current.parent.name == "Lineup")
                {
                    return current;
                }
            }
        }

        throw new InvalidOperationException($"Lineup/{bodyName} was not found.");
    }

    /// <summary>
    /// 永続的なLogs/Editor.logを削除せず、Unity Consoleの一時表示バッファだけを消去します。
    /// </summary>
    private static string ClearConsoleBuffer()
    {
        Type logEntriesType = Type.GetType("UnityEditor.LogEntries,UnityEditor.CoreModule");
        MethodInfo clearMethod = logEntriesType?.GetMethod(
            "Clear",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (clearMethod == null)
        {
            throw new MissingMethodException("UnityEditor.LogEntries.Clear was not found.");
        }

        clearMethod.Invoke(null, null);
        return "Unity Console buffer cleared; Logs/Editor.log was preserved.";
    }

    /// <summary>
    /// Unity Consoleの現在の件数を、内部APIの引数名と対応付けて報告します。
    /// Clear後のPlay検証で過去ログと新規エラーを混同しないための診断入口です。
    /// </summary>
    private static string ReportConsoleBufferState()
    {
        Type logEntriesType = Type.GetType("UnityEditor.LogEntries,UnityEditor.CoreModule");
        MethodInfo countMethod = logEntriesType?.GetMethod(
            "GetCountsByType",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (countMethod == null)
        {
            throw new MissingMethodException(
                "UnityEditor.LogEntries.GetCountsByType was not found.");
        }

        ParameterInfo[] parameters = countMethod.GetParameters();
        var values = new object[parameters.Length];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = 0;
        }

        countMethod.Invoke(null, values);
        var result = new StringBuilder("console-buffer-state: ");
        for (int index = 0; index < parameters.Length; index++)
        {
            if (index > 0)
            {
                result.Append(", ");
            }

            result.Append(parameters[index].Name);
            result.Append('=');
            result.Append(values[index]);
        }

        return result.ToString();
    }

    /// <summary>
    /// Galaxyのbaseline/candidate比較を、Runtime側の専用1,000フレーム比較器で判定します。
    /// 書式は <c>validate-galaxy-benchmark:baseline.json|candidate.json</c> です。
    /// </summary>
    private static string ValidateGalaxyBenchmarkComparison(
        string command, out bool succeeded)
    {
        string[] paths = GetGalaxyBenchmarkComparisonPaths(command);
        string baselineJson = File.ReadAllText(paths[0], Encoding.UTF8);
        string candidateJson = File.ReadAllText(paths[1], Encoding.UTF8);
        OmniGalaxyPerformanceComparisonResult comparison =
            OmniGalaxyPerformanceComparison.ValidateJson(
                baselineJson,
                candidateJson);
        succeeded = comparison.Passed;
        return JsonUtility.ToJson(
            new GalaxyBenchmarkComparisonBridgeResponse(comparison));
    }

    private static string[] GetGalaxyBenchmarkComparisonPaths(string command)
    {
        if (string.IsNullOrWhiteSpace(command) ||
            !command.StartsWith(
                ValidateGalaxyBenchmarkCommandPrefix,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "validate-galaxy-benchmark requires baseline.json|candidate.json.",
                nameof(command));
        }

        string payload = command.Substring(
            ValidateGalaxyBenchmarkCommandPrefix.Length).Trim();
        string[] rawPaths = payload.Split('|');
        if (rawPaths.Length != 2)
        {
            throw new ArgumentException(
                "validate-galaxy-benchmark requires baseline.json|candidate.json.",
                nameof(command));
        }

        return new[]
        {
            ResolveAbsoluteExistingJsonFile(
                rawPaths[0].Trim(),
                "Galaxy baseline comparison JSON"),
            ResolveAbsoluteExistingJsonFile(
                rawPaths[1].Trim(),
                "Galaxy candidate comparison JSON"),
        };
    }

    /// <summary>
    /// 外部入力のパスを絶対JSONファイルだけに限定して解決します。
    /// </summary>
    /// <param name="candidatePath">manifestまたはbenchmark JSONとして渡されたパスです。</param>
    /// <param name="description">失敗時に返す入力種別です。</param>
    /// <returns>存在確認済みで正規化された絶対JSONパスです。</returns>
    private static string ResolveAbsoluteExistingJsonFile(
        string candidatePath, string description)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) ||
            !Path.IsPathRooted(candidatePath))
        {
            throw new ArgumentException(
                $"{description} must be an absolute .json path.",
                nameof(candidatePath));
        }

        string fullPath = Path.GetFullPath(candidatePath);
        if (!string.Equals(
                Path.GetExtension(fullPath),
                ".json",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"{description} must be a .json file.",
                nameof(candidatePath));
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                $"{description} was not found.",
                fullPath);
        }

        return fullPath;
    }

    /// <summary>
    /// IPC応答として返す、C#比較validatorの不変結果をJSON化したDTOです。
    /// 非有限の計測値はJSON互換のため0と存在フラグへ正規化します。
    /// </summary>
    [Serializable]
    private sealed class GalaxyBenchmarkComparisonBridgeResponse
    {
        public bool passed;
        public string[] failureReasons;
        public float baselineCpuP95Ms;
        public float candidateCpuP95Ms;
        public float baselineGpuP95Ms;
        public float candidateGpuP95Ms;

        public GalaxyBenchmarkComparisonBridgeResponse(
            OmniGalaxyPerformanceComparisonResult comparison)
        {
            if (comparison == null)
            {
                throw new ArgumentNullException(nameof(comparison));
            }

            passed = comparison.Passed;
            failureReasons = comparison.FailureReasons ?? Array.Empty<string>();
            baselineCpuP95Ms = comparison.BaselineCpuP95Ms;
            candidateCpuP95Ms = comparison.CandidateCpuP95Ms;
            baselineGpuP95Ms = comparison.BaselineGpuP95Ms;
            candidateGpuP95Ms = comparison.CandidateGpuP95Ms;
        }
    }

    /// <summary>通常Refreshを1回だけ発行し、importまたはDomain Reload完了後まで応答を保留します。</summary>
    private static void BeginRefreshRequest(string requestId, string label)
    {
        BeginPendingRefresh(requestId, label, 1);
        try
        {
            RefreshAssetsOnce();
        }
        catch
        {
            ClearPendingRefreshRequest();
            throw;
        }
    }

    /// <summary>通常Refreshと混同しない明示的診断だけが強制再コンパイルを要求します。</summary>
    private static void BeginForcedCompilationRequest(string requestId)
    {
        BeginPendingRefresh(requestId, DiagnosticForceCompilationCommandName, 0);
        try
        {
            CompilationPipeline.RequestScriptCompilation();
        }
        catch
        {
            ClearPendingRefreshRequest();
            throw;
        }
    }

    private static void BeginPendingRefresh(string requestId, string label, int assetRefreshCount)
    {
        if (HasPendingRefreshRequest())
        {
            throw new InvalidOperationException("Another refresh request is already pending.");
        }

        SessionState.SetString(PendingRefreshRequestIdSessionStateKey, requestId);
        SessionState.SetString(PendingRefreshLabelSessionStateKey, label);
        SessionState.SetString(
            PendingRefreshStartedUtcTicksSessionStateKey,
            DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        SessionState.SetInt(
            PendingRefreshGenerationSessionStateKey,
            s_DomainReloadGeneration);
        SessionState.SetInt(PendingRefreshCompilationStartedSessionStateKey, 0);
        SessionState.SetInt(PendingRefreshCompilationFinishedSessionStateKey, 0);
        SessionState.SetInt(PendingRefreshStableUpdatesSessionStateKey, 0);
        SessionState.SetInt(
            PendingRefreshAssetRefreshCountSessionStateKey,
            assetRefreshCount);
    }

    private static void RefreshAssetsOnce()
    {
        AssetDatabase.Refresh(
            ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);
    }

    private static bool HasPendingRefreshRequest()
    {
        return !string.IsNullOrEmpty(SessionState.GetString(
            PendingRefreshRequestIdSessionStateKey,
            string.Empty));
    }

    /// <summary>
    /// Answers read-only state queries while a refresh request is pending.
    /// The diagnostic does not cancel the pending refresh and reports its progress.
    /// </summary>
    private static bool TryRespondToEditorStateDuringPendingRefresh()
    {
        string requestPath = FindRequestPath();
        if (requestPath == null)
        {
            return false;
        }

        string request;
        try
        {
            request = File.ReadAllText(requestPath, Encoding.UTF8).Trim();
        }
        catch (IOException)
        {
            return false;
        }

        string[] parts = request.Split(new[] { '|' }, 2);
        string id = parts.Length > 0 ? parts[0] : "unknown";
        string command = parts.Length > 1 ? parts[1] : string.Empty;
        if (!IsPendingRefreshDiagnosticCommand(command))
        {
            return false;
        }

        try
        {
            File.Delete(requestPath);
        }
        catch (IOException)
        {
            return false;
        }

        if (IsObservationPreconditionsCommand(command))
        {
            RespondToObservationPreconditions(id, command, refreshPending: true);
            return true;
        }

        // マーカーの無い OK は PowerShell 側で Passed になります。入力到達ログの read と stop は、
        // editor-state の文字列で答えずに、必ず専用の応答（マーカー付き）にします。
        if (IsPointerLogCommand(command))
        {
            HandlePointerLogCommand(id, command);
            return true;
        }

        WriteResponse(
            id,
            true,
            ReportEditorState() + ", " + ReportPendingRefreshState());
        return true;
    }

    private static bool IsPendingRefreshDiagnosticCommand(string command)
    {
        return string.Equals(command, "editor-state", StringComparison.Ordinal) ||
            IsObservationPreconditionsCommand(command) ||
            IsPointerLogReadOrStopCommand(command);
    }

    private const string ObservationPreconditionsCommandName = "observation-preconditions";
    private const string ObservationPreconditionsRequireForegroundItem = "require-foreground";

    private static bool IsObservationPreconditionsCommand(string command)
    {
        return command != null &&
            (string.Equals(command, ObservationPreconditionsCommandName, StringComparison.Ordinal) ||
             command.StartsWith(ObservationPreconditionsCommandName + ":", StringComparison.Ordinal));
    }

    /// <summary>
    /// `observation-preconditions[:item|item...]` の引数を読みます。item は Scene の asset path
    /// （Assets/ か Packages/ で始まり .unity で終わる）か `require-foreground` です。
    /// </summary>
    private static bool TryParseObservationPreconditionsArgument(
        string command,
        out string[] scenePaths,
        out bool requireForeground,
        out string error)
    {
        scenePaths = Array.Empty<string>();
        requireForeground = false;
        error = string.Empty;
        if (string.Equals(command, ObservationPreconditionsCommandName, StringComparison.Ordinal))
        {
            return true;
        }
        if (!IsObservationPreconditionsCommand(command))
        {
            error = "Not an observation-preconditions command.";
            return false;
        }

        var paths = new List<string>();
        string argument = command.Substring(ObservationPreconditionsCommandName.Length + 1);
        foreach (string rawItem in argument.Split('|'))
        {
            string item = rawItem.Trim();
            if (string.Equals(item, ObservationPreconditionsRequireForegroundItem, StringComparison.Ordinal))
            {
                requireForeground = true;
                continue;
            }

            bool isScenePath =
                (item.StartsWith("Assets/", StringComparison.Ordinal) ||
                 item.StartsWith("Packages/", StringComparison.Ordinal)) &&
                item.EndsWith(".unity", StringComparison.Ordinal);
            if (!isScenePath)
            {
                error = "observation-preconditions items must be Scene asset paths " +
                    "(Assets/...unity or Packages/...unity) or require-foreground: '" + item + "'.";
                scenePaths = Array.Empty<string>();
                requireForeground = false;
                return false;
            }

            paths.Add(item);
        }

        scenePaths = paths.ToArray();
        return true;
    }

    /// <summary>
    /// `observation-preconditions` に必ず応答します。要求ファイルは受理の時点で消しているので、判定が例外になっても
    /// 応答を書かないと外部ランナーは受理後のタイムアウトにしか見えません。例外は ERROR（Failed）として本文に残します。
    /// </summary>
    private static void RespondToObservationPreconditions(
        string id, string command, bool refreshPending)
    {
        try
        {
            ReportObservationPreconditions(id, command, refreshPending);
        }
        catch (Exception exception)
        {
            WriteResponse(
                id,
                false,
                "observation-preconditions could not be evaluated: " + exception);
        }
    }

    /// <summary>
    /// 読み取り専用で、観測の前提を判定して応答します。Scene・Play・Scene View・選択を変えません。
    /// 前面は外部端末から呼ぶ時点では端末が前面であることが普通なので、`require-foreground` を
    /// 指定したときだけ要求します（状態は JSON の environment.foreground に必ず出ます）。
    /// </summary>
    private static void ReportObservationPreconditions(
        string id, string command, bool refreshPending)
    {
        if (!TryParseObservationPreconditionsArgument(
                command, out string[] scenePaths, out bool requireForeground, out string error))
        {
            WriteResponse(id, false, error);
            return;
        }

        OmniObservationEnvironment environment = OmniObservationEnvironmentReader.Capture(
            SceneView.lastActiveSceneView, includeOcclusion: true);
        environment.testRunActive = HasPendingTestRequest();
        environment.refreshPending = refreshPending || HasPendingRefreshRequest();
        OmniObservationReport report = OmniObservationPreconditions.Evaluate(
            ObservationPreconditionsCommandName,
            environment,
            new OmniObservationRequirements
            {
                expectedScenePaths = scenePaths.Length > 0 ? scenePaths : null,
                requireForeground = requireForeground,
                allowPlayMode = false,
                requireCleanScenes = false,
                requireSceneView = false,
                requireNoOcclusion = false,
            });
        WriteResponse(id, report.IsPassed, report.PrependMarker(report.ToJson()));
    }

    private const string PointerLogCommandPrefix = "pointer-log-";
    private static readonly string[] s_PointerLogVerbs = { "start", "read", "stop" };
    private static int s_PointerLogOtherRequests;
    private static bool s_PointerLogTestRunSeen;

    /// <summary>`pointer-log-start|read|stop` の動詞を返します。入力到達ログのコマンドでなければ空文字です。</summary>
    private static string GetPointerLogVerb(string command)
    {
        if (command == null)
        {
            return string.Empty;
        }

        foreach (string verb in s_PointerLogVerbs)
        {
            string name = PointerLogCommandPrefix + verb;
            if (string.Equals(command, name, StringComparison.Ordinal) ||
                command.StartsWith(name + ":", StringComparison.Ordinal))
            {
                return verb;
            }
        }

        return string.Empty;
    }

    private static bool IsPointerLogCommand(string command)
    {
        return GetPointerLogVerb(command).Length > 0;
    }

    private static bool IsPointerLogReadOrStopCommand(string command)
    {
        string verb = GetPointerLogVerb(command);
        return verb == "read" || verb == "stop";
    }

    /// <summary>
    /// `pointer-log-start[:filter]`、`pointer-log-read[:session[|sinceUtcTicks[|Kind:arg,...]]]`、
    /// `pointer-log-stop[:session]` を読みます。外部ランナー側の検証（Invoke-OmniOpenEditorCommand.ps1）と
    /// 同じ規則で、ここでも検証します。
    /// </summary>
    private static bool TryParsePointerLogCommand(
        string command,
        out string verb,
        out string filter,
        out string session,
        out long sinceUtcTicks,
        out string expectations,
        out string error)
    {
        filter = string.Empty;
        session = string.Empty;
        sinceUtcTicks = 0;
        expectations = string.Empty;
        error = string.Empty;
        verb = GetPointerLogVerb(command);
        if (verb.Length == 0)
        {
            error = "Not a pointer-log command.";
            return false;
        }

        int nameLength = (PointerLogCommandPrefix + verb).Length;
        bool hasArgument = command.Length > nameLength;
        string argument = hasArgument ? command.Substring(nameLength + 1) : string.Empty;
        const string sessionPattern = "^[0-9a-f]{32}\\z";
        const string sincePattern = "^[0-9]{1,19}\\z";
        const string expectationPattern =
            "^[A-Za-z]+:[A-Za-z0-9-]{1,16}(,[A-Za-z]+:[A-Za-z0-9-]{1,16}){0,7}\\z";
        switch (verb)
        {
            case "start":
                if (hasArgument)
                {
                    if (argument.Length == 0 ||
                        !OmniInputDeliveryRecorder.TryValidateFilter(argument, out _))
                    {
                        error = "pointer-log-start requires a window filter of 1-" +
                            OmniInputDeliveryRecorder.MaximumFilterLength +
                            " characters without '|' or control characters.";
                        return false;
                    }

                    filter = argument;
                }

                return true;
            case "stop":
                if (hasArgument)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(
                            argument, sessionPattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                    {
                        error = "pointer-log-stop requires the 32 hex session returned by pointer-log-start.";
                        return false;
                    }

                    session = argument;
                }

                return true;
            default:
                if (!hasArgument)
                {
                    return true;
                }

                string[] parts = argument.Split(new[] { '|' }, 3);
                if (!System.Text.RegularExpressions.Regex.IsMatch(
                        parts[0], sessionPattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                {
                    error = "pointer-log-read requires <32 hex session>[|<utc ticks>[|<Kind:arg,...>]].";
                    return false;
                }

                session = parts[0];
                if (parts.Length > 1)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(
                            parts[1], sincePattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant) ||
                        !long.TryParse(
                            parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out sinceUtcTicks))
                    {
                        error = "pointer-log-read utc ticks must be 1-19 digits that fit in a long.";
                        sinceUtcTicks = 0;
                        return false;
                    }
                }

                if (parts.Length > 2)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(
                            parts[2],
                            expectationPattern,
                            System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                    {
                        error = "pointer-log-read expectations must be Kind:arg[,Kind:arg...] (at most 8).";
                        return false;
                    }

                    expectations = parts[2];
                }

                return true;
        }
    }

    // セッションの間にテスト実行が進行していたかを覚えます。テストは Scene View へ合成イベントを送ることがあり、
    // 届いた入力と区別できません。非アクティブな間は 1 回の bool 判定だけです。
    private static void NotePointerLogTestRun()
    {
        if (OmniInputDeliveryRecorder.IsActive && HasPendingTestRequest())
        {
            s_PointerLogTestRunSeen = true;
        }
    }

    // セッションの間に受理された、状態の照会と入力到達ログ以外の要求を数えます。verify-sceneview などは
    // SendEvent で合成イベントを送るため、数えた要求がある観測は届いた証拠にしません。
    private static void NotePointerLogOtherRequest(string command)
    {
        if (!OmniInputDeliveryRecorder.IsActive ||
            IsPointerLogCommand(command) ||
            IsObservationPreconditionsCommand(command) ||
            string.Equals(command, "editor-state", StringComparison.Ordinal))
        {
            return;
        }

        s_PointerLogOtherRequests++;
    }

    /// <summary>
    /// 入力到達ログのコマンドの応答本文を作ります。start と read は 1 行目にマーカーを付けた JSON、stop は短い文です。
    /// 例外は握りつぶさず、本文に残して失敗として返します。
    /// </summary>
    private static string BuildPointerLogResponse(string command, out bool succeeded)
    {
        if (!TryParsePointerLogCommand(
                command,
                out string verb,
                out string filter,
                out string session,
                out long sinceUtcTicks,
                out string expectations,
                out string error))
        {
            succeeded = false;
            return error;
        }

        try
        {
            switch (verb)
            {
                case "start":
                {
                    OmniInputDeliveryStartResult start = OmniInputDeliveryRecorder.Start(filter);
                    if (start.session.Length > 0)
                    {
                        s_PointerLogOtherRequests = 0;
                        s_PointerLogTestRunSeen = HasPendingTestRequest();
                    }

                    succeeded = start.observation.IsPassed;
                    return start.observation.PrependMarker(JsonUtility.ToJson(start));
                }
                case "stop":
                {
                    succeeded = OmniInputDeliveryRecorder.Stop(session, out string detail);
                    if (succeeded && !OmniInputDeliveryRecorder.IsActive)
                    {
                        s_PointerLogOtherRequests = 0;
                        s_PointerLogTestRunSeen = false;
                    }

                    return detail;
                }
                default:
                {
                    OmniInputDeliveryReadResult read = OmniInputDeliveryRecorder.Read(
                        session,
                        sinceUtcTicks,
                        expectations,
                        s_PointerLogTestRunSeen || HasPendingTestRequest(),
                        s_PointerLogOtherRequests);
                    succeeded = read.observation.IsPassed;
                    return read.observation.PrependMarker(JsonUtility.ToJson(read));
                }
            }
        }
        catch (Exception exception)
        {
            succeeded = false;
            return "pointer-log-" + verb + " failed: " + exception;
        }
    }

    private static void HandlePointerLogCommand(string id, string command)
    {
        string body = BuildPointerLogResponse(command, out bool succeeded);
        WriteResponse(id, succeeded, body);
    }

    private static string ReportPendingRefreshState()
    {
        long startedUtcTicks = ParseSessionLong(
            PendingRefreshStartedUtcTicksSessionStateKey,
            DateTime.UtcNow.Ticks);
        double elapsedSeconds = Math.Max(
            0d,
            TimeSpan.FromTicks(DateTime.UtcNow.Ticks - startedUtcTicks).TotalSeconds);
        return string.Format(
            CultureInfo.InvariantCulture,
            "pendingRefresh=true, pendingRefreshLabel={0}, " +
            "pendingRefreshElapsedSeconds={1:F3}, pendingRefreshCompilationStarted={2}, " +
            "pendingRefreshCompilationFinished={3}, pendingRefreshGeneration={4}->{5}, " +
            "pendingRefreshStableUpdates={6}",
            SessionState.GetString(PendingRefreshLabelSessionStateKey, "refresh"),
            elapsedSeconds,
            SessionState.GetInt(PendingRefreshCompilationStartedSessionStateKey, 0),
            SessionState.GetInt(PendingRefreshCompilationFinishedSessionStateKey, 0),
            SessionState.GetInt(
                PendingRefreshGenerationSessionStateKey,
                s_DomainReloadGeneration),
            s_DomainReloadGeneration,
            SessionState.GetInt(PendingRefreshStableUpdatesSessionStateKey, 0));
    }

    private static void OnRefreshCompilationStarted(object _)
    {
        if (!HasPendingRefreshRequest())
        {
            return;
        }
        int count = SessionState.GetInt(
            PendingRefreshCompilationStartedSessionStateKey,
            0);
        SessionState.SetInt(PendingRefreshCompilationStartedSessionStateKey, count + 1);
        SessionState.SetInt(PendingRefreshStableUpdatesSessionStateKey, 0);
    }

    private static void OnRefreshCompilationFinished(object _)
    {
        if (!HasPendingRefreshRequest())
        {
            return;
        }
        int count = SessionState.GetInt(
            PendingRefreshCompilationFinishedSessionStateKey,
            0);
        SessionState.SetInt(PendingRefreshCompilationFinishedSessionStateKey, count + 1);
        SessionState.SetInt(PendingRefreshStableUpdatesSessionStateKey, 0);
    }

    /// <summary>
    /// コンパイルなしRefreshは安定updateを、スクリプト変更時は新しいDomain generationを確認してから
    /// PowerShellへ最終応答します。
    /// </summary>
    private static void ContinuePendingRefreshRequest()
    {
        string requestId = SessionState.GetString(
            PendingRefreshRequestIdSessionStateKey,
            string.Empty);
        if (string.IsNullOrEmpty(requestId))
        {
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            SessionState.SetInt(PendingRefreshStableUpdatesSessionStateKey, 0);
            return;
        }

        long startedUtcTicks = ParseSessionLong(
            PendingRefreshStartedUtcTicksSessionStateKey,
            DateTime.UtcNow.Ticks);
        double elapsedSeconds = Math.Max(
            0d,
            TimeSpan.FromTicks(DateTime.UtcNow.Ticks - startedUtcTicks).TotalSeconds);
        int compilationStarted = SessionState.GetInt(
            PendingRefreshCompilationStartedSessionStateKey,
            0);
        int compilationFinished = SessionState.GetInt(
            PendingRefreshCompilationFinishedSessionStateKey,
            0);
        int startGeneration = SessionState.GetInt(
            PendingRefreshGenerationSessionStateKey,
            s_DomainReloadGeneration);
        int assetRefreshCount = SessionState.GetInt(
            PendingRefreshAssetRefreshCountSessionStateKey,
            0);
        bool domainReloaded = s_DomainReloadGeneration > startGeneration;
        int observedCompilationStarted=Math.Max(compilationStarted,domainReloaded?1:0);

        if (HasPendingRefreshTimedOut(elapsedSeconds))
        {
            CompletePendingRefresh(
                requestId,
                false,
                "Refresh completion was not observed before the timeout.",
                elapsedSeconds,
                observedCompilationStarted,
                compilationFinished,
                startGeneration,
                assetRefreshCount);
            return;
        }

        if (observedCompilationStarted > 1)
        {
            CompletePendingRefresh(
                requestId,
                false,
                "A single edit batch started multiple script compilations.",
                elapsedSeconds,
                observedCompilationStarted,
                compilationFinished,
                startGeneration,
                assetRefreshCount);
            return;
        }
        if (EditorUtility.scriptCompilationFailed && observedCompilationStarted > 0)
        {
            CompletePendingRefresh(
                requestId,
                false,
                "Script compilation failed; inspect the latest error CS diagnostics.",
                elapsedSeconds,
                observedCompilationStarted,
                compilationFinished,
                startGeneration,
                assetRefreshCount);
            return;
        }
        if (observedCompilationStarted > 0 && !domainReloaded)
        {
            // 成功コンパイルはDomain Reload後にのみ完了扱いにします。
            return;
        }
        if (observedCompilationStarted == 0 && elapsedSeconds < 1.5d)
        {
            // Refresh直後の遅延コンパイル検出窓を確保します。
            return;
        }

        int stableUpdates = SessionState.GetInt(
            PendingRefreshStableUpdatesSessionStateKey,
            0) + 1;
        SessionState.SetInt(PendingRefreshStableUpdatesSessionStateKey, stableUpdates);
        if (stableUpdates < 2)
        {
            return;
        }

        string label = SessionState.GetString(
            PendingRefreshLabelSessionStateKey,
            "refresh");
        string summary = observedCompilationStarted == 0
            ? label + " completed without script changes."
            : label + " completed after Domain Reload.";
        CompletePendingRefresh(
            requestId,
            true,
            summary,
            elapsedSeconds,
            observedCompilationStarted,
            Math.Max(compilationFinished, domainReloaded ? 1 : 0),
            startGeneration,
            assetRefreshCount);
    }

    private static bool HasPendingRefreshTimedOut(double elapsedSeconds)
    {
        return elapsedSeconds >= PendingRefreshCompletionTimeoutSeconds;
    }

    private static void CompletePendingRefresh(
        string requestId,
        bool succeeded,
        string summary,
        double elapsedSeconds,
        int compilationStarted,
        int compilationFinished,
        int startGeneration,
        int assetRefreshCount)
    {
        string telemetry = string.Format(
            CultureInfo.InvariantCulture,
            "{0} assetRefreshes={1}, compilationRequests={2}, tundraCompletions={3}, " +
            "domainReloadGeneration={4}->{5}, elapsedSeconds={6:F3}",
            summary,
            assetRefreshCount,
            compilationStarted,
            compilationFinished,
            startGeneration,
            s_DomainReloadGeneration,
            elapsedSeconds);
        ClearPendingRefreshRequest();
        WriteResponse(requestId, succeeded, telemetry);
    }

    private static long ParseSessionLong(string key, long fallback)
    {
        return long.TryParse(
            SessionState.GetString(key, string.Empty),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out long value)
            ? value
            : fallback;
    }

    private static void ClearPendingRefreshRequest()
    {
        SessionState.SetString(PendingRefreshRequestIdSessionStateKey, string.Empty);
        SessionState.SetString(PendingRefreshLabelSessionStateKey, string.Empty);
        SessionState.SetString(PendingRefreshStartedUtcTicksSessionStateKey, string.Empty);
        SessionState.SetInt(PendingRefreshGenerationSessionStateKey, 0);
        SessionState.SetInt(PendingRefreshCompilationStartedSessionStateKey, 0);
        SessionState.SetInt(PendingRefreshCompilationFinishedSessionStateKey, 0);
        SessionState.SetInt(PendingRefreshStableUpdatesSessionStateKey, 0);
        SessionState.SetInt(PendingRefreshAssetRefreshCountSessionStateKey, 0);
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

    /// <summary>標準の選択枠の設定を直接切り替えます。製品は使わず、見え方の切り分けだけに使います。</summary>
    private static string SetNativeSelectionOutlineForProbe(bool visible)
    {
        System.Reflection.PropertyInfo setting = typeof(SceneView).Assembly
            .GetType("UnityEditor.AnnotationUtility")
            ?.GetProperty("showSelectionOutline",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        setting?.SetValue(null, visible);
        SceneView.RepaintAll();
        return "dots-radial-outline-probe: requested=" + (visible ? 1 : 0) +
               ", applied=" + (setting != null ? 1 : 0);
    }

    /// <summary>URP Litだけを対象にsidecarを再生成します。全体BRP検証は実行しません。</summary>
    private static string GenerateRadialLitSidecar(bool userProfile = false)
    {
        const string path = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        string generated = OmniShaderGenerator.Generate(path);
        if (string.IsNullOrEmpty(generated))
        {
            throw new InvalidOperationException("URP Lit shader generation returned no output.");
        }

        return "URP Lit radial shader generated: " + generated;
    }

    private static string CaptureRadialShaderGoldens()
    {
        OmniRadialGoldenUpdater.CaptureCurrentGoldens();
        return "Radial shader goldens captured from the current patcher.";
    }
    private static string GenerateRadialShaders()
    {
        (int generated, int skipped, System.Collections.Generic.List<string> failed) =
            OmniSrpShaderBatchGenerator.GenerateAll();
        if (failed.Count > 0)
        {
            throw new InvalidOperationException(
                $"Standard URP Radial shader generation failed={failed.Count}:" +
                Environment.NewLine + string.Join(Environment.NewLine, failed));
        }

        return $"Standard URP Radial shaders generated={generated}, skipped={skipped}, failed=0";
    }

    /// <summary>
    /// 既に生成物を持つShaderのうち、現在のパッチャと食い違うものだけを更新します。
    /// GenerateAllの入力に非URP Shaderが混在してFail Closedした場合でも、既存の有効な
    /// Radial生成物を古いまま残さないための限定経路です。
    /// </summary>
    private static string GenerateStaleRadialShaders()
    {
        (int generated, int skipped, System.Collections.Generic.List<string> failed) =
            OmniSrpShaderBatchGenerator.GenerateStaleExisting();
        if (failed.Count > 0)
        {
            throw new InvalidOperationException(
                $"Stale Radial shader generation failed={failed.Count}:" +
                Environment.NewLine + string.Join(Environment.NewLine, failed));
        }

        return $"Stale Radial shaders: generated={generated}, skipped={skipped}, failed=0";
    }

    /// <summary>Scene Mesh BRG用Material sidecarとManifestを生成します。</summary>
    private static string GenerateSceneBrgSidecars()
    {
        RadialSceneBrgEditorIntegration.GenerateSidecars();
        if (!RadialSceneBrgEditorIntegration.TryValidateManifest(out string reason))
            throw new InvalidOperationException(reason);
        return "Scene BRG sidecars generated and validated.";
    }

    /// <summary>現在SceneのPlay Mode開始を要求します。</summary>
    private static string EnterPlayMode()
    {
        if (EditorApplication.isPlaying)
            return "Editor is already in Play Mode.";
        EditorApplication.isPlaying = true;
        return "Play Mode requested.";
    }

    /// <summary>
    /// Animator が material property を書く ControlPanel の MeshRenderer を明示的に
    /// Native Radial 経路へ残します。外部 MPB を持つ一個の Renderer が Scene BRG 全体を
    /// Fail Closed させる構成を、AnimationClip の実 binding から修復します。
    /// </summary>
    private static string RepairTerminalControlPanelBrgExclusions()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException("Exit Play Mode before repairing the prefab.");
        }

        const string prefabPath =
            "Assets/Scenes/Terminal/Art/Props/Prefabs/ControlPanel_Prefab.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var targets = new HashSet<GameObject>();
            foreach (Animator animator in root.GetComponentsInChildren<Animator>(true))
            {
                RuntimeAnimatorController controller = animator.runtimeAnimatorController;
                if (controller == null)
                {
                    continue;
                }

                foreach (AnimationClip clip in controller.animationClips)
                {
                    foreach (EditorCurveBinding binding in
                             AnimationUtility.GetCurveBindings(clip))
                    {
                        if (binding.type != typeof(MeshRenderer) ||
                            !binding.propertyName.StartsWith(
                                "material.", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        Transform target = string.IsNullOrEmpty(binding.path)
                            ? animator.transform
                            : animator.transform.Find(binding.path);
                        if (target != null && target.TryGetComponent(out MeshRenderer _))
                        {
                            targets.Add(target.gameObject);
                        }
                    }
                }
            }

            int added = 0;
            foreach (GameObject target in targets)
            {
                if (target.GetComponent<RadialSceneBatchRendererExclusion>() != null)
                {
                    continue;
                }

                target.AddComponent<RadialSceneBatchRendererExclusion>();
                added++;
            }

            if (targets.Count == 0)
            {
                throw new InvalidOperationException(
                    "No material-animated MeshRenderer binding was found in " + prefabPath);
            }

            if (added > 0 && !PrefabUtility.SaveAsPrefabAsset(root, prefabPath))
            {
                throw new IOException("Failed to save " + prefabPath);
            }

            AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
            return $"ControlPanel BRG exclusions: targets={targets.Count}, added={added}.";
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>Scene Mesh BRGバックエンドの現在状態を返します。</summary>
    /// <summary>Scene BRG を使っていない理由（停止理由、Forward による停止、作り直しの要求）を読み取り専用で返します。</summary>
    private static string ReportSceneBrgFailure()
    {
        Type serviceType = typeof(RadialSceneBatchRendererService);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        object forwardBlocked = serviceType.GetField("s_ForwardRenderingBlocked", flags)?.GetValue(null);
        object rebuildRequested = serviceType.GetField("s_RebuildRequested", flags)?.GetValue(null);
        object driver = serviceType.GetField("s_Driver", flags)?.GetValue(null);
        object pending = serviceType.GetField("s_EditorManifestPreparationPending", flags)?.GetValue(null);
        object manifest = serviceType.GetField("s_EditorManifest", flags)?.GetValue(null);
        return "active=" + RadialSceneBatchRendererService.IsActive +
               ", forwardBlocked=" + forwardBlocked +
               ", rebuildRequested=" + rebuildRequested +
               ", driver=" + (driver != null) +
               ", editorManifestPending=" + pending +
               ", editorManifest=" + (manifest != null) +
               ", mode=" + RadialBatchRendererRegistry.Mode +
               ", failure=" + RadialSceneBatchRendererService.LastFailureReason;
    }

    /// <summary>
    /// 計測専用のScene BRGカリング上書きを設定します（default / fail-open / plane）。
    /// 比較計測が終わったら必ずdefaultへ戻します。
    /// </summary>
    private static string SetBrgCullingDiagnostic(string modeText)
    {
        string enumName = modeText switch
        {
            "default" => "Default",
            "fail-open" => "ForceFailOpen",
            "plane" => "ForcePlaneCulling",
            _ => throw new ArgumentException(
                "set-brg-culling-diagnostic requires default, fail-open, or plane.", nameof(modeText)),
        };
        Type backendType = typeof(RadialSceneBatchRendererService).Assembly.GetType(
            "Omni.BatchRendering.RadialSceneBatchBackend", throwOnError: true);
        Type modeType = typeof(RadialSceneBatchRendererService).Assembly.GetType(
            "Omni.BatchRendering.RadialSceneCullingDiagnosticMode", throwOnError: true);
        PropertyInfo property = backendType.GetProperty(
            "CullingDiagnosticMode", BindingFlags.Static | BindingFlags.NonPublic) ??
            throw new MissingMemberException(backendType.FullName, "CullingDiagnosticMode");
        property.SetValue(null, Enum.Parse(modeType, enumName));
        SceneView.RepaintAll();
        return "BRG culling diagnostic mode=" + property.GetValue(null);
    }

    private static string ReportSceneBrgState()
    {
        RadialSceneBatchRendererService.EnsureInitialized();
        RadialSceneBatchRendererService.ProcessPendingChanges();
        Type serviceType = typeof(RadialSceneBatchRendererService);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        bool rebuildRequested = (bool)serviceType
            .GetField("s_RebuildRequested", flags).GetValue(null);
        bool shuttingDown = (bool)serviceType
            .GetField("s_ShuttingDown", flags).GetValue(null);
        object driver = serviceType.GetField("s_Driver", flags).GetValue(null);
        object backend = serviceType.GetField("s_Backend", flags).GetValue(null);
        const BindingFlags instanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        int culls = backend == null
            ? 0
            : (int)backend.GetType()
                .GetProperty("CullingInvocationCount", instanceFlags).GetValue(backend);
        int visible = backend == null
            ? 0
            : (int)backend.GetType()
                .GetProperty("LastVisibleCount", instanceFlags).GetValue(backend);
        int commands = backend == null
            ? 0
            : (int)backend.GetType()
                .GetProperty("LastCommandCount", instanceFlags).GetValue(backend);
        int logicalPoseResolutions = backend == null
            ? 0
            : (int)backend.GetType()
                .GetProperty("PoseResolutionCount", instanceFlags).GetValue(backend);
        object view = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("LastCullingViewType", instanceFlags).GetValue(backend);
        object sceneMask = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("FirstBatchSceneCullingMask", instanceFlags).GetValue(backend);
        object contextSceneMask = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("LastDrawRangeSceneCullingMask", instanceFlags).GetValue(backend);
        object radialMode = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("FirstResidentRadialMode", instanceFlags).GetValue(backend);
        object radialRelative = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("FirstResidentRadialRelative", instanceFlags).GetValue(backend);
        object radialExponents = backend == null
            ? "None"
            : backend.GetType()
                 .GetProperty("FirstResidentRadialExponents", instanceFlags).GetValue(backend);
        object registration = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("FirstBatchRegistrationDiagnostics", instanceFlags)
                .GetValue(backend);
        object cameraPacketSlots = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("CameraPacketSlotCount", instanceFlags)
                .GetValue(backend);
        object cameraBatchCount = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("CameraBatchCount", instanceFlags)
                .GetValue(backend);
        object cameraPacketOverflowCount = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("CameraPacketOverflowCount", instanceFlags)
                .GetValue(backend);
        object cameraPacketDiagnostics = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("CameraPacketDiagnostics", instanceFlags)
                .GetValue(backend);
        object cameraRelativeTransformDiagnostics = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("CameraRelativeTransformDiagnostics", instanceFlags)
                .GetValue(backend);
        object residentDiagnostics = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("ResidentDiagnostics", instanceFlags)
                .GetValue(backend);
        object lightmapDiagnostics = backend == null
            ? "None"
            : backend.GetType()
                .GetProperty("LightmapMaterialDiagnostics", instanceFlags)
                .GetValue(backend);
        Type radialSystem = Type.GetType("Omni.RadialGlobalRenderSystem, Radial.Runtime");
        object packet = radialSystem?
            .GetField("s_LastSharedCameraPacket", flags)?.GetValue(null);
        string packetState = packet == null
            ? "None"
            : packet.GetType().GetField("State", instanceFlags)?.GetValue(packet)?.ToString();
        string packetCurve = packet == null
            ? "None"
            : packet.GetType().GetField("Curve", instanceFlags)?.GetValue(packet)?.ToString();
        // Scene View単位の共有packetを、BRG投影ずれの失敗診断へそのまま残します。
        string packetEye = packet == null
            ? "None"
            : packet.GetType().GetField("EyeRelative", instanceFlags)?.GetValue(packet)?.ToString();
        string packetOrigin = packet == null
            ? "None"
            : packet.GetType().GetField("OriginRelative", instanceFlags)?.GetValue(packet)?.ToString();
        string packetViewRow0 = packet == null
            ? "None"
            : packet.GetType().GetField("ViewRow0", instanceFlags)?.GetValue(packet)?.ToString();
        string packetViewRow1 = packet == null
            ? "None"
            : packet.GetType().GetField("ViewRow1", instanceFlags)?.GetValue(packet)?.ToString();
        string packetViewRow2 = packet == null
            ? "None"
            : packet.GetType().GetField("ViewRow2", instanceFlags)?.GetValue(packet)?.ToString();
        object packetCameraValue = radialSystem?
            .GetField("s_LastSharedPacketCameraId", flags)?.GetValue(null);
        string packetCameraId = packetCameraValue is EntityId packetEntityId
            ? EntityId.ToULong(packetEntityId).ToString()
            : "None";
        bool manifestPreparationPending = (bool?)serviceType
            .GetField("s_EditorManifestPreparationPending", flags)?.GetValue(null) ?? false;
        SceneView sceneView = SceneView.lastActiveSceneView;
        Camera sceneCamera = sceneView != null ? sceneView.camera : null;
        string expectedSceneViewCameraId = sceneCamera != null
            ? EntityId.ToULong(sceneCamera.GetEntityId()).ToString()
            : "None";
        string viewIds = sceneView == null
            ? "None"
            : $"sceneView={EntityId.ToULong(sceneView.GetEntityId())}," +
              $"camera={EntityId.ToULong(sceneCamera != null ? sceneCamera.GetEntityId() : EntityId.None)}," +
              $"cameraGo={EntityId.ToULong(sceneCamera != null ? sceneCamera.gameObject.GetEntityId() : EntityId.None)}";
        var sceneViewIds = new StringBuilder();
        foreach (SceneView candidate in SceneView.sceneViews)
        {
            if (sceneViewIds.Length > 0) sceneViewIds.Append('|');
            Camera candidateCamera = candidate != null ? candidate.camera : null;
            sceneViewIds.Append(candidate != null
                    ? EntityId.ToULong(candidate.GetEntityId())
                    : 0UL)
                .Append('/')
                .Append(candidateCamera != null
                    ? EntityId.ToULong(candidateCamera.GetEntityId())
                    : 0UL)
                .Append('/')
                .Append(candidateCamera != null
                    ? EntityId.ToULong(candidateCamera.gameObject.GetEntityId())
                    : 0UL);
        }
        var cameraRing = new StringBuilder();
        var cameraPacketRing = new StringBuilder();
        var cameraInventory = new StringBuilder();
        Camera[] loadedCameras = Resources.FindObjectsOfTypeAll<Camera>();
        foreach (Camera candidate in loadedCameras)
        {
            if (candidate == null || candidate.gameObject == null)
            {
                continue;
            }

            if (cameraInventory.Length > 0)
            {
                cameraInventory.Append('|');
            }

            cameraInventory.Append(candidate.name)
                .Append('@')
                .Append(EntityId.ToULong(candidate.GetEntityId()))
                .Append("/type:")
                .Append(candidate.cameraType)
                .Append("/enabled:")
                .Append(candidate.enabled)
                .Append("/active:")
                .Append(candidate.gameObject.activeInHierarchy)
                .Append("/scene:")
                .Append(candidate.gameObject.scene.name)
                .Append("/target:")
                .Append(candidate.targetTexture != null ? candidate.targetTexture.name : "<screen>");
        }
        if (backend != null)
        {
            long[] ringIds = (long[])backend.GetType()
                .GetField("m_CameraDiagnosticViewIds", instanceFlags).GetValue(backend);
            long[] ringBatchIds = (long[])backend.GetType()
                .GetField("m_CameraDiagnosticBatchIds", instanceFlags).GetValue(backend);
            int[] ringVersions = (int[])backend.GetType()
                .GetField("m_CameraDiagnosticVersions", instanceFlags).GetValue(backend);
            for (int index = 0; index < ringIds.Length; index++)
            {
                if (ringVersions[index] == 0) continue;
                if (cameraRing.Length > 0) cameraRing.Append('|');
                cameraRing.Append(unchecked((ulong)ringIds[index]))
                    .Append('@').Append(ringVersions[index])
                    .Append('#').Append(unchecked((ulong)ringBatchIds[index]));
            }

            long[] packetViewIds = (long[])backend.GetType()
                .GetField("m_CameraPacketSlotViewIds", instanceFlags).GetValue(backend);
            for (int index = 0; index < packetViewIds.Length; index++)
            {
                ulong packetViewId = unchecked((ulong)packetViewIds[index]);
                if (packetViewId == 0UL) continue;
                if (cameraPacketRing.Length > 0) cameraPacketRing.Append('|');
                cameraPacketRing.Append(index).Append(':').Append(packetViewId);
            }
        }
        return $"mode={RadialBatchRendererRegistry.Mode}, " +
               $"state={RadialSceneBatchRendererService.BackendState}, " +
               $"active={RadialSceneBatchRendererService.IsActive}, " +
               $"residents={RadialSceneBatchRendererService.ResidentInstanceCount}, " +
               $"culls={culls}, visible={visible}, commands={commands}, view={view}, " +
               $"logicalPoseResolutions={logicalPoseResolutions}, " +
               $"sceneMask={sceneMask}, contextSceneMask={contextSceneMask}, " +
               $"radialMode={radialMode}, " +
               $"radialRelative={radialRelative}, radialExponents={radialExponents}, " +
               $"registration={registration}, " +
                $"residentsDetail={residentDiagnostics}, " +
                $"lightmaps={lightmapDiagnostics}, " +
                $"cameraPacketSlots={cameraPacketSlots}, cameraBatchCount={cameraBatchCount}, " +
                $"cameraPacketOverflow={cameraPacketOverflowCount}, " +
                $"cameraPacketDiagnostics={cameraPacketDiagnostics}, " +
                $"cameraRelativeTransformDiagnostics={cameraRelativeTransformDiagnostics}, " +
                $"srpBatcher={UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching}, " +
               $"bufferTarget={UnityEngine.Rendering.BatchRendererGroup.BufferTarget}, " +
               $"brgStripping={GetEditorBrgStrippingMode()}, " +
               $"registered={RadialBatchRendererRegistry.RegisteredRendererCount}, " +
               $"manifestPreparationPending={manifestPreparationPending}, " +
               $"packetState={packetState}, packetCurve={packetCurve}, packetEye={packetEye}, " +
               $"packetOrigin={packetOrigin}, packetViewRow0={packetViewRow0}, " +
               $"packetViewRow1={packetViewRow1}, packetViewRow2={packetViewRow2}, " +
               $"packetCameraId={packetCameraId}, expectedSceneViewCameraId={expectedSceneViewCameraId}, " +
               $"packetCameraMatchesSceneView={string.Equals(packetCameraId, expectedSceneViewCameraId, StringComparison.Ordinal)}, " +
               $"viewIds={viewIds}, " +
               $"sceneViews={sceneViewIds}, cameraRing={cameraRing}, " +
               $"cameraPacketRing={cameraPacketRing}, cameraInventory={cameraInventory}, " +
               $"driver={driver != null}, rebuildPending={rebuildRequested}, " +
               $"shuttingDown={shuttingDown}, " +
               $"failure={RadialSceneBatchRendererService.LastFailureReason}";
    }

    /// <summary>
    /// Omni ManagerのScene BRGタブと同じ準備状態を、生成や再構築を起こさずに読み取ります。
    /// </summary>
    /// <summary>案内の「Omni Managerで場所を示す」と同じく、Omni Managerを開いて対数レンダリングのラジオを示します。</summary>
    private static string ShowLogarithmicGuideHighlight()
    {
        OmniManagerWindow.OpenAndHighlight(OmniManagerWindow.GuideLogarithmicRendering);
        return "Omni Manager opened with the logarithmic rendering guide highlight.";
    }

    private static string ReportSceneBrgPreparationStatus()
    {
        RadialSceneBrgPreparationReport report =
            RadialSceneBrgEditorIntegration.LastPreparationReport;
        var builder = new StringBuilder();
        builder.Append("readiness=").Append(RadialSceneBrgEditorIntegration.CurrentReadiness)
            .Append("; backend=").Append(RadialBatchRendererRegistry.Mode)
            .Append("; preparing=").Append(RadialSceneBrgEditorIntegration.IsPreparationInProgress)
            .Append("; manualPending=")
            .Append(RadialSceneBrgEditorIntegration.IsManualRequestPending)
            .Append("; serviceState=").Append(RadialSceneBatchRendererService.BackendState)
            .Append("; residents=").Append(RadialSceneBatchRendererService.ResidentInstanceCount);
        if (report == null)
        {
            builder.Append("; report=<none>");
        }
        else
        {
            builder.Append("; report=#").Append(report.Sequence)
                .Append(" trigger=").Append(report.Trigger)
                .Append(" scope=").Append(report.Scope)
                .Append(" backendAtRun=").Append(report.BackendMode)
                .Append(" required=").Append(report.RequiredMaterials)
                .Append(" updated=").Append(report.UpdatedSidecars)
                .Append(" scenes=[").Append(string.Join(", ", report.Scenes)).Append(']')
                .Append(" failure=");
            if (report.Failure == null)
            {
                builder.Append("<none>");
            }
            else
            {
                builder.Append(report.Failure);
            }
        }

        RadialSceneBrgPreparationReport build =
            RadialSceneBrgEditorIntegration.LastBuildScenesReport;
        builder.Append("; buildReport=");
        if (build == null)
        {
            builder.Append("<none>");
        }
        else
        {
            builder.Append($"#{build.Sequence} succeeded={build.Succeeded} " +
                $"updated={build.UpdatedSidecars}");
        }

        return builder.ToString();
    }

    /// <summary>
    /// Play中だけ、RadialCameraを持つCameraへRadialCameraToggleを付けます。Play終了でUnityが
    /// Sceneを元に戻すため、検証用Sceneを保存・汚染しません。実入力がボタンへ届いたかを
    /// radial-camera-toggle-stateで確かめられるよう、Panelが受けたPointer操作を記録します。
    /// </summary>
    /// <summary>
    /// Play中にRadialCameraの無いCameraへRadialCameraを付けます。RadialCameraの無いSceneで
    /// Radial投影を要求しない基準のまま有効にしたScene BRGが、その場で止まるかを確かめるために使います。
    /// </summary>
    private static string AddRadialCameraInPlayMode()
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException("play-add-radial-camera requires Play Mode.");
        }

        Camera camera = Camera.main;
        if (camera == null)
        {
            throw new InvalidOperationException("No main Camera was found.");
        }

        bool existed = camera.TryGetComponent(out Omni.RadialCamera _);
        Omni.RadialCamera.GetOrAdd(camera);
        return "camera=" + camera.name + ", added=" + (!existed) + "; " + ReportSceneBrgPreparationStatus();
    }

    private static string AttachRadialCameraToggleInPlayMode()
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "play-attach-radial-camera-toggle requires Play Mode.");
        }

        int attached = 0;
        s_RadialCameraTogglePointerLog = "";
        var toggleTargets = new System.Collections.Generic.List<Omni.RadialCamera>();
        Omni.RadialCamera.FindAll(toggleTargets);
        foreach (Omni.RadialCamera radial in toggleTargets)
        {
            if (radial.GetComponent<Camera>() == null ||
                radial.GetComponent<Omni.RadialCameraToggle>() != null)
            {
                continue;
            }

            radial.gameObject.AddComponent<Omni.RadialCameraToggle>();
            UnityEngine.UIElements.UIDocument document = FindRadialCameraToggleDocument(radial.transform);
            if (document != null)
            {
                document.rootVisualElement.RegisterCallback<UnityEngine.UIElements.PointerDownEvent>(
                    e => s_RadialCameraTogglePointerLog += " down->" +
                         (e.target as UnityEngine.UIElements.VisualElement)?.name,
                    UnityEngine.UIElements.TrickleDown.TrickleDown);
                document.rootVisualElement.RegisterCallback<UnityEngine.UIElements.ClickEvent>(
                    e => s_RadialCameraTogglePointerLog += " click",
                    UnityEngine.UIElements.TrickleDown.TrickleDown);
            }

            attached++;
        }

        return "attached=" + attached + "; " + ReportRadialCameraToggleState();
    }

    private static string s_RadialCameraTogglePointerLog = "";

    /// <summary>
    /// RadialCameraToggleとRadialCameraの状態、Panelが受けたPointer操作、およびボタン中心で
    /// 各UIDocumentのPanelが拾う要素を読み取り専用で返します。
    /// </summary>
    private static string ReportRadialCameraToggleState()
    {
        var builder = new StringBuilder();
        builder.Append("playing=").Append(EditorApplication.isPlaying)
            .Append(" focusedWindow=").Append(EditorWindow.focusedWindow != null
                ? EditorWindow.focusedWindow.GetType().Name
                : "null")
            .Append(" pointerLog=[").Append(s_RadialCameraTogglePointerLog).Append(']');

        // 実行時UIはDontSaveのためFindObjectsByTypeに現れません。Toggleの子から直接読みます。
        var documents = new List<UnityEngine.UIElements.UIDocument>(
            UnityEngine.Object.FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsInactive.Exclude));
        foreach (Omni.RadialCameraToggle toggle in
                 UnityEngine.Object.FindObjectsByType<Omni.RadialCameraToggle>(FindObjectsInactive.Include))
        {
            UnityEngine.UIElements.UIDocument own = FindRadialCameraToggleDocument(toggle.transform);
            UnityEngine.Object theme = new SerializedObject(toggle).FindProperty("m_Theme").objectReferenceValue;
            builder.Append("; camera=").Append(toggle.name)
                .Append(" radialEnabled=").Append(toggle.RadialEnabled)
                .Append(" hasTarget=").Append(toggle.Target != null)
                .Append(" buttonUi=").Append(own != null)
                .Append(" theme=").Append(theme != null ? theme.name : "null");
            if (own == null || own.rootVisualElement == null)
            {
                continue;
            }

            documents.Add(own);
            UnityEngine.UIElements.VisualElement button =
                UnityEngine.UIElements.UQueryExtensions.Q(own.rootVisualElement, "omni-radial-camera-toggle");
            if (button == null)
            {
                continue;
            }

            Vector2 center = button.worldBound.center;
            builder.Append(" buttonBound=").Append(button.worldBound);
            foreach (UnityEngine.UIElements.UIDocument document in documents)
            {
                UnityEngine.UIElements.VisualElement picked = document.rootVisualElement?.panel?.Pick(center);
                builder.Append("; doc=").Append(document.name)
                    .Append(" order=").Append(document.panelSettings != null
                        ? document.panelSettings.sortingOrder.ToString(CultureInfo.InvariantCulture)
                        : "none")
                    .Append(" picked=").Append(picked != null ? picked.name : "null");
            }
        }

        return builder.ToString();
    }

    private static UnityEngine.UIElements.UIDocument FindRadialCameraToggleDocument(Transform owner)
    {
        Transform child = owner.Find("Omni Radial Camera Toggle UI");
        if (child != null && child.TryGetComponent(out UnityEngine.UIElements.UIDocument document))
        {
            return document;
        }

        return null;
    }

    /// <summary>
    /// 検証用にScene assetを開きます。Single指定では、未保存の変更を失わないよう
    /// dirtyなSceneがあれば開かずに失敗します。
    /// </summary>
    private static string OpenSceneForVerification(string scenePath, bool additive)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException("Scene open requires Edit Mode.");
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
        {
            throw new ArgumentException("Scene asset was not found: " + scenePath);
        }

        if (!additive)
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loaded = SceneManager.GetSceneAt(index);
                if (loaded.isDirty)
                {
                    throw new InvalidOperationException(
                        "A loaded Scene has unsaved changes: " + DescribeSceneLabel(loaded));
                }
            }
        }

        OpenSceneMode mode = OpenSceneMode.Single;
        string modeLabel = "single";
        if (additive)
        {
            mode = OpenSceneMode.Additive;
            modeLabel = "additive";
        }

        Scene scene = EditorSceneManager.OpenScene(scenePath, mode);
        var labels = new List<string>();
        for (int index = 0; index < SceneManager.sceneCount; index++)
        {
            labels.Add(DescribeSceneLabel(SceneManager.GetSceneAt(index)));
        }

        return $"Opened {scene.path} ({modeLabel}); " +
            "loaded=[" + string.Join(", ", labels) + "]";
    }

    /// <summary>
    /// 読み込み済みSceneの"Floor"という名前のMeshRendererのMeshを、同じ大きさで200×200に細かく分けた
    /// 一時Meshへ替えます（Sceneは保存しない。調べた後はdiscard-active-scene-changesで戻す）。
    /// 巨大な三角形が対数描画の深度を狂わせているかを切り分ける診断です。
    /// </summary>
    private static string SubdivideFloorPlanes()
    {
        const int cells = 200;
        var replaced = new List<string>();
        foreach (MeshFilter filter in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
        {
            if (filter == null || filter.name != "Floor" || filter.sharedMesh == null)
            {
                continue;
            }

            Bounds bounds = filter.sharedMesh.bounds;
            var vertices = new Vector3[(cells + 1) * (cells + 1)];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            for (int z = 0; z <= cells; z++)
            {
                for (int x = 0; x <= cells; x++)
                {
                    int index = z * (cells + 1) + x;
                    float u = x / (float)cells;
                    float v = z / (float)cells;
                    vertices[index] = new Vector3(
                        Mathf.Lerp(bounds.min.x, bounds.max.x, u), bounds.center.y, Mathf.Lerp(bounds.min.z, bounds.max.z, v));
                    normals[index] = Vector3.up;
                    uvs[index] = new Vector2(u, v);
                }
            }

            var triangles = new int[cells * cells * 6];
            int t = 0;
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int i0 = z * (cells + 1) + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + cells + 1;
                    int i3 = i2 + 1;
                    triangles[t++] = i0; triangles[t++] = i2; triangles[t++] = i1;
                    triangles[t++] = i1; triangles[t++] = i2; triangles[t++] = i3;
                }
            }

            var mesh = new Mesh { name = "FloorSubdivided(Omni diagnostic)", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            filter.sharedMesh = mesh;
            replaced.Add(filter.gameObject.scene.name + "/" + filter.name);
        }

        SceneView.RepaintAll();
        return "subdivided=[" + string.Join(", ", replaced) + "]";
    }

    /// <summary>読み込み済みのSceneのパスを返します（自動化の途中で利用者が別のSceneを開いていないかの確認用）。</summary>
    private static string ReportLoadedScenes()
    {
        var labels = new List<string>();
        for (int index = 0; index < SceneManager.sceneCount; index++)
        {
            Scene scene = SceneManager.GetSceneAt(index);
            if (scene.isLoaded)
            {
                labels.Add(DescribeSceneLabel(scene));
            }
        }

        return "loaded=[" + string.Join(", ", labels) + "]";
    }

    /// <summary>
    /// 元を失ったAssets/Radial生成物のプロジェクト全体の判定結果を返します。何も変更しません。
    /// </summary>
    private static string ReportRadialOrphanSweep()
    {
        Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.Plan plan =
            Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.CollectPlan();
        var lines = new List<string>
        {
            "delete=" + plan.Count(Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.Decision.Delete) +
            " keptReferenced=" +
            plan.Count(Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.Decision.KeptReferenced) +
            " unverifiable=" +
            plan.Count(Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.Decision.Unverifiable) +
            " manifestEntries=" + plan.ManifestEntriesToRemove.Count +
            " skip=" + (plan.SkipReason ?? "none"),
        };
        foreach (Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.Item item in plan.Items)
        {
            lines.Add(item.Decision + " " + item.Kind + " " + item.Path + " | " + item.Reason +
                      (item.Referrers.Count > 0 ? " <- " + string.Join(", ", item.Referrers) : string.Empty));
        }

        foreach (string path in plan.ManifestEntriesToRemove)
        {
            lines.Add("ManifestEntry " + path);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string DescribeSceneLabel(Scene scene)
    {
        if (string.IsNullOrEmpty(scene.path))
        {
            return scene.name;
        }

        return scene.path;
    }

    private static string SetSceneBrgMode(RadialSceneBatchBackendMode mode)
    {
        RadialBatchRendererRegistry.Mode = mode;
        RadialSceneBatchRendererService.RequestRebuild();
        RadialSceneBatchRendererService.ProcessPendingChanges();
        SceneView.RepaintAll();
        return "Scene BRG mode=" + mode;
    }

    /// <summary>
    /// 名前で指定したRendererについて、Scene BRGのresident buffer（行列・法線行列・SHなど）と、
    /// 同じ位置でUnityが通常Rendererへ渡すLight Probe補間値・ambient probeを並べて返します。
    /// BRGだけが暗い・黒いときに、環境光の入力の差を切り分けるための読み取り専用診断です。
    /// </summary>
    private static string ReportBrgResidentBuffer(string rendererName)
    {
        Type serviceType = typeof(RadialSceneBatchRendererService);
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
        object backend = serviceType.GetField("s_Backend", staticFlags)?.GetValue(null);
        string residentText = "<backend missing>";
        if (backend != null)
        {
            MethodInfo method = backend.GetType().GetMethod(
                "ResidentBufferDiagnosticsForRenderer",
                BindingFlags.Instance | BindingFlags.NonPublic);
            residentText = method == null ? "<diagnostic missing>" :
                (string)method.Invoke(backend, new object[] { rendererName });
        }

        var native = new StringBuilder();
        foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
        {
            if (renderer == null || renderer.name != rendererName)
            {
                continue;
            }

            UnityEngine.Rendering.SphericalHarmonicsL2 probe;
            LightProbes.GetInterpolatedProbe(renderer.bounds.center, renderer, out probe);
            UnityEngine.Rendering.SphericalHarmonicsL2 ambient = RenderSettings.ambientProbe;
            native.Append(" native[").Append(renderer.name).Append("] usage=").Append(renderer.lightProbeUsage)
                .Append(" probeL0=(").Append(probe[0, 0].ToString("F4")).Append(',')
                .Append(probe[1, 0].ToString("F4")).Append(',').Append(probe[2, 0].ToString("F4"))
                .Append(") ambientL0=(").Append(ambient[0, 0].ToString("F4")).Append(',')
                .Append(ambient[1, 0].ToString("F4")).Append(',').Append(ambient[2, 0].ToString("F4"))
                .Append(") lightProbes=").Append(LightmapSettings.lightProbes == null ? 0 : LightmapSettings.lightProbes.count)
                .Append(" ambientMode=").Append(RenderSettings.ambientMode)
                .Append(" ambientIntensity=").Append(RenderSettings.ambientIntensity.ToString("F3"));
            break;
        }

        return "brg-resident-buffer: " + residentText + " |" + native;
    }

    /// <summary>
    /// 名前に指定文字列を含むMeshRendererごとに、現在のworld／local Boundsと、Unityがそのboundsから選ぶ
    /// Reflection Probe（重み付き）を返します。Radialの保守Boundsが反射の選択を変えるかを切り分ける読み取り専用診断です。
    /// </summary>
    private static string ReportRendererProbes(string nameFilter)
    {
        var text = new StringBuilder("renderer-probes:");
        var probes = new List<UnityEngine.Rendering.ReflectionProbeBlendInfo>();
        foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
        {
            if (renderer == null || renderer.name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            renderer.GetClosestReflectionProbes(probes);
            text.Append(" [").Append(renderer.name).Append(" usage=").Append(renderer.reflectionProbeUsage)
                .Append(" bounds=").Append(renderer.bounds.center.ToString("F2")).Append('/')
                .Append(renderer.bounds.extents.ToString("F2"))
                .Append(" local=").Append(renderer.localBounds.center.ToString("F2")).Append('/')
                .Append(renderer.localBounds.extents.ToString("F2"))
                .Append(" probes=");
            foreach (UnityEngine.Rendering.ReflectionProbeBlendInfo info in probes)
            {
                text.Append(info.probe == null ? "<null>" : info.probe.name).Append(':')
                    .Append(info.weight.ToString("F2")).Append(',');
            }

            text.Append(']');
        }

        return text.ToString();
    }

    private static string ReportTerminalShadowBallBufferState()
    {
        Type serviceType = typeof(RadialSceneBatchRendererService);
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
        object backend = serviceType.GetField("s_Backend", staticFlags)?.GetValue(null);
        if (backend == null)
        {
            return "terminal-shadow-ball-buffer-state: backend=<missing>";
        }

        MethodInfo method = backend.GetType().GetMethod(
            "ResidentBufferDiagnosticsForRenderer",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (method == null)
        {
            return "terminal-shadow-ball-buffer-state: diagnostic=<missing>";
        }

        object result = method.Invoke(backend, new object[] { "Ball_Part" });
        return "terminal-shadow-ball-buffer-state: " + result;
    }

    private static string ReportTerminalShadowState()
    {
        Scene scene = SceneManager.GetActiveScene();
        var lights = new List<string>();
        var renderers = new List<string>();
        RadialBrgMaterialManifest manifest =
            AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(
                "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
            {
                lights.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}:type={1},enabled={2},active={3},shadows={4},strength={5:R}," +
                    "intensity={6:R},cullingMask={7},renderingLayerMask={8}",
                    BuildTerminalShadowHierarchyPath(light.transform),
                    light.type,
                    light.enabled,
                    light.gameObject.activeInHierarchy,
                    light.shadows,
                    light.shadowStrength,
                    light.intensity,
                    light.cullingMask,
                    light.renderingLayerMask));
            }

            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!IsTerminalShadowDiagnosticRenderer(renderer.name))
                {
                    continue;
                }

                var materials = new StringBuilder();
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (materials.Length > 0)
                    {
                        materials.Append(',');
                    }

                    if (material == null)
                    {
                        materials.Append("<null>");
                        continue;
                    }

                    Shader shader = material.shader;
                    materials.Append(material.name)
                        .Append("/asset:").Append(AssetDatabase.GetAssetPath(material))
                        .Append("/shader:").Append(shader != null ? shader.name : "<null>")
                        .Append("/shaderAsset:")
                        .Append(shader != null ? AssetDatabase.GetAssetPath(shader) : string.Empty)
                        .Append("/passes:").Append(material.passCount)
                        .Append("/shadowPass:").Append(material.FindPass("ShadowCaster"))
                        .Append("/shadowEnabled:")
                        .Append(material.GetShaderPassEnabled("ShadowCaster"));

                    if (manifest != null &&
                        manifest.TryResolve(material, out Material sidecar, out string hash))
                    {
                        Shader sidecarShader = sidecar.shader;
                        materials.Append("/brg:").Append(AssetDatabase.GetAssetPath(sidecar))
                            .Append("/brgHash:").Append(hash)
                            .Append("/brgShader:")
                            .Append(sidecarShader != null ? sidecarShader.name : "<null>")
                            .Append("/brgShaderAsset:")
                            .Append(sidecarShader != null
                                ? AssetDatabase.GetAssetPath(sidecarShader)
                                : string.Empty)
                            .Append("/brgPasses:").Append(sidecar.passCount)
                            .Append("/brgShadowPass:").Append(sidecar.FindPass("ShadowCaster"))
                            .Append("/brgShadowEnabled:")
                            .Append(sidecar.GetShaderPassEnabled("ShadowCaster"));
                    }
                    else
                    {
                        materials.Append("/brg:<unresolved>");
                    }
                }

                renderers.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}:enabled={1},active={2},forceOff={3},cast={4},receive={5}," +
                    "layerMask={6},sceneMask={7},boundsCenter={8},materials=[{9}]",
                    BuildTerminalShadowHierarchyPath(renderer.transform),
                    renderer.enabled,
                    renderer.gameObject.activeInHierarchy,
                    renderer.forceRenderingOff,
                    renderer.shadowCastingMode,
                    renderer.receiveShadows,
                    renderer.renderingLayerMask,
                    renderer.gameObject.sceneCullingMask,
                    renderer.bounds.center,
                    materials));
            }
        }

        return $"terminal-shadow-state: scene={scene.path}, " +
               $"brgMode={RadialBatchRendererRegistry.Mode}, " +
               $"brgActive={RadialSceneBatchRendererService.IsActive}, " +
               $"lightCulls={RadialSceneBatchRendererService.LightCullingInvocationCount}, " +
               $"lastLightPacketSlot={RadialSceneBatchRendererService.LastLightCameraPacketSlot}, " +
               $"lastLightBatchId={RadialSceneBatchRendererService.LastLightBatchId}, " +
               $"lights={lights.Count}[{string.Join("|", lights)}], " +
               $"renderers={renderers.Count}[{string.Join("|", renderers)}]";
    }

    private static string ReportTerminalBrgBlockerState()
    {
        string[] blockerNames =
        {
            "Screens",
            "ProjectionCone",
            "ControlPanelScrollingEffect",
        };
        var entries = new List<string>();
        foreach (MeshRenderer renderer in Resources.FindObjectsOfTypeAll<MeshRenderer>())
        {
            if (renderer == null || EditorUtility.IsPersistent(renderer) ||
                !blockerNames.Contains(renderer.name, StringComparer.Ordinal))
            {
                continue;
            }

            bool hasSelfExclusion = renderer.TryGetComponent(
                out RadialSceneBatchRendererExclusion selfExclusion);
            RadialSceneBatchRendererExclusion parentExclusion =
                renderer.GetComponentInParent<RadialSceneBatchRendererExclusion>(true);
            bool explicitlyRegistered =
                renderer.GetComponent("RadialBatchRendererLifecycleRelay") != null;
            UnityEngine.Object source = PrefabUtility.GetCorrespondingObjectFromSource(renderer);
            string materials = string.Join(",", renderer.sharedMaterials.Select(material =>
                material == null
                    ? "<null>"
                    : $"{material.name}@{AssetDatabase.GetAssetPath(material)}"));
            entries.Add(
                $"scene={renderer.gameObject.scene.path}/{renderer.gameObject.scene.name}," +
                $"path={BuildTerminalShadowHierarchyPath(renderer.transform)}," +
                $"enabled={renderer.enabled},active={renderer.gameObject.activeInHierarchy}," +
                $"propertyBlock={renderer.HasPropertyBlock()}," +
                $"registered={explicitlyRegistered}," +
                $"selfExclusion={hasSelfExclusion}/{selfExclusion != null && selfExclusion.isActiveAndEnabled}," +
                $"parentExclusion={(parentExclusion != null ? BuildTerminalShadowHierarchyPath(parentExclusion.transform) : "<null>")}," +
                $"source={AssetDatabase.GetAssetPath(source)},materials=[{materials}]" );
        }

        return $"terminal-brg-blocker-state: count={entries.Count}[{string.Join("|", entries)}]";
    }

    private static string ReportTerminalShadowRouteDataState()
    {
        Type serviceType = typeof(RadialSceneBatchRendererService);
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
        object backend = serviceType.GetField("s_Backend", staticFlags)?.GetValue(null);
        MethodInfo residentDiagnostic = backend?.GetType().GetMethod(
            "ResidentBufferDiagnosticsForRenderer",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var entries = new List<string>();
        string[] targetPaths =
        {
            "Root/UnityMaterialBall/Ball/Ball_Part",
            "Root/MainRoom/Terminal_MainRoom/Floor",
            "Root/MainRoom/Terminal_MainRoom/MeshDecal_Floor Center Ring",
        };
        MeshRenderer[] renderers = Resources.FindObjectsOfTypeAll<MeshRenderer>();
        foreach (string targetPath in targetPaths)
        {
            MeshRenderer renderer = renderers.FirstOrDefault(candidate =>
                candidate != null &&
                candidate.gameObject.scene == SceneManager.GetActiveScene() &&
                string.Equals(
                    BuildTerminalShadowHierarchyPath(candidate.transform),
                    targetPath,
                    StringComparison.Ordinal));
            if (renderer == null)
            {
                entries.Add(targetPath + ":<missing>");
                continue;
            }

            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            Matrix4x4 matrix = renderer.localToWorldMatrix;
            string resident = "backend=<missing>";
            if (residentDiagnostic != null)
            {
                string originalName = renderer.name;
                string diagnosticName = "__TerminalShadowRouteData_" +
                    EntityId.ToULong(renderer.GetEntityId())
                        .ToString(CultureInfo.InvariantCulture);
                try
                {
                    renderer.name = diagnosticName;
                    resident = residentDiagnostic.Invoke(
                        backend, new object[] { diagnosticName })?.ToString() ?? "<null>";
                }
                finally
                {
                    renderer.name = originalName;
                }
            }

            entries.Add(
                $"{targetPath}:bounds={renderer.bounds}," +
                $"matrix0={matrix.GetRow(0)},matrix1={matrix.GetRow(1)},matrix2={matrix.GetRow(2)}," +
                $"use={block.GetFloat(Shader.PropertyToID("_RadialGlobal_UseRadialTransform")):R}," +
                $"relative={block.GetVector(Shader.PropertyToID("_RadialGlobal_RadialTransformRelative")):R}," +
                $"exponents={block.GetVector(Shader.PropertyToID("_RadialGlobal_RadialTransformExponents")):R}," +
                $"resident=[{resident}]");
        }

        return "terminal-shadow-route-data-state: " + string.Join("|", entries);
    }

    private static string SetRealtimeShadowCasterRoute(string selectedRoute)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                Omni.Verification.LightingVerificationPaths.RealtimeShadowScene,
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Realtime shadow caster selection requires RealtimeShadows.unity.");

        MeshRenderer[] casters = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
            .Where(renderer => renderer.name.EndsWith(" Caster", StringComparison.Ordinal))
            .ToArray();
        foreach (MeshRenderer caster in casters)
        {
            bool enabled = selectedRoute == null ||
                caster.name.StartsWith(selectedRoute, StringComparison.Ordinal);
            caster.shadowCastingMode = enabled
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        RadialSceneBatchRendererService.RequestRebuild();
        Omni.RadialGlobalRenderSystem.MarkDirty();
        return "lighting-shadow-casters: selected=" +
               (selectedRoute ?? "<all>") + ", count=" + casters.Length;
    }

    private static string SetRealtimeShadowBrgResidentCasting(bool enabled)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                Omni.Verification.LightingVerificationPaths.RealtimeShadowScene,
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Realtime shadow BRG resident selection requires RealtimeShadows.unity.");

        MeshRenderer[] renderers = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
            .Where(renderer =>
                renderer.name.StartsWith("Omni Scene BRG", StringComparison.Ordinal))
            .ToArray();
        foreach (MeshRenderer renderer in renderers)
        {
            renderer.shadowCastingMode = enabled
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        RadialSceneBatchRendererService.RequestRebuild();
        return $"lighting-shadow-brg-residents: enabled={enabled}, count={renderers.Length}";
    }

    private static string CaptureRealtimeShadowFrame(bool useStandardCamera)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                Omni.Verification.LightingVerificationPaths.RealtimeShadowScene,
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Realtime shadow frame capture requires RealtimeShadows.unity.");

        Camera camera = useStandardCamera
            ? Resources.FindObjectsOfTypeAll<Camera>().Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Standard Lighting Verification Camera")
            : Camera.main;
        MeshRenderer[] renderers = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
            .ToArray();
        MeshRenderer receiver = renderers.Single(renderer =>
            renderer.name == "Standard Native Receiver Floor");
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "RealtimeShadowFrames",
            runId);
        using Omni.Verification.LightingVerificationCaptureService.Capture capture =
            Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "frame",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
        string casterState = string.Join(
            "|",
            renderers
                .Where(renderer => renderer.name.EndsWith(" Caster", StringComparison.Ordinal))
                .Select(renderer =>
                    $"{renderer.name}:cast={renderer.shadowCastingMode}," +
                    $"forceOff={renderer.forceRenderingOff}," +
                    $"warpExcluded={Omni.RadialGlobalRenderSystem.IsWarpExcluded(renderer)}," +
                    $"boundsCenter={renderer.bounds.center.ToString("F3")}," +
                    $"boundsExtents={renderer.bounds.extents.ToString("F3")}"));
        string result = $"realtime-shadow-frame: output={outputDirectory}, " +
            $"camera={camera.name}, " +
            $"brgMode={RadialBatchRendererRegistry.Mode}, " +
            $"brgActive={RadialSceneBatchRendererService.IsActive}, " +
            $"casters=[{casterState}]";
        File.WriteAllText(
            Path.Combine(outputDirectory, "state.txt"),
            result + Environment.NewLine,
            Encoding.UTF8);
        return result;
    }

    private static string CaptureRealtimeShadowVerification()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                Omni.Verification.LightingVerificationPaths.RealtimeShadowScene,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Realtime shadow capture requires RealtimeShadows.unity.");
        }

        // Omni側のレーン（OmniDiffuse）は元のURP Litで保存しているので、撮影の間だけRadial版へ差し替えます。
        using Omni.Verification.Editor.RadialComparisonScope comparison =
            Omni.Verification.Editor.RadialComparisonScope.Apply(scene);

        Camera camera = Camera.main;
        if (camera == null || !camera.gameObject.activeInHierarchy)
            throw new InvalidOperationException(
                "Realtime shadow verification camera was not found.");
        Camera standardCamera = Resources.FindObjectsOfTypeAll<Camera>()
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Standard Lighting Verification Camera");
        Omni.RadialCamera radial = camera.GetComponent<Omni.RadialCamera>();
        if (radial == null)
            throw new InvalidOperationException(
                "Realtime shadow verification camera requires RadialCamera.");

        Light light = UnityEngine.Object.FindObjectsByType<Light>(
                FindObjectsInactive.Include)
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Realtime Directional Shadow Light");
        MeshRenderer[] sceneRenderers = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
            .ToArray();
        MeshRenderer[] receivers =
        {
            sceneRenderers.Single(renderer =>
                renderer.name == "Standard Native Receiver Floor"),
            sceneRenderers.Single(renderer =>
                renderer.name == "Omni Native Receiver Floor"),
            sceneRenderers.Single(renderer =>
                renderer.name == "Omni Scene BRG Receiver Floor")
        };
        MeshRenderer[] casters =
        {
            sceneRenderers.Single(renderer => renderer.name == "Standard Native Caster"),
            sceneRenderers.Single(renderer => renderer.name == "Omni Native Caster"),
            sceneRenderers.Single(renderer => renderer.name == "Omni Scene BRG Caster")
        };
        string[] routeNames = { "standard-native", "omni-native", "omni-scene-brg" };
        Camera[] routeCameras = { standardCamera, camera, camera };
        Transform[] routeRoots = receivers
            .Select(receiver => receiver.transform.parent)
            .ToArray();
        float[] viewScales =
        {
            Omni.Verification.LightingVerificationController.ProductViewScale,
            Omni.Verification.LightingVerificationController.StressViewScale
        };

        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "RealtimeShadows",
            runId);
        Omni.Logical.ScalarField originalNearClip = radial.nearClip;
        Vector3[] originalRouteRootPositions = routeRoots
            .Select(root => root.localPosition)
            .ToArray();
        LightShadows originalShadows = light.shadows;
        UnityEngine.Rendering.ShadowCastingMode[] originalCasterModes = casters
            .Select(caster => caster.shadowCastingMode)
            .ToArray();
        var report = new StringBuilder();
        report.AppendLine(
            $"scene={scene.path}, brgMode={RadialBatchRendererRegistry.Mode}, " +
            $"brgActive={RadialSceneBatchRendererService.IsActive}");
        try
        {
            foreach (float viewScale in viewScales)
            {
                var shadowDifferenceMasks =
                    new Omni.Verification.LightingVerificationShadowDifferenceMask[
                        receivers.Length];
                radial.SetViewScale(viewScale);
                Omni.RadialGlobalRenderSystem.MarkDirty();
                string octaveName = viewScale <= 1f ? "viewscale-1" : "viewscale-100";
                light.shadows = originalShadows;
                foreach (MeshRenderer caster in casters)
                    caster.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Omni.RadialGlobalRenderSystem.MarkDirty();

                for (int routeIndex = 0; routeIndex < receivers.Length; routeIndex++)
                {
                    MeshRenderer receiver = receivers[routeIndex];
                    MeshRenderer caster = casters[routeIndex];
                    Camera routeCamera = routeCameras[routeIndex];
                    for (int index = 0; index < routeRoots.Length; index++)
                    {
                        Vector3 isolatedRootPosition = originalRouteRootPositions[index];
                        isolatedRootPosition.z = -1000f - index * 10f;
                        routeRoots[index].localPosition = isolatedRootPosition;
                    }
                    Transform routeRoot = routeRoots[routeIndex];
                    Vector3 alignedRootPosition = originalRouteRootPositions[routeIndex];
                    alignedRootPosition.x = 0f;
                    routeRoot.localPosition = alignedRootPosition;
                    Physics.SyncTransforms();
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    caster.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.On;
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    using Omni.Verification.LightingVerificationCaptureService.Capture shadowOn =
                        Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                            routeCamera,
                            receiver,
                            outputDirectory,
                            octaveName + "-" + routeNames[routeIndex] + "-on",
                            physicalBounds: receiver.bounds,
                            requireInputBuffers: false);
                    caster.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    using Omni.Verification.LightingVerificationCaptureService.Capture shadowOff =
                        Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                            routeCamera,
                            receiver,
                            outputDirectory,
                            octaveName + "-" + routeNames[routeIndex] + "-off",
                            physicalBounds: receiver.bounds,
                            requireInputBuffers: false);
                    shadowDifferenceMasks[routeIndex] = Omni.Verification
                        .LightingVerificationCaptureService.CreateShadowDifferenceMask(
                            shadowOn,
                            shadowOff,
                            useReceiverMask: true);
                    report.AppendLine(
                        $"{octaveName}/{routeNames[routeIndex]}: " +
                        $"camera={routeCamera.name}, " +
                        $"cameraPosition={routeCamera.transform.position:R}, " +
                        $"casterTransform={caster.transform.position:R}, " +
                        $"casterBounds={caster.bounds.center:R}, " +
                        $"casterForceOff={caster.forceRenderingOff}, " +
                        $"receiverForceOff={receiver.forceRenderingOff}, " +
                        "masked=[" + MeasureTerminalShadowDifference(
                            shadowOn,
                            shadowOff,
                            useReceiverMask: true) + "], fullFrame=[" +
                        MeasureTerminalShadowDifference(
                            shadowOn,
                            shadowOff,
                            useReceiverMask: false) + "]");
                }

                Omni.Verification.LightingVerificationShadowParityMetrics
                    standardToOmni = Omni.Verification
                        .LightingVerificationCaptureService.CompareShadowDifferenceMasks(
                            shadowDifferenceMasks[0],
                            shadowDifferenceMasks[1],
                            runId,
                            octaveName,
                            routeNames[0],
                            routeNames[1]);
                Omni.Verification.LightingVerificationShadowParityMetrics
                    nativeToBrg = Omni.Verification
                        .LightingVerificationCaptureService.CompareShadowDifferenceMasks(
                            shadowDifferenceMasks[1],
                            shadowDifferenceMasks[2],
                            runId,
                            octaveName,
                            routeNames[1],
                            routeNames[2],
                            minimumIntersectionOverUnion: 0.999f,
                            maximumCentroidDistancePixels: 0.05f);
                Omni.Verification.LightingVerificationCaptureService
                    .WriteShadowParityMetrics(
                        standardToOmni,
                        outputDirectory,
                        octaveName + "-standard-vs-omni-native");
                Omni.Verification.LightingVerificationCaptureService
                    .WriteShadowParityMetrics(
                        nativeToBrg,
                        outputDirectory,
                        octaveName + "-omni-native-vs-brg");
                report.AppendLine(
                    $"{octaveName}/shadow-mask-parity: " +
                    $"standard-vs-omni-native=[iou={standardToOmni.intersectionOverUnion:F6}, " +
                    $"centroidDistance={standardToOmni.centroidDistancePixels:F3}px, " +
                    $"referenceBounds={standardToOmni.referenceBounds}, " +
                    $"candidateBounds={standardToOmni.candidateBounds}, " +
                    $"passed={standardToOmni.passed}], " +
                    $"omni-native-vs-brg=[iou={nativeToBrg.intersectionOverUnion:F6}, " +
                    $"centroidDistance={nativeToBrg.centroidDistancePixels:F3}px, " +
                    $"referenceBounds={nativeToBrg.referenceBounds}, " +
                    $"candidateBounds={nativeToBrg.candidateBounds}, " +
                    $"passed={nativeToBrg.passed}]");
            }
        }
        finally
        {
            radial.nearClip = originalNearClip;
            radial.SetIdentityViewScale();
            for (int index = 0; index < routeRoots.Length; index++)
                routeRoots[index].localPosition = originalRouteRootPositions[index];
            Physics.SyncTransforms();
            light.shadows = originalShadows;
            for (int index = 0; index < casters.Length; index++)
                casters[index].shadowCastingMode = originalCasterModes[index];
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }

        Directory.CreateDirectory(outputDirectory);
        string reportText = report.ToString();
        File.WriteAllText(
            Path.Combine(outputDirectory, "metrics.txt"),
            reportText,
            Encoding.UTF8);
        return $"realtime-shadow-capture: output={outputDirectory}{Environment.NewLine}" +
               reportText;
    }

    private static string CaptureTerminalShadowIsolationVerification()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                Omni.Verification.LightingVerificationPaths.TerminalShadowIsolationScene,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal shadow isolation capture requires TerminalShadowIsolation.unity.");
        }
        if (scene.isDirty)
        {
            throw new InvalidOperationException(
                "Refusing to mutate a dirty TerminalShadowIsolation scene.");
        }

        Camera standardCamera = Resources.FindObjectsOfTypeAll<Camera>()
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Standard Lighting Verification Camera");
        Camera radialCamera = Resources.FindObjectsOfTypeAll<Camera>()
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Lighting Verification Camera");
        Omni.RadialCamera radialDriver = radialCamera.GetComponent<Omni.RadialCamera>();
        if (radialDriver == null)
        {
            throw new InvalidOperationException(
                "Terminal shadow isolation camera requires RadialCamera.");
        }

        // 経路は名前や添字ではなく、Sceneが持つ印で探します。被写体6つ×列4つの24経路です。
        Omni.Verification.TerminalShadowIsolationRoute[] routes = scene.GetRootGameObjects()
            .SelectMany(root => root
                .GetComponentsInChildren<Omni.Verification.TerminalShadowIsolationRoute>(true))
            .OrderBy(route => route.transform.GetSiblingIndex())
            .ToArray();
        if (routes.Length != 24)
        {
            throw new InvalidOperationException(
                $"Terminal shadow isolation requires 24 routes, found {routes.Length}. " +
                "Rebuild the scene with build-terminal-shadow-isolation.");
        }
        Transform[] stressRootCandidates = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Where(candidate =>
                candidate.name.StartsWith("Terminal BRG Stress ", StringComparison.Ordinal) &&
                candidate.parent != null &&
                !candidate.name.Contains(" Resident ", StringComparison.Ordinal))
            .ToArray();
        if (stressRootCandidates.Length != 3)
        {
            throw new InvalidOperationException(
                $"Terminal shadow isolation requires 3 stress roots, found {stressRootCandidates.Length}.");
        }
        Transform[] stressRoots =
        {
            stressRootCandidates.Single(candidate => candidate.name.EndsWith(
                " Near", StringComparison.Ordinal)),
            stressRootCandidates.Single(candidate => candidate.name.EndsWith(
                " Mid", StringComparison.Ordinal)),
            stressRootCandidates.Single(candidate => candidate.name.EndsWith(
                " Remote", StringComparison.Ordinal)),
        };
        Light light = UnityEngine.Object.FindObjectsByType<Light>(
                FindObjectsInactive.Include)
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Terminal Isolation Directional Light");

        var target = new Vector3(74f, 366.116455f, -2418.301f);
        Vector3[] originalRoutePositions = routes
            .Select(route => route.transform.localPosition)
            .ToArray();
        bool[] originalRouteStates = routes
            .Select(route => route.gameObject.activeSelf)
            .ToArray();
        bool[] originalStressStates = stressRoots
            .Select(root => root.gameObject.activeSelf)
            .ToArray();
        var originalCasterModes =
            new Dictionary<MeshRenderer, UnityEngine.Rendering.ShadowCastingMode>();
        foreach (Omni.Verification.TerminalShadowIsolationRoute route in routes)
        {
            foreach (MeshRenderer renderer in
                     route.Caster.GetComponentsInChildren<MeshRenderer>(true))
            {
                originalCasterModes[renderer] = renderer.shadowCastingMode;
            }
        }
        bool originalStandardCameraActive = standardCamera.gameObject.activeSelf;
        bool originalRadialCameraActive = radialCamera.gameObject.activeSelf;
        Vector3 originalStandardCameraPosition = standardCamera.transform.localPosition;
        Quaternion originalStandardCameraRotation = standardCamera.transform.localRotation;
        Omni.Logical.ScalarField originalRadialNearClip = radialDriver.nearClip;
        LightShadows originalLightShadows = light.shadows;
        RadialSceneBatchBackendMode originalMode = RadialBatchRendererRegistry.Mode;
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "TerminalShadowIsolation",
            runId);
        var report = new StringBuilder();
        report.AppendLine(
            $"scene={scene.path}, routes={routes.Length}, standardCamera={standardCamera.name}, " +
            $"cameraPosition={standardCamera.transform.position:R}, target={target:R}");
        Omni.Verification.Editor.TerminalShadowIsolationRadialMaterials radialMaterials = null;
        // 生成直後のShader（Scene BRGのShaderは追跡しない生成物）を非同期コンパイルのまま撮ると、
        // 物体が1画素も描かれない画像で「影の差0」と誤判定します。撮影の間は同期コンパイルにします。
        bool originalAsyncCompilation = ShaderUtil.allowAsyncCompilation;

        try
        {
            ShaderUtil.allowAsyncCompilation = false;
            // 保存済みSceneは元のMaterialだけを参照します。Radialの列だけ、撮影の間Radial版へ差し替えます。
            radialMaterials =
                Omni.Verification.Editor.TerminalShadowIsolationRadialMaterials.Apply(scene);
            report.AppendLine(
                $"radialMaterialRenderers={radialMaterials.ReplacedRendererCount}");
            // Scene BRGはRadial版の材質からsidecarを作るため、差替の後に準備し、再構築を消化します。
            RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            for (int routeIndex = 0; routeIndex < routes.Length; routeIndex++)
            {
                Omni.Verification.TerminalShadowIsolationRoute route = routes[routeIndex];
                bool urp = route.Column ==
                    Omni.Verification.TerminalShadowIsolationColumn.UrpNative;
                Camera camera = urp ? standardCamera : radialCamera;
                // URPの列は標準Cameraで撮ります。同じSceneのRadial Cameraが共有Boundsや
                // camera packetを先に更新する影響を混ぜません。
                standardCamera.gameObject.SetActive(urp);
                radialCamera.gameObject.SetActive(!urp);
                RadialSceneBatchBackendMode routeMode = route.Column ==
                    Omni.Verification.TerminalShadowIsolationColumn.RadialLogSceneBrg
                    ? RadialSceneBatchBackendMode.BatchRendererGroup
                    : RadialSceneBatchBackendMode.Legacy;
                SetSceneBrgMode(routeMode);

                // Exclusionはmarker.isActiveAndEnabledを契約に含むため、比較対象外の経路を
                // 非アクティブ化するとBRG候補へ戻ります。有効なままCamera far外へ退避します。
                for (int index = 0; index < routes.Length; index++)
                {
                    routes[index].gameObject.SetActive(true);
                    routes[index].transform.localPosition = index == routeIndex
                        ? target
                        : target + Vector3.right * (1000f + index * 100f);
                }

                // 被写体の対照。拡散面の経路は、Scene BRGの常駐が増えても影の差が変わらないことも測る。
                bool stressControl = route.Subject == "Diffuse" &&
                    (urp ||
                     route.Column == Omni.Verification.TerminalShadowIsolationColumn.RadialLogSceneBrg);
                int[] stressCounts = stressControl ? new[] { 0, 128 } : new[] { 0 };
                // 保存済みTerminalの写しは、製品と検証で使う2つのOctaveStepで測る。
                float[] viewScales = route.Subject == "Saved Scene" && !urp
                    ? new[]
                    {
                        Omni.Verification.LightingVerificationController.ProductViewScale,
                        Omni.Verification.LightingVerificationController.StressViewScale,
                    }
                    : new[] { Omni.Verification.LightingVerificationController.ProductViewScale };
                MeshRenderer[] casters =
                    route.Caster.GetComponentsInChildren<MeshRenderer>(true);
                string stem = Slug(route.Subject) + "-" + Slug(
                    Omni.Verification.TerminalShadowIsolationRoute.ColumnLabel(route.Column));

                foreach (int stressCount in stressCounts)
                {
                    foreach (float viewScale in viewScales)
                    {
                        radialDriver.SetViewScale(viewScale);
                        for (int index = 0; index < stressRoots.Length; index++)
                        {
                            int threshold = index == 0 ? 16 : index == 1 ? 64 : 128;
                            stressRoots[index].gameObject.SetActive(stressCount >= threshold);
                        }
                        light.shadows = originalLightShadows;
                        foreach (MeshRenderer caster in casters)
                        {
                            caster.shadowCastingMode =
                                UnityEngine.Rendering.ShadowCastingMode.On;
                        }
                        Physics.SyncTransforms();
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        Omni.RadialGlobalRenderSystem.MarkDirty();
                        if (routeMode == RadialSceneBatchBackendMode.BatchRendererGroup &&
                            !RadialSceneBatchRendererService.IsActive)
                        {
                            throw new InvalidOperationException(
                                "Terminal shadow isolation Scene BRG route did not activate: " +
                                route.name);
                        }

                        string routeStem = stem;
                        if (stressControl)
                        {
                            routeStem += "-stress-" + stressCount;
                        }
                        if (viewScales.Length > 1)
                        {
                            routeStem += viewScale <= 1f ? "-viewscale-1" : "-viewscale-100";
                        }
                        using Omni.Verification.LightingVerificationCaptureService.Capture shadowOn =
                            Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                                camera,
                                route.Receiver,
                                outputDirectory,
                                routeStem + "-on",
                                physicalBounds: route.Receiver.bounds,
                                requireInputBuffers: false);

                        foreach (MeshRenderer caster in casters)
                        {
                            caster.shadowCastingMode =
                                UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        using Omni.Verification.LightingVerificationCaptureService.Capture shadowOff =
                            Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                                camera,
                                route.Receiver,
                                outputDirectory,
                                routeStem + "-off",
                                physicalBounds: route.Receiver.bounds,
                                requireInputBuffers: false);

                        report.AppendLine(
                            $"route={route.name}, subject={route.Subject}, column={route.Column}, " +
                            $"mode={routeMode}, stress={stressCount}, viewScale={viewScale:R}, " +
                            $"casterRenderers={casters.Length}, " +
                            $"brgActive={RadialSceneBatchRendererService.IsActive}, " +
                            $"residents={RadialSceneBatchRendererService.ResidentInstanceCount}, " +
                            $"receiverViewport={camera.WorldToViewportPoint(route.Receiver.bounds.center):R}, " +
                            $"receiverRenderers={route.Receiver.enabled}/{route.Receiver.forceRenderingOff}, " +
                            $"lightCulls={RadialSceneBatchRendererService.LightCullingInvocationCount}, " +
                            "masked=[" + MeasureTerminalShadowDifference(
                                shadowOn, shadowOff, useReceiverMask: true) +
                            "], fullFrame=[" + MeasureTerminalShadowDifference(
                                shadowOn, shadowOff, useReceiverMask: false) + "]");
                    }
                }
            }
        }
        finally
        {
            ShaderUtil.allowAsyncCompilation = originalAsyncCompilation;
            radialMaterials?.Dispose();
            for (int index = 0; index < routes.Length; index++)
            {
                routes[index].transform.localPosition = originalRoutePositions[index];
                routes[index].gameObject.SetActive(originalRouteStates[index]);
            }
            standardCamera.gameObject.SetActive(originalStandardCameraActive);
            radialCamera.gameObject.SetActive(originalRadialCameraActive);
            standardCamera.transform.localPosition = originalStandardCameraPosition;
            standardCamera.transform.localRotation = originalStandardCameraRotation;
            radialDriver.nearClip = originalRadialNearClip;
            radialDriver.SetIdentityViewScale();
            foreach (KeyValuePair<MeshRenderer, UnityEngine.Rendering.ShadowCastingMode> pair in
                     originalCasterModes)
            {
                if (pair.Key != null)
                {
                    pair.Key.shadowCastingMode = pair.Value;
                }
            }
            for (int index = 0; index < stressRoots.Length; index++)
                stressRoots[index].gameObject.SetActive(originalStressStates[index]);
            light.shadows = originalLightShadows;
            SetSceneBrgMode(originalMode);
            Physics.SyncTransforms();
            ClearAcceptanceSceneDirtiness(scene);
        }

        Directory.CreateDirectory(outputDirectory);
        string reportText = report.ToString();
        File.WriteAllText(
            Path.Combine(outputDirectory, "metrics.txt"),
            reportText,
            Encoding.UTF8);
        return $"terminal-shadow-isolation-capture: output={outputDirectory}" +
               Environment.NewLine + reportText;
    }

    private static string Slug(string value)
    {
        return value.ToLowerInvariant().Replace(' ', '-');
    }

    private static string CaptureTerminalShadowVerification()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal shadow verification requires TerminalScene.unity.");
        }

        bool playMode = EditorApplication.isPlaying;
        bool sceneWasDirty = scene.isDirty;
        Camera camera = ResolveTerminalShadowCamera();
        Light mainLight = ResolveTerminalShadowLight(scene);
        Vector3 originalCameraPosition = camera.transform.position;
        Quaternion originalCameraRotation = camera.transform.rotation;
        Vector3 focus = SetTerminalShadowCameraPose(camera);
        Vector3 captureCameraPosition = camera.transform.position;
        Quaternion captureCameraRotation = camera.transform.rotation;
        MeshRenderer receiver = ResolveTerminalShadowReceiver(scene, camera);
        string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "TerminalShadow",
            runId);

        LightShadows originalShadows = mainLight.shadows;
        Omni.Verification.LightingVerificationCaptureService.Capture shadowOn = null;
        Omni.Verification.LightingVerificationCaptureService.Capture shadowOff = null;
        try
        {
            mainLight.shadows = originalShadows;
            SetTerminalShadowCameraPose(camera);
            shadowOn = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "shadow-on",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
            mainLight.shadows = LightShadows.None;
            SetTerminalShadowCameraPose(camera);
            shadowOff = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "shadow-off",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
        }
        finally
        {
            mainLight.shadows = originalShadows;
            camera.transform.SetPositionAndRotation(
                originalCameraPosition,
                originalCameraRotation);
            Physics.SyncTransforms();
            if (!sceneWasDirty)
            {
                ClearAcceptanceSceneDirtiness(scene);
            }
        }

        try
        {
            string maskedMetrics = MeasureTerminalShadowDifference(
                shadowOn, shadowOff, useReceiverMask: true);
            string fullFrameMetrics = MeasureTerminalShadowDifference(
                shadowOn, shadowOff, useReceiverMask: false);
            string cameraPath = BuildTerminalShadowHierarchyPath(camera.transform);
            string receiverPath = BuildTerminalShadowHierarchyPath(receiver.transform);
            string lightPath = BuildTerminalShadowHierarchyPath(mainLight.transform);
            string result = $"terminal-shadow-capture: output={outputDirectory}, " +
                $"playMode={playMode}, " +
                $"camera={cameraPath}, cameraPosition={captureCameraPosition:R}, " +
                $"cameraRotation={captureCameraRotation.eulerAngles:R}, focus={focus:R}, " +
                $"receiver={receiverPath}, receiverBounds={receiver.bounds}, " +
                $"light={lightPath}, originalShadows={originalShadows}, " +
                $"masked=[{maskedMetrics}], fullFrame=[{fullFrameMetrics}]";
            File.WriteAllText(
                Path.Combine(outputDirectory, "metrics.txt"),
                result + Environment.NewLine,
                Encoding.UTF8);
            return result;
        }
        finally
        {
            shadowOn?.Dispose();
            shadowOff?.Dispose();
        }
    }

    private static string CaptureTerminalBallShadowVerification(
        bool useStandardReceiver,
        bool useStandardCaster,
        bool isolateOtherCasters = false)
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "Terminal ball shadow verification requires Play Mode.");
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal ball shadow verification requires TerminalScene.unity.");
        }

        Camera camera = ResolveTerminalShadowCamera();
        Light mainLight = ResolveTerminalShadowLight(scene);
        if (mainLight.shadows == LightShadows.None)
        {
            throw new InvalidOperationException(
                "Terminal MainLight must keep shadows enabled for the caster-only comparison.");
        }

        Vector3 originalCameraPosition = camera.transform.position;
        Quaternion originalCameraRotation = camera.transform.rotation;
        Vector3 focus = SetTerminalShadowCameraPose(camera);
        Vector3 captureCameraPosition = camera.transform.position;
        Quaternion captureCameraRotation = camera.transform.rotation;
        MeshRenderer sourceReceiver = ResolveTerminalShadowReceiver(scene, camera);
        bool originalSourceReceiverEnabled = sourceReceiver.enabled;
        MeshRenderer[] sceneRenderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Include)
            .Where(renderer => renderer != null && renderer.gameObject.scene == scene)
            .ToArray();
        UnityEngine.Rendering.ShadowCastingMode[] originalSceneCasterModes = sceneRenderers
            .Select(renderer => renderer.shadowCastingMode)
            .ToArray();
        GameObject standardReceiverObject = null;
        Material standardReceiverMaterial = null;
        MeshRenderer receiver = sourceReceiver;
        if (useStandardReceiver)
        {
            receiver = CreateTerminalStandardShadowReceiverProxy(
                sourceReceiver,
                out standardReceiverObject,
                out standardReceiverMaterial);
        }
        string receiverPath = BuildTerminalShadowHierarchyPath(receiver.transform);
        string receiverShader = receiver.sharedMaterial != null &&
            receiver.sharedMaterial.shader != null
                ? receiver.sharedMaterial.shader.name
                : "<null>";
        MeshRenderer[] sourceCasters = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Exclude)
            .Where(renderer =>
                renderer != null &&
                renderer.gameObject.scene == scene &&
                BuildTerminalShadowHierarchyPath(renderer.transform)
                    .Contains("/UnityMaterialBall/", StringComparison.Ordinal))
            .ToArray();
        if (sourceCasters.Length == 0)
        {
            throw new InvalidOperationException(
                "Terminal UnityMaterialBall did not provide any shadow casters.");
        }

        UnityEngine.Rendering.ShadowCastingMode[] originalCasterModes = sourceCasters
            .Select(caster => caster.shadowCastingMode)
            .ToArray();
        var addedSourceCasterExclusions = new List<RadialSceneBatchRendererExclusion>();
        if (useStandardCaster)
        {
            foreach (MeshRenderer sourceCaster in sourceCasters)
            {
                if (sourceCaster.GetComponent<RadialSceneBatchRendererExclusion>() == null)
                {
                    addedSourceCasterExclusions.Add(
                        sourceCaster.gameObject.AddComponent<RadialSceneBatchRendererExclusion>());
                }
            }
        }
        GameObject standardCasterRoot = null;
        Material standardCasterMaterial = null;
        MeshRenderer[] activeCasters = sourceCasters;
        if (useStandardCaster)
        {
            activeCasters = CreateTerminalStandardShadowCasterProxies(
                sourceCasters,
                out standardCasterRoot,
                out standardCasterMaterial);
        }
        Light[] sceneLights = UnityEngine.Object.FindObjectsByType<Light>(
                FindObjectsInactive.Include)
            .Where(light => light != null && light.gameObject.scene.IsValid())
            .ToArray();
        LightShadows[] originalLightShadows = sceneLights
            .Select(light => light.shadows)
            .ToArray();
        bool[] originalLightEnabled = sceneLights
            .Select(light => light.enabled)
            .ToArray();
        int mutedShadowLightCount = sceneLights.Count(light =>
            light != mainLight && light.shadows != LightShadows.None);
        int mutedDirectionalLightCount = sceneLights.Count(light =>
            light != mainLight && light.type == LightType.Directional && light.enabled);
        string renderSettingsSun = RenderSettings.sun != null
            ? BuildTerminalShadowHierarchyPath(RenderSettings.sun.transform)
            : "<null>";
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            isolateOtherCasters
                ? "TerminalBallShadowStandardRouteIsolated"
                : useStandardCaster
                ? "TerminalBallShadowStandardRoute"
                : useStandardReceiver
                ? "TerminalBallShadowStandardReceiver"
                : "TerminalBallShadow",
            runId);
        Omni.Verification.LightingVerificationCaptureService.Capture shadowOn = null;
        Omni.Verification.LightingVerificationCaptureService.Capture shadowOff = null;
        string shadowGlobals = "<not-captured>";
        try
        {
            if (useStandardReceiver)
            {
                sourceReceiver.enabled = false;
            }
            if (isolateOtherCasters)
            {
                foreach (MeshRenderer renderer in sceneRenderers)
                {
                    renderer.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            foreach (Light light in sceneLights)
            {
                if (light != mainLight)
                {
                    light.shadows = LightShadows.None;
                    if (light.type == LightType.Directional)
                    {
                        light.enabled = false;
                    }
                }
            }
            if (useStandardCaster)
            {
                foreach (MeshRenderer sourceCaster in sourceCasters)
                {
                    sourceCaster.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            foreach (MeshRenderer caster in activeCasters)
            {
                caster.shadowCastingMode =
                    UnityEngine.Rendering.ShadowCastingMode.On;
            }
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Omni.RadialGlobalRenderSystem.MarkDirty();
            SetTerminalShadowCameraPose(camera);
            shadowOn = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "ball-shadow-on",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
            shadowGlobals = ReportMainLightShadowGlobals();

            foreach (MeshRenderer caster in activeCasters)
            {
                caster.shadowCastingMode =
                    UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Omni.RadialGlobalRenderSystem.MarkDirty();
            SetTerminalShadowCameraPose(camera);
            shadowOff = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "ball-shadow-off",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
        }
        finally
        {
            sourceReceiver.enabled = originalSourceReceiverEnabled;
            for (int index = 0; index < sceneRenderers.Length; index++)
            {
                sceneRenderers[index].shadowCastingMode = originalSceneCasterModes[index];
            }
            for (int index = 0; index < sourceCasters.Length; index++)
            {
                sourceCasters[index].shadowCastingMode = originalCasterModes[index];
            }
            foreach (RadialSceneBatchRendererExclusion exclusion in addedSourceCasterExclusions)
            {
                if (exclusion != null)
                {
                    UnityEngine.Object.DestroyImmediate(exclusion);
                }
            }
            for (int index = 0; index < sceneLights.Length; index++)
            {
                sceneLights[index].shadows = originalLightShadows[index];
                sceneLights[index].enabled = originalLightEnabled[index];
            }
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Omni.RadialGlobalRenderSystem.MarkDirty();
            camera.transform.SetPositionAndRotation(
                originalCameraPosition,
                originalCameraRotation);
            Physics.SyncTransforms();
            if (standardReceiverObject != null)
            {
                UnityEngine.Object.DestroyImmediate(standardReceiverObject);
            }
            if (standardReceiverMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(standardReceiverMaterial);
            }
            if (standardCasterRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(standardCasterRoot);
            }
            if (standardCasterMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(standardCasterMaterial);
            }
        }

        try
        {
            string maskedMetrics = MeasureTerminalShadowDifference(
                shadowOn, shadowOff, useReceiverMask: true);
            string fullFrameMetrics = MeasureTerminalShadowDifference(
                shadowOn, shadowOff, useReceiverMask: false);
            string result =
                $"terminal-ball-shadow: output={outputDirectory}, " +
                $"mode={RadialBatchRendererRegistry.Mode}, " +
                $"brgActive={RadialSceneBatchRendererService.IsActive}, " +
                $"camera={BuildTerminalShadowHierarchyPath(camera.transform)}, " +
                $"cameraPosition={captureCameraPosition:R}, " +
                $"cameraRotation={captureCameraRotation.eulerAngles:R}, focus={focus:R}, " +
                $"receiver={receiverPath}, receiverShader={receiverShader}, " +
                $"sourceReceiverHidden={useStandardReceiver}, " +
                $"casters={activeCasters.Length}, standardCaster={useStandardCaster}, " +
                $"sourceCasterExclusionsAdded={addedSourceCasterExclusions.Count}, " +
                $"isolatedOtherCasters={isolateOtherCasters}, " +
                $"mainLight={mainLight.name}, mainLightForward={mainLight.transform.forward:R}, " +
                $"renderSettingsSun={renderSettingsSun}, " +
                $"mutedShadowLights={mutedShadowLightCount}, " +
                $"mutedDirectionalLights={mutedDirectionalLightCount}, " +
                $"shadowGlobals=[{shadowGlobals}], " +
                $"masked=[{maskedMetrics}], fullFrame=[{fullFrameMetrics}]";
            File.WriteAllText(
                Path.Combine(outputDirectory, "metrics.txt"),
                result + Environment.NewLine,
                Encoding.UTF8);
            return result;
        }
        finally
        {
            shadowOn?.Dispose();
            shadowOff?.Dispose();
        }
    }

    private static string ReportMainLightShadowGlobals()
    {
        Matrix4x4[] matrices = Shader.GetGlobalMatrixArray("_MainLightWorldToShadow");
        var values = new List<string>();
        int count = matrices != null ? matrices.Length : 0;
        for (int index = 0; index < Math.Min(count, 5); index++)
        {
            Matrix4x4 matrix = matrices[index];
            values.Add(
                $"m{index}=({matrix.m00:R},{matrix.m01:R},{matrix.m02:R},{matrix.m03:R};" +
                $"{matrix.m10:R},{matrix.m11:R},{matrix.m12:R},{matrix.m13:R};" +
                $"{matrix.m20:R},{matrix.m21:R},{matrix.m22:R},{matrix.m23:R})");
        }

        Vector4 parameters = Shader.GetGlobalVector("_MainLightShadowParams");
        Vector4 split0 = Shader.GetGlobalVector("_CascadeShadowSplitSpheres0");
        Vector4 split1 = Shader.GetGlobalVector("_CascadeShadowSplitSpheres1");
        Vector4 split2 = Shader.GetGlobalVector("_CascadeShadowSplitSpheres2");
        Vector4 split3 = Shader.GetGlobalVector("_CascadeShadowSplitSpheres3");
        Vector4 shadowBias = Shader.GetGlobalVector("_ShadowBias");
        Vector4 lightDirection = Shader.GetGlobalVector("_LightDirection");
        Vector4 lightPosition = Shader.GetGlobalVector("_LightPosition");
        return $"count={count},params={parameters:R},split0={split0:R}," +
               $"split1={split1:R},split2={split2:R},split3={split3:R}," +
               $"shadowBias={shadowBias:R},lightDirection={lightDirection:R}," +
               $"lightPosition={lightPosition:R}," +
               string.Join(",", values);
    }

    private static string CaptureTerminalShadowGlobalBoundsComparison()
    {
        Type backendType = typeof(RadialSceneBatchRendererService).Assembly.GetType(
            "Omni.BatchRendering.RadialSceneBatchBackend",
            throwOnError: true);
        PropertyInfo overrideProperty = backendType.GetProperty(
            "GlobalCullingProxyExtentOverrideForDiagnostics",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (overrideProperty == null)
        {
            throw new InvalidOperationException(
                "Global culling proxy diagnostic override is unavailable.");
        }

        object original = overrideProperty.GetValue(null);
        var results = new List<string>();
        try
        {
            foreach (float extent in new[] { 1.0f, 10.0f, 50.0f, 100.0f })
            {
                overrideProperty.SetValue(null, extent);
                string capture = CaptureTerminalBallShadowVerification(
                    useStandardReceiver: true,
                    useStandardCaster: true);
                results.Add($"extent={extent:G9}[{capture}]");
            }
        }
        finally
        {
            overrideProperty.SetValue(null, original);
        }

        return "terminal-shadow-global-bounds-comparison: " +
               string.Join("|", results);
    }

    private static string CaptureTerminalShadowLightViewComparison()
    {
        Type backendType = typeof(RadialSceneBatchRendererService).Assembly.GetType(
            "Omni.BatchRendering.RadialSceneBatchBackend",
            throwOnError: true);
        PropertyInfo suppressProperty = backendType.GetProperty(
            "SuppressLightViewForDiagnostics",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (suppressProperty == null)
        {
            throw new InvalidOperationException(
                "Light-view diagnostic override is unavailable.");
        }

        object original = suppressProperty.GetValue(null);
        var results = new List<string>();
        try
        {
            foreach (bool suppress in new[] { false, true })
            {
                suppressProperty.SetValue(null, suppress);
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                string capture = CaptureTerminalBallShadowVerification(
                    useStandardReceiver: true,
                    useStandardCaster: true);
                results.Add($"lightView={!suppress}[{capture}]");
            }
        }
        finally
        {
            suppressProperty.SetValue(null, original);
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        return "terminal-shadow-light-view-comparison: " +
               string.Join("|", results);
    }

    private static MeshRenderer CreateTerminalStandardShadowReceiverProxy(
        MeshRenderer source,
        out GameObject proxy,
        out Material material)
    {
        MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
        if (sourceFilter == null || sourceFilter.sharedMesh == null)
        {
            throw new InvalidOperationException(
                "Terminal shadow receiver does not have a MeshFilter mesh.");
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            throw new InvalidOperationException(
                "Universal Render Pipeline/Lit was not found for the standard receiver proxy.");
        }

        proxy = new GameObject("[Omni] Terminal Standard Shadow Receiver Proxy");
        SceneManager.MoveGameObjectToScene(proxy, source.gameObject.scene);
        proxy.transform.SetPositionAndRotation(
            source.transform.position + Vector3.up * 0.003f,
            source.transform.rotation);
        proxy.transform.localScale = source.transform.lossyScale;
        proxy.layer = source.gameObject.layer;
        proxy.AddComponent<RadialSceneBatchRendererExclusion>();
        proxy.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
        material = new Material(shader)
        {
            name = "[Omni] Terminal Standard Shadow Receiver Material"
        };
        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", new Color(0.65f, 0.65f, 0.65f, 1f));
        }
        MeshRenderer renderer = proxy.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = true;
        renderer.renderingLayerMask = source.renderingLayerMask;
        return renderer;
    }

    private static MeshRenderer[] CreateTerminalStandardShadowCasterProxies(
        MeshRenderer[] sources,
        out GameObject root,
        out Material material)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            throw new InvalidOperationException(
                "Universal Render Pipeline/Lit was not found for the standard caster proxies.");
        }

        root = new GameObject("[Omni] Terminal Standard Shadow Caster Proxies");
        SceneManager.MoveGameObjectToScene(root, sources[0].gameObject.scene);
        material = new Material(shader)
        {
            name = "[Omni] Terminal Standard Shadow Caster Material"
        };
        var proxies = new List<MeshRenderer>(sources.Length);
        foreach (MeshRenderer source in sources)
        {
            MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
            if (sourceFilter == null || sourceFilter.sharedMesh == null)
            {
                continue;
            }

            var proxy = new GameObject(source.name + " [Standard Shadow Proxy]");
            proxy.transform.SetParent(root.transform, worldPositionStays: false);
            proxy.transform.SetPositionAndRotation(
                source.transform.position,
                source.transform.rotation);
            proxy.transform.localScale = source.transform.lossyScale;
            proxy.layer = source.gameObject.layer;
            proxy.AddComponent<RadialSceneBatchRendererExclusion>();
            proxy.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
            MeshRenderer renderer = proxy.AddComponent<MeshRenderer>();
            int materialCount = Math.Max(1, source.sharedMaterials.Length);
            renderer.sharedMaterials = Enumerable.Repeat(material, materialCount).ToArray();
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            renderer.receiveShadows = false;
            renderer.renderingLayerMask = source.renderingLayerMask;
            proxies.Add(renderer);
        }

        if (proxies.Count == 0)
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(material);
            root = null;
            material = null;
            throw new InvalidOperationException(
                "Terminal UnityMaterialBall did not provide any standard caster proxies.");
        }

        return proxies.ToArray();
    }

    private static string EnableTerminalShadowNativeProxyCaster()
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "Terminal native shadow proxy diagnostics require Play Mode.");
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal native shadow proxy diagnostics require TerminalScene.unity.");
        }

        GameObject existing = GameObject.Find("[Omni] Terminal Native Shadow Proxy");
        if (existing != null)
        {
            UnityEngine.Object.DestroyImmediate(existing);
        }

        GameObject root = CreateTerminalNativeShadowProxy(scene);
        return $"terminal-shadow-native-proxy-caster: renderers={root.transform.childCount}";
    }

    private static string EnableTerminalShadowNativeProxyReceiver()
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "Terminal native shadow proxy diagnostics require Play Mode.");
        }

        Scene scene = SceneManager.GetActiveScene();
        GameObject root = GameObject.Find("[Omni] Terminal Native Shadow Proxy");
        if (root == null)
        {
            throw new InvalidOperationException(
                "Enable the Terminal native shadow caster proxy first.");
        }

        MeshRenderer receiver = ResolveTerminalShadowReceiver(
            scene,
            ResolveTerminalShadowCamera());
        CreateTerminalNativeShadowReceiverProxy(receiver, root.transform);
        return "terminal-shadow-native-proxy-receiver: receiver=" +
               BuildTerminalShadowHierarchyPath(receiver.transform);
    }

    private static string ReportTerminalShadowNativeProxyState()
    {
        GameObject root = GameObject.Find("[Omni] Terminal Native Shadow Proxy");
        if (root == null)
        {
            return "terminal-shadow-native-proxy-state: root=<missing>";
        }

        MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(
            includeInactive: true);
        var entries = new List<string>(renderers.Length);
        foreach (MeshRenderer renderer in renderers)
        {
            string materials = string.Join(",", renderer.sharedMaterials
                .Select(material => material == null
                    ? "<null>"
                    : material.name + "/" +
                      (material.shader == null ? "<null>" : material.shader.name)));
            entries.Add(
                $"{renderer.name}:enabled={renderer.enabled}," +
                $"active={renderer.gameObject.activeInHierarchy}," +
                $"forceOff={renderer.forceRenderingOff}," +
                $"cast={renderer.shadowCastingMode}," +
                $"receive={renderer.receiveShadows}," +
                $"layer={renderer.gameObject.layer}," +
                $"renderingLayerMask={renderer.renderingLayerMask}," +
                $"bounds={renderer.bounds},materials=[{materials}]");
        }

        return $"terminal-shadow-native-proxy-state: count={renderers.Length}, " +
               string.Join("|", entries);
    }

    private static string FocusTerminalShadowBall()
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "Terminal shadow camera focus requires Play Mode.");
        }

        Camera camera = ResolveTerminalShadowCamera();
        MeshRenderer target = null;
        MeshRenderer[] renderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
            FindObjectsInactive.Exclude);
        foreach (MeshRenderer renderer in renderers)
        {
            if (renderer != null &&
                string.Equals(renderer.name, "Ball_Part", StringComparison.Ordinal) &&
                BuildTerminalShadowHierarchyPath(renderer.transform)
                    .Contains("/UnityMaterialBall/", StringComparison.Ordinal))
            {
                target = renderer;
                break;
            }
        }
        if (target == null)
        {
            throw new InvalidOperationException(
                "Terminal UnityMaterialBall/Ball/Ball_Part was not found.");
        }

        Vector3 focus = SetTerminalShadowCameraPose(camera);
        return $"terminal-shadow-focus-ball: camera={camera.transform.position:R}, " +
               $"rotation={camera.transform.rotation.eulerAngles:R}, focus={focus:R}";
    }

    private static Vector3 SetTerminalShadowCameraPose(Camera camera)
    {
        // TerminalScene sample contract: UnityMaterialBall physical center. Native
        // display proxies can move to the origin after BRG exclusion, so their bounds
        // are not a stable focus source for this mixed-path experiment.
        Vector3 focus = new Vector3(74.0f, 366.116455f, -2418.301f);
        camera.transform.position = focus + new Vector3(3.0f, 1.1f, 6.0f);
        camera.transform.rotation = Quaternion.LookRotation(
            focus - camera.transform.position,
            Vector3.up);
        Physics.SyncTransforms();
        return focus;
    }

    private static string CaptureTerminalShadowOctaveComparison()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal shadow octave comparison requires TerminalScene.unity.");
        }

        bool playMode = EditorApplication.isPlaying;
        bool sceneWasDirty = scene.isDirty;
        Camera camera = ResolveTerminalShadowCamera();
        Omni.RadialCamera driver = camera.GetComponent<Omni.RadialCamera>();
        if (driver == null)
        {
            throw new InvalidOperationException(
                "Terminal Game camera does not have a RadialCamera.");
        }

        Vector3 originalCameraPosition = camera.transform.position;
        Quaternion originalCameraRotation = camera.transform.rotation;
        Vector3 focus = SetTerminalShadowCameraPose(camera);
        MeshRenderer receiver = ResolveTerminalShadowReceiver(scene, camera);
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "TerminalShadowOctave",
            runId);

        Omni.Logical.ScalarField originalNearClip = driver.nearClip;
        Omni.Verification.LightingVerificationCaptureService.Capture octaveOne = null;
        Omni.Verification.LightingVerificationCaptureService.Capture octaveExtreme = null;
        try
        {
            driver.SetViewScale(1f);
            octaveOne = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "octave-1",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);

            driver.SetViewScale(100f);
            octaveExtreme =
                Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                    camera,
                    receiver,
                    outputDirectory,
                    "octave-0p01",
                    physicalBounds: receiver.bounds,
                    requireInputBuffers: false);

            string maskedMetrics = MeasureTerminalShadowDifference(
                octaveExtreme, octaveOne, useReceiverMask: true);
            string fullFrameMetrics = MeasureTerminalShadowDifference(
                octaveExtreme, octaveOne, useReceiverMask: false);
            string result =
                $"terminal-shadow-octave-comparison: output={outputDirectory}, " +
                $"playMode={playMode}, " +
                $"camera={BuildTerminalShadowHierarchyPath(camera.transform)}, " +
                $"cameraPosition={camera.transform.position:R}, focus={focus:R}, " +
                $"log2ViewScale={driver.EffectiveLog2ViewScale:R}, " +
                $"masked=[{maskedMetrics}], fullFrame=[{fullFrameMetrics}]";
            File.WriteAllText(
                Path.Combine(outputDirectory, "metrics.txt"),
                result + Environment.NewLine,
                Encoding.UTF8);
            return result;
        }
        finally
        {
            octaveOne?.Dispose();
            octaveExtreme?.Dispose();
            driver.nearClip = originalNearClip;
            camera.transform.SetPositionAndRotation(
                originalCameraPosition,
                originalCameraRotation);
            Physics.SyncTransforms();
            if (!sceneWasDirty)
            {
                ClearAcceptanceSceneDirtiness(scene);
            }
        }
    }

    private static string CaptureTerminalLightingInputsCurrentBackend()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal lighting input capture requires TerminalScene.unity.");
        }

        RadialSceneBatchBackendMode backend = RadialBatchRendererRegistry.Mode;
        if (backend == RadialSceneBatchBackendMode.BatchRendererGroup &&
            (!RadialSceneBatchRendererService.IsActive ||
             RadialSceneBatchRendererService.ResidentInstanceCount <= 0))
        {
            throw new InvalidOperationException(
                "Terminal Scene BRG is not active; refusing fallback evidence. " +
                RadialSceneBatchRendererService.LastFailureReason);
        }

        bool sceneWasDirty = scene.isDirty;
        Camera camera = ResolveTerminalShadowCamera();
        Omni.RadialCamera driver = camera.GetComponent<Omni.RadialCamera>();
        if (driver == null)
        {
            throw new InvalidOperationException(
                "Terminal Game camera does not have a RadialCamera.");
        }
        MeshRenderer receiver = ResolveTerminalShadowReceiver(scene, camera);
        Vector3 originalCameraPosition = camera.transform.position;
        Quaternion originalCameraRotation = camera.transform.rotation;
        Omni.Logical.ScalarField originalNearClip = driver.nearClip;
        int diagnosticProperty = Shader.PropertyToID("_OmniLightingVerificationMode");
        int originalDiagnostic = Shader.GetGlobalInt(diagnosticProperty);
        string route = backend == RadialSceneBatchBackendMode.BatchRendererGroup
            ? "Omni-SceneBRG"
            : "Omni-Native";
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "TerminalLightingInputsCurrent",
            runId + "-" + route);
        (int Mode, string Name)[] modes =
        {
            (0, "full"),
            (1, "baked-gi"),
            (2, "normal-ws"),
            (3, "main-shadow"),
            (4, "main-unshadowed")
        };

        try
        {
            SetTerminalShadowCameraPose(camera);
            driver.SetViewScale(1f);
            Physics.SyncTransforms();
            foreach ((int mode, string name) in modes)
            {
                Shader.SetGlobalInt(diagnosticProperty, mode);
                Omni.RadialGlobalRenderSystem.MarkDirty();
                using (Omni.Verification.LightingVerificationCaptureService.Capture capture =
                       Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                           camera,
                           receiver,
                           outputDirectory,
                           route + "-" + name,
                           physicalBounds: receiver.bounds,
                           requireInputBuffers: false))
                {
                }
            }

            string result =
                $"terminal-lighting-inputs-current: output={outputDirectory}, " +
                $"route={route}, backend={backend}, " +
                $"active={RadialSceneBatchRendererService.IsActive}, " +
                $"residents={RadialSceneBatchRendererService.ResidentInstanceCount}, " +
                $"camera={BuildTerminalShadowHierarchyPath(camera.transform)}, " +
                $"log2ViewScale={driver.EffectiveLog2ViewScale:R}";
            File.WriteAllText(
                Path.Combine(outputDirectory, "summary.txt"),
                result + Environment.NewLine,
                Encoding.UTF8);
            return result;
        }
        finally
        {
            Shader.SetGlobalInt(diagnosticProperty, originalDiagnostic);
            driver.nearClip = originalNearClip;
            driver.SetIdentityViewScale();
            camera.transform.SetPositionAndRotation(
                originalCameraPosition,
                originalCameraRotation);
            Physics.SyncTransforms();
            if (!sceneWasDirty)
            {
                ClearAcceptanceSceneDirtiness(scene);
            }
        }
    }
    private static string CaptureTerminalShadowNativeProxyComparison()
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException(
                "Terminal native shadow proxy comparison requires Play Mode.");
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal native shadow proxy comparison requires TerminalScene.unity.");
        }

        Camera camera = ResolveTerminalShadowCamera();
        MeshRenderer receiver = ResolveTerminalShadowReceiver(scene, camera);
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "TerminalShadowNativeProxy",
            runId);

        Omni.Verification.LightingVerificationCaptureService.Capture brgOnly = null;
        Omni.Verification.LightingVerificationCaptureService.Capture nativeCaster = null;
        Omni.Verification.LightingVerificationCaptureService.Capture nativeCasterReceiver = null;
        GameObject proxyRoot = null;
        try
        {
            brgOnly = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "brg-only",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
            proxyRoot = CreateTerminalNativeShadowProxy(scene);
            int casterCount = proxyRoot.transform.childCount;
            nativeCaster = Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                receiver,
                outputDirectory,
                "native-caster",
                physicalBounds: receiver.bounds,
                requireInputBuffers: false);
            CreateTerminalNativeShadowReceiverProxy(receiver, proxyRoot.transform);
            nativeCasterReceiver =
                Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                    camera,
                    receiver,
                    outputDirectory,
                    "native-caster-receiver",
                    physicalBounds: receiver.bounds,
                    requireInputBuffers: false);

            string casterMasked = MeasureTerminalShadowDifference(
                nativeCaster, brgOnly, useReceiverMask: true);
            string casterFull = MeasureTerminalShadowDifference(
                nativeCaster, brgOnly, useReceiverMask: false);
            string receiverMasked = MeasureTerminalShadowDifference(
                nativeCasterReceiver, nativeCaster, useReceiverMask: true);
            string receiverFull = MeasureTerminalShadowDifference(
                nativeCasterReceiver, nativeCaster, useReceiverMask: false);
            string result =
                $"terminal-shadow-native-proxy: output={outputDirectory}, " +
                $"casterRenderers={casterCount}, " +
                $"casterVsBrgMasked=[{casterMasked}], " +
                $"casterVsBrgFull=[{casterFull}], " +
                $"receiverVsCasterMasked=[{receiverMasked}], " +
                $"receiverVsCasterFull=[{receiverFull}]";
            File.WriteAllText(
                Path.Combine(outputDirectory, "metrics.txt"),
                result + Environment.NewLine,
                Encoding.UTF8);
            return result;
        }
        finally
        {
            brgOnly?.Dispose();
            nativeCaster?.Dispose();
            nativeCasterReceiver?.Dispose();
            if (proxyRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(proxyRoot);
            }
        }
    }

    private static GameObject CreateTerminalNativeShadowProxy(Scene scene)
    {
        var root = new GameObject("[Omni] Terminal Native Shadow Proxy");
        SceneManager.MoveGameObjectToScene(root, scene);
        MeshRenderer[] renderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(
            FindObjectsInactive.Exclude);
        int created = 0;
        foreach (MeshRenderer source in renderers)
        {
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy ||
                !BuildTerminalShadowHierarchyPath(source.transform)
                    .Contains("/UnityMaterialBall/", StringComparison.Ordinal))
            {
                continue;
            }

            MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
            if (sourceFilter == null || sourceFilter.sharedMesh == null)
            {
                continue;
            }

            var proxy = new GameObject(source.name + " [Native Shadow Proxy]");
            proxy.transform.SetParent(root.transform, worldPositionStays: false);
            proxy.transform.SetPositionAndRotation(
                source.transform.position,
                source.transform.rotation);
            proxy.transform.localScale = source.transform.lossyScale;
            proxy.layer = source.gameObject.layer;
            proxy.AddComponent<RadialSceneBatchRendererExclusion>();
            proxy.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
            MeshRenderer proxyRenderer = proxy.AddComponent<MeshRenderer>();
            proxyRenderer.sharedMaterials = source.sharedMaterials;
            proxyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            proxyRenderer.receiveShadows = false;
            proxyRenderer.renderingLayerMask = source.renderingLayerMask;
            created++;
        }

        if (created == 0)
        {
            UnityEngine.Object.DestroyImmediate(root);
            throw new InvalidOperationException(
                "Terminal UnityMaterialBall did not provide any native shadow proxy renderers.");
        }

        return root;
    }

    private static void CreateTerminalNativeShadowReceiverProxy(
        MeshRenderer source,
        Transform parent)
    {
        MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
        if (sourceFilter == null || sourceFilter.sharedMesh == null)
        {
            throw new InvalidOperationException(
                "Terminal shadow receiver does not have a MeshFilter mesh.");
        }

        var proxy = new GameObject(source.name + " [Native Shadow Receiver Proxy]");
        proxy.transform.SetParent(parent, worldPositionStays: false);
        proxy.transform.SetPositionAndRotation(
            source.transform.position + Vector3.up * 0.003f,
            source.transform.rotation);
        proxy.transform.localScale = source.transform.lossyScale;
        proxy.layer = source.gameObject.layer;
        proxy.AddComponent<RadialSceneBatchRendererExclusion>();
        proxy.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
        MeshRenderer proxyRenderer = proxy.AddComponent<MeshRenderer>();
        proxyRenderer.sharedMaterials = source.sharedMaterials;
        proxyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        proxyRenderer.receiveShadows = true;
        proxyRenderer.renderingLayerMask = source.renderingLayerMask;
        proxyRenderer.lightmapIndex = source.lightmapIndex;
        proxyRenderer.lightmapScaleOffset = source.lightmapScaleOffset;
        proxyRenderer.realtimeLightmapIndex = source.realtimeLightmapIndex;
        proxyRenderer.realtimeLightmapScaleOffset = source.realtimeLightmapScaleOffset;
    }

    private static Camera ResolveTerminalShadowCamera()
    {
        Camera camera = Camera.main;
        if (camera != null && camera.enabled && camera.gameObject.activeInHierarchy)
        {
            return camera;
        }

        foreach (Camera candidate in Camera.allCameras)
        {
            if (candidate != null && candidate.enabled &&
                candidate.gameObject.activeInHierarchy &&
                candidate.cameraType == CameraType.Game)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "No active Game camera was found for Terminal shadow verification.");
    }

    private static Light ResolveTerminalShadowLight(Scene scene)
    {
        Light best = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (Light light in root.GetComponentsInChildren<Light>(true))
        {
            // SceneTransitionManager switches the same MainLight on and off in
            // beginCameraRendering for MainCamera and ScreenCamera.  The value
            // observed between camera renders therefore describes only the last
            // rendered camera and is not a stable eligibility condition.
            if (light == null || !light.gameObject.activeInHierarchy ||
                light.type != LightType.Directional || light.shadows == LightShadows.None)
            {
                continue;
            }

            if (best == null ||
                string.Equals(light.name, "MainLight", StringComparison.Ordinal) ||
                light.intensity > best.intensity)
            {
                best = light;
            }
        }

        return best ?? throw new InvalidOperationException(
            "No active shadow-casting Directional Light was found in TerminalScene.");
    }

    private static MeshRenderer ResolveTerminalShadowReceiver(Scene scene, Camera camera)
    {
        MeshRenderer best = null;
        float bestScore = float.NegativeInfinity;
        Vector3 cameraPosition = camera.transform.position;
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer == null || !renderer.enabled ||
                !renderer.gameObject.activeInHierarchy || !renderer.receiveShadows ||
                !IsTerminalShadowReceiverName(renderer.name))
            {
                continue;
            }

            Bounds bounds = renderer.bounds;
            Vector3 viewport = camera.WorldToViewportPoint(bounds.center);
            if (viewport.z <= camera.nearClipPlane || viewport.z >= camera.farClipPlane ||
                viewport.x < -0.25f || viewport.x > 1.25f ||
                viewport.y < -0.25f || viewport.y > 1.25f)
            {
                continue;
            }

            float distance = Vector3.Distance(cameraPosition, bounds.center);
            float centerBias =
                Mathf.Abs(viewport.x - 0.5f) + Mathf.Abs(viewport.y - 0.5f);
            float receiverBias = string.Equals(
                    renderer.name, "Floor", StringComparison.OrdinalIgnoreCase)
                ? 1000f
                : renderer.name.IndexOf(
                    "Floor", StringComparison.OrdinalIgnoreCase) >= 0
                    ? 500f
                    : 0f;
            float score = receiverBias - distance - (centerBias * 10f);
            if (score > bestScore)
            {
                best = renderer;
                bestScore = score;
            }
        }

        return best ?? throw new InvalidOperationException(
            "No visible Terminal floor or wall receiver was found in the Game camera.");
    }

    private static bool IsTerminalShadowReceiverName(string name)
    {
        return name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Room", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string MeasureTerminalShadowDifference(
        Omni.Verification.LightingVerificationCaptureService.Capture shadowOn,
        Omni.Verification.LightingVerificationCaptureService.Capture shadowOff,
        bool useReceiverMask)
    {
        if (shadowOn == null || shadowOff == null ||
            shadowOn.Width != shadowOff.Width || shadowOn.Height != shadowOff.Height)
        {
            throw new ArgumentException("Terminal shadow capture dimensions must match.");
        }

        const float affectedThreshold = 0.0001f;
        int sampleCount = 0;
        int affectedCount = 0;
        double affectedDarkeningSum = 0d;
        float maximumDarkening = 0f;
        for (int index = 0; index < shadowOn.Pixels.Length; index++)
        {
            if (useReceiverMask && (!shadowOn.Mask[index] || !shadowOff.Mask[index]))
            {
                continue;
            }

            Color on = shadowOn.Pixels[index];
            Color off = shadowOff.Pixels[index];
            float onLuminance = 0.2126f * on.r + 0.7152f * on.g + 0.0722f * on.b;
            float offLuminance = 0.2126f * off.r + 0.7152f * off.g + 0.0722f * off.b;
            float darkening = Mathf.Max(0f, offLuminance - onLuminance);
            sampleCount++;
            maximumDarkening = Mathf.Max(maximumDarkening, darkening);
            if (darkening <= affectedThreshold)
            {
                continue;
            }

            affectedCount++;
            affectedDarkeningSum += darkening;
        }

        float affectedRatio = sampleCount > 0 ? (float)affectedCount / sampleCount : 0f;
        float affectedMean = affectedCount > 0
            ? (float)(affectedDarkeningSum / affectedCount)
            : 0f;
        return string.Format(
            CultureInfo.InvariantCulture,
            "samples={0}, affected={1}, affectedRatio={2:F6}, affectedMean={3:F6}, max={4:F6}",
            sampleCount,
            affectedCount,
            affectedRatio,
            affectedMean,
            maximumDarkening);
    }

    private static string MeasureTerminalColorDifference(
        Omni.Verification.LightingVerificationCaptureService.Capture first,
        Omni.Verification.LightingVerificationCaptureService.Capture second,
        bool lowerFrameOnly)
    {
        if (first == null || second == null || first.Width != second.Width ||
            first.Height != second.Height)
        {
            throw new ArgumentException("Terminal color capture dimensions must match.");
        }

        // GetPixelsは左下原点。PNGの上から59%以降と同じ床領域を測る。
        int endY = lowerFrameOnly ? first.Height - Mathf.RoundToInt(first.Height * .59f) : first.Height;
        int changed = 0;
        int samples = 0;
        double channelErrorSum = 0d;
        float maximum = 0f;
        for (int y = 0; y < endY; y++)
        for (int x = 0; x < first.Width; x++)
        {
            int index = y * first.Width + x;
            Color a = first.Pixels[index];
            Color b = second.Pixels[index];
            float red = Mathf.Abs(a.r - b.r);
            float green = Mathf.Abs(a.g - b.g);
            float blue = Mathf.Abs(a.b - b.b);
            float pixelMaximum = Mathf.Max(red, green, blue);
            channelErrorSum += red + green + blue;
            maximum = Mathf.Max(maximum, pixelMaximum);
            if (pixelMaximum > 3f / 255f) changed++;
            samples++;
        }
        return string.Format(CultureInfo.InvariantCulture,
            "samples={0}, changed={1}, meanRgb={2:F8}, max={3:F6}",
            samples, changed, samples > 0 ? channelErrorSum / (samples * 3d) : 0d,
            maximum);
    }

    private static int CountTerminalChangedLowerFramePixels(
        Omni.Verification.LightingVerificationCaptureService.Capture first,
        Omni.Verification.LightingVerificationCaptureService.Capture second)
    {
        int changed = 0;
        for (int y = 0; y < first.Height - Mathf.RoundToInt(first.Height * .59f); y++)
        for (int x = 0; x < first.Width; x++)
        {
            int index = y * first.Width + x;
            Color a = first.Pixels[index];
            Color b = second.Pixels[index];
            if (Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g),
                    Mathf.Abs(a.b - b.b)) > 3f / 255f)
            {
                changed++;
            }
        }
        return changed;
    }

    private static bool IsTerminalShadowDiagnosticRenderer(string name)
    {
        return name == "Ball_Part" ||
               name == "Bottom_Cap" ||
               name == "Front_Part" ||
               name == "Front_Part_Logo" ||
               name == "Back_Part_1" ||
               name == "Back_Part_2" ||
               name == "Back_Part_Logo" ||
               name == "Rings" ||
               name == "Stand_Logo" ||
               name == "Stand_Part_1" ||
               name == "Stand_Part_2" ||
               name == "Floor Center" ||
               name == "Floor Center Recessed" ||
               name == "Terminal_SubRoom_ShadowCaster" ||
               name == "Terminal_SubRoom_ShadowCaster_02" ||
               name == "Floor Sides";
    }

    private static string BuildTerminalShadowHierarchyPath(Transform transform)
    {
        string path = transform.name;
        while (transform.parent != null)
        {
            transform = transform.parent;
            path = transform.name + "/" + path;
        }
        return path;
    }


    private static string SwitchRenderingMode(RadialRenderingSwitch.RenderingMode mode)
    {
        RadialRenderingSwitch.RadialRenderingSwitchResult result =
            RadialRenderingSwitch.TrySwitch(mode);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Rendering switch to {mode} failed at {result.FailedAt}: " +
                $"target={result.TargetAsset}, reason={result.Reason}, " +
                $"rollback={result.RollbackSucceeded}");
        }

        SceneView.RepaintAll();
        return $"Rendering mode={mode}, cameras={result.FinalState.CamerasWithRadialEnabled}/" +
               $"{result.FinalState.CamerasTotal}, materials=" +
               $"{result.FinalState.Materials.AppliedSlots}/" +
               $"{result.FinalState.Materials.ApplicableSlots}";
    }

    /// <summary>
    /// Omni Manager の「プロジェクト全体」の切替と同じ手順（材質の走査、Project 範囲の材質の切替、ロード済み Scene の Camera）を
    /// 画面を介さずに実行します。切替は追跡中の資産を書き換えます。
    /// </summary>
    private static string SwitchProjectRenderingMode(RadialRenderingSwitch.RenderingMode mode)
    {
        DiscardUnsavedLoadedScenes();
        var targets = new System.Collections.Generic.List<Material>();
        var seen = new System.Collections.Generic.HashSet<Material>();
        foreach (MaterialEntry entry in OmniMaterialScanner.ScanWritableProjectAssets().Entries)
        {
            if (entry == null || entry.IsExcluded || entry.SourceMaterial == null || !seen.Add(entry.SourceMaterial))
            {
                continue;
            }

            targets.Add(entry.SourceMaterial);
        }

        RadialRenderingSwitch.RadialRenderingSwitchResult project =
            RadialRenderingSwitch.TrySwitchProjectMaterials(mode, targets);
        if (!project.IsCompleted)
        {
            throw new InvalidOperationException(
                $"Project switch to {mode} did not complete: targets={targets.Count}, " +
                $"failedAt={project.FailedAt}, reason={project.Reason}");
        }

        RadialRenderingSwitch.RadialRenderingSwitchResult cameras =
            RadialRenderingSwitch.TrySwitchLoadedSceneCameras(mode);
        return $"Project switch mode={mode}, targets={targets.Count}, projectSucceeded={project.Succeeded}, " +
               $"camerasSucceeded={cameras.Succeeded}, reason={project.Reason}";
    }

    /// <summary>
    /// ロード済みSceneの全 VisualEffect の状態（生きている粒子数、カリング、再生の状態）を返します。読み取りだけです。
    /// 標準と対数で VFX の見え方が違う件の調査用です（Play Mode で、同じ再生時間に呼びます）。
    /// </summary>
    private static string ReportVfxState()
    {
        var builder = new System.Text.StringBuilder();
        UnityEngine.VFX.VisualEffect[] effects =
            UnityEngine.Object.FindObjectsByType<UnityEngine.VFX.VisualEffect>(
                FindObjectsInactive.Include);
        System.Array.Sort(effects, (left, right) => string.CompareOrdinal(left.name, right.name));
        int alive = 0;
        foreach (UnityEngine.VFX.VisualEffect effect in effects)
        {
            alive += effect.aliveParticleCount;
            builder.Append(effect.name)
                .Append(" | active=").Append(effect.isActiveAndEnabled)
                .Append(" | alive=").Append(effect.aliveParticleCount)
                .Append(" | culled=").Append(effect.culled)
                .Append(" | pause=").Append(effect.pause)
                .Append(" | rate=").Append(effect.playRate)
                .Append(" | asset=").Append(effect.visualEffectAsset != null ? effect.visualEffectAsset.name : "(none)")
                .Append(" | pos=").Append(effect.transform.position.ToString("F1"))
                .AppendLine();
        }

        return "playing=" + Application.isPlaying + ", time=" + Time.timeSinceLevelLoad.ToString("F1") +
               ", effects=" + effects.Length + ", aliveTotal=" + alive + "\n" + builder;
    }

    /// <summary>
    /// 未保存の変更があるロード済みSceneを、保存せずに閉じて、同じ Scene を開き直します（変更は破棄されます）。
    /// Project 範囲の切替は未保存の Scene があると拒否されるため、自動化の実行前にだけ使います。
    /// パスの無い（保存されていない）Scene は開き直せないので、そのまま失われます。
    /// </summary>
    private static void DiscardUnsavedLoadedScenes()
    {
        var paths = new System.Collections.Generic.List<string>();
        bool anyDirty = false;
        for (int index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
        {
            UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(index);
            if (!string.IsNullOrEmpty(scene.path))
            {
                paths.Add(scene.path);
            }

            anyDirty |= scene.isDirty;
        }

        if (!anyDirty)
        {
            return;
        }

        UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
            UnityEditor.SceneManagement.NewSceneMode.Single);
        for (int index = 0; index < paths.Count; index++)
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                paths[index],
                index == 0
                    ? UnityEditor.SceneManagement.OpenSceneMode.Single
                    : UnityEditor.SceneManagement.OpenSceneMode.Additive);
        }
    }

    /// <summary>固定カタログ上の検証Sceneの主操作Cameraへ、自由飛行と共通操作を冪等に配線します。</summary>
    private static string InstallVerificationSceneControls()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException(
                "Verification scene controls installation requires Edit Mode.");
        }

        Omni.Verification.Editor.OmniVerificationFlyCameraSceneInstaller.InstallAll();
        return "Installed verification fly cameras and scene controls for the explicit scene catalog.";
    }

    /// <summary>共通カリング診断状態を返します。</summary>
    private static string ReportSceneCullingState()
    {
        return "useCulling=" + Omni.Logical.OmniCullingDebug.UseCulling;
    }

    /// <summary>共通カリング診断状態を切り替え、次のScene View描画だけを要求します。</summary>
    private static string SetSceneCullingForDiagnostics(bool useCulling)
    {
        Omni.Logical.OmniCullingDebug.UseCulling = useCulling;
        SceneView.RepaintAll();
        return ReportSceneCullingState();
    }

    /// <summary>世代番号を0に戻さず、Domain Reload完了を外部から判定可能にします。</summary>
    private static int GetNextDomainReloadGeneration(int currentGeneration)
    {
        return currentGeneration == int.MaxValue ? 1 : currentGeneration + 1;
    }

    /// <summary>応答を書き終えた次のEditor更新でDomain Reloadを要求します。</summary>
    private static string RequestDomainReloadForDiagnostics()
    {
        int requestedGeneration = GetNextDomainReloadGeneration(
            s_DomainReloadGeneration);
        SessionState.SetInt(
            RequestedDomainReloadGenerationSessionStateKey,
            requestedGeneration);
        EditorApplication.delayCall += EditorUtility.RequestScriptReload;
        return $"requestedGeneration={requestedGeneration}, " +
               $"currentGeneration={s_DomainReloadGeneration}";
    }

    /// <summary>Domain Reload要求と現在世代を、外部runner用の安定形式で返します。</summary>
    private static string ReportDomainReloadState()
    {
        int requestedGeneration = SessionState.GetInt(
            RequestedDomainReloadGenerationSessionStateKey,
            0);
        bool completed = requestedGeneration != 0 &&
                         requestedGeneration == s_DomainReloadGeneration;
        return $"generation={s_DomainReloadGeneration}, " +
               $"requestedGeneration={requestedGeneration}, completed={completed}";
    }

    private static string GetEditorBrgStrippingMode()
    {
        foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
        {
            Type type = assembly.GetType(
                "UnityEditor.Rendering.EditorGraphicsSettings", false);
            PropertyInfo property = type?.GetProperty(
                "batchRendererGroupShaderStrippingMode",
                BindingFlags.Public | BindingFlags.Static);
            if (property != null) return property.GetValue(null)?.ToString() ?? "<null>";
        }
        return "<unavailable>";
    }

    private static string GenerateRadialVfx()
    {
        if (!RadialVfxBackend.GenerateForLoadedScenes(out string error))
            throw new InvalidOperationException("Radial VFX generation failed: " + error);

        RadialVfxSceneState state = RadialVfxBackend.ScanLoadedScenes();
        return $"Radial VFX: state={state.Backend}, ready={state.ReadyAssets}/{state.RequiredAssets}";
    }

    /// <summary>
    /// 統合回帰 Fixture の VFX の対数用の写しを、Scene の開閉状態に依存せずに作ります。
    /// loaded-scene コマンドの 0/0 を成功証拠として扱わないための専用入口です。
    /// </summary>
    private static string GenerateRenderingRegressionVfx()
    {
        string[] assetPaths =
        {
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_Quad.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_Mesh.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_Strip.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_ShaderGraph.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_LitDecal.vfx",
            "Assets/Developer/Verification/Core/Generated/VFX/VFX_SoftParticle.vfx",
        };
        if (!RadialVfxBackend.GenerateForAssetPaths(assetPaths, out string error))
        {
            throw new InvalidOperationException(
                "Rendering regression VFX generation failed: " + error);
        }

        RadialVfxSceneState state = RadialVfxBackend.ScanAssetPaths(assetPaths);
        if (!state.IsReady || state.RequiredAssets != assetPaths.Length)
        {
            throw new InvalidOperationException(
                $"Rendering regression VFX generation incomplete: " +
                $"state={state.Backend}, ready={state.ReadyAssets}/{state.RequiredAssets}, " +
                $"stale={state.StaleAssets}, faulted={state.FaultedAssets}.");
        }

        return $"Rendering regression VFX: state={state.Backend}, " +
               $"ready={state.ReadyAssets}/{state.RequiredAssets}";
    }
    /// <summary>
    /// 有効なBuild Settings Sceneが参照するVFXを集め、対数用の写しが無いか古いものを
    /// 作り直します。Scene assetは保存変更しません。
    /// </summary>
    private static string GenerateBuildRadialVfx()
    {
        var assetPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes)
        {
            if (!buildScene.enabled || string.IsNullOrEmpty(buildScene.path))
            {
                continue;
            }

            foreach (string dependency in AssetDatabase.GetDependencies(buildScene.path, true))
            {
                if (dependency.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase))
                {
                    assetPaths.Add(dependency);
                }
            }
        }

        if (!RadialVfxBackend.GenerateForAssetPaths(assetPaths, out string error))
        {
            throw new InvalidOperationException(
                "Build VFX generation failed: " + error);
        }

        return $"Build VFX generation completed: assets={assetPaths.Count}";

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
    /// 計測に必要なフレーム数を、利用者の Preferences を変えずに確保します。公開APIが無いため、開発用のここだけで使います。
    /// </summary>
    private static void ExtendProfilerHistory()
    {
        System.Reflection.MethodInfo setter = typeof(UnityEditorInternal.ProfilerDriver).GetMethod(
            "SetMaxFrameHistoryLength",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        if (setter == null)
        {
            throw new MissingMethodException("ProfilerDriver.SetMaxFrameHistoryLength");
        }

        setter.Invoke(null, new object[] { 4096 });
    }

    /// <summary>
    /// 起動中EditorでProfiler履歴を120 frame warmup＋600 frame採取し、.dataへ保存します。
    /// 保存完了後にIPC応答を書き込むため、要求受付は非同期です。
    /// </summary>
    private static void BeginProfilerCapture(
        string requestId,
        string command,
        bool cpuOnly)
    {
        ExtendProfilerHistory();
        string outputPath = GetProfilerCaptureOutputPath(command);
        if (cpuOnly)
        {
            OmniProfilerCaptureSession.BeginDefaultCpuOnly(
                outputPath,
                (succeeded, message) => WriteResponse(requestId, succeeded, message));
        }
        else
        {
            OmniProfilerCaptureSession.BeginDefault(
                outputPath,
                (succeeded, message) => WriteResponse(requestId, succeeded, message));
        }
    }

    /// <summary>
    /// Garden比較用にRadialワープ状態を一時指定し、CPU-only Profiler収集を開始します。
    /// </summary>
    private static void BeginRadialProfilerCapture(string requestId, string command)
    {
        ExtendProfilerHistory();
        string outputPath = GetRadialProfilerCaptureOutputPath(
            command,
            out bool warpEnabled);
        OmniProfilerCaptureSession.BeginDefaultCpuOnlyWithWarpEnabled(
            outputPath,
            warpEnabled,
            (succeeded, message) => WriteResponse(
                requestId,
                succeeded,
                message + "; capturedWarpEnabled=" +
                    warpEnabled.ToString().ToLowerInvariant()));
    }

    /// <summary>Garden Playの300 warmup/1000 sample CPU計測を開始します。</summary>
    private static void BeginPlayBrgProfilerCapture(string requestId, string command)
    {
        ExtendProfilerHistory();
        string outputPath = command
            .Substring(CapturePlayBrgProfilerCommandPrefix.Length).Trim();
        outputPath = ValidateProfilerCaptureOutputPath(
            outputPath, CapturePlayBrgProfilerCommandName);
        OmniProfilerCaptureSession.BeginPlayModeCpuOnly(
            outputPath,
            300,
            1000,
            (succeeded, message) => WriteResponse(
                requestId,
                succeeded,
                message + "; warmup=300; sample=1000; profileEditor=false"));
    }

    /// <summary>
    /// 比較判定には使用しない固定35 frameのRadial CPU診断を開始します。
    /// </summary>
    private static void BeginDiagnosticRadialProfilerCapture(
        string requestId,
        string command)
    {
        ExtendProfilerHistory();
        string outputPath = GetDiagnosticRadialProfilerCaptureOutputPath(
            command,
            out bool warpEnabled);
        OmniProfilerCaptureSession.BeginDiagnosticCpuOnlyWithWarpEnabled(
            outputPath,
            warpEnabled,
            (succeeded, message) => WriteResponse(
                requestId,
                succeeded,
                message + "; diagnosticOnly=true; validForComparison=false" +
                    "; warmup=5; sample=30; capturedWarpEnabled=" +
                    warpEnabled.ToString().ToLowerInvariant()));
    }

    /// <summary>
    /// 比較判定には使わない35 frameの論理Scene View往復操作診断を開始します。
    /// </summary>
    private static void BeginDiagnosticMotionRadialProfilerCapture(
        string requestId,
        string command)
    {
        ExtendProfilerHistory();
        string outputPath = GetDiagnosticMotionRadialProfilerCaptureOutputPath(
            command,
            out bool warpEnabled);
        OmniProfilerCaptureSession.BeginDiagnosticCpuOnlyWithCameraMotionAndWarpEnabled(
            outputPath,
            warpEnabled,
            (succeeded, message) => WriteResponse(
                requestId,
                succeeded,
                message + "; diagnosticOnly=true; cameraMotion=true" +
                    "; validForComparison=false; warmup=5; sample=30" +
                    "; capturedWarpEnabled=" +
                    warpEnabled.ToString().ToLowerInvariant()));
    }

    private static string CaptureTerminalDecalOctaveIsolation()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying ||
            !string.Equals(scene.path, "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal decal octave isolation requires TerminalScene in Edit Mode.");
        }

        if (RadialBatchRendererRegistry.Mode !=
                RadialSceneBatchBackendMode.BatchRendererGroup ||
            !RadialSceneBatchRendererService.IsActive ||
            RadialSceneBatchRendererService.ResidentInstanceCount <= 0)
        {
            throw new InvalidOperationException(
                "Terminal BRG is not active; refusing fallback evidence.");
        }

        bool sceneWasDirty = scene.isDirty;
        Camera camera = ResolveTerminalShadowCamera();
        Omni.RadialCamera driver = camera.GetComponent<Omni.RadialCamera>();
        if (driver == null)
        {
            throw new InvalidOperationException("Terminal Game camera lacks RadialCamera.");
        }

        MeshRenderer receiver = ResolveTerminalShadowReceiver(scene, camera);
        var projectors = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<
                UnityEngine.Rendering.Universal.DecalProjector>(true))
            .Where(projector => projector != null)
            .ToArray();
        bool[] originalEnabled = projectors.Select(projector => projector.enabled).ToArray();
        Omni.Logical.ScalarField originalNearClip = driver.nearClip;
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults", "TerminalDecalOctave", runId);
        var captures = new Omni.Verification.LightingVerificationCaptureService.Capture[2, 3];
        float[] viewScales = { 100f, 1f, 100f };
        try
        {
            for (int projectorMode = 0; projectorMode < 2; projectorMode++)
            {
                if (projectorMode == 1)
                {
                    for (int index = 0; index < projectors.Length; index++)
                    {
                        projectors[index].enabled = false;
                    }
                }

                for (int stepIndex = 0; stepIndex < viewScales.Length; stepIndex++)
                {
                    driver.SetViewScale(viewScales[stepIndex]);
                    captures[projectorMode, stepIndex] =
                        Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                            camera, receiver, outputDirectory,
                            $"projectors-{(projectorMode == 0 ? "on" : "off")}-step-{stepIndex}",
                            width: 900, height: 1000,
                            physicalBounds: receiver.bounds,
                            requireInputBuffers: false);
                    if (!RadialSceneBatchRendererService.IsActive ||
                        RadialSceneBatchRendererService.ResidentInstanceCount <= 0)
                    {
                        throw new InvalidOperationException(
                            "Terminal BRG became inactive during capture.");
                    }
                }
            }

            var result = new StringBuilder();
            result.AppendLine($"output={outputDirectory}");
            result.AppendLine($"camera={BuildTerminalShadowHierarchyPath(camera.transform)}, " +
                $"position={camera.transform.position:R}, rotation={camera.transform.rotation:R}");
            result.AppendLine($"receiver={BuildTerminalShadowHierarchyPath(receiver.transform)}, " +
                $"projectors={projectors.Length}, enabled={originalEnabled.Count(value => value)}, " +
                $"log2ViewScale={driver.EffectiveLog2ViewScale:R}, " +
                $"brgResidents={RadialSceneBatchRendererService.ResidentInstanceCount}");
            for (int projectorMode = 0; projectorMode < 2; projectorMode++)
            {
                string label = projectorMode == 0 ? "on" : "off";
                result.AppendLine($"projectors-{label} scales=" +
                    string.Join(",", Enumerable.Range(0, 3).Select(index =>
                        Omni.RadialSettings.RadialScale.ToString("R",
                            CultureInfo.InvariantCulture))));
                result.AppendLine($"projectors-{label} 0.01-vs-1 masked=[" +
                    MeasureTerminalShadowDifference(captures[projectorMode, 0],
                        captures[projectorMode, 1], useReceiverMask: true) + "]");
                result.AppendLine($"projectors-{label} 0.01-vs-1 lowerFrame=[" +
                    MeasureTerminalColorDifference(captures[projectorMode, 0],
                        captures[projectorMode, 1], lowerFrameOnly: true) + "]");
                result.AppendLine($"projectors-{label} return masked=[" +
                    MeasureTerminalShadowDifference(captures[projectorMode, 0],
                        captures[projectorMode, 2], useReceiverMask: true) + "]");
                result.AppendLine($"projectors-{label} return lowerFrame=[" +
                    MeasureTerminalColorDifference(captures[projectorMode, 0],
                        captures[projectorMode, 2], lowerFrameOnly: true) + "]");
            }
            result.AppendLine("projector contribution lowerFrame=[" +
                MeasureTerminalColorDifference(captures[0, 0], captures[1, 0],
                    lowerFrameOnly: true) + "]");
            int projectorContributionPixels = CountTerminalChangedLowerFramePixels(
                captures[0, 0], captures[1, 0]);
            if (projectorContributionPixels < 32)
            {
                throw new InvalidOperationException(
                    "Terminal Projectors did not contribute visible floor pixels; " +
                    "the OctaveStep comparison cannot be accepted. Captures: " +
                    outputDirectory);
            }

            Directory.CreateDirectory(outputDirectory);
            File.WriteAllText(Path.Combine(outputDirectory, "metrics.txt"),
                result.ToString(), Encoding.UTF8);
            return "terminal-decal-octave-isolation: " + result.ToString();
        }
        finally
        {
            foreach (var capture in captures)
            {
                capture?.Dispose();
            }
            driver.nearClip = originalNearClip;
            for (int index = 0; index < projectors.Length; index++)
            {
                if (projectors[index] != null)
                {
                    projectors[index].enabled = originalEnabled[index];
                }
            }
            Physics.SyncTransforms();
            if (!sceneWasDirty)
            {
                ClearAcceptanceSceneDirtiness(scene);
            }
        }
    }

    /// <summary>Terminalの正式な720 frame Scene View移動計測を開始します。</summary>
    private static void BeginTerminalSceneViewProfilerCapture(
        string requestId,
        string command)
    {
        ExtendProfilerHistory();
        string outputPath=GetTerminalSceneViewProfilerCaptureOutputPath(
            command,
            out bool warpEnabled,
            out bool suppressHoverRefresh);
        OmniProfilerCaptureSession.BeginDefaultCpuOnlyWithCameraMotionAndWarpEnabled(
            outputPath,
            warpEnabled,
            suppressHoverRefresh,
            (succeeded,message)=>WriteResponse(
                requestId,
                succeeded,
                message+"; cameraMotion=true; validForComparison=true"+
                    "; warmup=120; sample=600; capturedWarpEnabled="+
                    warpEnabled+"; suppressHoverRefresh="+suppressHoverRefresh));
    }

    private static string GetProfilerCaptureOutputPath(string command)
    {
        string prefix;
        if (command.StartsWith(CaptureProfilerCpuCommandPrefix, StringComparison.Ordinal))
        {
            prefix = CaptureProfilerCpuCommandPrefix;
        }
        else if (command.StartsWith(CaptureProfilerCommandPrefix, StringComparison.Ordinal))
        {
            prefix = CaptureProfilerCommandPrefix;
        }
        else
        {
            throw new ArgumentException(
                "Profiler captureにはCPU-onlyまたはGPU対応commandと.dataの絶対パスを指定してください。",
                nameof(command));
        }

        string outputPath = command.Substring(prefix.Length).Trim();
        return ValidateProfilerCaptureOutputPath(outputPath, "Profiler capture");
    }

    /// <summary>
    /// true/falseの比較条件と.data出力先を、Windowsドライブ区切りを壊さず解析します。
    /// </summary>
    private static string GetRadialProfilerCaptureOutputPath(
        string command,
        out bool warpEnabled)
    {
        if (!command.StartsWith(
                CaptureProfilerCpuRadialCommandPrefix,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "capture-sceneview-profiler-cpu-radialには " +
                "capture-sceneview-profiler-cpu-radial:<true|false>:<.data絶対パス> " +
                "を指定してください。",
                nameof(command));
        }

        string arguments = command.Substring(
            CaptureProfilerCpuRadialCommandPrefix.Length);
        int modeSeparatorIndex = arguments.IndexOf(':');
        if (modeSeparatorIndex <= 0 || modeSeparatorIndex >= arguments.Length - 1)
        {
            throw new ArgumentException(
                "capture-sceneview-profiler-cpu-radialにはtrue/falseと.data絶対パスが必要です。",
                nameof(command));
        }

        string warpEnabledText = arguments.Substring(0, modeSeparatorIndex).Trim();
        if (string.Equals(warpEnabledText, "true", StringComparison.Ordinal))
        {
            warpEnabled = true;
        }
        else if (string.Equals(warpEnabledText, "false", StringComparison.Ordinal))
        {
            warpEnabled = false;
        }
        else
        {
            throw new ArgumentException(
                "capture-sceneview-profiler-cpu-radialのワープ状態には小文字のtrueまたはfalseを指定してください。",
                nameof(command));
        }

        string outputPath = arguments.Substring(modeSeparatorIndex + 1).Trim();
        return ValidateProfilerCaptureOutputPath(
            outputPath,
            CaptureProfilerCpuRadialCommandName);
    }

    private static string GetDiagnosticRadialProfilerCaptureOutputPath(
        string command,
        out bool warpEnabled)
    {
        return GetWarpedProfilerCaptureOutputPath(
            command,
            CaptureProfilerCpuDiagnosticRadialCommandName,
            CaptureProfilerCpuDiagnosticRadialCommandPrefix,
            out warpEnabled);
    }

    private static string GetDiagnosticMotionRadialProfilerCaptureOutputPath(
        string command,
        out bool warpEnabled)
    {
        return GetWarpedProfilerCaptureOutputPath(
            command,
            CaptureProfilerCpuDiagnosticMotionRadialCommandName,
            CaptureProfilerCpuDiagnosticMotionRadialCommandPrefix,
            out warpEnabled);
    }

    private static string GetTerminalSceneViewProfilerCaptureOutputPath(
        string command,
        out bool warpEnabled,
        out bool suppressHoverRefresh)
    {
        if (!command.StartsWith(
                CaptureTerminalSceneViewProfilerCommandPrefix,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                CaptureTerminalSceneViewProfilerCommandName+
                "には<true|false>:<true|false>:<.data絶対パス>を指定してください。",
                nameof(command));
        }

        string arguments=command.Substring(
            CaptureTerminalSceneViewProfilerCommandPrefix.Length);
        int warpSeparator=arguments.IndexOf(':');
        int hoverSeparator=warpSeparator<0?-1:arguments.IndexOf(':',warpSeparator+1);
        if (warpSeparator<=0||hoverSeparator<=warpSeparator+1||
            hoverSeparator>=arguments.Length-1)
        {
            throw new ArgumentException(
                CaptureTerminalSceneViewProfilerCommandName+
                "にはwarp、hover停止、.data絶対パスが必要です。",
                nameof(command));
        }

        warpEnabled=ParseLowercaseBoolean(
            arguments.Substring(0,warpSeparator),"warpEnabled",command);
        suppressHoverRefresh=ParseLowercaseBoolean(
            arguments.Substring(warpSeparator+1,hoverSeparator-warpSeparator-1),
            "suppressHoverRefresh",command);
        return ValidateProfilerCaptureOutputPath(
            arguments.Substring(hoverSeparator+1).Trim(),
            CaptureTerminalSceneViewProfilerCommandName);
    }

    private static bool ParseLowercaseBoolean(
        string value,string argumentName,string command)
    {
        string trimmed=value.Trim();
        if (string.Equals(trimmed,"true",StringComparison.Ordinal))return true;
        if (string.Equals(trimmed,"false",StringComparison.Ordinal))return false;
        throw new ArgumentException(
            command+"の"+argumentName+"には小文字のtrueまたはfalseを指定してください。",
            nameof(command));
    }

    private static string GetWarpedProfilerCaptureOutputPath(
        string command,
        string commandName,
        string commandPrefix,
        out bool warpEnabled)
    {
        if (!command.StartsWith(commandPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                commandName + "には" + commandName +
                ":<true|false>:<.data絶対パス>を指定してください。",
                nameof(command));
        }

        string arguments = command.Substring(commandPrefix.Length);
        int modeSeparatorIndex = arguments.IndexOf(':');
        if (modeSeparatorIndex <= 0 || modeSeparatorIndex >= arguments.Length - 1)
        {
            throw new ArgumentException(
                commandName + "にはtrue/falseと.data絶対パスが必要です。",
                nameof(command));
        }

        string warpEnabledText = arguments.Substring(0, modeSeparatorIndex).Trim();
        if (string.Equals(warpEnabledText, "true", StringComparison.Ordinal))
        {
            warpEnabled = true;
        }
        else if (string.Equals(warpEnabledText, "false", StringComparison.Ordinal))
        {
            warpEnabled = false;
        }
        else
        {
            throw new ArgumentException(
                commandName + "のワープ状態には小文字のtrueまたはfalseを指定してください。",
                nameof(command));
        }

        string outputPath = arguments.Substring(modeSeparatorIndex + 1).Trim();
        return ValidateProfilerCaptureOutputPath(outputPath, commandName);
    }

    private static string ValidateProfilerCaptureOutputPath(
        string outputPath,
        string commandName)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException(
                commandName + "出力先の.data絶対パスを指定してください。",
                nameof(outputPath));
        }

        if (!Path.IsPathFullyQualified(outputPath))
        {
            throw new ArgumentException(
                commandName + "出力先には.dataの絶対パスを指定してください。",
                nameof(outputPath));
        }

        string fullPath = Path.GetFullPath(outputPath);
        if (!string.Equals(
                Path.GetExtension(fullPath),
                ".data",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                commandName + "出力先には.dataの絶対パスを指定してください。",
                nameof(outputPath));
        }

        return fullPath;
    }
    /// <summary>
    /// 全デモ(<c>Assets/Omni/Demos/&lt;デモ&gt;/*.unity</c>)の保存済みの Scene を 1 つずつ開き、有効な Game 用カメラが
    /// 中身の詰まった物の内側にないかを確かめます(<see cref="Omni.Editor.Manager.OmniCameraInsideDetector"/>)。
    /// 2026-11-24、Moon の保存されたカメラが月の中心にあり、Game View にも Scene View にも何も写らなかった。
    /// Scene の作り直しや保存で同じことが起きたら、ここで止めます。開いていた Scene の組は最後に戻します。
    /// 保存していない変更がある Scene が開いていれば、何もしません。
    /// </summary>
    private static string VerifyDemoCamerasOutside(out bool passed)
    {
        passed = false;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            return "verify-demo-cameras-outside: outcome=Unavailable reason=play-mode";
        }

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            if (SceneManager.GetSceneAt(i).isDirty)
            {
                return "verify-demo-cameras-outside: outcome=Unavailable reason=dirty-scene:" + SceneManager.GetSceneAt(i).path;
            }
        }

        var scenes = new List<string>();
        foreach (string demo in Directory.GetDirectories("Assets/Omni/Demos"))
        {
            foreach (string scene in Directory.GetFiles(demo, "*.unity", SearchOption.TopDirectoryOnly))
            {
                scenes.Add(scene.Replace('\\', '/'));
            }
        }

        scenes.Sort(StringComparer.Ordinal);
        var report = new System.Text.StringBuilder();
        int failed = 0;
        SceneSetup[] saved = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            foreach (string scene in scenes)
            {
                EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
                if (Omni.Editor.Manager.OmniCameraInsideDetector.TryFind(out Omni.Editor.Manager.OmniCameraInsideDetector.Finding finding))
                {
                    failed++;
                    report.Append(" [").Append(scene).Append(": FAILED camera=").Append(finding.Camera.name)
                        .Append(" inside=").Append(finding.Enclosing.name).Append(' ').Append(finding.Detail).Append(']');
                }
                else
                {
                    report.Append(" [").Append(scene).Append(": OK]");
                }
            }
        }
        finally
        {
            if (saved.Length > 0)
            {
                EditorSceneManager.RestoreSceneManagerSetup(saved);
            }
        }

        passed = failed == 0 && scenes.Count > 0;
        return "verify-demo-cameras-outside: outcome=" + (passed ? "Passed" : "Failed") + " scenes=" + scenes.Count + " failed=" + failed + report;
    }

    private static void BeginSceneViewCapture(string requestId, string command)
    {
        string outputPath = GetSceneViewCaptureOutputPath(command);
        OmniSceneViewCapture.Begin(
            outputPath,
            (succeeded, message) => WriteResponse(requestId, succeeded, message));
    }

    /// <summary>
    /// `compare-sceneview:<expected.png>|<actual.png>[|<mask.png>]` に応答します。mask 無しは従来どおり差分の診断だけを
    /// OK で返します。mask 付きは比較型の観測で、対象の画素が無い・背景だけの比較を Unavailable にし、本文の1行目に
    /// マーカーを置きます（<see cref="OmniSceneViewCapture.CompareWithTargetMask"/>）。
    /// </summary>
    private static void RespondToCompareSceneView(string id, string command)
    {
        if (!command.StartsWith(CompareSceneViewCommandPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "compare-sceneviewには compare-sceneview:<expected.png>|<actual.png>[|<mask.png>] を指定してください。",
                nameof(command));
        }

        string[] paths = command.Substring(CompareSceneViewCommandPrefix.Length).Split('|');
        if (paths.Length != 2 && paths.Length != 3)
        {
            throw new ArgumentException(
                "compare-sceneviewにはexpectedとactualの2つ（maskを付けるなら3つ）のPNG絶対パスが必要です。",
                nameof(command));
        }

        for (int index = 0; index < paths.Length; index++)
        {
            paths[index] = paths[index].Trim();
            if (!IsAbsolutePngPath(paths[index]))
            {
                throw new ArgumentException(
                    "compare-sceneviewのPNGパスは絶対パスで指定してください。",
                    nameof(command));
            }
        }

        if (paths.Length == 2)
        {
            WriteResponse(id, true, OmniSceneViewCapture.Compare(paths[0], paths[1]));
            return;
        }

        OmniObservationReport report =
            OmniSceneViewCapture.CompareWithTargetMask(paths[0], paths[1], paths[2]);
        WriteResponse(id, report.IsPassed, report.PrependMarker(report.detail));
    }

    private static bool IsAbsolutePngPath(string path)
    {
        return !string.IsNullOrWhiteSpace(path) &&
            Path.IsPathFullyQualified(path) &&
            string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase);
    }
    private static string GetSceneViewCaptureOutputPath(string command)
    {
        if (!command.StartsWith(CaptureSceneViewCommandPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "capture-sceneviewには capture-sceneview:<.pngの絶対パス> を指定してください。",
                nameof(command));
        }

        string outputPath = command.Substring(CaptureSceneViewCommandPrefix.Length).Trim();
        string fullPath = Path.GetFullPath(outputPath);
        if (!Path.IsPathFullyQualified(fullPath) ||
            !string.Equals(Path.GetExtension(fullPath), ".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Scene View PNG出力先には.pngの絶対パスを指定してください。",
                nameof(command));
        }

        return fullPath;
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
    /// Build Settingsを変更せず、許可済み段階Sceneまたは製品Sceneだけで性能計測Playerを生成します。
    /// Builderが返すIL2CPP未導入などの例外は、IPC応答へそのまま返します。
    /// </summary>
    /// <param name="command">build-performance:段階Scene、Galaxy、Scale、GardenまたはTerminal。</param>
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
    /// <returns>Builderへ渡す正規化済みの許可Scene名。</returns>
    private static string GetPerformanceBenchmarkSceneName(string command)
    {
        if (!command.StartsWith(BuildPerformanceCommandPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "build-performanceには許可済み段階Scene、Galaxy、Scale、GardenまたはTerminalを指定してください。",
                nameof(command));
        }

        string sceneName = command.Substring(BuildPerformanceCommandPrefix.Length);
        switch (sceneName)
        {
            case "S00":
            case "S01":
            case "S02":
            case "S03":
            case "S04":
            case "S05":
            case "S06":
            case "S07":
            case "S08A":
            case "S08B":
            case "S08Y":
            case "S08Z":
            case "S08":
            case "S09A":
            case "S09B":
            case "S09C":
            case "S09D":
            case "S09":
            case "S10":
            case "S10A":
                return sceneName;
        }

        if (string.Equals(sceneName, "Galaxy", StringComparison.Ordinal))
        {
            return "Galaxy";
        }

        if (string.Equals(sceneName, "Scale", StringComparison.Ordinal))
        {
            return "Scale";
        }

        if (string.Equals(sceneName, "Garden", StringComparison.Ordinal))
        {
            return "Garden";
        }

        if (string.Equals(sceneName, "Terminal", StringComparison.Ordinal))
        {
            return "Terminal";
        }

        throw new ArgumentException(
            "build-performanceには許可済み段階Scene、Galaxy、Scale、GardenまたはTerminalを指定してください。",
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

    private static string ResumePlayMode()
    {
        if (!EditorApplication.isPlaying)
        {
            return "Editor is not in play mode.";
        }
        EditorApplication.isPaused = false;
        return "Play Mode resumed; isPaused=" + EditorApplication.isPaused;
    }

    private static string PausePlayMode()
    {
        if (!EditorApplication.isPlaying)
        {
            return "Editor is not in play mode.";
        }
        EditorApplication.isPaused = true;
        return "Play Mode paused; isPaused=" + EditorApplication.isPaused;
    }

    /// <summary>
    /// エディタの現在状態を返します。自動化が固まったときの切り分け用です。
    /// </summary>
    private const string ProjectCleanerTypeName =
        "Omni.Development.ProjectMaintenance.OmniProjectCleaner, Omni.ProjectMaintenance";
    private const string ProjectCleanOptionsTypeName =
        "Omni.Development.ProjectMaintenance.OmniProjectCleanOptions, Omni.ProjectMaintenance";

    /// <summary>
    /// Window/Omni Development/Debug/Clean Project to Pre-Omni State の既定選択
    /// （生成物・キャッシュを削除、Logs・TestResultsは残す、終了後に再起動）です。
    /// Omni.ProjectMaintenanceは自動参照されない開発用アセンブリなのでリフレクションで呼びます。
    /// </summary>
    private static object CreateDefaultProjectCleanOptions()
    {
        Type options = Type.GetType(ProjectCleanOptionsTypeName, true);
        return Activator.CreateInstance(
            options,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new object[] { true, true, false, false, true },
            CultureInfo.InvariantCulture);
    }

    private static MethodInfo GetProjectCleanerMethod(string name)
    {
        Type cleaner = Type.GetType(ProjectCleanerTypeName, true);
        MethodInfo method = cleaner.GetMethod(
            name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (method == null)
        {
            throw new MissingMethodException(ProjectCleanerTypeName, name);
        }

        return method;
    }

    /// <summary>クリーンの確認結果を返します。ファイルもMaterialも変更しません。</summary>
    private static string ReportProjectClean()
    {
        object report = GetProjectCleanerMethod("CreateReport")
            .Invoke(null, new[] { CreateDefaultProjectCleanOptions() });
        Type type = report.GetType();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var builder = new StringBuilder();
        builder.AppendLine("materialsToRevert=" + type.GetField("MaterialsToRevert", fields).GetValue(report));
        builder.AppendLine("cameraMotionVectorsInstalled=" +
            type.GetField("CameraMotionVectorsInstalled", fields).GetValue(report));
        builder.AppendLine("targetFiles=" + type.GetField("TargetFiles", fields).GetValue(report) +
            " targetBytes=" + type.GetField("TargetBytes", fields).GetValue(report));
        foreach (string name in new[] { "Blockers", "Targets", "BrokenReferences" })
        {
            var values = (List<string>)type.GetField(name, fields).GetValue(report);
            builder.AppendLine(name + "=" + values.Count);
            foreach (string value in values)
            {
                builder.AppendLine("  " + value);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// クリーンを実行します。成功するとEditorが終了するため、応答は返らないことがあります。
    /// 結果は %TEMP%\OmniProjectClean-&lt;時刻&gt;.log を読みます。
    /// </summary>
    private static string ExecuteProjectClean()
    {
        var arguments = new object[] { CreateDefaultProjectCleanOptions(), null };
        bool started = (bool)GetProjectCleanerMethod("TryExecute").Invoke(null, arguments);
        string message = arguments[1] as string ?? string.Empty;
        if (!started)
        {
            throw new InvalidOperationException("Project clean was not started: " + message);
        }

        return "Project clean started; the Editor is exiting. " + message;
    }

    private static string ReportEditorState()
    {
        Scene activeScene =
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
        return $"isPlaying={EditorApplication.isPlaying}, " +
            $"isPaused={EditorApplication.isPaused}, " +
            $"isCompiling={EditorApplication.isCompiling}, " +
            $"scriptCompilationFailed={EditorUtility.scriptCompilationFailed}, " +
            $"isUpdating={EditorApplication.isUpdating}, " +
            $"scene={activeScene.path}, " +
            $"sceneDirty={activeScene.isDirty}, " +
            $"selectionCount={Selection.objects.Length}, " +
            $"profilerEnabled={UnityEditorInternal.ProfilerDriver.enabled}, " +
            $"profileEditor={UnityEditorInternal.ProfilerDriver.profileEditor}, " +
            $"profileGPU={UnityEditorInternal.ProfilerDriver.profileGPU}, " +
            $"warpEnabled={Omni.RadialGlobalRenderSystem.WarpEnabled}";
    }

    /// <summary>Game ViewへEditorフォーカスを与え、OS入力用の画面座標を返します。</summary>
    /// <summary>
    /// デモのWindowsビルドを、Forward+専用のスコープ（OmniForwardPlusOnlyBuildScope）を止めた基準（baseline）か、
    /// 既定（有効）で実行します。所要時間を返します（Shaderキャッシュがあると2回目以降は速いので、参考値）。
    /// </summary>
    private static string RunDemoWindowsBuild(string demo, bool baseline, Func<string> build)
    {
        bool previous = Omni.Editor.Build.OmniForwardPlusOnlyBuildScope.Enabled;
        Omni.Editor.Build.OmniForwardPlusOnlyBuildScope.Enabled = !baseline;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            string result = build();
            return demo + " windows build (" + (baseline ? "baseline: Forward+ only scope OFF" : "Forward+ only scope ON") +
                "), elapsedSeconds=" + stopwatch.Elapsed.TotalSeconds.ToString("F0") + ": " + result;
        }
        finally
        {
            Omni.Editor.Build.OmniForwardPlusOnlyBuildScope.Enabled = previous;
        }
    }

    private static string FocusVerificationGameView()
    {
        Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
        if (gameViewType == null)
        {
            throw new InvalidOperationException("UnityEditor.GameView type was not found.");
        }

        EditorWindow gameView = null;
        int gameViewCount = 0;
        UnityEngine.Object[] candidates = Resources.FindObjectsOfTypeAll(gameViewType);
        foreach (UnityEngine.Object candidate in candidates)
        {
            if (candidate is EditorWindow editorWindow)
            {
                gameView = editorWindow;
                gameViewCount++;
            }
        }

        if (gameViewCount == 0)
        {
            throw new InvalidOperationException(
                "An existing Game View was not found. Open one before OS input verification.");
        }

        if (gameViewCount != 1)
        {
            throw new InvalidOperationException(
                "Multiple Game Views were found. Close extra Game Views before OS input verification.");
        }

        gameView.Focus();
        gameView.Repaint();
        Rect position = gameView.position;
        return string.Format(
            CultureInfo.InvariantCulture,
            "focus-verification-game-view: count={0}, focused={1}, rect=({2:R},{3:R},{4:R},{5:R})",
            gameViewCount,
            ReferenceEquals(EditorWindow.focusedWindow, gameView),
            position.x,
            position.y,
            position.width,
            position.height);
    }

    private static void OnTerminalInputPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode ||
            state == PlayModeStateChange.ExitingPlayMode)
        {
            ClearTerminalInputTrace();
        }
    }

    private static void CaptureTerminalInputAfterUpdate()
    {
        if (!EditorApplication.isPlaying ||
            !string.Equals(
                SceneManager.GetActiveScene().path,
                "Assets/Scenes/Terminal/TerminalScene.unity",
                StringComparison.Ordinal))
        {
            return;
        }

        bool observed = false;
        UnityEngine.InputSystem.Keyboard keyboard =
            UnityEngine.InputSystem.Keyboard.current;
        if (keyboard?.wKey.wasPressedThisFrame ?? false)
        {
            s_TerminalWPressed = true;
            observed = true;
        }

        UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
        Vector2 mouseDelta = mouse?.delta.ReadValue() ?? Vector2.zero;
        if (mouseDelta.sqrMagnitude > 0f)
        {
            s_TerminalMouseMoved = true;
            s_TerminalLastMouseDelta = mouseDelta;
            observed = true;
        }
        if (mouse?.leftButton.wasPressedThisFrame ?? false)
        {
            s_TerminalLeftPressed = true;
            observed = true;
        }

        if (s_TerminalInputs == null)
        {
            s_TerminalInputs =
                UnityEngine.Object.FindAnyObjectByType<StarterAssets.StarterAssetsInputs>(
                    FindObjectsInactive.Exclude);
        }
        if (s_TerminalInputs != null && s_TerminalInputs.move.sqrMagnitude > 0f)
        {
            s_TerminalMoveObserved = true;
            s_TerminalLastMove = s_TerminalInputs.move;
            observed = true;
        }
        if (s_TerminalInputs != null && s_TerminalInputs.look.sqrMagnitude > 0f)
        {
            s_TerminalLookObserved = true;
            s_TerminalLastLook = s_TerminalInputs.look;
            observed = true;
        }

        if (observed)
        {
            s_TerminalInputSampleCount++;
        }
    }

    private static string ResetTerminalInputTrace()
    {
        ClearTerminalInputTrace();
        return "terminal-input-trace-reset: cleared";
    }

    private static void ClearTerminalInputTrace()
    {
        s_TerminalWPressed = false;
        s_TerminalMoveObserved = false;
        s_TerminalLookObserved = false;
        s_TerminalMouseMoved = false;
        s_TerminalLeftPressed = false;
        s_TerminalLastMove = Vector2.zero;
        s_TerminalLastLook = Vector2.zero;
        s_TerminalLastMouseDelta = Vector2.zero;
        s_TerminalInputSampleCount = 0;
        s_TerminalInputs = null;
    }

    /// <summary>
    /// Reports Terminal PlayerInput state without mutating input or transforms.
    /// </summary>
    private static string ReportTerminalInputState()
    {
        StarterAssets.StarterAssetsInputs inputs =
            UnityEngine.Object.FindAnyObjectByType<StarterAssets.StarterAssetsInputs>(
                FindObjectsInactive.Exclude);
        if (inputs == null)
        {
            return "terminal-input-state: missing";
        }

        UnityEngine.InputSystem.PlayerInput playerInput =
            inputs.GetComponent<UnityEngine.InputSystem.PlayerInput>();
        Transform playerTransform = inputs.transform;
        Vector2 mouseDelta =
            UnityEngine.InputSystem.Mouse.current?.delta.ReadValue() ?? Vector2.zero;
        string currentState = string.Format(
            CultureInfo.InvariantCulture,
            "terminal-input-state: playing={0}, active={1}, " +
            "move=({2:R},{3:R}), look=({4:R},{5:R}), jump={6}, sprint={7}, " +
            "keyboard=(w={8}), mouse=(left={9},delta=({10:R},{11:R})), " +
            "player=({12:R},{13:R},{14:R}), actionMap={15}, controlScheme={16}, devices={17}",
            EditorApplication.isPlaying,
            inputs.isActiveAndEnabled,
            inputs.move.x,
            inputs.move.y,
            inputs.look.x,
            inputs.look.y,
            inputs.jump,
            inputs.sprint,
            UnityEngine.InputSystem.Keyboard.current?.wKey.isPressed ?? false,
            UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed ?? false,
            mouseDelta.x,
            mouseDelta.y,
            playerTransform.position.x,
            playerTransform.position.y,
            playerTransform.position.z,
            playerInput?.currentActionMap?.name ?? "none",
            playerInput?.currentControlScheme ?? "none",
            playerInput?.devices.Count ?? 0);
        return currentState + string.Format(
            CultureInfo.InvariantCulture,
            ", trace=(wPressed={0},moveObserved={1},lookObserved={2}," +
            "mouseMoved={3},leftPressed={4},lastMove=({5:R},{6:R})," +
            "lastLook=({7:R},{8:R}),lastMouseDelta=({9:R},{10:R}),samples={11})",
            s_TerminalWPressed,
            s_TerminalMoveObserved,
            s_TerminalLookObserved,
            s_TerminalMouseMoved,
            s_TerminalLeftPressed,
            s_TerminalLastMove.x,
            s_TerminalLastMove.y,
            s_TerminalLastLook.x,
            s_TerminalLastLook.y,
            s_TerminalLastMouseDelta.x,
            s_TerminalLastMouseDelta.y,
            s_TerminalInputSampleCount);
    }
    /// <summary>
    /// 検証 Scene の共通操作（OmniVerificationSceneControls）の Radial を切り替えます（描画の確認用。
    /// 画面のボタンの入力の検証には使いません）。
    /// </summary>
    private static string SetVerificationSceneRadial(bool enabled)
    {
        var results = new List<string>();
        foreach (Omni.Verification.OmniVerificationSceneControls controls in
                 UnityEngine.Object.FindObjectsByType<Omni.Verification.OmniVerificationSceneControls>(FindObjectsInactive.Exclude))
        {
            results.Add(controls.name + "=" + controls.SetRadialEnabled(enabled) + "/" + controls.RadialEnabled);
        }
        return results.Count == 0 ? "no verification scene controls" : "radial " + (enabled ? "on" : "off") + ": " + string.Join(", ", results);
    }

    /// <summary>
    /// 粒子の降着円盤（Verification の AccretionDiskParticles）の状態を返します（描けない理由の切り分け用）。
    /// 駆動部品の準備、生きている粒子の数、Renderer、代理の Transform（原点から遠い VFX は番号の印の位置）を並べます。
    /// </summary>
    private static string ReportAccretionDiskState()
    {
        var text = new StringBuilder();
        var boundsByRenderer = new List<(Renderer Renderer, Bounds Bounds)>();
        foreach (Omni.Verification.Vfx.AccretionDiskParticles disk in
                 UnityEngine.Object.FindObjectsByType<Omni.Verification.Vfx.AccretionDiskParticles>(FindObjectsInactive.Include))
        {
            var effect = disk.GetComponent<UnityEngine.VFX.VisualEffect>();
            var renderer = disk.GetComponent<Renderer>();
            var logical = disk.GetComponent<Omni.Logical.Transform>();
            text.Append(FormattableString.Invariant(
                $"{disk.name}: ready={disk.IsReady} reason={disk.Reason ?? "-"} observer={disk.LastObserverLocal} "));
            text.Append(FormattableString.Invariant(
                $"effect.enabled={(effect != null && effect.enabled)} alive={(effect != null ? effect.aliveParticleCount : -1)} paused={(effect != null && effect.pause)} culled={(effect != null && effect.culled)} "));
            text.Append(FormattableString.Invariant(
                $"renderer.enabled={(renderer != null && renderer.enabled)} visible={(renderer != null && renderer.isVisible)} position={disk.transform.position:F5} lossyScale={disk.transform.lossyScale} "));
            text.Append(FormattableString.Invariant(
                $"proxy={(logical != null && logical.IsPoseNeutralizedForFiniteProxy)} placeholder={(logical != null && logical.IsUnityTransformPlaceholder)}"));
            if (renderer != null)
            {
                Bounds world = renderer.bounds;
                Bounds local = renderer.localBounds;
                boundsByRenderer.Add((renderer, world));
                text.Append(FormattableString.Invariant(
                    $" forceOff={renderer.forceRenderingOff} layer={renderer.gameObject.layer} worldBounds={world.center:F5}/{world.size:F5} localBounds={local.center:F5}/{local.size:F5}"));
                text.Append(" materials=").Append(string.Join(",", renderer.sharedMaterials.Select(material =>
                    material == null ? "null" : material.shader.name + "/" + material.renderQueue +
                    (AssetDatabase.GetAssetPath(material.shader).StartsWith("Assets/Radial/", StringComparison.Ordinal) ? "/copy" : "/original"))));
            }
            text.Append('\n');
        }
        foreach (Camera camera in Camera.allCameras)
        {
            var radial = camera.GetComponent<Omni.RadialCamera>();
            bool hasLastMatrix = Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingMatrix(
                camera, out Matrix4x4 matrix, out string matrixSource);
            Plane[] frustum = GeometryUtility.CalculateFrustumPlanes(hasLastMatrix ? matrix : camera.cullingMatrix);
            text.Append(FormattableString.Invariant(
                $"camera {camera.name}: position={camera.transform.position} forward={camera.transform.forward} radial={(radial != null && radial.isActiveAndEnabled)} clips={camera.nearClipPlane:R}/{camera.farClipPlane:R} culling={matrixSource ?? "camera matrix"}"));
            if (Omni.Logical.OmniCullingDebug.TryGetLastFrameNearClip(camera, out var near))
                text.Append(FormattableString.Invariant($" nearLogical={near.Near} nearApplied={near.RenderNear:R}"));
            if (hasLastMatrix)
                text.Append(" lastMatrix=").Append(matrix.ToString("F5").Replace('\n', '|'));
            foreach (var (renderer, bounds) in boundsByRenderer)
            {
                text.Append(FormattableString.Invariant(
                    $" {renderer.name}: inFrustum={GeometryUtility.TestPlanesAABB(frustum, bounds)} inMask={(camera.cullingMask & (1 << renderer.gameObject.layer)) != 0}"));
                text.Append(" planeMargins=").Append(string.Join(",", frustum.Select(plane =>
                {
                    Vector3 n = plane.normal;
                    var absolute = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
                    return (plane.GetDistanceToPoint(bounds.center) + Vector3.Dot(absolute, bounds.extents)).ToString("R", CultureInfo.InvariantCulture);
                })));
            }
            text.Append('\n');
        }
        return text.Length == 0 ? "no accretion disk" : text.ToString().TrimEnd();
    }

    /// <summary>
    /// 実OS入力試験がAPI経由のTransform変更で代替されないよう、Play Mode中の
    /// フライカメラ姿勢を外部ランナーへ返します。
    /// </summary>
    private static string ReportVerificationFlyCameraState()
    {
        Omni.Verification.OmniVerificationFlyCamera flyCamera =
            UnityEngine.Object.FindAnyObjectByType<Omni.Verification.OmniVerificationFlyCamera>(
                FindObjectsInactive.Exclude);
        if (flyCamera == null)
        {
            return "verification-fly-camera-state: missing";
        }

        Transform cameraTransform = flyCamera.transform;
        Omni.Logical.Transform logicalTransform =
            flyCamera.GetComponent<Omni.Logical.Transform>();
        string logical = logicalTransform == null
            ? "none"
            : logicalTransform.LocalPosition + ";" + logicalTransform.LocalRotation;
        return string.Format(
            CultureInfo.InvariantCulture,
            "verification-fly-camera-state: playing={0}, active={1}, " +
            "position=({2:R},{3:R},{4:R}), rotation=({5:R},{6:R},{7:R},{8:R}), " +
            "logical={9}, input=(rmb={10},w={11})",
            EditorApplication.isPlaying,
            flyCamera.isActiveAndEnabled,
            cameraTransform.position.x,
            cameraTransform.position.y,
            cameraTransform.position.z,
            cameraTransform.rotation.x,
            cameraTransform.rotation.y,
            cameraTransform.rotation.z,
            cameraTransform.rotation.w,
            logical,
            UnityEngine.InputSystem.Mouse.current?.rightButton.isPressed ?? false,
            UnityEngine.InputSystem.Keyboard.current?.wKey.isPressed ?? false);
    }

    private static string ConfigureSceneViewComparisonShading(
        OmniMeshDisplayMode standard,
        OmniMeshDisplayMode radial,
        bool connectionWire)
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null || sceneView.camera == null)
            throw new InvalidOperationException("An active Scene View is required.");

        OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
        state.StandardDisplayMode = standard;
        state.RadialDisplayMode = radial;
        state.ConnectionWireEnabled = connectionWire;
        sceneView.Repaint();
        return $"sceneview-comparison-shading: standard={state.StandardDisplayMode}, " +
            $"radial={state.RadialDisplayMode}, connectionWire={state.ConnectionWireEnabled}";
    }

    private static string FrameSceneViewOnHubSelection()
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null || sceneView.camera == null)
            throw new InvalidOperationException("An active Scene View is required.");

        Omni.Verification.HubScaleDistanceInspectionController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.HubScaleDistanceInspectionController>(
                FindObjectsInactive.Include);
        if (controller == null ||
            !controller.TryGetSelectedPattern(
                out Omni.Verification.HubScaleDistanceInspectionController.PatternSpec spec))
        {
            throw new InvalidOperationException("A selected Hub inspection pattern is required.");
        }

        var logicalCameraPosition = new Omni.Logical.Position3(spec.CameraPosition);
        if (!OmniSceneViewVerification.TryMoveLogicalCameraForAutomation(
                sceneView,
                in logicalCameraPosition,
                Quaternion.identity,
                out string failure))
        {
            throw new InvalidOperationException(
                "Could not frame the Hub target in Scene View: " + failure);
        }
        sceneView.Repaint();
        return $"sceneview-frame-hub-selection: selected={spec.Id}, " +
            $"logicalCamera={spec.CameraPosition}, logicalTarget={spec.TargetPosition}, " +
            $"physicalSize={sceneView.size:R}";
    }

    private static string ReportHubInspectionState()
    {
        Omni.Verification.HubScaleDistanceInspectionController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.HubScaleDistanceInspectionController>(
                FindObjectsInactive.Include);
        return controller != null
            ? controller.DescribeState()
            : "hub-inspection-state: missing";
    }

    private static string SelectHubInspectionPattern(int index)
    {
        Omni.Verification.HubScaleDistanceInspectionController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.HubScaleDistanceInspectionController>(
                FindObjectsInactive.Include);
        if (controller == null)
            throw new InvalidOperationException("Hub inspection controller is missing.");
        if (!controller.SelectPattern(index))
            throw new InvalidOperationException(
                $"Hub inspection pattern {index + 1} could not be selected.");
        return controller.DescribeState();
    }

    private static string CaptureHubInspection()
    {
        Omni.Verification.HubScaleDistanceInspectionController controller =
            UnityEngine.Object.FindAnyObjectByType<
                Omni.Verification.HubScaleDistanceInspectionController>(
                FindObjectsInactive.Include);
        if (controller == null)
            throw new InvalidOperationException("Hub inspection controller is missing.");
        Camera camera = controller.InspectionCamera;
        Renderer renderer = controller.SelectedTargetRenderer;
        if (camera == null || renderer == null)
            throw new InvalidOperationException(
                "Hub inspection camera or selected renderer is missing.");

        string runId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Path.GetDirectoryName(Application.dataPath) ?? string.Empty,
            "TestResults",
            "HubInspection",
            runId);
        string stem = controller.SelectedPatternId;
        using Omni.Verification.LightingVerificationCaptureService.Capture capture =
            Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                camera,
                renderer,
                outputDirectory,
                stem);
        int maskPixels = 0;
        int visiblePixels = 0;
        double maskLuminance = 0d;
        double visibleLuminance = 0d;
        for (int index = 0; index < capture.Pixels.Length; index++)
        {
            Color color = capture.Pixels[index];
            if (!float.IsFinite(color.r) || !float.IsFinite(color.g) ||
                !float.IsFinite(color.b))
            {
                continue;
            }

            double pixelLuminance =
                color.r * 0.2126d + color.g * 0.7152d + color.b * 0.0722d;
            if (capture.Mask[index])
            {
                maskPixels++;
                maskLuminance += pixelLuminance;
            }
            if (Math.Max(color.r, Math.Max(color.g, color.b)) > 1.0e-5f)
            {
                visiblePixels++;
                visibleLuminance += pixelLuminance;
            }
        }

        double maskMeanLuminance = maskPixels > 0 ? maskLuminance / maskPixels : 0d;
        double visibleMeanLuminance = visiblePixels > 0
            ? visibleLuminance / visiblePixels
            : 0d;
        return string.Format(
            CultureInfo.InvariantCulture,
            "capture-hub-inspection: selected={0}, maskPixels={1}, " +
            "maskMeanLuminance={2:R}, visiblePixels={3}, " +
            "visibleMeanLuminance={4:R}, png={5}",
            stem,
            maskPixels,
            maskMeanLuminance,
            visiblePixels,
            visibleMeanLuminance,
            Path.Combine(outputDirectory, stem + ".png"));
    }
    /// <summary>
    /// Galaxy全面受入の開始・復元境界で使用する、機械可読なEditor状態です。
    /// 通常の <c>editor-state</c> は後方互換の一行診断として残し、受入ランナーは
    /// このJSONだけを正本として保存します。
    /// </summary>
    private static string ReportAcceptanceState()
    {
        Scene activeScene = EditorSceneManager.GetActiveScene();
        SceneView sceneView = SceneView.lastActiveSceneView;
        OmniViewState sceneViewState = sceneView != null
            ? OmniViewStateRegistry.GetOrCreate(sceneView)
            : null;
        Camera sceneViewRadialCamera = sceneViewState != null
            ? Omni.Logical.WarpCameraSelection.Resolve(sceneViewState)
            : null;
        Omni.Editor.Diagnostics.GalaxyAcceptanceEditorSnapshot snapshot =
            new Omni.Editor.Diagnostics.GalaxyAcceptanceEditorSnapshot
            {
                activeScenePath = activeScene.path,
                activeSceneDirty = activeScene.isDirty,
                sceneSetup = BuildAcceptanceSceneSetupSnapshots(),
                sceneViews = BuildAcceptanceSceneViewSnapshots(),
                selectionGlobalObjectIds = BuildSelectionGlobalObjectIds(),
                sceneViewPivot = sceneView != null ? sceneView.pivot : Vector3.zero,
                sceneViewRotation = sceneView != null ? sceneView.rotation : Quaternion.identity,
                sceneViewSize = sceneView != null ? sceneView.size : 10.0f,
                sceneViewOrthographic = sceneView != null && sceneView.orthographic,
                sceneViewIn2D = sceneView != null && sceneView.in2DMode,
                sceneViewRotationLocked = sceneView != null && sceneView.isRotationLocked,
                navigatorOverlayVisible = ResolveAcceptanceNavigatorOverlayVisible(sceneView),
                hasSceneViewRadialState = sceneViewState != null,
                sceneViewRadialCameraGlobalObjectId = sceneViewRadialCamera != null
                    ? GlobalObjectId.GetGlobalObjectIdSlow(sceneViewRadialCamera).ToString()
                    : string.Empty,
                sceneViewExploreFromSceneView = sceneViewState == null ||
                    sceneViewState.ExploreFromSceneView,
                renderingMode = ResolveAcceptanceRenderingMode(),
                brgEnabled = RadialBatchRendererRegistry.Mode ==
                    RadialSceneBatchBackendMode.BatchRendererGroup,
                cullingEnabled = ResolveAcceptanceCullingEnabled(),
                qualityName = QualitySettings.names.Length > QualitySettings.GetQualityLevel()
                    ? QualitySettings.names[QualitySettings.GetQualityLevel()]
                    : string.Empty,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                useDefaultGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(
                    BuildTarget.StandaloneWindows64),
                graphicsApis = ResolveAcceptanceGraphicsApis(),
                isPlaying = EditorApplication.isPlaying,
                isCompiling = EditorApplication.isCompiling,
                isUpdating = EditorApplication.isUpdating,
            };

        if (sceneView != null &&
            OmniSceneViewVerification.TryGetAcceptancePivot(
                sceneView,
                out Omni.Logical.Position3 logicalPivot))
        {
            snapshot.logicalSceneViewPivotX = logicalPivot.Value.X.Raw.ToLimbArray();
            snapshot.logicalSceneViewPivotY = logicalPivot.Value.Y.Raw.ToLimbArray();
            snapshot.logicalSceneViewPivotZ = logicalPivot.Value.Z.Raw.ToLimbArray();
        }

        return Omni.Editor.Diagnostics.GalaxyAcceptanceStateContract.Serialize(snapshot);
    }

    private static GalaxyAcceptanceSceneSetupSnapshot[] BuildAcceptanceSceneSetupSnapshots()
    {
        UnityEditor.SceneManagement.SceneSetup[] setup =
            EditorSceneManager.GetSceneManagerSetup();
        var result = new GalaxyAcceptanceSceneSetupSnapshot[setup.Length];
        for (int index = 0; index < setup.Length; index++)
        {
            Scene scene = SceneManager.GetSceneByPath(setup[index].path);
            result[index] = new GalaxyAcceptanceSceneSetupSnapshot
            {
                path = setup[index].path,
                isLoaded = setup[index].isLoaded,
                isActive = setup[index].isActive,
                isDirty = scene.IsValid() && scene.isDirty,
            };
        }
        return result;
    }

    private static GalaxyAcceptanceSceneViewSnapshot[] BuildAcceptanceSceneViewSnapshots()
    {
        var result = new List<GalaxyAcceptanceSceneViewSnapshot>(SceneView.sceneViews.Count);
        foreach (SceneView sceneView in SceneView.sceneViews)
        {
            if (sceneView == null)
            {
                continue;
            }

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            Camera radialCamera = viewState != null
                ? Omni.Logical.WarpCameraSelection.Resolve(viewState)
                : null;
            var snapshot = new GalaxyAcceptanceSceneViewSnapshot
            {
                viewEntityId = sceneView.camera != null
                    ? EntityId.ToULong(sceneView.camera.GetEntityId())
                    : 0UL,
                pivot = sceneView.pivot,
                rotation = sceneView.rotation,
                size = sceneView.size,
                orthographic = sceneView.orthographic,
                in2D = sceneView.in2DMode,
                rotationLocked = sceneView.isRotationLocked,
                navigatorOverlayVisible = ResolveAcceptanceNavigatorOverlayVisible(sceneView),
                hasRadialState = viewState != null,
                radialCameraGlobalObjectId = radialCamera != null
                    ? GlobalObjectId.GetGlobalObjectIdSlow(radialCamera).ToString()
                    : string.Empty,
                exploreFromSceneView = viewState == null || viewState.ExploreFromSceneView,
            };
            if (OmniSceneViewVerification.TryGetAcceptancePivot(
                    sceneView,
                    out Omni.Logical.Position3 logicalPivot))
            {
                snapshot.logicalPivotX = logicalPivot.Value.X.Raw.ToLimbArray();
                snapshot.logicalPivotY = logicalPivot.Value.Y.Raw.ToLimbArray();
                snapshot.logicalPivotZ = logicalPivot.Value.Z.Raw.ToLimbArray();
            }
            result.Add(snapshot);
        }
        return result.ToArray();
    }

    private static string[] ResolveAcceptanceGraphicsApis()
    {
        UnityEngine.Rendering.GraphicsDeviceType[] apis =
            PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
        if (apis == null || apis.Length == 0)
        {
            return Array.Empty<string>();
        }

        string[] result = new string[apis.Length];
        for (int index = 0; index < apis.Length; index++)
        {
            result[index] = apis[index].ToString();
        }

        return result;
    }

    private static string RestoreAcceptanceState(string command)
    {
        bool comparisonOnly = command.StartsWith("restore-comparison-editor-state:", StringComparison.Ordinal);
        string path = command.Substring(command.IndexOf(':') + 1).Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException(
                "restore-acceptance-state requires an absolute JSON snapshot path.",
                nameof(command));
        }

        path = Path.GetFullPath(path);
        if (!GalaxyAcceptanceStateContract.TryReadFile(
                path,
                out GalaxyAcceptanceEditorSnapshot snapshot,
                out string readFailure))
        {
            throw new InvalidOperationException(
                "Could not read acceptance state snapshot: " + readFailure);
        }

        // 保存時のPlay Modeは復元対象として許可します。受入実行前の入力状態検証は
        // isPlaying=trueを専有セッション要求に分類しますが、復元時まで同じ検証を
        // 適用すると「保存できた状態」を戻せなくなるため、検証用コピーだけ編集します。
        GalaxyAcceptanceEditorSnapshot validationSnapshot = snapshot;
        if (snapshot.isPlaying)
        {
            validationSnapshot = GalaxyAcceptanceStateContract.Deserialize(
                GalaxyAcceptanceStateContract.Serialize(snapshot));
            validationSnapshot.isPlaying = false;
        }

        if (!GalaxyAcceptanceStateContract.TryValidate(
                validationSnapshot,
                out GalaxyAcceptanceFailureClass failureClass,
                out string validationFailure))
        {
            throw new InvalidOperationException(
                GalaxyAcceptanceStateContract.ToWireString(failureClass) +
                ": " + validationFailure);
        }

        if (string.IsNullOrWhiteSpace(snapshot.activeScenePath) ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(snapshot.activeScenePath) == null)
        {
            throw new FileNotFoundException(
                "Acceptance state scene was not found.",
                snapshot.activeScenePath);
        }

        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException(
                "requires-exclusive-session: exit Play Mode before restoring acceptance state.");
        }

        OmniSceneViewVerification.BeginAcceptanceSceneStateRestore();
        try
        {
        RestoreAcceptanceSceneSetup(snapshot);

        if (!comparisonOnly)
        {
            RestoreAcceptanceQuality(snapshot.qualityName);
            RestoreAcceptanceGraphicsApis(snapshot);
            RestoreAcceptanceRenderingMode(snapshot.renderingMode);
            SetSceneBrgMode(snapshot.brgEnabled
                ? RadialSceneBatchBackendMode.BatchRendererGroup
                : RadialSceneBatchBackendMode.Legacy);
            Omni.Logical.OmniCullingDebug.UseCulling = snapshot.cullingEnabled;
        }

        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null)
        {
            throw new InvalidOperationException(
                "Acceptance state restore requires an active Scene View.");
        }

        sceneView.in2DMode = snapshot.sceneViewIn2D;
        sceneView.orthographic = snapshot.sceneViewOrthographic;
        sceneView.rotation = snapshot.sceneViewRotation;
        sceneView.LookAt(
            snapshot.sceneViewPivot,
            snapshot.sceneViewRotation,
            snapshot.sceneViewSize,
            snapshot.sceneViewOrthographic,
            false);
        if (TryBuildAcceptancePivot(
                snapshot,
                out Omni.Logical.Position3 logicalPivot) &&
            !OmniSceneViewVerification.TryRestoreAcceptancePivot(
                sceneView,
                in logicalPivot,
                snapshot.sceneViewSize))
        {
            throw new InvalidOperationException(
                "The logical Scene View Pivot could not be restored.");
        }

        sceneView.rotation = snapshot.sceneViewRotation;
        sceneView.isRotationLocked = snapshot.sceneViewRotationLocked;
        if (snapshot.hasSceneViewRadialState)
        {
            OmniViewState sceneViewState = OmniViewStateRegistry.GetOrCreate(sceneView);
            Camera radialCamera = null;
            if (!string.IsNullOrWhiteSpace(snapshot.sceneViewRadialCameraGlobalObjectId))
            {
                if (!GlobalObjectId.TryParse(
                        snapshot.sceneViewRadialCameraGlobalObjectId,
                        out GlobalObjectId radialCameraId))
                {
                    throw new InvalidOperationException(
                        "Acceptance state contains an invalid Scene View RadialCamera GlobalObjectId.");
                }

                radialCamera = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(radialCameraId)
                    as Camera;
                if (!Omni.Logical.WarpCameraSelection.IsSelectableWarpCamera(radialCamera))
                {
                    radialCamera = null;
                }
            }

            sceneViewState.WarpCameraOverride = radialCamera;
            sceneViewState.ExploreFromSceneView = snapshot.sceneViewExploreFromSceneView;
        }
        RestoreAdditionalAcceptanceSceneViews(snapshot, sceneView);
        RestoreAcceptanceSelection(snapshot);
        OmniSceneViewVerification.SetNavigatorOverlayVisibleForAutomation(
            snapshot.navigatorOverlayVisible);
        SceneView.RepaintAll();

        // Full受入は初期dirty Sceneを専有セッション要求として拒否するため、ここで
        // 設定復元中に発生したScene dirtyだけを保存せずに解消します。ユーザーの
        // 未保存変更を含むsnapshotは上の契約検証で到達前に拒否されます。
        if (!snapshot.activeSceneDirty)
        {
            ClearAcceptanceSceneDirtiness(EditorSceneManager.GetActiveScene());
        }

        if (snapshot.isPlaying && !EditorApplication.isPlaying)
        {
            EditorApplication.isPlaying = true;
        }

        return ReportAcceptanceState();
        }
        finally
        {
            OmniSceneViewVerification.CompleteAcceptanceSceneStateRestore();
        }
    }

    private static void ClearAcceptanceSceneDirtiness(Scene scene)
    {
        MethodInfo method = typeof(EditorSceneManager).GetMethod(
            "ClearSceneDirtiness",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (method == null)
        {
            throw new MissingMethodException(
                typeof(EditorSceneManager).FullName,
                "ClearSceneDirtiness");
        }

        method.Invoke(null, new object[] { scene });
    }

    private static void RestoreAcceptanceSceneSetup(
        GalaxyAcceptanceEditorSnapshot snapshot)
    {
        GalaxyAcceptanceSceneSetupSnapshot[] saved = snapshot.sceneSetup ??
            Array.Empty<GalaxyAcceptanceSceneSetupSnapshot>();
        if (saved.Length == 0)
        {
            EditorSceneManager.OpenScene(snapshot.activeScenePath, OpenSceneMode.Single);
            return;
        }

        var setup = new UnityEditor.SceneManagement.SceneSetup[saved.Length];
        for (int index = 0; index < saved.Length; index++)
        {
            if (saved[index] == null || string.IsNullOrWhiteSpace(saved[index].path) ||
                AssetDatabase.LoadAssetAtPath<SceneAsset>(saved[index].path) == null)
            {
                throw new FileNotFoundException(
                    "Acceptance Scene setup entry was not found.",
                    saved[index]?.path);
            }
            if (saved[index].isDirty)
            {
                throw new InvalidOperationException(
                    "requires-exclusive-session: dirty Scene setup cannot be reopened losslessly: " +
                    saved[index].path);
            }

            setup[index] = new UnityEditor.SceneManagement.SceneSetup
            {
                path = saved[index].path,
                isLoaded = saved[index].isLoaded,
                isActive = saved[index].isActive,
            };
        }

        EditorSceneManager.RestoreSceneManagerSetup(setup);
    }

    private static void RestoreAdditionalAcceptanceSceneViews(
        GalaxyAcceptanceEditorSnapshot snapshot,
        SceneView primary)
    {
        GalaxyAcceptanceSceneViewSnapshot[] saved = snapshot.sceneViews ??
            Array.Empty<GalaxyAcceptanceSceneViewSnapshot>();
        if (saved.Length == 0)
        {
            return;
        }

        var available = new List<SceneView>();
        foreach (SceneView sceneView in SceneView.sceneViews)
        {
            if (sceneView != null)
            {
                available.Add(sceneView);
            }
        }
        var used = new HashSet<SceneView>();
        for (int index = 0; index < saved.Length; index++)
        {
            GalaxyAcceptanceSceneViewSnapshot savedView = saved[index];
            if (savedView == null)
            {
                continue;
            }

            SceneView sceneView = null;
            for (int candidateIndex = 0; candidateIndex < available.Count; candidateIndex++)
            {
                SceneView candidate = available[candidateIndex];
                if (!used.Contains(candidate) && candidate.camera != null &&
                    EntityId.ToULong(candidate.camera.GetEntityId()) == savedView.viewEntityId)
                {
                    sceneView = candidate;
                    break;
                }
            }
            if (sceneView == null && index < available.Count && !used.Contains(available[index]))
            {
                sceneView = available[index];
            }
            if (sceneView == null && index == 0 && primary != null && !used.Contains(primary))
            {
                sceneView = primary;
            }
            if (sceneView == null)
            {
                continue;
            }
            used.Add(sceneView);

            sceneView.in2DMode = savedView.in2D;
            sceneView.orthographic = savedView.orthographic;
            sceneView.rotation = savedView.rotation;
            sceneView.LookAt(
                savedView.pivot,
                savedView.rotation,
                savedView.size,
                savedView.orthographic,
                false);
            if (TryBuildAcceptancePivot(
                    savedView.logicalPivotX,
                    savedView.logicalPivotY,
                    savedView.logicalPivotZ,
                    out Omni.Logical.Position3 logicalPivot) &&
                !OmniSceneViewVerification.TryRestoreAcceptancePivot(
                    sceneView,
                    in logicalPivot,
                    savedView.size))
            {
                throw new InvalidOperationException(
                    "A logical Scene View Pivot could not be restored.");
            }

            sceneView.rotation = savedView.rotation;
            sceneView.isRotationLocked = savedView.rotationLocked;
            if (savedView.hasRadialState)
            {
                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(sceneView);
                Camera radialCamera = null;
                if (!string.IsNullOrWhiteSpace(savedView.radialCameraGlobalObjectId))
                {
                    if (!GlobalObjectId.TryParse(
                            savedView.radialCameraGlobalObjectId,
                            out GlobalObjectId radialCameraId))
                    {
                        throw new InvalidOperationException(
                            "Acceptance Scene View contains an invalid RadialCamera GlobalObjectId.");
                    }
                    radialCamera = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(radialCameraId)
                        as Camera;
                    if (!Omni.Logical.WarpCameraSelection.IsSelectableWarpCamera(radialCamera))
                    {
                        radialCamera = null;
                    }
                }
                viewState.WarpCameraOverride = radialCamera;
                viewState.ExploreFromSceneView = savedView.exploreFromSceneView;
            }

            if (sceneView.TryGetOverlay(
                    "Omni.SceneOverlay",
                    out UnityEditor.Overlays.Overlay overlay) && overlay != null)
            {
                overlay.displayed = savedView.navigatorOverlayVisible;
            }
        }
    }

    private static void RestoreAcceptanceQuality(string qualityName)
    {
        if (string.IsNullOrWhiteSpace(qualityName))
        {
            return;
        }

        string[] names = QualitySettings.names;
        for (int index = 0; index < names.Length; index++)
        {
            if (string.Equals(names[index], qualityName, StringComparison.Ordinal))
            {
                QualitySettings.SetQualityLevel(index, true);
                return;
            }
        }

        throw new InvalidOperationException(
            "Acceptance state quality was not found: " + qualityName);
    }

    private static void RestoreAcceptanceGraphicsApis(
        GalaxyAcceptanceEditorSnapshot snapshot)
    {
        if (snapshot.graphicsApis == null || snapshot.graphicsApis.Length == 0)
        {
            return;
        }

        UnityEngine.Rendering.GraphicsDeviceType[] apis =
            new UnityEngine.Rendering.GraphicsDeviceType[snapshot.graphicsApis.Length];
        for (int index = 0; index < apis.Length; index++)
        {
            if (!Enum.TryParse(
                    snapshot.graphicsApis[index],
                    true,
                    out UnityEngine.Rendering.GraphicsDeviceType api))
            {
                throw new InvalidOperationException(
                    "Acceptance state contains an unknown Graphics API: " +
                    snapshot.graphicsApis[index]);
            }

            apis[index] = api;
        }

        PlayerSettings.SetUseDefaultGraphicsAPIs(
            BuildTarget.StandaloneWindows64,
            snapshot.useDefaultGraphicsApis);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, apis);
    }

    private static void RestoreAcceptanceRenderingMode(string renderingMode)
    {
        if (string.Equals(
                renderingMode,
                "mixed-or-unreliable",
                StringComparison.Ordinal) &&
            string.Equals(
                ResolveAcceptanceRenderingMode(),
                renderingMode,
                StringComparison.Ordinal))
        {
            // mixed状態を一括スイッチで再構成すると個別Rendererの状態を失うため、
            // Scene再読込後も同じ判定なら既存状態をそのまま保持します。
            return;
        }

        if (string.Equals(renderingMode, "radial", StringComparison.Ordinal))
        {
            SwitchRenderingMode(RadialRenderingSwitch.RenderingMode.Logarithmic);
            return;
        }

        if (string.Equals(renderingMode, "standard", StringComparison.Ordinal))
        {
            SwitchRenderingMode(RadialRenderingSwitch.RenderingMode.Standard);
            return;
        }

        throw new InvalidOperationException(
            "Acceptance state rendering mode is not losslessly restorable: " +
            renderingMode);
    }

    private static void RestoreAcceptanceSelection(
        GalaxyAcceptanceEditorSnapshot snapshot)
    {
        string[] ids = snapshot.selectionGlobalObjectIds ??
            Array.Empty<string>();
        List<UnityEngine.Object> objects = new List<UnityEngine.Object>(ids.Length);
        for (int index = 0; index < ids.Length; index++)
        {
            if (!GlobalObjectId.TryParse(ids[index], out GlobalObjectId globalId))
            {
                throw new InvalidOperationException(
                    "Acceptance state contains an invalid Selection GlobalObjectId.");
            }

            UnityEngine.Object selected =
                GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId);
            if (selected == null)
            {
                throw new InvalidOperationException(
                    "Acceptance state Selection object could not be resolved: " +
                    ids[index]);
            }

            objects.Add(selected);
        }

        Selection.objects = objects.ToArray();
    }

    private static bool TryBuildAcceptancePivot(
        GalaxyAcceptanceEditorSnapshot snapshot,
        out Omni.Logical.Position3 logicalPivot)
    {
        return TryBuildAcceptancePivot(
            snapshot.logicalSceneViewPivotX,
            snapshot.logicalSceneViewPivotY,
            snapshot.logicalSceneViewPivotZ,
            out logicalPivot);
    }

    private static bool TryBuildAcceptancePivot(
        ulong[] x,
        ulong[] y,
        ulong[] z,
        out Omni.Logical.Position3 logicalPivot)
    {
        logicalPivot = Omni.Logical.Position3.Zero;
        if (x == null || y == null || z == null ||
            x.Length != Omni.Logical.Precision.LimbCount ||
            y.Length != Omni.Logical.Precision.LimbCount ||
            z.Length != Omni.Logical.Precision.LimbCount)
        {
            return false;
        }

        Omni.Logical.Vector3 value = new Omni.Logical.Vector3(
            new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromLimbArray(
                x)),
            new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromLimbArray(
                y)),
            new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromLimbArray(
                z)));
        logicalPivot = new Omni.Logical.Position3(value);
        return true;
    }

    private static bool ResolveAcceptanceNavigatorOverlayVisible(SceneView sceneView)
    {
        if (sceneView == null)
        {
            return false;
        }

        if (sceneView.TryGetOverlay(
                "Omni.SceneOverlay",
                out UnityEditor.Overlays.Overlay overlay))
        {
            return overlay != null && overlay.displayed;
        }

        return false;
    }

    private static string[] BuildSelectionGlobalObjectIds()
    {
        UnityEngine.Object[] selected = Selection.objects;
        if (selected == null || selected.Length == 0)
        {
            return Array.Empty<string>();
        }

        string[] result = new string[selected.Length];
        for (int index = 0; index < selected.Length; index++)
        {
            result[index] = GlobalObjectId.GetGlobalObjectIdSlow(selected[index]).ToString();
        }

        return result;
    }

    private static string ResolveAcceptanceRenderingMode()
    {
        RadialRenderingSwitch.State state = RadialRenderingSwitch.Scan();
        if (state.IsFullyRadial)
        {
            return "radial";
        }

        if (state.IsFullyUnity)
        {
            return "standard";
        }

        return "mixed-or-unreliable";
    }

    private static bool ResolveAcceptanceCullingEnabled()
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null)
        {
            return true;
        }

        return sceneView.camera != null && sceneView.camera.cullingMask != 0;
    }
    private static string ReportPreciseBasisResidentState()
    {
        return Omni.Editor.BatchRendering.RadialSceneResidentCacheDiagnostics
            .ReportPreciseBasisResidentState();
    }

    private static string SetPreciseBasisResidentState(bool enabled)
    {
        string state = Omni.Editor.BatchRendering.RadialSceneResidentCacheDiagnostics
            .SetPreciseBasisResidentState(enabled);
        SceneView.RepaintAll();
        return state;
    }

    /// <summary>
    /// Profiler capture中断は引数やprefixを認めず、固定commandだけを受理します。
    /// </summary>
    private static bool IsAbortProfilerCaptureCommand(string command)
    {
        return string.Equals(
            command,
            AbortProfilerCaptureCommandName,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// 指定文字列がテスト要求の明示中断コマンドかを判定します。
    /// </summary>
    /// <param name="command">IPC要求から取得した完全なコマンド文字列です。</param>
    /// <returns>中断コマンド名またはそのID引数を持つ場合にtrueです。</returns>
    private static bool IsAbortActiveTestRequestCommand(string command)
    {
        return string.Equals(
                   command,
                   AbortActiveTestRequestCommandName,
                   StringComparison.Ordinal) ||
            (!string.IsNullOrEmpty(command) &&
                command.StartsWith(
                    AbortActiveTestRequestCommandPrefix,
                    StringComparison.Ordinal));
    }

    /// <summary>
    /// 停止済みのTest Runner要求だけを、要求ID完全一致で解放します。
    /// </summary>
    /// <param name="command">abort-active-test-request:&lt;requestId&gt; のIPCコマンドです。</param>
    /// <param name="succeeded">安全に解放またはNOOPできた場合だけtrueです。</param>
    /// <returns>PowerShell応答へ返す、対象IDを含む状態説明です。</returns>
    private static string AbortActiveTestRequest(string command, out bool succeeded)
    {
        return AbortActiveTestRequestForEditorState(
            command,
            EditorApplication.isPlaying,
            EditorApplication.isCompiling,
            EditorApplication.isUpdating,
            out succeeded);
    }

    /// <summary>
    /// Editor状態を明示して中断契約を評価するテスト可能な実装です。
    /// </summary>
    /// <param name="command">abort-active-test-request:&lt;requestId&gt; のIPCコマンドです。</param>
    /// <param name="isPlaying">PlayMode中ならtrueです。</param>
    /// <param name="isCompiling">スクリプトcompile中ならtrueです。</param>
    /// <param name="isUpdating">AssetDatabase更新中ならtrueです。</param>
    /// <param name="succeeded">ID一致かつ停止済みの要求を解放した場合だけtrueです。</param>
    /// <returns>PowerShell応答へ返す、対象IDを含む状態説明です。</returns>
    private static string AbortActiveTestRequestForEditorState(
        string command,
        bool isPlaying,
        bool isCompiling,
        bool isUpdating,
        out bool succeeded)
    {
        string requestedRequestId = GetAbortActiveTestRequestId(command);
        if (isPlaying || isCompiling || isUpdating)
        {
            succeeded = false;
            string state = isPlaying
                ? "PlayMode is active"
                : (isCompiling ? "script compilation is active" : "asset update is active");
            return $"Test request {requestedRequestId} was not aborted because {state}.";
        }

        string activeRequestId = GetActiveTestRequestId();
        if (string.IsNullOrEmpty(activeRequestId))
        {
            succeeded = true;
            return $"No active test request exists; abort for {requestedRequestId} was a no-op.";
        }

        if (!string.Equals(
                activeRequestId,
                requestedRequestId,
                StringComparison.Ordinal))
        {
            succeeded = false;
            return $"Test request {requestedRequestId} was not aborted because active request " +
                $"{activeRequestId} does not match.";
        }

        ReleaseTestRunner();
        succeeded = true;
        return $"Aborted active test request {requestedRequestId}.";
    }

    /// <summary>
    /// 中断コマンドから、空白やプロトコル区切りを含まない完全な要求IDを取得します。
    /// </summary>
    /// <param name="command">完全なIPCコマンド文字列です。</param>
    /// <returns>検証済みの要求IDです。</returns>
    private static string GetAbortActiveTestRequestId(string command)
    {
        if (string.IsNullOrEmpty(command) ||
            !command.StartsWith(
                AbortActiveTestRequestCommandPrefix,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "abort-active-test-request requires an exact request ID.",
                nameof(command));
        }

        string requestId = command.Substring(
            AbortActiveTestRequestCommandPrefix.Length);
        if (!IsValidAbortActiveTestRequestId(requestId))
        {
            throw new ArgumentException(
                "abort-active-test-request requires an exact request ID.",
                nameof(command));
        }

        return requestId;
    }

    /// <summary>
    /// ファイルIPCの区切りを壊さない、短い要求IDだけを許可します。
    /// </summary>
    /// <param name="requestId">abort要求に含まれるIDです。</param>
    /// <returns>英数字、ハイフン、アンダースコア、ドットだけで構成される場合にtrueです。</returns>
    private static bool IsValidAbortActiveTestRequestId(string requestId)
    {
        if (string.IsNullOrEmpty(requestId) || requestId.Length > 128)
        {
            return false;
        }

        for (int index = 0; index < requestId.Length; index++)
        {
            char character = requestId[index];
            if (!char.IsLetterOrDigit(character) && character != '-' &&
                character != '_' && character != '.')
            {
                return false;
            }
        }

        return true;
    }

    private static void StartEditModeTests(
        string requestId, string suiteKey, string[] assemblyNames)
    {
        StartTests(requestId, suiteKey, assemblyNames, TestMode.EditMode);
    }

    /// <summary>
    /// 指定したテスト種別を実行します。要求ID・suite・XMLは一つの実行にだけ紐付けます。
    /// </summary>
    /// <summary>
    /// 診断: VFX 資産の表示用シェーダーと compute のエラーの有無とメッセージ、読み込み済みの Scene でその資産を使う
    /// VisualEffect の粒子の数を返します（VFX が描かれないときの切り分け用）。
    /// </summary>
    /// <summary>
    /// 診断: 空の Scene に新しい Camera と VisualEffect（Radial 無し）を作って描画し、粒子数と culled を記録します。
    /// Edit Mode で VFX が更新されない（alive=0・culled=True のまま）条件の切り分けに使います（<see cref="VfxPlayProbe"/> が Play Mode の対照）。
    /// </summary>
    private static System.Collections.IEnumerator ProbeFreshVfxRoutine(string assetPath, Action<string> done)
    {
        var text = new StringBuilder();
        var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(assetPath);
        if (asset == null)
        {
            done("no VisualEffectAsset at " + assetPath);
            yield break;
        }
        var cameraObject = new GameObject("Probe Camera");
        cameraObject.transform.position = new Vector3(0f, 0f, -10f);
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var targetObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        targetObject.transform.position = new Vector3(0f, -3f, 5f);
        var effectObject = new GameObject("Probe VFX");
        UnityEngine.VFX.VisualEffect effect = effectObject.AddComponent<UnityEngine.VFX.VisualEffect>();
        effect.visualEffectAsset = asset;
        try
        {
            text.Append($"sceneViews={SceneView.sceneViews.Count} focused={UnityEditorInternal.InternalEditorUtility.isApplicationActive} frame={Time.frameCount}\n");
            yield return null;
            effect.Reinit();
            effect.Simulate(1f / 60f, 10);
            for (int index = 0; index < 4; index++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                for (int wait = 0; wait < 5; wait++) yield return null;
                using (Omni.Verification.LightingVerificationCaptureService.Capture capture =
                    Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
                        camera, targetObject.GetComponent<Renderer>(), Path.Combine("Temp", "VfxProbe"), "fresh" + index, 480, 270,
                        requireInputBuffers: false, captureRendererMask: false))
                {
                    int lit = 0;
                    foreach (Color pixel in capture.Pixels) if (pixel.r + pixel.g + pixel.b > 0.3f) lit++;
                    text.Append($"capture {index}: litPixels={lit} alive={effect.aliveParticleCount} culled={effect.culled} frame={Time.frameCount}\n");
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(effectObject);
            UnityEngine.Object.DestroyImmediate(targetObject);
            UnityEngine.Object.DestroyImmediate(cameraObject);
        }
        done(text.ToString());
    }

    private static string ExportTerrainSandSources()
    {
        const string path = "Assets/Developer/Verification/Integration/Generated/TerrainSand/TerrainSandComparison.vfx";
        var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(path);
        if (asset == null) throw new FileNotFoundException("比較用の砂塵 Graph が見つかりません。", path);
        var sources = VfxGraphAuthoring.ReadGeneratedSources(asset);
        if (sources.Count == 0) throw new InvalidOperationException("比較用の砂塵 Graph に生成ソースがありません。");
        var folder = Path.GetFullPath(Path.Combine("TestResults", "TerrainSandCpuAttribution", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        var manifest = new StringBuilder().AppendLine(path).AppendLine("unity=" + Application.unityVersion);
        for (int index = 0; index < sources.Count; index++)
        {
            string file = $"{index:D2}.txt";
            manifest.AppendLine($"{file}\t{sources[index].Name}");
            File.WriteAllText(Path.Combine(folder, file), sources[index].Source);
        }
        File.WriteAllText(Path.Combine(folder, "sources.txt"), manifest.ToString());
        return folder;
    }

    private static string DescribeVfxShaderState(string assetPath)
    {
        var text = new StringBuilder();
        UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
        if (assets.Length == 0) return "no assets at " + assetPath;
        foreach (UnityEngine.Object sub in assets)
        {
            if (sub is Shader shader)
            {
                text.Append($"shader '{shader.name}': passes={shader.passCount} supported={shader.isSupported} " +
                    $"hasError={ShaderUtil.ShaderHasError(shader)}\n");
                foreach (ShaderMessage message in ShaderUtil.GetShaderMessages(shader))
                {
                    text.Append($"  {message.severity}: {message.message} ({message.file}:{message.line}) [{message.platform}]\n");
                }
            }
            else if (sub is ComputeShader compute)
            {
                ShaderMessage[] messages = ShaderUtil.GetComputeShaderMessages(compute);
                text.Append($"compute '{compute.name}': messages={messages.Length}\n");
                foreach (ShaderMessage message in messages)
                {
                    text.Append($"  {message.severity}: {message.message} ({message.file}:{message.line})\n");
                }
            }
            else if (sub is Material material)
            {
                text.Append($"material '{material.name}': shader='{(material.shader != null ? material.shader.name : "null")}' queue={material.renderQueue}\n");
            }
        }
        foreach (UnityEngine.VFX.VisualEffect effect in UnityEngine.Object.FindObjectsByType<UnityEngine.VFX.VisualEffect>(FindObjectsInactive.Include))
        {
            if (effect.visualEffectAsset == null || AssetDatabase.GetAssetPath(effect.visualEffectAsset) != assetPath) continue;
            Renderer renderer = effect.GetComponent<Renderer>();
            text.AppendLine($"effect '{effect.name}': renderer={(renderer != null && renderer.enabled)} " +
                $"bounds={(renderer != null ? renderer.bounds.ToString() : "-")}");
            foreach (string line in Omni.Verification.Editor.VfxModuleVerification.DescribeSimulation(effect))
                text.AppendLine(line);
        }
        return text.ToString();
    }

    private static void StartTests(
        string requestId,
        string suiteKey,
        string[] assemblyNames,
        TestMode testMode,
        string[] testNames = null)
    {
        // 開始の前提（他の実行・Play・コンパイル失敗・未保存Scene）が崩れていれば開始せず、
        // 状態行はERRORのまま、本文の1行目にUnavailableのマーカーを置きます。
        OmniObservationEnvironment environment =
            OmniObservationEnvironmentReader.Capture(null, includeOcclusion: false);
        environment.testRunActive = HasPendingTestRequest();
        OmniObservationReport startPreconditions = OmniObservationPreconditions.Evaluate(
            TestRunObserverName,
            environment,
            new OmniObservationRequirements
            {
                allowPlayMode = false,
                requireCleanScenes = true,
            });
        if (!startPreconditions.IsPassed)
        {
            var message = new StringBuilder();
            if (environment.testRunActive)
            {
                // 遅延した別requestは実行中suiteを置換・再開しない。
                message.Append(
                    $"EditMode tests was not started because test request " +
                    $"{GetActiveTestRequestId()} is already active.");
            }
            if (!CanStartTestRunForLoadedScenes(out string sceneStateFailure))
            {
                AppendResponseLine(message, sceneStateFailure);
            }
            AppendResponseLine(
                message,
                "Test run was not started because its preconditions were not met: reasons=" +
                string.Join(",", startPreconditions.reasons) +
                (string.IsNullOrEmpty(startPreconditions.detail)
                    ? string.Empty
                    : "; " + startPreconditions.detail));
            WriteResponse(requestId, false, startPreconditions.PrependMarker(message.ToString()));
            return;
        }

        string normalizedSuiteKey = NormalizeTestSuiteKey(suiteKey);
        DisposeTestCallbacks();
        DeletePreviousTestResults(normalizedSuiteKey);
        SetActiveTestRequest(requestId, normalizedSuiteKey);
        SetActiveTestFilters(requestId, testNames);
        EnsureTestCallbacksRegistered();
        try
        {
            s_TestRunnerApi.Execute(new ExecutionSettings(new Filter
            {
                testMode = testMode,
                assemblyNames = assemblyNames,
                testNames = testNames,
            }));
        }
        catch
        {
            ReleaseTestRunner();
            throw;
        }
    }

    /// <summary>
    /// 読み込み済みSceneの状態だけから、Test Runnerへ安全に処理を渡せるかを判定します。
    /// </summary>
    /// <param name="hasDirtyLoadedScene">未保存変更を持つ読み込み済みSceneがある場合はtrueです。</param>
    /// <param name="failureReason">拒否時に外部ランナーへ返す理由です。許可時は空文字です。</param>
    /// <returns>利用者の未保存Sceneを閉じる危険がない場合にtrueです。</returns>
    private static bool CanStartTestRunForSceneState(
        bool hasDirtyLoadedScene,
        out string failureReason)
    {
        if (hasDirtyLoadedScene)
        {
            failureReason =
                "Test run was not started because a loaded Scene has unsaved changes.";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }

    /// <summary>
    /// Unity Test Runnerへ処理を渡す前に、開いている全Sceneの未保存変更を保護します。
    /// 保存済みSceneのsetup復元はTest Runnerに委譲し、完了応答は既存のcleanup待機後に返します。
    /// </summary>
    private static bool CanStartTestRunForLoadedScenes(out string failureReason)
    {
        bool hasDirtyLoadedScene = false;
        string dirtyScenePath = string.Empty;
        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene loadedScene = SceneManager.GetSceneAt(sceneIndex);
            if (!loadedScene.isLoaded || !loadedScene.isDirty)
            {
                continue;
            }

            hasDirtyLoadedScene = true;
            dirtyScenePath = string.IsNullOrEmpty(loadedScene.path)
                ? loadedScene.name
                : loadedScene.path;
            if (string.IsNullOrEmpty(dirtyScenePath))
            {
                dirtyScenePath = "<untitled>";
            }

            break;
        }

        bool canStart = CanStartTestRunForSceneState(
            hasDirtyLoadedScene,
            out failureReason);
        if (!canStart && !string.IsNullOrEmpty(dirtyScenePath))
        {
            failureReason += " Scene=" + dirtyScenePath;
        }

        return canStart;
    }

    private static bool CompleteEditModeTests(
        ITestResultAdaptor result, string failureDetails)
    {
        string suiteKey = GetActiveTestSuiteKey();
        // 要求IDを取り出すとフィルターも消えるため、先に同じ要求のフィルターを読みます。
        bool filtersKnown = TryGetActiveTestFilters(out string[] requestedFilters);
        if (!TryTakeActiveTestRequestId(out string requestId))
        {
            return false;
        }

        var nodes = new List<OmniTestNode>();
        CollectTestNodes(result, nodes);
        OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRunWithFilterState(
            TestRunObserverName,
            new OmniTestRunCounts
            {
                passed = result.PassCount,
                failed = result.FailCount,
                skipped = result.SkipCount,
                inconclusive = result.InconclusiveCount,
            },
            filtersKnown,
            requestedFilters,
            nodes);
        bool succeeded = report.IsPassed;
        string body =
            $"EditMode tests: passed={result.PassCount}, failed={result.FailCount}, " +
            $"skipped={result.SkipCount}, inconclusive={result.InconclusiveCount}, " +
            $"duration={result.Duration:F3}s";
        string currentFailureDetails = SelectFailureDetailsForCompletedRun(
            result.FailCount, failureDetails);
        if (!string.IsNullOrEmpty(currentFailureDetails))
        {
            body += Environment.NewLine + currentFailureDetails;
        }
        body = AppendTestObservationDetail(body, report, filtersKnown);

        ReleaseTestRunner();
        ScheduleAfterTestRunnerCleanup(() =>
            WriteResponse(requestId, succeeded, body));
        return true;
    }

    private const string TestRunObserverName = "editmode-test-run";

    /// <summary>
    /// 結果の木を辿り、全節点の完全名と、その配下で合格か不合格になった test case の数を集めます。
    /// </summary>
    private static int CollectTestNodes(ITestResultAdaptor node, List<OmniTestNode> nodes)
    {
        return CollectTestNodeTree(
            node,
            current => current.Test != null && !current.Test.IsSuite,
            current => current.TestStatus == TestStatus.Passed ||
                       current.TestStatus == TestStatus.Failed,
            current => current.HasChildren ? current.Children : null,
            current => current.FullName,
            nodes);
    }

    /// <summary>
    /// 結果の木を辿る本体です。test case は合格か不合格なら 1 件の実行、suite は配下の合計です。
    /// 木の型に依存しないので、テストは偽の木で同じ規則を確かめます。
    /// </summary>
    private static int CollectTestNodeTree<TNode>(
        TNode node,
        Func<TNode, bool> isTestCase,
        Func<TNode, bool> wasExecuted,
        Func<TNode, IEnumerable<TNode>> children,
        Func<TNode, string> fullName,
        List<OmniTestNode> nodes)
        where TNode : class
    {
        if (node == null)
        {
            return 0;
        }

        int executed = 0;
        if (isTestCase(node))
        {
            executed = wasExecuted(node) ? 1 : 0;
        }
        else
        {
            IEnumerable<TNode> nodeChildren = children(node);
            if (nodeChildren != null)
            {
                foreach (TNode child in nodeChildren)
                {
                    executed += CollectTestNodeTree(
                        child, isTestCase, wasExecuted, children, fullName, nodes);
                }
            }
        }

        nodes.Add(new OmniTestNode(fullName(node), executed));
        return executed;
    }

    /// <summary>
    /// テスト応答の本文へ観測の補足を足し、1行目にマーカー行を置きます。
    /// </summary>
    private static string AppendTestObservationDetail(
        string body, OmniObservationReport report, bool filtersKnown)
    {
        var builder = new StringBuilder(body ?? string.Empty);
        if (!filtersKnown)
        {
            AppendResponseLine(
                builder,
                "filters-unknown: the requested test names of this request were not recorded; " +
                "the name check was not evaluated, so the run is Unavailable (TestFilterStateUnknown).");
        }
        if (report.reasons.Length > 0)
        {
            AppendResponseLine(
                builder,
                "Observation " + report.outcome + ": reasons=" +
                string.Join(",", report.reasons) + "; " + report.detail);
        }

        return report.PrependMarker(builder.ToString());
    }

    private static void AppendResponseLine(StringBuilder builder, string line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }
        if (builder.Length > 0)
        {
            builder.Append(Environment.NewLine);
        }
        builder.Append(line);
    }

    /// <summary>
    /// Test RunnerのRunFinishedは、fixture前のScene setupをEditorへ復元し終える前に
    /// 通知されます。同じdelayCallで完了応答を返すと、外部runnerが次Sceneを開いた後から
    /// Test Runnerの復元が走り、そのSceneを上書きします。二つ先のEditor turnまで待ってから
    /// 応答し、Test Runner所有のScene復元を先に完了させます。
    /// </summary>
    private const double TestRunnerCleanupMinimumSeconds = 2.0;

    private static void ScheduleAfterTestRunnerCleanup(Action completion)
    {
        if (completion == null)
        {
            throw new ArgumentNullException(nameof(completion));
        }

        double notBefore =
            EditorApplication.timeSinceStartup + TestRunnerCleanupMinimumSeconds;
        int editorTurns = 0;
        EditorApplication.CallbackFunction poll = null;
        poll = () =>
        {
            editorTurns++;
            if (editorTurns < 2 ||
                EditorApplication.timeSinceStartup < notBefore ||
                EditorApplication.isCompiling ||
                EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            EditorApplication.update -= poll;
            completion();
        };
        EditorApplication.update += poll;
    }

    /// <summary>
    /// 最終集計と同じrunに属する失敗詳細だけを応答へ採用します。
    /// callback通知が遅延・再登録されても、成功runへ過去の失敗文を混入させません。
    /// </summary>
    private static string SelectFailureDetailsForCompletedRun(
        int failCount, string failureDetails)
    {
        if (failCount <= 0 || string.IsNullOrWhiteSpace(failureDetails))
        {
            return string.Empty;
        }

        return failureDetails.TrimEnd();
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

    private static string GetSuiteTestResultsPath(string suiteKey)
    {
        return NormalizeTestSuiteKey(suiteKey) switch
        {
            ManagerEditModeSuiteKey => Path.Combine(
                DirectoryPath, "TestResults.Manager.EditMode.xml"),
            GalaxyEditModeSuiteKey => Path.Combine(
                DirectoryPath, "TestResults.Galaxy.EditMode.xml"),
            _ => TestResultsPath,
        };
    }

    private static string NormalizeTestSuiteKey(string suiteKey)
    {
        if (string.Equals(suiteKey, ManagerEditModeSuiteKey, StringComparison.Ordinal))
        {
            return ManagerEditModeSuiteKey;
        }

        if (string.Equals(suiteKey, GalaxyEditModeSuiteKey, StringComparison.Ordinal))
        {
            return GalaxyEditModeSuiteKey;
        }

        return LegacyEditModeSuiteKey;
    }

    private static void DeletePreviousTestResults(string suiteKey)
    {
        string suiteResultPath = GetSuiteTestResultsPath(suiteKey);
        DeleteTestResultsFile(suiteResultPath);
        if (!string.Equals(suiteResultPath, TestResultsPath, StringComparison.Ordinal))
        {
            DeleteTestResultsFile(TestResultsPath);
        }
    }

    private static void DeleteTestResultsFile(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void SaveTestResults(ITestResultAdaptor result)
    {
        string suiteResultPath = GetSuiteTestResultsPath(GetActiveTestSuiteKey());
        TestRunnerApi.SaveResultToFile(result, suiteResultPath);
        if (!string.Equals(suiteResultPath, TestResultsPath, StringComparison.Ordinal))
        {
            TestRunnerApi.SaveResultToFile(result, TestResultsPath);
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
        ScheduleAfterTestRunnerCleanup(() =>
            WriteResponse(requestId, succeeded, body));
        return true;
    }

    private static bool TryReadTestResultResponse(out bool succeeded, out string body)
    {
        succeeded = false;
        body = string.Empty;
        string suiteResultPath = GetSuiteTestResultsPath(GetActiveTestSuiteKey());
        if (TryReadTestResultResponse(suiteResultPath, out succeeded, out body))
        {
            return true;
        }

        if (!string.Equals(suiteResultPath, TestResultsPath, StringComparison.Ordinal) &&
            TryReadTestResultResponse(TestResultsPath, out succeeded, out body))
        {
            return true;
        }

        return TryReadTestResultResponse(ProjectTestResultsPath, out succeeded, out body);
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

            bool filtersKnown = TryGetActiveTestFilters(out string[] requestedFilters);
            if (!TryBuildTestResultResponse(
                    File.ReadAllText(path, Encoding.UTF8),
                    filtersKnown ? requestedFilters : null,
                    out OmniObservationReport report,
                    out string summary,
                    filtersKnown))
            {
                return false;
            }

            succeeded = report.IsPassed;
            body = summary;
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
    /// 完全な NUnit test-run XML だけを、PowerShell 応答に必要な集計値と観測の報告へ変換します。
    /// </summary>
    /// <param name="xml">NUnit test-run XML です。</param>
    /// <param name="requestedFilters">要求したテスト名です。null なら照合しません。</param>
    /// <param name="report">0 件・未実行・名前の不一致を区別した観測の報告です。</param>
    /// <param name="body">1 行目にマーカー行を置いた応答本文です。</param>
    private static bool TryBuildTestResultResponse(
        string xml,
        string[] requestedFilters,
        out OmniObservationReport report,
        out string body,
        bool filtersKnown)
    {
        report = null;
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

            var nodes = new List<OmniTestNode>();
            foreach (XmlNode node in root.SelectNodes("//test-suite | //test-case"))
            {
                if (!(node is XmlElement element))
                {
                    continue;
                }

                int executed = string.Equals(element.Name, "test-case", StringComparison.Ordinal)
                    ? (IsExecutedTestCaseResult(element.GetAttribute("result")) ? 1 : 0)
                    : element.SelectNodes(
                        ".//test-case[@result='Passed' or @result='Failed']").Count;
                nodes.Add(new OmniTestNode(element.GetAttribute("fullname"), executed));
            }

            report = OmniObservationPreconditions.ClassifyTestRunWithFilterState(
                TestRunObserverName,
                new OmniTestRunCounts
                {
                    passed = passed,
                    failed = failed,
                    skipped = skipped,
                    inconclusive = inconclusive,
                },
                filtersKnown,
                requestedFilters,
                nodes);
            body = AppendTestObservationDetail(
                $"EditMode tests: passed={passed}, failed={failed}, " +
                $"skipped={skipped}, inconclusive={inconclusive}, " +
                $"duration={duration.ToString("F3", CultureInfo.InvariantCulture)}s" +
                Environment.NewLine +
                "Recovered from TestResults.xml after a domain reload.",
                report,
                filtersKnown);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
        catch (System.Xml.XPath.XPathException)
        {
            return false;
        }
    }

    private static bool IsExecutedTestCaseResult(string result)
    {
        return string.Equals(result, "Passed", StringComparison.Ordinal) ||
            string.Equals(result, "Failed", StringComparison.Ordinal);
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

    private static string GetActiveTestSuiteKey()
    {
        if (string.IsNullOrEmpty(s_ActiveTestSuiteKey))
        {
            s_ActiveTestSuiteKey = NormalizeTestSuiteKey(SessionState.GetString(
                ActiveTestSuiteKeySessionStateKey, LegacyEditModeSuiteKey));
        }

        return s_ActiveTestSuiteKey;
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
        SetActiveTestRequest(requestId, LegacyEditModeSuiteKey);
    }

    private static void SetActiveTestRequest(string requestId, string suiteKey)
    {
        s_ActiveTestRequestId = requestId ?? string.Empty;
        s_ActiveTestSuiteKey = NormalizeTestSuiteKey(suiteKey);
        SessionState.SetString(ActiveTestRequestIdSessionStateKey, s_ActiveTestRequestId);
        SessionState.SetString(ActiveTestSuiteKeySessionStateKey, s_ActiveTestSuiteKey);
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
        s_ActiveTestSuiteKey = null;
        SessionState.SetString(ActiveTestRequestIdSessionStateKey, string.Empty);
        SessionState.SetString(ActiveTestSuiteKeySessionStateKey, string.Empty);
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
        WriteStoredActiveTestFilters(string.Empty);
    }

    /// <summary>
    /// 要求したテスト名を要求IDと組にして、SessionStateと一時ファイルの両方へ保存します。
    /// 完了時は要求IDが一致する場合だけ使い、存在しない名前の要求を0件の成功にしません。
    /// </summary>
    private static void SetActiveTestFilters(string requestId, string[] testNames)
    {
        var stored = new StringBuilder(requestId ?? string.Empty);
        stored.Append('\n');
        if (testNames != null)
        {
            foreach (string name in testNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    stored.Append(name.Trim()).Append('\n');
                }
            }
        }

        WriteStoredActiveTestFilters(stored.ToString());
    }

    /// <summary>
    /// 実行中の要求IDに結び付いたテスト名を返します。要求IDと組で見つからない場合は false です。
    /// 名前を指定しない実行では空配列で true です。
    /// </summary>
    private static bool TryGetActiveTestFilters(out string[] testNames)
    {
        string requestId = GetActiveTestRequestId();
        testNames = null;
        if (string.IsNullOrEmpty(requestId))
        {
            return false;
        }

        return TryParseStoredActiveTestFilters(
                   SessionState.GetString(ActiveTestFiltersSessionStateKey, string.Empty),
                   requestId,
                   out testNames) ||
               TryParseStoredActiveTestFilters(
                   ReadActiveTestFiltersFile(), requestId, out testNames);
    }

    private static string ReadActiveTestFiltersFile()
    {
        try
        {
            if (File.Exists(ActiveTestFiltersPath))
            {
                return File.ReadAllText(ActiveTestFiltersPath, Encoding.UTF8);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return string.Empty;
    }

    private static bool TryParseStoredActiveTestFilters(
        string stored, string requestId, out string[] testNames)
    {
        testNames = null;
        if (string.IsNullOrEmpty(stored))
        {
            return false;
        }

        string[] lines = stored.Replace("\r", string.Empty).Split('\n');
        if (lines.Length == 0 || !string.Equals(lines[0], requestId, StringComparison.Ordinal))
        {
            return false;
        }

        var names = new List<string>();
        for (int index = 1; index < lines.Length; index++)
        {
            if (!string.IsNullOrWhiteSpace(lines[index]))
            {
                names.Add(lines[index].Trim());
            }
        }

        testNames = names.ToArray();
        return true;
    }

    /// <summary>保存済みのテスト名（要求IDつきの生の値）を返します。テストの退避と復元に使います。</summary>
    private static string ReadStoredActiveTestFilters()
    {
        string stored = SessionState.GetString(ActiveTestFiltersSessionStateKey, string.Empty);
        return string.IsNullOrEmpty(stored) ? ReadActiveTestFiltersFile() : stored;
    }

    /// <summary>保存済みのテスト名を生の値で置き換えます。空文字なら両方の保存先から消します。</summary>
    private static void WriteStoredActiveTestFilters(string stored)
    {
        stored ??= string.Empty;
        SessionState.SetString(ActiveTestFiltersSessionStateKey, stored);
        try
        {
            if (string.IsNullOrEmpty(stored))
            {
                if (File.Exists(ActiveTestFiltersPath))
                {
                    File.Delete(ActiveTestFiltersPath);
                }
            }
            else
            {
                File.WriteAllText(ActiveTestFiltersPath, stored, new UTF8Encoding(false));
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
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
            // TestRunnerApiがcallbackを再利用しても、失敗詳細はrun単位で分離します。
            m_Failures.Clear();
            m_ReportedFailures = 0;
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            if (!HasPendingTestRequest())
            {
                return;
            }

            SaveTestResults(result);
            string failures = SelectFailureDetailsForCompletedRun(
                result.FailCount, m_Failures.ToString());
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

    private static void WriteComparisonAxisResponse(string id, string path)
    {
        OmniObservationOutcome outcome;
        try { outcome = Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.ReadOutcome(path); }
        catch (Exception exception)
        {
            WriteResponse(id, false, path + "\n" + exception);
            return;
        }
        if (outcome == OmniObservationOutcome.Unavailable)
        {
            var observation = OmniObservationReport.Create("comparison-axis", outcome,
                new[] { OmniObservationReason.IncompleteComparisonCases }, path);
            WriteResponse(id, false, observation.ToMarkerLine() + "\n" + path);
            return;
        }
        WriteResponse(id, outcome == OmniObservationOutcome.Passed, path);
    }

    private static void WriteResponse(string id, bool succeeded, string body)
    {
        string status = succeeded ? "OK" : "ERROR";
        string text = $"{id}|{status}\n{body}";
        // 要求ごとの応答は他の要求に上書きされない。先に書き、従来の単一ファイルは古い外部ランナーのために残す。
        try
        {
            if (!string.IsNullOrEmpty(id) && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            {
                Directory.CreateDirectory(ResponsesDirectoryPath);
                string target = Path.Combine(ResponsesDirectoryPath, id + ".txt");
                string temporary = target + ".tmp";
                File.WriteAllText(temporary, text, new UTF8Encoding(false));
                if (File.Exists(target)) File.Delete(target);
                File.Move(temporary, target);
            }
        }
        catch (IOException exception)
        {
            // 呼び出し側はこの要求 ID の応答を待つため、書けなかった事実を Editor のログに残します。再試行はしません。
            Debug.LogError(
                $"Failed to write the response for request '{id}' to '{ResponsesDirectoryPath}': {exception.Message}");
        }

        File.WriteAllText(ResponsePath, text, new UTF8Encoding(false));
    }
}

/// <summary>診断: Play Mode で新しい Camera と VisualEffect を作り、数フレームの粒子数を Temp/VfxProbe/play.txt へ書きます（Edit Mode の対照）。</summary>
[InitializeOnLoad]
internal static class VfxPlayProbe
{
    private const string StateKey = "Omni.VfxPlayProbe";
    private const string AssetKey = "Omni.VfxPlayProbe.Asset";
    private static int s_Frame;
    private static GameObject s_CameraObject, s_EffectObject;
    private static UnityEngine.VFX.VisualEffect s_Effect;
    private static StringBuilder s_Text;

    static VfxPlayProbe()
    {
        EditorApplication.playModeStateChanged += OnState;
        if (EditorApplication.isPlaying && SessionState.GetBool(StateKey, false)) Begin();
    }

    internal static void Request(string asset)
    {
        SessionState.SetString(AssetKey, asset);
        SessionState.SetBool(StateKey, true);
        EditorApplication.EnterPlaymode();
    }

    private static void OnState(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(StateKey, false)) Begin();
    }

    private static void Begin()
    {
        if (s_Text != null) return;
        s_Text = new StringBuilder();
        var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(SessionState.GetString(AssetKey, ""));
        s_CameraObject = new GameObject("Probe Camera");
        s_CameraObject.transform.position = new Vector3(0f, 0f, -10f);
        s_CameraObject.AddComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
        s_EffectObject = new GameObject("Probe VFX");
        s_Effect = s_EffectObject.AddComponent<UnityEngine.VFX.VisualEffect>();
        s_Effect.visualEffectAsset = asset;
        s_Frame = 0;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        s_Frame++;
        if (s_Effect == null) return;
        if (s_Frame % 15 == 0)
        {
            Renderer renderer = s_Effect.GetComponent<Renderer>();
            s_Text.Append($"frame {s_Frame}: alive={s_Effect.aliveParticleCount} culled={s_Effect.culled} " +
                $"bounds={(renderer != null ? renderer.bounds.ToString() : "-")} playing={Application.isPlaying}\n");
        }
        if (s_Frame >= 120)
        {
            EditorApplication.update -= Tick;
            Directory.CreateDirectory(Path.Combine("Temp", "VfxProbe"));
            File.WriteAllText(Path.Combine("Temp", "VfxProbe", "play.txt"), s_Text.ToString());
            SessionState.SetBool(StateKey, false);
            s_Text = null;
            EditorApplication.ExitPlaymode();
        }
    }
}
