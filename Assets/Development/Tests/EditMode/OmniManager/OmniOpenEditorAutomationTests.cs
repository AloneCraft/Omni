using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// ファイル要求で起動した EditMode テストが、アセンブリ再読み込み後にも
    /// 元の応答要求 ID を失わないことを固定する回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniOpenEditorAutomationTests
    {
        private Type m_AutomationType;
        private MethodInfo m_GetActiveTestRequestId;
        private MethodInfo m_GetActiveTestSuiteKey;
        private MethodInfo m_SetActiveTestRequestId;
        private MethodInfo m_SetActiveTestRequest;
        private MethodInfo m_ClearActiveTestRequestId;
        private MethodInfo m_TryBuildTestResultResponse;
        private MethodInfo m_GetProfilerCapturePath;
        private MethodInfo m_GetRadialProfilerCaptureOutputPath;
        private MethodInfo m_GetDiagnosticRadialProfilerCaptureOutputPath;
        private MethodInfo m_GetDiagnosticMotionRadialProfilerCaptureOutputPath;
        private MethodInfo m_GetTerminalSceneViewProfilerCaptureOutputPath;
        private MethodInfo m_GetPerformanceBenchmarkSceneName;
        private MethodInfo m_GetSuiteTestResultsPath;
        private MethodInfo m_HasPendingTestRequest;
        private MethodInfo m_IsTestRunSuccessful;
        private MethodInfo m_StartTests;
        private MethodInfo m_CanStartTestRunForSceneState;
        private FieldInfo m_ActiveTestRequestId;
        private MethodInfo m_ValidateSaturnBenchmarkComparison;
        private MethodInfo m_AbortActiveTestRequestForEditorState;
        private MethodInfo m_IsAbortProfilerCaptureCommand;
        private MethodInfo m_ReportEditorState;
        private MethodInfo m_SetSceneCullingForDiagnostics;
        private MethodInfo m_GetNextDomainReloadGeneration;
        private MethodInfo m_ReportDomainReloadState;
        private FieldInfo m_ResponsePathField;
        private string m_OriginalRequestId;
        private string m_OriginalSuiteKey;
        private string m_ResponsePath;
        private string m_ResponseWrittenByTestRequestId;
        private bool m_HadOriginalResponse;
        private byte[] m_OriginalResponseBytes;

        private string m_BenchmarkComparisonTestDirectory;

        [SetUp]
        public void SetUp()
        {
            m_AutomationType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("OmniOpenEditorAutomation", false))
                .FirstOrDefault(type => type != null);
            Assert.IsNotNull(m_AutomationType, "OmniOpenEditorAutomation を読み込めません。");

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            m_GetActiveTestRequestId = m_AutomationType.GetMethod(
                "GetActiveTestRequestId", flags);
            m_GetActiveTestSuiteKey = m_AutomationType.GetMethod(
                "GetActiveTestSuiteKey", flags);
            m_SetActiveTestRequestId = m_AutomationType.GetMethod(
                "SetActiveTestRequestId", flags);
            m_SetActiveTestRequest = m_AutomationType.GetMethod(
                "SetActiveTestRequest", flags);
            m_ClearActiveTestRequestId = m_AutomationType.GetMethod(
                "ClearActiveTestRequestId", flags);
            m_TryBuildTestResultResponse = m_AutomationType.GetMethod(
                "TryBuildTestResultResponse", flags);
            m_GetProfilerCapturePath = m_AutomationType.GetMethod(
                "GetProfilerCapturePath", flags);
            m_GetRadialProfilerCaptureOutputPath = m_AutomationType.GetMethod(
                "GetRadialProfilerCaptureOutputPath", flags);
            m_GetDiagnosticRadialProfilerCaptureOutputPath = m_AutomationType.GetMethod(
                "GetDiagnosticRadialProfilerCaptureOutputPath", flags);
            m_GetDiagnosticMotionRadialProfilerCaptureOutputPath =
                m_AutomationType.GetMethod(
                    "GetDiagnosticMotionRadialProfilerCaptureOutputPath", flags);
            m_GetTerminalSceneViewProfilerCaptureOutputPath=
                m_AutomationType.GetMethod(
                    "GetTerminalSceneViewProfilerCaptureOutputPath",flags);
            m_GetPerformanceBenchmarkSceneName = m_AutomationType.GetMethod(
                "GetPerformanceBenchmarkSceneName", flags);
            m_GetSuiteTestResultsPath = m_AutomationType.GetMethod(
                "GetSuiteTestResultsPath", flags);
            m_HasPendingTestRequest = m_AutomationType.GetMethod(
                "HasPendingTestRequest", flags);
            m_IsTestRunSuccessful = m_AutomationType.GetMethod(
                "IsTestRunSuccessful", flags);
            m_StartTests = m_AutomationType.GetMethod("StartTests", flags);
            m_CanStartTestRunForSceneState = m_AutomationType.GetMethod(
                "CanStartTestRunForSceneState", flags);
            m_ValidateSaturnBenchmarkComparison = m_AutomationType.GetMethod(
                "ValidateSaturnBenchmarkComparison", flags);
            m_AbortActiveTestRequestForEditorState = m_AutomationType.GetMethod(
                "AbortActiveTestRequestForEditorState", flags);
            m_IsAbortProfilerCaptureCommand = m_AutomationType.GetMethod(
                "IsAbortProfilerCaptureCommand", flags);
            m_ReportEditorState = m_AutomationType.GetMethod(
                "ReportEditorState", flags);
            m_SetSceneCullingForDiagnostics = m_AutomationType.GetMethod(
                "SetSceneCullingForDiagnostics", flags);
            m_GetNextDomainReloadGeneration = m_AutomationType.GetMethod(
                "GetNextDomainReloadGeneration", flags);
            m_ReportDomainReloadState = m_AutomationType.GetMethod(
                "ReportDomainReloadState", flags);
            m_ActiveTestRequestId = m_AutomationType.GetField(
                "s_ActiveTestRequestId", flags);
            m_ResponsePathField = m_AutomationType.GetField("ResponsePath", flags);

            Assert.IsNotNull(m_GetActiveTestRequestId);
            Assert.IsNotNull(m_GetActiveTestSuiteKey);
            Assert.IsNotNull(m_SetActiveTestRequestId);
            Assert.IsNotNull(m_SetActiveTestRequest);
            Assert.IsNotNull(m_ClearActiveTestRequestId);
            Assert.IsNotNull(m_TryBuildTestResultResponse);
            Assert.IsNotNull(m_GetProfilerCapturePath);
            Assert.IsNotNull(m_GetRadialProfilerCaptureOutputPath);
            Assert.IsNotNull(m_GetDiagnosticMotionRadialProfilerCaptureOutputPath);
            Assert.IsNotNull(m_GetDiagnosticRadialProfilerCaptureOutputPath);
            Assert.IsNotNull(m_GetPerformanceBenchmarkSceneName);
            Assert.IsNotNull(m_GetSuiteTestResultsPath);
            Assert.IsNotNull(m_HasPendingTestRequest);
            Assert.IsNotNull(m_IsTestRunSuccessful);
            Assert.IsNotNull(m_StartTests);
            Assert.IsNotNull(m_CanStartTestRunForSceneState);
            Assert.IsNotNull(m_ActiveTestRequestId);
            Assert.IsNotNull(m_AbortActiveTestRequestForEditorState);
            Assert.IsNotNull(m_IsAbortProfilerCaptureCommand);
            Assert.IsNotNull(m_ReportEditorState);
            Assert.IsNotNull(m_SetSceneCullingForDiagnostics);
            Assert.IsNotNull(m_GetNextDomainReloadGeneration);
            Assert.IsNotNull(m_ReportDomainReloadState);
            Assert.IsNotNull(m_ValidateSaturnBenchmarkComparison);
            Assert.IsNotNull(m_ResponsePathField);
            m_OriginalRequestId = ReadActiveTestRequestId();
            m_OriginalSuiteKey = ReadActiveTestSuiteKey();
            m_ResponsePath = (string)m_ResponsePathField.GetValue(null);
            m_HadOriginalResponse = File.Exists(m_ResponsePath);
            m_OriginalResponseBytes = m_HadOriginalResponse
                ? File.ReadAllBytes(m_ResponsePath)
                : null;
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (string.IsNullOrEmpty(m_OriginalRequestId))
                {
                    m_ClearActiveTestRequestId?.Invoke(null, null);
                }
                else
                {
                    m_SetActiveTestRequest?.Invoke(
                        null, new object[] { m_OriginalRequestId, m_OriginalSuiteKey });
                }
            }
            finally
            {
                RestoreResponseFile();
                DeleteBenchmarkComparisonTestDirectory();
            }
        }

        /// <summary>
        /// domain reload により静的キャッシュだけが消えても、SessionState の要求 ID を
        /// 応答時に復元するため、PowerShell 側の待機対象と一致し続けます。
        /// </summary>
        [Test]
        public void ActiveTestRequestId_AfterStaticCacheReset_RestoresPersistedRequestId()
        {
            const string requestId = "omni-open-editor-domain-reload-regression";
            m_SetActiveTestRequestId.Invoke(null, new object[] { requestId });

            // Unity の domain reload を、静的フィールドが初期値へ戻った状態として再現します。
            m_ActiveTestRequestId.SetValue(null, null);

            Assert.AreEqual(requestId, ReadActiveTestRequestId());
        }

        [Test]
        public void PendingTestRequest_AfterStaticCacheReset_RemainsDetected()
        {
            m_SetActiveTestRequestId.Invoke(
                null, new object[] { "omni-open-editor-pending-request-regression" });
            m_ActiveTestRequestId.SetValue(null, null);

            bool pending = (bool)m_HasPendingTestRequest.Invoke(null, null);

            Assert.That(pending, Is.True);
        }

        [Test]
        public void ActiveTestRequest_TracksSuiteKeyForSeparatedResults()
        {
            m_SetActiveTestRequest.Invoke(null, new object[]
            {
                "omni-open-editor-suite-key-regression",
                "saturn-playmode",
            });

            Assert.That(ReadActiveTestSuiteKey(), Is.EqualTo("saturn-playmode"));
        }

        /// <summary>
        /// 実行中suiteがある間に遅延した別要求を受けても、既存の要求を置換せず、
        /// 遅延要求だけを明示的に拒否することを固定します。
        /// </summary>
        [Test]
        public void StartTests_WhenAnotherRequestIsActive_RejectsWithoutReplacingActiveRequest()
        {
            const string activeRequestId = "omni-open-editor-active-request-regression";
            const string delayedRequestId = "omni-open-editor-delayed-request-regression";
            m_SetActiveTestRequest.Invoke(null, new object[]
            {
                activeRequestId,
                "saturn-playmode",
            });
            m_ResponseWrittenByTestRequestId = delayedRequestId;

            Assert.DoesNotThrow(() => m_StartTests.Invoke(null, new object[]
            {
                delayedRequestId,
                "saturn-editmode",
                new[] { "Omni.Saturn.Tests" },
                TestMode.EditMode,
                null,
            }));

            Assert.That(ReadActiveTestRequestId(), Is.EqualTo(activeRequestId));
            Assert.That(ReadActiveTestSuiteKey(), Is.EqualTo("saturn-playmode"));
            string response = File.ReadAllText(m_ResponsePath);
            Assert.That(response, Does.StartWith(delayedRequestId + "|ERROR"));
            Assert.That(response, Does.Contain(activeRequestId));
            Assert.That(response, Does.Contain("was not started because test request"));
        }

        /// <summary>
        /// 読み込み済みSceneに未保存変更がある間は、Test RunnerがSingle Sceneを開く
        /// fixtureを開始せず、利用者の作業内容を保護することを固定します。
        /// </summary>
        [Test]
        public void TestRunSceneGate_WhenLoadedSceneIsDirty_RejectsRun()
        {
            object[] arguments = { true, null };

            bool canStart = (bool)m_CanStartTestRunForSceneState.Invoke(null, arguments);

            Assert.That(canStart, Is.False);
            Assert.That(
                (string)arguments[1],
                Does.Contain("unsaved changes"));
        }

        /// <summary>
        /// 読み込み済みSceneがすべて保存済みなら、Unity Test Runner自身のScene復元契約へ
        /// 実行を委譲できることを固定します。
        /// </summary>
        [Test]
        public void TestRunSceneGate_WhenLoadedScenesAreClean_AllowsRun()
        {
            object[] arguments = { false, null };

            bool canStart = (bool)m_CanStartTestRunForSceneState.Invoke(null, arguments);

            Assert.That(canStart, Is.True);
            Assert.That((string)arguments[1], Is.Empty);
        }

        /// <summary>
        /// 応答を書いた後に一時IDを消し、後続の自動化要求を過去の実行として拒否しないことを固定します。
        /// </summary>
        [Test]
        public void ClearedActiveTestRequestId_AfterStaticCacheReset_DoesNotRestoreStaleRequestId()
        {
            m_SetActiveTestRequestId.Invoke(
                null, new object[] { "omni-open-editor-cleanup-regression" });
            m_ClearActiveTestRequestId.Invoke(null, null);

            // 完了直後にdomain reloadが起きても、削除済みのIDは戻りません。
            m_ActiveTestRequestId.SetValue(null, null);

            Assert.That(ReadActiveTestRequestId(), Is.Empty);
        }

        /// <summary>
        /// コンパイル失敗後も旧Editor assemblyは自動化要求へ応答できます。
        /// 総合検証がその旧DLLを現行コードとして誤合格させないため、状態応答へ
        /// Unityの公式コンパイル失敗フラグを必ず含めます。
        /// </summary>
        [Test]
        public void EditorState_ReportsScriptCompilationFailureGate()
        {
            string state = (string)m_ReportEditorState.Invoke(null, null);

            Assert.That(
                state,
                Does.Contain(
                    "scriptCompilationFailed=" + EditorUtility.scriptCompilationFailed));
        }
        /// <summary>
        /// callback が消えた後でも、完全に書かれた NUnit XML の集計値から
        /// PowerShell 応答を再構成できることを固定します。
        /// </summary>
        [Test]
        public void CompletedTestResultsXml_BuildsSuccessfulFallbackResponse()
        {
            const string xml =
                "<test-run result=\"Passed\" passed=\"19\" failed=\"0\" " +
                "skipped=\"0\" inconclusive=\"0\" duration=\"1.25\" />";
            object[] arguments = { xml, false, null };

            bool parsed = (bool)m_TryBuildTestResultResponse.Invoke(null, arguments);

            Assert.That(parsed, Is.True);
            Assert.That((bool)arguments[1], Is.True);
            Assert.That((string)arguments[2], Does.Contain("passed=19, failed=0"));
            Assert.That((string)arguments[2], Does.Contain("duration=1.250s"));
        }

        /// <summary>
        /// callback が前回runの失敗文字列を保持していても、最終集計が成功なら
        /// 現在runの応答へ混入させないことを固定します。
        /// </summary>
        [Test]
        public void SuccessfulRunFailureDetails_DropsStaleFailureAndKeepsCurrentFailureOnly()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo selectFailureDetails = m_AutomationType.GetMethod(
                "SelectFailureDetailsForCompletedRun", flags);
            Assert.That(selectFailureDetails, Is.Not.Null,
                "成功runから古い失敗詳細を除外する共通入口が必要です。");

            string successful = (string)selectFailureDetails.Invoke(
                null, new object[] { 0, "FAIL previous run" });
            string failed = (string)selectFailureDetails.Invoke(
                null, new object[] { 1, "FAIL current run\r\n" });

            Assert.That(successful, Is.Empty);
            Assert.That(failed, Is.EqualTo("FAIL current run"));
        }

        /// <summary>
        /// Profiler出力コマンドは、引数なしと空パスを.dataの指定漏れとして明確に拒否します。
        /// </summary>
        [Test]
        public void ProfilerCaptureCommand_WithoutPath_ThrowsClearArgumentException()
        {
            {
                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => m_GetProfilerCapturePath.Invoke(null, new object[] { "export-profiler" }));

                Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
                Assert.That(exception.InnerException.Message, Does.Contain("絶対パス"));
            }

            {
                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => m_GetProfilerCapturePath.Invoke(null, new object[] { "export-profiler:" }));

                Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
                Assert.That(exception.InnerException.Message, Does.Contain("絶対パス"));
            }
        }

        /// <summary>
        /// 既存ファイルを読み込む前に、Unity Profiler以外の拡張子を拒否します。
        /// </summary>
        [Test]
        public void ProfilerCaptureCommand_NonDataPath_ThrowsClearArgumentException()
        {
            string capturePath = Path.Combine(
                @"G:\", Guid.NewGuid().ToString("N") + ".txt");
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetProfilerCapturePath.Invoke(
                    null, new object[] { "export-profiler:" + capturePath }));

            Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(exception.InnerException.Message, Does.Contain("Unity Profiler"));
        }

        /// <summary>
        /// Windowsドライブ指定の.dataを文字列分割で壊さず、存在しない場合は元の絶対パスを
        /// エラー詳細として返します。
        /// </summary>
        [Test]
        public void ProfilerCaptureCommand_NonexistentAbsolutePath_PreservesWindowsDrivePath()
        {
            string capturePath = Path.Combine(
                @"G:\", Guid.NewGuid().ToString("N") + ".data");
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetProfilerCapturePath.Invoke(
                    null, new object[] { "export-profiler:" + capturePath }));

            Assert.That(exception.InnerException, Is.TypeOf<FileNotFoundException>());
            var missing = (FileNotFoundException)exception.InnerException;
            Assert.That(missing.FileName, Is.EqualTo(capturePath));
        }

        /// <summary>
        /// Garden比較コマンドはtrue/falseとWindows絶対パスを分離し、ドライブ区切りを保持します。
        /// </summary>
        [TestCase("true", true)]
        [TestCase("false", false)]
        public void RadialProfilerCaptureCommand_ValidMode_PreservesPath(
            string mode,
            bool expectedWarpEnabled)
        {
            string capturePath = Path.Combine(
                "G:/",
                "Omni Performance",
                Guid.NewGuid().ToString("N") + ".data");
            object[] arguments =
            {
                "capture-sceneview-profiler-cpu-radial:" + mode + ":" + capturePath,
                false,
            };

            string resolvedPath = (string)m_GetRadialProfilerCaptureOutputPath.Invoke(
                null,
                arguments);

            Assert.That((bool)arguments[1], Is.EqualTo(expectedWarpEnabled));
            Assert.That(resolvedPath, Is.EqualTo(Path.GetFullPath(capturePath)));
        }

        /// <summary>
        /// 指定漏れ、大小文字違い、未知値は、Profiler開始前に明示的に拒否します。
        /// </summary>
        [TestCase("capture-sceneview-profiler-cpu-radial")]
        [TestCase("capture-sceneview-profiler-cpu-radial:")]
        [TestCase("capture-sceneview-profiler-cpu-radial:True:G:/capture.data")]
        [TestCase("capture-sceneview-profiler-cpu-radial:on:G:/capture.data")]
        [TestCase("capture-sceneview-profiler-cpu-radial:true:relative.data")]
        [TestCase("capture-sceneview-profiler-cpu-radial:false:G:/capture.txt")]
        public void RadialProfilerCaptureCommand_InvalidInput_ThrowsClearArgumentException(
            string command)
        {
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetRadialProfilerCaptureOutputPath.Invoke(
                    null,
                    new object[] { command, false }));

            Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(exception.InnerException.Message, Does.Contain(
                "capture-sceneview-profiler-cpu-radial"));
        }

        [TestCase("true", true)]
        [TestCase("false", false)]
        public void DiagnosticRadialProfilerCaptureCommand_UsesStrictFixedPrefix(
            string mode,
            bool expectedWarpEnabled)
        {
            string capturePath = Path.Combine(
                "G:/",
                "Omni Diagnostic",
                Guid.NewGuid().ToString("N") + ".data");
            object[] arguments =
            {
                "capture-sceneview-profiler-cpu-diagnostic-radial:" +
                    mode + ":" + capturePath,
                false,
            };

            string resolvedPath =
                (string)m_GetDiagnosticRadialProfilerCaptureOutputPath.Invoke(
                    null,
                    arguments);

            Assert.That((bool)arguments[1], Is.EqualTo(expectedWarpEnabled));
            Assert.That(resolvedPath, Is.EqualTo(Path.GetFullPath(capturePath)));
        }

        [TestCase("capture-sceneview-profiler-cpu-diagnostic-radial")]
        [TestCase("capture-sceneview-profiler-cpu-diagnostic-radial:")]
        [TestCase("capture-sceneview-profiler-cpu-diagnostic-radial:True:G:/capture.data")]
        [TestCase("capture-sceneview-profiler-cpu-diagnostic-radial:true:relative.data")]
        [TestCase("capture-sceneview-profiler-cpu-diagnostic-radial:false:G:/capture.txt")]
        [TestCase("capture-sceneview-profiler-cpu-radial:true:G:/capture.data")]
        public void DiagnosticRadialProfilerCaptureCommand_InvalidOrNormalCommand_IsRejected(
            string command)
        {
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetDiagnosticRadialProfilerCaptureOutputPath.Invoke(
                    null,
                    new object[] { command, false }));

            Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(exception.InnerException.Message, Does.Contain(
                "capture-sceneview-profiler-cpu-diagnostic-radial"));
        }

        /// <summary>
        /// 外部IPCラッパーも同じ一意コマンド名と小文字true/falseを検証することを固定します。
        /// </summary>
        [Test]
        public void RadialProfilerCapturePowerShell_UsesMatchingStrictContract()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string script = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniOpenEditorCommand.ps1"));

            StringAssert.Contains(
                "$captureProfilerCpuRadialPrefix = " +
                "'capture-sceneview-profiler-cpu-radial:'",
                script);
            StringAssert.Contains("$isWarpEnabled", script);
            StringAssert.Contains("$isWarpDisabled", script);
            StringAssert.Contains(
                "$isDriveAbsolute = $outputPath -match",
                script);
            StringAssert.Contains(
                "$isUncAbsolute = $outputPath -match",
                script);
            StringAssert.DoesNotContain(
                "[System.IO.Path]::IsPathFullyQualified",
                script,
                "Windows PowerShell 5.1で利用できないAPIをIPC入口へ持ち込まない");
            StringAssert.Contains("requires lowercase true or false", script);
        }

        [Test]
        public void DiagnosticRadialProfilerCapturePowerShell_UsesFixedContract()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string script = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniOpenEditorCommand.ps1"));

            StringAssert.Contains(
                "$captureProfilerCpuDiagnosticRadialPrefix = " +
                "'capture-sceneview-profiler-cpu-diagnostic-radial:'",
                script);
            StringAssert.Contains("requires lowercase true or false", script);
            StringAssert.DoesNotContain("diagnostic-warmup", script);
            StringAssert.DoesNotContain("diagnostic-sample", script);
            StringAssert.Contains(
                "$captureProfilerCpuRadialPrefix = " +
                "'capture-sceneview-profiler-cpu-radial:'",
                script,
                "通常の600 frame比較コマンドを維持する");
        }

        [TestCase(false,false)]
        [TestCase(false,true)]
        [TestCase(true,false)]
        [TestCase(true,true)]
        public void TerminalSceneViewProfilerCaptureCommand_ParsesBothOverrides(
            bool warpEnabled,
            bool suppressHover)
        {
            string capturePath=Path.GetFullPath(Path.Combine(
                "Temp","OmniPerformance",Guid.NewGuid()+".data"));
            object[] arguments={
                "capture-terminal-sceneview-profiler:"+
                    warpEnabled.ToString().ToLowerInvariant()+":"+
                    suppressHover.ToString().ToLowerInvariant()+":"+capturePath,
                false,
                false,
            };

            string resolved=(string)m_GetTerminalSceneViewProfilerCaptureOutputPath.Invoke(
                null,arguments);

            Assert.That((bool)arguments[1],Is.EqualTo(warpEnabled));
            Assert.That((bool)arguments[2],Is.EqualTo(suppressHover));
            Assert.That(resolved,Is.EqualTo(capturePath));
        }

        [TestCase("capture-terminal-sceneview-profiler")]
        [TestCase("capture-terminal-sceneview-profiler:false:false:relative.data")]
        [TestCase("capture-terminal-sceneview-profiler:False:false:G:/capture.data")]
        [TestCase("capture-terminal-sceneview-profiler:false:False:G:/capture.data")]
        [TestCase("capture-terminal-sceneview-profiler:false:false:G:/capture.txt")]
        public void TerminalSceneViewProfilerCaptureCommand_RejectsInvalidInput(string command)
        {
            TargetInvocationException exception=Assert.Throws<TargetInvocationException>(
                ()=>m_GetTerminalSceneViewProfilerCaptureOutputPath.Invoke(
                    null,new object[]{command,false,false}));
            Assert.That(exception.InnerException,Is.TypeOf<ArgumentException>());
        }

        /// <summary>
        /// Profiler中断IPCは引数付きprefixや大小文字違いを許さず、固定名だけを受理します。
        /// </summary>
        [TestCase("abort-profiler-capture", true)]
        [TestCase("abort-profiler-capture:", false)]
        [TestCase("abort-profiler-capture:force", false)]
        [TestCase("Abort-Profiler-Capture", false)]
        [TestCase(null, false)]
        public void AbortProfilerCaptureCommand_RequiresExactFixedName(
            string command,
            bool expected)
        {
            bool actual = (bool)m_IsAbortProfilerCaptureCommand.Invoke(
                null,
                new object[] { command });

            Assert.That(actual, Is.EqualTo(expected));
        }

        /// <summary>
        /// 外部wrapperも固定名だけを許可し、引数付き中断prefixを実装しません。
        /// </summary>
        [Test]
        public void AbortProfilerCapturePowerShell_UsesExactFixedCommand()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string script = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniOpenEditorCommand.ps1"));

            StringAssert.Contains("'abort-profiler-capture'", script);
            StringAssert.DoesNotContain("$abortProfilerCapturePrefix", script);
        }

        [Test]
        public void EditModeCompletion_WaitsTwoEditorTurnsForSceneRestoration()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Development",
                "Tools",
                "Editor",
                "ProjectAutomation",
                "OmniOpenEditorAutomation.cs"));
            int begin = source.IndexOf(
                "private static void ScheduleAfterTestRunnerCleanup",
                StringComparison.Ordinal);
            int end = source.IndexOf(
                "private static string SelectFailureDetailsForCompletedRun",
                begin,
                StringComparison.Ordinal);
            Assert.That(begin, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(begin));
            string scheduler = source.Substring(begin, end - begin);

            StringAssert.Contains(
                "TestRunnerCleanupMinimumSeconds = 2.0",
                source);
            StringAssert.Contains(
                "EditorApplication.timeSinceStartup < notBefore",
                scheduler);
            StringAssert.Contains("editorTurns < 2", scheduler);
            StringAssert.Contains("EditorApplication.update += poll", scheduler);
            StringAssert.Contains("EditorApplication.update -= poll", scheduler);
            StringAssert.DoesNotContain(
                "EditorApplication.delayCall",
                scheduler,
                "delayCall内で追加したdelayCallは同一Editor更新内に消化され得る。");

            int completionBegin = source.IndexOf(
                "private static bool CompleteEditModeTests",
                StringComparison.Ordinal);
            int completionEnd = source.IndexOf(
                "private static void ScheduleAfterTestRunnerCleanup",
                completionBegin,
                StringComparison.Ordinal);
            Assert.That(completionBegin, Is.GreaterThanOrEqualTo(0));
            Assert.That(completionEnd, Is.GreaterThan(completionBegin));
            string completion = source.Substring(
                completionBegin,
                completionEnd - completionBegin);
            int release = completion.IndexOf(
                "ReleaseTestRunner();",
                StringComparison.Ordinal);
            int scheduledResponse = completion.IndexOf(
                "ScheduleAfterTestRunnerCleanup(() =>",
                StringComparison.Ordinal);
            Assert.That(release, Is.GreaterThanOrEqualTo(0));
            Assert.That(scheduledResponse, Is.GreaterThan(release),
                "Scene復元はTest Runner解放後に予約されるため、解放後から二つ先を待つ。");
        }

        [Test]
        public void InteractionStageAcceptance_RequiresStableExactSceneAndBoundedReanchor()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string script = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniInteractionStageAcceptance.ps1"));

            StringAssert.Contains("function Wait-ForStableEditorScene", script);
            StringAssert.Contains("StableSeconds = 2.0", script);
            StringAssert.Contains("$sceneAttempt -le 2", script);
            StringAssert.Contains("$expectedScenePath", script);
            StringAssert.Contains("verification-harness-scene-stability", script);
        }

        /// <summary>
        /// Galaxy総合受入は部分スクリプトを別runとして寄せ集めず、一つのRunIdで
        /// 段階Scene、U-08、実Galaxy入力/GPU証拠を親manifestへ束ねます。
        /// </summary>
        [Test]
        public void GalaxyFullAcceptance_UsesOneRunIdAndRestoresWorkspaceOnFailure()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string scriptPath = Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyFull.ps1");

            Assert.That(File.Exists(scriptPath), Is.True,
                "verify-galaxy-fullの外部実行入口がありません。");
            string script = File.ReadAllText(scriptPath);

            StringAssert.Contains("Invoke-OmniInteractionStageAcceptance.ps1", script);
            StringAssert.Contains("Invoke-OmniGalaxyU08Acceptance.ps1", script);
            StringAssert.Contains("Invoke-OmniGalaxyExternalInput.ps1", script);
            int sharedRunIdUses = script.Split(
                new[] { "-RunId $RunId" },
                StringSplitOptions.None).Length - 1;
            Assert.That(sharedRunIdUses,
                Is.GreaterThanOrEqualTo(2),
                "子受入は親と同じRunIdを受け取る必要があります。");
            StringAssert.Contains("InteractionStageFocusGpu", script);
            StringAssert.Contains("GalaxyWheelGpu", script);
            StringAssert.Contains("GalaxyWheelGpuLegacy", script);
            StringAssert.Contains("InteractionStageGizmoGpu", script);
            StringAssert.Contains("InteractionStageBoundaryGpu.GalaxyAlignment", script);
            StringAssert.Contains("$galaxyShowPresets", script);
            StringAssert.Contains("'standard', 'short', 'long'", script);
            StringAssert.Contains("verify-galaxy:$preset", script);
            StringAssert.Contains("play-galaxy:$preset", script);
            StringAssert.Contains("Wait-GalaxyPlayResult", script);
            StringAssert.Contains("targetPixels=", script);
            StringAssert.Contains("targetMask=", script);
            StringAssert.Contains("captionMain=", script);
            StringAssert.Contains("captionSub=", script);
            StringAssert.Contains("GalaxyShowShot", script);
            StringAssert.Contains("galaxy-full.json", script);
            StringAssert.Contains("finally", script);
            StringAssert.Contains("open-galaxy-scene", script);
            StringAssert.Contains("scene-brg-state", script);
            StringAssert.Contains("diagnostic-domain-reload", script);
            StringAssert.Contains("diagnostic-domain-reload-state", script);
            StringAssert.Contains("diagnostic-reload-active-scene", script);
            StringAssert.Contains("scene-culling-off", script);
            StringAssert.Contains("scene-culling-on", script);
            StringAssert.Contains("lifecycle-domain-reload", script);
            StringAssert.Contains("lifecycle-scene-reload", script);
            StringAssert.Contains("initialEditorState", script);
            StringAssert.Contains("restoreFailure", script);
        }

        /// <summary>外部受入が使うカリング切替は共通状態を変更し、元へ戻せます。</summary>
        [Test]
        public void SceneCullingDiagnostics_TogglesSharedStateAndReportsIt()
        {
            bool original = Omni.Logical.OmniCullingDebug.UseCulling;
            try
            {
                string disabled = (string)m_SetSceneCullingForDiagnostics.Invoke(
                    null, new object[] { false });
                Assert.That(Omni.Logical.OmniCullingDebug.UseCulling, Is.False);
                Assert.That(disabled, Does.Contain("useCulling=False"));

                string enabled = (string)m_SetSceneCullingForDiagnostics.Invoke(
                    null, new object[] { true });
                Assert.That(Omni.Logical.OmniCullingDebug.UseCulling, Is.True);
                Assert.That(enabled, Does.Contain("useCulling=True"));
            }
            finally
            {
                m_SetSceneCullingForDiagnostics.Invoke(null, new object[] { original });
            }
        }

        /// <summary>Domain Reload世代は単調増加し、int上限でも0へ戻りません。</summary>
        [TestCase(0, 1)]
        [TestCase(41, 42)]
        [TestCase(int.MaxValue, 1)]
        public void DomainReloadGeneration_AdvancesWithoutZero(
            int currentGeneration,
            int expectedGeneration)
        {
            int actual = (int)m_GetNextDomainReloadGeneration.Invoke(
                null, new object[] { currentGeneration });

            Assert.That(actual, Is.EqualTo(expectedGeneration));
            Assert.That(actual, Is.Not.Zero);
            Assert.That((string)m_ReportDomainReloadState.Invoke(null, null),
                Does.Contain("generation="));
        }

        /// <summary>
        /// Legacy受入はGPU画素と実入力を共通のまま維持し、BRG固有所有権だけを分岐します。
        /// </summary>
        [Test]
        public void GalaxyLegacyWheelScenario_SeparatesOnlyBrgOwnershipChecks()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(
                UnityEngine.Application.dataPath,
                ".."));
            string dispatcher = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "Diagnostics",
                "OmniSceneViewVerification.cs"));
            string verifier = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "Diagnostics",
                "GalaxyWheelGpu.cs"));

            StringAssert.Contains("GalaxyWheelGpuLegacy", dispatcher);
            StringAssert.Contains("requireBrgOwnership: false", dispatcher);
            StringAssert.Contains("if (!s_RequireBrgOwnership)", verifier);
            StringAssert.Contains("TryValidateTargetPixels(", verifier);
            StringAssert.Contains("TryImageDifferenceRatio(", verifier);
            StringAssert.Contains("RequestExternalPointerGesture(", verifier);
        }

        /// <summary>
        /// 性能計測PlayerのIPCは、Build Settingsに依存しない許可済みのシーン名だけをBuilderへ渡します。
        /// </summary>
        [TestCase("build-performance:S00", "S00")]
        [TestCase("build-performance:S01", "S01")]
        [TestCase("build-performance:S02", "S02")]
        [TestCase("build-performance:S03", "S03")]
        [TestCase("build-performance:S04", "S04")]
        [TestCase("build-performance:S05", "S05")]
        [TestCase("build-performance:S06", "S06")]
        [TestCase("build-performance:S07", "S07")]
        [TestCase("build-performance:S08A", "S08A")]
        [TestCase("build-performance:S08B", "S08B")]
        [TestCase("build-performance:S08Y", "S08Y")]
        [TestCase("build-performance:S08Z", "S08Z")]
        [TestCase("build-performance:S08", "S08")]
        [TestCase("build-performance:S09A", "S09A")]
        [TestCase("build-performance:S09B", "S09B")]
        [TestCase("build-performance:S09C", "S09C")]
        [TestCase("build-performance:S09D", "S09D")]
        [TestCase("build-performance:S09", "S09")]
        [TestCase("build-performance:S10", "S10")]
        [TestCase("build-performance:S10A", "S10A")]
        [TestCase("build-performance:Galaxy", "Galaxy")]
        [TestCase("build-performance:Scale", "Scale")]
        [TestCase("build-performance:Saturn", "Saturn")]
        [TestCase("build-performance:Garden", "Garden")]
        [TestCase("build-performance:Terminal", "Terminal")]
        public void PerformanceBenchmarkCommand_AllowedScene_ReturnsCanonicalSceneName(
            string command,
            string expectedSceneName)
        {
            string sceneName = (string)m_GetPerformanceBenchmarkSceneName.Invoke(
                null, new object[] { command });

            Assert.That(sceneName, Is.EqualTo(expectedSceneName));
        }

        /// <summary>
        /// 引数なし、空、未知名、大小文字違いをビルド開始前に明確に拒否します。
        /// </summary>
        [TestCase("")]
        [TestCase("build-performance")]
        [TestCase("build-performance:")]
        [TestCase("build-performance:Unknown")]
        [TestCase("build-performance:galaxy")]
        public void PerformanceBenchmarkCommand_InvalidScene_ThrowsClearArgumentException(
            string command)
        {
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_GetPerformanceBenchmarkSceneName.Invoke(null, new object[] { command }));

            Assert.That(exception.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(
                exception.InnerException.Message,
                Does.Contain("Galaxy、Scale、Saturn、GardenまたはTerminal"));
        }

        [TestCase("manager-editmode", "TestResults.Manager.EditMode.xml")]
        [TestCase("galaxy-editmode", "TestResults.Galaxy.EditMode.xml")]
        [TestCase("saturn-editmode", "TestResults.Saturn.EditMode.xml")]
        [TestCase("saturn-playmode", "TestResults.Saturn.PlayMode.xml")]
        [TestCase("saturn-gpu", "TestResults.Saturn.Gpu.xml")]
        public void SuiteTestResultsPath_UsesDistinctStableXmlName(
            string suiteKey,
            string expectedFileName)
        {
            string path = (string)m_GetSuiteTestResultsPath.Invoke(
                null, new object[] { suiteKey });

            Assert.That(Path.GetFileName(path), Is.EqualTo(expectedFileName));
        }

        [TestCase("saturn-playmode", 0, 0, 0, true)]
        [TestCase("saturn-playmode", 1, 0, 0, false)]
        [TestCase("saturn-playmode", 0, 1, 0, false)]
        [TestCase("saturn-playmode", 0, 0, 1, false)]
        [TestCase("saturn-gpu", 0, 0, 0, true)]
        [TestCase("saturn-gpu", 1, 0, 0, false)]
        [TestCase("saturn-gpu", 0, 1, 0, false)]
        [TestCase("saturn-gpu", 0, 0, 1, false)]
        [TestCase("saturn-editmode", 0, 1, 1, true)]
        public void TestRunSuccess_SaturnPlayModeRejectsFailureSkipAndInconclusive(
            string suiteKey, int failed, int skipped, int inconclusive, bool expected)
        {
            bool succeeded = (bool)m_IsTestRunSuccessful.Invoke(
                null, new object[] { suiteKey, failed, skipped, inconclusive });

            Assert.That(succeeded, Is.EqualTo(expected));
        }

        /// <summary>
        /// 正常なschema v6 JSONを指すmanifestは、Automationが既存C# validatorの合格DTOを
        /// 返すことを確認します。
        /// </summary>
        [Test]
        public void SaturnBenchmarkComparison_ValidManifest_ReturnsPassedDto()
        {
            string directory = CreateBenchmarkComparisonTestDirectory();
            string frustumOnlyJsonPath = WriteBenchmarkComparisonReport(
                directory, "frustum.json", "FrustumOnly",
                600000000L, 600000000L, 10f);
            string omniJsonPath = WriteBenchmarkComparisonReport(
                directory, "omni.json", "Omni",
                300000000L, 300000000L, 8f);
            string manifestPath = WriteBenchmarkComparisonManifest(
                directory, frustumOnlyJsonPath, omniJsonPath);
            object[] arguments =
            {
                "validate-saturn-benchmark:" + manifestPath,
                false,
            };

            string responseJson = (string)m_ValidateSaturnBenchmarkComparison.Invoke(
                null, arguments);
            var response = UnityEngine.JsonUtility.FromJson<BenchmarkBridgeResponse>(
                responseJson);

            Assert.That((bool)arguments[1], Is.True);
            Assert.That(response, Is.Not.Null);
            Assert.That(response.passed, Is.True);
            Assert.That(response.failureReasons, Is.Empty);
        }

        /// <summary>
        /// 存在しないmanifestと必須フィールドを欠くmanifestを、判定前に明示的に拒否します。
        /// </summary>
        [Test]
        public void SaturnBenchmarkComparison_MissingOrInvalidManifest_ThrowsClearException()
        {
            string directory = CreateBenchmarkComparisonTestDirectory();
            string missingPath = Path.Combine(directory, "missing-manifest.json");
            TargetInvocationException missing = Assert.Throws<TargetInvocationException>(
                () => m_ValidateSaturnBenchmarkComparison.Invoke(
                    null,
                    new object[]
                    {
                        "validate-saturn-benchmark:" + missingPath,
                        false,
                    }));
            Assert.That(missing.InnerException, Is.TypeOf<FileNotFoundException>());
            Assert.That(((FileNotFoundException)missing.InnerException).FileName,
                Is.EqualTo(missingPath));

            string invalidPath = Path.Combine(directory, "invalid-manifest.json");
            File.WriteAllText(
                invalidPath,
                "{\"schemaVersion\":1}",
                new UTF8Encoding(false));
            TargetInvocationException invalid = Assert.Throws<TargetInvocationException>(
                () => m_ValidateSaturnBenchmarkComparison.Invoke(
                    null,
                    new object[]
                    {
                        "validate-saturn-benchmark:" + invalidPath,
                        false,
                    }));
            Assert.That(invalid.InnerException, Is.TypeOf<ArgumentException>());
            Assert.That(invalid.InnerException.Message,
                Does.Contain("comparison input manifest is invalid"));
        }

        /// <summary>
        /// C# validatorが不合格にした比較はERROR用のfalse DTOとして返し、PowerShellが
        /// 旧ValidatorCommandだけで合格へ迂回できないようにします。
        /// </summary>
        [Test]
        public void SaturnBenchmarkComparison_ValidatorFailure_ReturnsFailedDto()
        {
            string directory = CreateBenchmarkComparisonTestDirectory();
            string frustumOnlyJsonPath = WriteBenchmarkComparisonReport(
                directory, "frustum.json", "FrustumOnly",
                600000000L, 600000000L, 10f);
            string invalidOmniJsonPath = WriteBenchmarkComparisonReport(
                directory, "invalid-omni.json", "FrustumOnly",
                300000000L, 300000000L, 8f);
            string manifestPath = WriteBenchmarkComparisonManifest(
                directory, frustumOnlyJsonPath, invalidOmniJsonPath);
            object[] arguments =
            {
                "validate-saturn-benchmark:" + manifestPath,
                true,
            };

            string responseJson = (string)m_ValidateSaturnBenchmarkComparison.Invoke(
                null, arguments);
            var response = UnityEngine.JsonUtility.FromJson<BenchmarkBridgeResponse>(
                responseJson);

            Assert.That((bool)arguments[1], Is.False);
            Assert.That(response, Is.Not.Null);
            Assert.That(response.passed, Is.False);
            Assert.That(response.failureReasons,
                Does.Contain("omni_culling_mode_invalid"));
        }

        /// <summary>
        /// テスト専用の比較成果物ディレクトリを作成します。
        /// </summary>
        private string CreateBenchmarkComparisonTestDirectory()
        {
            string parent = Path.Combine(
                Path.GetTempPath(),
                "OmniOpenEditorAutomationTests");
            m_BenchmarkComparisonTestDirectory = Path.Combine(
                parent,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_BenchmarkComparisonTestDirectory);
            return m_BenchmarkComparisonTestDirectory;
        }

        /// <summary>
        /// 既存C# validatorが合格できるschema v6測定JSONをテスト専用に書き出します。
        /// </summary>
        private static string WriteBenchmarkComparisonReport(
            string directory,
            string fileName,
            string cullingMode,
            long candidateCount,
            long workingSetWriteCount,
            float ringCullingP95Ms)
        {
            var report = new BenchmarkReport
            {
                schemaVersion = 6,
                unityVersion = "6000.5.0f1",
                platform = "WindowsPlayer",
                developmentBuild = true,
                backend = "BRG",
                benchmarkKind = "SaturnLargeResident",
                cullingMode = cullingMode,
                residencyMode = "Resident",
                contentFingerprint = "automation-comparison-content",
                validForComparison = true,
                comparisonInvalidReason = string.Empty,
                hasSequenceTime = true,
                sequenceTimeSeconds = 156d,
                hasStreamingRange = false,
                environment = new BenchmarkEnvironment
                {
                    operatingSystem = "Windows 11",
                    processorType = "Test CPU",
                    processorCount = 16,
                    systemMemorySizeMb = 32768,
                    graphicsDeviceName = "Test GPU",
                    graphicsDeviceVendor = "Test Vendor",
                    graphicsDeviceVersion = "1.0",
                    graphicsDeviceType = "Direct3D12",
                    graphicsMemorySizeMb = 8192,
                    graphicsMultiThreaded = true,
                    targetFrameRate = -1,
                },
                qualityName = "PC High",
                screenWidth = 1920,
                screenHeight = 1080,
                vSyncCount = 0,
                hasExpectedQuality = true,
                hasExpectedScreenResolution = true,
                hasExpectedVSync = true,
                hasExpectedRuntimeConfiguration = true,
                requestedBenchmarkScene = "Saturn",
                activeSceneName = "Saturn",
                activeScenePath = "Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity",
                warmupFrames = 120,
                requestedSampleFrames = 600,
                collectedSampleFrames = 600,
                frameTimingFeatureEnabled = true,
                frameTimingSampleCount = 600,
                hasRequiredFrameTiming = true,
                hasRequiredRecorders = true,
                hasRequiredGcRecorder = true,
                gcAllocationScope = "MainThread",
                gcAllocationMetric = "GC.Alloc.Sample.Count",
                hasSteadyStateZeroGcAllocation = true,
                scenePreparationSucceeded = true,
                counterCaptureSucceeded = true,
                postWarmupCpuFrameTiming = CreateTiming(10f, 20f),
                postWarmupGpuFrameTiming = CreateTiming(11f, 21f),
                timings = new BenchmarkTimings
                {
                    markerStatistics = new[]
                    {
                        new BenchmarkMarker
                        {
                            markerName = "Omni.Saturn.BRG.Culling",
                            hasData = true,
                            sampleCount = 600,
                            p95Ms = ringCullingP95Ms,
                            maximumMs = ringCullingP95Ms + 1f,
                        },
                    },
                },
                counters = new[]
                {
                    CreateCounter("cullingCandidateCount", candidateCount),
                    CreateCounter("instanceWriteCount", workingSetWriteCount),
                    CreateCounter("visibleInstanceCount", 120000000L),
                    CreateCounter("failOpenCount", 0L),
                    CreateCounter("staleViewContextCount", 0L),
                    CreateCounter("indeterminateShellRelationCount", 0L),
                },
                gatePassed = true,
                benchmarkStatus = "completed",
            };
            string path = Path.Combine(directory, fileName);
            File.WriteAllText(
                path,
                UnityEngine.JsonUtility.ToJson(report),
                new UTF8Encoding(false));
            return path;
        }

        /// <summary>
        /// Automation bridgeが受け取る最小manifestを書き出します。
        /// </summary>
        private static string WriteBenchmarkComparisonManifest(
            string directory,
            string frustumOnlyJsonPath,
            string omniJsonPath)
        {
            var manifest = new BenchmarkComparisonManifest
            {
                schemaVersion = 1,
                validator =
                    "Omni.Diagnostics.OmniBenchmarkComparisonValidator.ValidateJson",
                frustumOnlyJsonPath = frustumOnlyJsonPath,
                omniJsonPath = omniJsonPath,
            };
            string path = Path.Combine(directory, "comparison-input.json");
            File.WriteAllText(
                path,
                UnityEngine.JsonUtility.ToJson(manifest),
                new UTF8Encoding(false));
            return path;
        }

        /// <summary>
        /// 必須FrameTimingの統計値を作成します。
        /// </summary>
        private static BenchmarkTiming CreateTiming(float p95Ms, float maximumMs)
        {
            return new BenchmarkTiming
            {
                hasData = true,
                sampleCount = 600,
                p95Ms = p95Ms,
                maximumMs = maximumMs,
            };
        }

        /// <summary>
        /// 600フレームのカウンター統計値を作成します。
        /// </summary>
        private static BenchmarkCounter CreateCounter(string name, long total)
        {
            return new BenchmarkCounter
            {
                counterName = name,
                sampleCount = 600,
                total = total,
                p95PerFrame = total / 600L,
                maximumPerFrame = total / 600L,
            };
        }

        /// <summary>
        /// テストで作成した一時ディレクトリだけを削除します。
        /// </summary>
        private void DeleteBenchmarkComparisonTestDirectory()
        {
            if (string.IsNullOrEmpty(m_BenchmarkComparisonTestDirectory))
            {
                return;
            }

            string parent = Path.GetFullPath(Path.Combine(
                Path.GetTempPath(),
                "OmniOpenEditorAutomationTests"));
            string directory = Path.GetFullPath(m_BenchmarkComparisonTestDirectory);
            string prefix = parent.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (directory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }

            m_BenchmarkComparisonTestDirectory = null;
        }

        /// <summary>
        /// schema v6 validatorの入力に合わせるテスト専用レポートです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkReport
        {
            public int schemaVersion;
            public string unityVersion;
            public string platform;
            public bool developmentBuild;
            public string backend;
            public string benchmarkKind;
            public string cullingMode;
            public string residencyMode;
            public string contentFingerprint;
            public bool validForComparison;
            public string comparisonInvalidReason;
            public bool hasSequenceTime;
            public double sequenceTimeSeconds;
            public bool hasStreamingRange;
            public BenchmarkEnvironment environment;
            public string qualityName;
            public int screenWidth;
            public int screenHeight;
            public int vSyncCount;
            public bool hasExpectedQuality;
            public bool hasExpectedScreenResolution;
            public bool hasExpectedVSync;
            public bool hasExpectedRuntimeConfiguration;
            public string requestedBenchmarkScene;
            public string activeSceneName;
            public string activeScenePath;
            public int warmupFrames;
            public int requestedSampleFrames;
            public int collectedSampleFrames;
            public bool frameTimingFeatureEnabled;
            public int frameTimingSampleCount;
            public bool hasRequiredFrameTiming;
            public bool hasRequiredRecorders;
            public bool hasRequiredGcRecorder;
            public string gcAllocationScope;
            public string gcAllocationMetric;
            public bool hasSteadyStateZeroGcAllocation;
            public bool scenePreparationSucceeded;
            public bool counterCaptureSucceeded;
            public BenchmarkTiming postWarmupCpuFrameTiming;
            public BenchmarkTiming postWarmupGpuFrameTiming;
            public BenchmarkTimings timings;
            public BenchmarkCounter[] counters;
            public bool gatePassed;
            public string benchmarkStatus;
        }

        /// <summary>
        /// schema v6の実行環境情報を表すテスト用DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkEnvironment
        {
            public string operatingSystem;
            public string processorType;
            public int processorCount;
            public int systemMemorySizeMb;
            public string graphicsDeviceName;
            public string graphicsDeviceVendor;
            public string graphicsDeviceVersion;
            public string graphicsDeviceType;
            public int graphicsMemorySizeMb;
            public bool graphicsMultiThreaded;
            public int targetFrameRate;
        }

        /// <summary>
        /// schema v6のFrameTiming統計値を表すテスト用DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkTiming
        {
            public bool hasData;
            public int sampleCount;
            public float p95Ms;
            public float maximumMs;
        }

        /// <summary>
        /// schema v4のmarker集合を表すテスト用DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkTimings
        {
            public BenchmarkMarker[] markerStatistics;
        }

        /// <summary>
        /// schema v4の単一Profiler markerを表すテスト用DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkMarker
        {
            public string markerName;
            public bool hasData;
            public int sampleCount;
            public float p95Ms;
            public float maximumMs;
        }

        /// <summary>
        /// schema v4の粒子カウンター統計値を表すテスト用DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkCounter
        {
            public string counterName;
            public int sampleCount;
            public long total;
            public long p95PerFrame;
            public long maximumPerFrame;
        }

        /// <summary>
        /// Automation bridgeへ渡す比較input manifestのテスト用DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkComparisonManifest
        {
            public int schemaVersion;
            public string validator;
            public string frustumOnlyJsonPath;
            public string omniJsonPath;
        }

        /// <summary>
        /// Automation bridgeから返る比較結果JSONの最小DTOです。
        /// </summary>
        [Serializable]
        private sealed class BenchmarkBridgeResponse
        {
            public bool passed = false;
            public string[] failureReasons = new string[0];
        }

        /// <summary>
        /// 停止済み要求のIDが完全一致する場合だけ、既存ReleaseTestRunner経由で
        /// callback、SessionState、要求ファイルをまとめて解放することを固定します。
        /// </summary>
        [Test]
        public void AbortActiveTestRequest_MatchingStoppedRequest_ReleasesAllRequestState()
        {
            const string requestId = "omni-open-editor-abort-matching-regression";
            m_SetActiveTestRequest.Invoke(null, new object[]
            {
                requestId,
                "saturn-playmode",
            });
            object[] arguments =
            {
                "abort-active-test-request:" + requestId,
                false,
                false,
                false,
                false,
            };

            string response = (string)m_AbortActiveTestRequestForEditorState.Invoke(
                null, arguments);

            Assert.That((bool)arguments[4], Is.True);
            Assert.That(response, Does.Contain(
                "Aborted active test request " + requestId));
            Assert.That(ReadActiveTestRequestId(), Is.Empty);
            Assert.That((bool)m_HasPendingTestRequest.Invoke(null, null), Is.False);
        }

        /// <summary>
        /// 別IDのabortは、要求状態とTestRunnerを変更せず明示的に拒否することを固定します。
        /// </summary>
        [Test]
        public void AbortActiveTestRequest_MismatchedRequestId_RejectsWithoutRelease()
        {
            const string activeRequestId = "omni-open-editor-abort-active-regression";
            const string requestedRequestId = "omni-open-editor-abort-other-regression";
            m_SetActiveTestRequest.Invoke(null, new object[]
            {
                activeRequestId,
                "saturn-playmode",
            });
            object[] arguments =
            {
                "abort-active-test-request:" + requestedRequestId,
                false,
                false,
                false,
                true,
            };

            string response = (string)m_AbortActiveTestRequestForEditorState.Invoke(
                null, arguments);

            Assert.That((bool)arguments[4], Is.False);
            Assert.That(response, Does.Contain(requestedRequestId));
            Assert.That(response, Does.Contain(activeRequestId));
            Assert.That(ReadActiveTestRequestId(), Is.EqualTo(activeRequestId));
            Assert.That((bool)m_HasPendingTestRequest.Invoke(null, null), Is.True);
        }

        /// <summary>
        /// PlayMode中のabortは、停止済み要求の解放でも拒否して状態を保持することを固定します。
        /// </summary>
        [Test]
        public void AbortActiveTestRequest_PlayModeActive_RejectsWithoutRelease()
        {
            const string requestId = "omni-open-editor-abort-playmode-regression";
            m_SetActiveTestRequest.Invoke(null, new object[]
            {
                requestId,
                "saturn-playmode",
            });
            object[] arguments =
            {
                "abort-active-test-request:" + requestId,
                true,
                false,
                false,
                true,
            };

            string response = (string)m_AbortActiveTestRequestForEditorState.Invoke(
                null, arguments);

            Assert.That((bool)arguments[4], Is.False);
            Assert.That(response, Does.Contain("PlayMode is active"));
            Assert.That(ReadActiveTestRequestId(), Is.EqualTo(requestId));
            Assert.That((bool)m_HasPendingTestRequest.Invoke(null, null), Is.True);
        }

        private string ReadActiveTestRequestId()
        {
            return (string)m_GetActiveTestRequestId.Invoke(null, null);
        }

        private string ReadActiveTestSuiteKey()
        {
            return (string)m_GetActiveTestSuiteKey.Invoke(null, null);
        }

        private void RestoreResponseFile()
        {
            if (string.IsNullOrEmpty(m_ResponsePath) ||
                string.IsNullOrEmpty(m_ResponseWrittenByTestRequestId) ||
                !File.Exists(m_ResponsePath))
            {
                return;
            }

            string currentResponse = File.ReadAllText(m_ResponsePath);
            if (!currentResponse.StartsWith(
                    m_ResponseWrittenByTestRequestId + "|", StringComparison.Ordinal))
            {
                return;
            }

            if (m_HadOriginalResponse)
            {
                File.WriteAllBytes(m_ResponsePath, m_OriginalResponseBytes);
            }
            else
            {
                File.Delete(m_ResponsePath);
            }
        }
    }
}
