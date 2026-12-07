using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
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
        private MethodInfo m_ReadStoredActiveTestFilters;
        private MethodInfo m_WriteStoredActiveTestFilters;
        private MethodInfo m_SetActiveTestFilters;
        private MethodInfo m_StartTests;
        private MethodInfo m_CanStartTestRunForSceneState;
        private FieldInfo m_ActiveTestRequestId;
        private MethodInfo m_AbortActiveTestRequestForEditorState;
        private MethodInfo m_IsAbortProfilerCaptureCommand;
        private MethodInfo m_ReportEditorState;
        private MethodInfo m_SetSceneCullingForDiagnostics;
        private MethodInfo m_GetNextDomainReloadGeneration;
        private MethodInfo m_ReportDomainReloadState;
        private FieldInfo m_ResponsePathField;
        private string m_OriginalRequestId;
        private string m_OriginalSuiteKey;
        private string m_OriginalStoredFilters;
        private string m_ResponsePath;
        private string m_ResponseWrittenByTestRequestId;
        private bool m_HadOriginalResponse;
        private byte[] m_OriginalResponseBytes;


        [SetUp]
        public void SetUp()
        {
            m_AutomationType = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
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
            m_ReadStoredActiveTestFilters = m_AutomationType.GetMethod(
                "ReadStoredActiveTestFilters", flags);
            m_WriteStoredActiveTestFilters = m_AutomationType.GetMethod(
                "WriteStoredActiveTestFilters", flags);
            m_SetActiveTestFilters = m_AutomationType.GetMethod(
                "SetActiveTestFilters", flags);
            m_StartTests = m_AutomationType.GetMethod("StartTests", flags);
            m_CanStartTestRunForSceneState = m_AutomationType.GetMethod(
                "CanStartTestRunForSceneState", flags);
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
            Assert.IsNotNull(m_ReadStoredActiveTestFilters);
            Assert.IsNotNull(m_WriteStoredActiveTestFilters);
            Assert.IsNotNull(m_SetActiveTestFilters);
            Assert.IsNotNull(m_StartTests);
            Assert.IsNotNull(m_CanStartTestRunForSceneState);
            Assert.IsNotNull(m_ActiveTestRequestId);
            Assert.IsNotNull(m_AbortActiveTestRequestForEditorState);
            Assert.IsNotNull(m_IsAbortProfilerCaptureCommand);
            Assert.IsNotNull(m_ReportEditorState);
            Assert.IsNotNull(m_SetSceneCullingForDiagnostics);
            Assert.IsNotNull(m_GetNextDomainReloadGeneration);
            Assert.IsNotNull(m_ReportDomainReloadState);
            Assert.IsNotNull(m_ResponsePathField);
            m_OriginalRequestId = ReadActiveTestRequestId();
            m_OriginalSuiteKey = ReadActiveTestSuiteKey();
            // このテストを走らせている要求のテスト名フィルターも、要求IDと同じく退避して戻します。
            m_OriginalStoredFilters = (string)m_ReadStoredActiveTestFilters.Invoke(null, null);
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
                m_WriteStoredActiveTestFilters?.Invoke(
                    null, new object[] { m_OriginalStoredFilters ?? string.Empty });
            }
            finally
            {
                RestoreResponseFile();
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
                "galaxy-editmode",
            });

            Assert.That(ReadActiveTestSuiteKey(), Is.EqualTo("galaxy-editmode"));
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
                "galaxy-editmode",
            });
            m_ResponseWrittenByTestRequestId = delayedRequestId;

            Assert.DoesNotThrow(() => m_StartTests.Invoke(null, new object[]
            {
                delayedRequestId,
                "manager-editmode",
                new[] { "Omni.Manager.Tests" },
                TestMode.EditMode,
                null,
            }));

            Assert.That(ReadActiveTestRequestId(), Is.EqualTo(activeRequestId));
            Assert.That(ReadActiveTestSuiteKey(), Is.EqualTo("galaxy-editmode"));
            string response = File.ReadAllText(m_ResponsePath);
            Assert.That(response, Does.StartWith(delayedRequestId + "|ERROR"));
            Assert.That(response, Does.Contain(activeRequestId));
            Assert.That(response, Does.Contain("was not started because test request"));
            string marker = response.Split('\n')[1];
            Assert.That(marker, Does.StartWith("omni-observation-outcome=Unavailable; reasons="));
            Assert.That(marker, Does.Contain("TestRunActive"));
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
                "skipped=\"0\" inconclusive=\"0\" duration=\"1.25\">" +
                "<test-suite type=\"TestFixture\" fullname=\"Omni.A.Tests.Fixture\">" +
                "<test-case fullname=\"Omni.A.Tests.Fixture.Method\" result=\"Passed\" />" +
                "</test-suite></test-run>";
            object[] arguments = { xml, null, null, null, true };

            bool parsed = (bool)m_TryBuildTestResultResponse.Invoke(null, arguments);

            Assert.That(parsed, Is.True);
            var report = (OmniObservationReport)arguments[2];
            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That((string)arguments[3], Does.StartWith(
                "omni-observation-outcome=Passed; reasons=none\n"));
            Assert.That((string)arguments[3], Does.Contain("passed=19, failed=0"));
            Assert.That((string)arguments[3], Does.Contain("duration=1.250s"));
        }

        /// <summary>
        /// 0件のNUnit XMLは、失敗0件でも成功にせず、Unavailable（ZeroTests）として応答します。
        /// </summary>
        [Test]
        public void CompletedTestResultsXml_ZeroTotal_ReturnsUnavailableMarker()
        {
            const string xml =
                "<test-run result=\"Passed\" total=\"0\" passed=\"0\" failed=\"0\" " +
                "skipped=\"0\" inconclusive=\"0\" duration=\"0.01\" />";
            object[] arguments =
            {
                xml, new[] { "Omni.Editor.Manager.Tests.DoesNotExistTests" }, null, null, true,
            };

            bool parsed = (bool)m_TryBuildTestResultResponse.Invoke(null, arguments);

            Assert.That(parsed, Is.True);
            var report = (OmniObservationReport)arguments[2];
            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(report.reasons, Does.Contain("ZeroTests"));
            Assert.That((string)arguments[3], Does.StartWith(
                "omni-observation-outcome=Unavailable; reasons=ZeroTests,UnmatchedTestFilter\n"));
        }

        /// <summary>
        /// 要求した名前に一致して実行された節点が無ければ、他のテストが合格していても Unavailable です。
        /// [TestCase(TestName=...)] の子の名前が親メソッド名で始まらなくても、親の節点の完全名で一致します。
        /// </summary>
        [Test]
        public void CompletedTestResultsXml_RequestedFilterAbsent_ReturnsUnavailableUnmatchedTestFilter()
        {
            const string xml =
                "<test-run result=\"Passed\" passed=\"2\" failed=\"0\" " +
                "skipped=\"1\" inconclusive=\"0\" duration=\"0.5\">" +
                "<test-suite type=\"TestFixture\" fullname=\"Omni.A.Tests.Fixture\">" +
                "<test-suite type=\"ParameterizedMethod\" fullname=\"Omni.A.Tests.Fixture.Method\">" +
                "<test-case fullname=\"Omni.A.Tests.Fixture.NamedCase\" result=\"Passed\" />" +
                "</test-suite>" +
                "<test-case fullname=\"Omni.A.Tests.Fixture.Ignored\" result=\"Skipped\" />" +
                "<test-case fullname=\"Omni.A.Tests.Fixture.Other\" result=\"Passed\" />" +
                "</test-suite></test-run>";
            object[] matched = { xml, new[] { "Omni.A.Tests.Fixture.Method" }, null, null, true };
            object[] absent = { xml, new[] { "Omni.A.Tests.Fixture.Renamed" }, null, null, true };
            object[] skippedOnly = { xml, new[] { "Omni.A.Tests.Fixture.Ignored" }, null, null, true };

            Assert.That((bool)m_TryBuildTestResultResponse.Invoke(null, matched), Is.True);
            Assert.That((bool)m_TryBuildTestResultResponse.Invoke(null, absent), Is.True);
            Assert.That((bool)m_TryBuildTestResultResponse.Invoke(null, skippedOnly), Is.True);

            Assert.That(
                ((OmniObservationReport)matched[2]).Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
            var absentReport = (OmniObservationReport)absent[2];
            Assert.That(absentReport.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(absentReport.reasons, Is.EqualTo(new[] { "UnmatchedTestFilter" }));
            Assert.That((string)absent[3], Does.Contain("unmatched=Omni.A.Tests.Fixture.Renamed"));
            Assert.That(
                ((OmniObservationReport)skippedOnly[2]).Outcome,
                Is.EqualTo(OmniObservationOutcome.Unavailable));
        }

        /// <summary>
        /// 要求したテスト名が読めない（要求の記録が無い）完了では、他のテストが合格でも合格にしません。
        /// 名前を読めた全件の実行（記録に名前が無い）は、従来どおり合格にします。
        /// </summary>
        [Test]
        public void CompletedTestResultsXml_FilterStateUnknown_IsUnavailableNotPassed()
        {
            const string xml =
                "<test-run result=\"Passed\" passed=\"2\" failed=\"0\" " +
                "skipped=\"0\" inconclusive=\"0\" duration=\"0.5\">" +
                "<test-suite type=\"TestFixture\" fullname=\"Omni.A.Tests.Fixture\">" +
                "<test-case fullname=\"Omni.A.Tests.Fixture.One\" result=\"Passed\" />" +
                "<test-case fullname=\"Omni.A.Tests.Fixture.Two\" result=\"Passed\" />" +
                "</test-suite></test-run>";
            object[] unknown = { xml, null, null, null, false };
            object[] fullRun = { xml, null, null, null, true };

            Assert.That((bool)m_TryBuildTestResultResponse.Invoke(null, unknown), Is.True);
            var unknownReport = (OmniObservationReport)unknown[2];
            Assert.That(unknownReport.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(unknownReport.reasons, Is.EqualTo(new[] { "TestFilterStateUnknown" }));
            Assert.That((string)unknown[3], Does.StartWith(
                "omni-observation-outcome=Unavailable; reasons=TestFilterStateUnknown\n"));

            Assert.That((bool)m_TryBuildTestResultResponse.Invoke(null, fullRun), Is.True);
            var fullRunReport = (OmniObservationReport)fullRun[2];
            Assert.That(fullRunReport.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(fullRunReport.reasons, Is.Empty);
        }

        /// <summary>
        /// 要求 ID ごとの応答ファイルを書けなかったとき、Editor のログにエラーを残します。
        /// 書き込みの失敗を黙って捨てると、呼び出し側は時間切れまで待つだけになります。
        /// 応答の移動を失敗させるため、同じ名前の既存ディレクトリを置きます。
        /// </summary>
        [Test]
        public void WriteResponse_WhenRequestResponseCannotBeWritten_LogsError()
        {
            const string id = "omni-open-editor-write-failure";
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo writeResponse = m_AutomationType.GetMethod("WriteResponse", flags);
            FieldInfo responsesDirectory = m_AutomationType.GetField("ResponsesDirectoryPath", flags);
            Assert.That(writeResponse, Is.Not.Null);
            Assert.That(responsesDirectory, Is.Not.Null);

            string directory = (string)responsesDirectory.GetValue(null);
            string blocker = Path.Combine(directory, id + ".txt");
            string temporary = blocker + ".tmp";
            Directory.CreateDirectory(blocker);
            try
            {
                UnityEngine.TestTools.LogAssert.Expect(
                    UnityEngine.LogType.Error,
                    new System.Text.RegularExpressions.Regex(
                        System.Text.RegularExpressions.Regex.Escape(id)));

                writeResponse.Invoke(null, new object[] { id, true, "body" });
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
                if (Directory.Exists(blocker))
                {
                    Directory.Delete(blocker, true);
                }
            }
        }

        private sealed class FakeResultNode
        {
            public FakeResultNode(
                string fullName, bool isTestCase, TestStatus status, params FakeResultNode[] children)
            {
                FullName = fullName;
                IsTestCase = isTestCase;
                Status = status;
                Children = children.Length > 0 ? children : null;
            }

            public string FullName { get; }
            public bool IsTestCase { get; }
            public TestStatus Status { get; }
            public FakeResultNode[] Children { get; }
        }

        /// <summary>
        /// テストの完了の主経路（ITestResultAdaptor の木）は、XML の経路と同じ規則で節点を集めます。test case は
        /// 合格か不合格のときだけ 1 件の実行で、suite は配下の合計です。子の無い suite と skip だけの節点は 0 件なので、
        /// その名前の要求は一致しません。
        /// </summary>
        [Test]
        public void CollectTestNodeTree_CountsExecutedCasesPerNode()
        {
            MethodInfo collect = m_AutomationType.GetMethod(
                "CollectTestNodeTree", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(collect, Is.Not.Null);
            var tree = new FakeResultNode(
                "Omni.A.Tests",
                false,
                TestStatus.Failed,
                new FakeResultNode(
                    "Omni.A.Tests.Fixture",
                    false,
                    TestStatus.Failed,
                    new FakeResultNode(
                        "Omni.A.Tests.Fixture.Method",
                        false,
                        TestStatus.Failed,
                        new FakeResultNode("Omni.A.Tests.Fixture.NamedCase", true, TestStatus.Passed),
                        new FakeResultNode("Omni.A.Tests.Fixture.FailedCase", true, TestStatus.Failed)),
                    new FakeResultNode("Omni.A.Tests.Fixture.Ignored", true, TestStatus.Skipped),
                    new FakeResultNode("Omni.A.Tests.Fixture.Empty", false, TestStatus.Passed)));
            var nodes = new List<OmniTestNode>();

            int executed = (int)collect.MakeGenericMethod(typeof(FakeResultNode)).Invoke(
                null,
                new object[]
                {
                    tree,
                    new Func<FakeResultNode, bool>(node => node.IsTestCase),
                    new Func<FakeResultNode, bool>(node =>
                        node.Status == TestStatus.Passed || node.Status == TestStatus.Failed),
                    new Func<FakeResultNode, IEnumerable<FakeResultNode>>(node => node.Children),
                    new Func<FakeResultNode, string>(node => node.FullName),
                    nodes,
                });

            Assert.That(executed, Is.EqualTo(2));
            var executedByName = nodes.ToDictionary(node => node.fullName, node => node.executedLeafCount);
            Assert.That(executedByName.Count, Is.EqualTo(7));
            Assert.That(executedByName["Omni.A.Tests"], Is.EqualTo(2));
            Assert.That(executedByName["Omni.A.Tests.Fixture"], Is.EqualTo(2));
            Assert.That(executedByName["Omni.A.Tests.Fixture.Method"], Is.EqualTo(2));
            Assert.That(executedByName["Omni.A.Tests.Fixture.NamedCase"], Is.EqualTo(1));
            Assert.That(executedByName["Omni.A.Tests.Fixture.FailedCase"], Is.EqualTo(1));
            Assert.That(executedByName["Omni.A.Tests.Fixture.Ignored"], Is.EqualTo(0));
            Assert.That(executedByName["Omni.A.Tests.Fixture.Empty"], Is.EqualTo(0));
            Assert.That(
                OmniObservationPreconditions.IsFilterMatched("Omni.A.Tests.Fixture.Method", nodes),
                Is.True);
            Assert.That(
                OmniObservationPreconditions.IsFilterMatched("Omni.A.Tests.Fixture.Ignored", nodes),
                Is.False);
            Assert.That(
                OmniObservationPreconditions.IsFilterMatched("Omni.A.Tests.Fixture.Empty", nodes),
                Is.False);
            Assert.That(
                OmniObservationPreconditions.IsFilterMatched("Omni.A.Tests.Fix", nodes),
                Is.False);
        }

        /// <summary>
        /// テスト名フィルターは要求IDと組で保存し、別の要求IDからは読みません（filters-unknown）。
        /// </summary>
        [Test]
        public void ActiveTestFilters_AreBoundToTheirRequestId()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo tryGetFilters = m_AutomationType.GetMethod("TryGetActiveTestFilters", flags);
            Assert.That(tryGetFilters, Is.Not.Null);
            m_SetActiveTestRequestId.Invoke(null, new object[] { "omni-open-editor-filter-owner" });
            m_SetActiveTestFilters.Invoke(null, new object[]
            {
                "omni-open-editor-filter-owner",
                new[] { "Omni.A.Tests.Fixture", "Omni.B.Tests" },
            });

            object[] owned = { null };
            bool ownedFound = (bool)tryGetFilters.Invoke(null, owned);
            m_SetActiveTestRequestId.Invoke(null, new object[] { "omni-open-editor-filter-other" });
            object[] other = { null };
            bool otherFound = (bool)tryGetFilters.Invoke(null, other);
            m_ClearActiveTestRequestId.Invoke(null, null);

            Assert.That(ownedFound, Is.True);
            Assert.That(
                (string[])owned[0],
                Is.EqualTo(new[] { "Omni.A.Tests.Fixture", "Omni.B.Tests" }));
            Assert.That(otherFound, Is.False);
            Assert.That((string)m_ReadStoredActiveTestFilters.Invoke(null, null), Is.Empty,
                "要求IDの解放と同時にフィルターも消します。");
        }

        [TestCase("observation-preconditions", true, 0, false)]
        [TestCase("observation-preconditions:Assets/A.unity|Packages/com.x/B.unity", true, 2, false)]
        [TestCase("observation-preconditions:require-foreground", true, 0, true)]
        [TestCase("observation-preconditions:Assets/A.unity|require-foreground", true, 1, true)]
        [TestCase("observation-preconditions:", false, 0, false)]
        [TestCase("observation-preconditions:Assets/A.prefab", false, 0, false)]
        [TestCase("observation-preconditions:C:/A.unity", false, 0, false)]
        [TestCase("observation-preconditions:Assets/A.unity||Assets/B.unity", false, 0, false)]
        [TestCase("editor-state", false, 0, false)]
        public void ObservationPreconditionsArgument_ParsesScenePathsAndRequireForeground(
            string command, bool expectedValid, int expectedScenes, bool expectedForeground)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo parse = m_AutomationType.GetMethod(
                "TryParseObservationPreconditionsArgument", flags);
            Assert.That(parse, Is.Not.Null);
            object[] arguments = { command, null, false, null };

            bool valid = (bool)parse.Invoke(null, arguments);

            Assert.That(valid, Is.EqualTo(expectedValid), (string)arguments[3]);
            Assert.That(((string[])arguments[1]).Length, Is.EqualTo(expectedScenes));
            Assert.That((bool)arguments[2], Is.EqualTo(expectedForeground));
            if (!expectedValid)
            {
                Assert.That((string)arguments[3], Is.Not.Empty);
            }
        }

        /// <summary>
        /// 実行中のEditorを読むだけで、存在しないSceneを期待するとExpectedSceneMissingのUnavailableを返し、
        /// 本文の1行目がマーカー、2行目以降が報告のJSONになることを固定します。
        /// </summary>
        [Test]
        public void ObservationPreconditionsCommand_ReportsMarkerAndJson()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo report = m_AutomationType.GetMethod("ReportObservationPreconditions", flags);
            Assert.That(report, Is.Not.Null);
            const string requestId = "omni-open-editor-observation-preconditions-regression";
            m_ResponseWrittenByTestRequestId = requestId;

            report.Invoke(null, new object[]
            {
                requestId,
                "observation-preconditions:Assets/Omni/NonExistent.unity",
                false,
            });

            string response = File.ReadAllText(m_ResponsePath).Replace("\r", string.Empty);
            string[] lines = response.Split(new[] { '\n' }, 3);
            Assert.That(lines.Length, Is.EqualTo(3), response);
            Assert.That(lines[0], Is.EqualTo(requestId + "|ERROR"));
            Assert.That(OmniObservationReport.TryParseMarkerLine(
                lines[1], out OmniObservationOutcome outcome, out string[] reasons), Is.True, lines[1]);
            Assert.That(outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(reasons, Does.Contain("ExpectedSceneMissing"));
            Assert.That(
                OmniObservationReport.TryFromJson(lines[2], out OmniObservationReport parsed),
                Is.True,
                lines[2]);
            Assert.That(parsed.reasons, Is.EqualTo(reasons));
            Assert.That(parsed.environment.loadedScenePaths, Is.Not.Null);
        }

        /// <summary>
        /// mask 付きの compare-sceneview は、背景だけの比較を Unavailable のマーカー付き ERROR で返します
        /// （Unity の中で応答を作る経路まで通します）。
        /// </summary>
        [Test]
        public void CompareSceneViewCommand_WithBackgroundOnlyMask_ReportsUnavailableMarker()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo respond = m_AutomationType.GetMethod("RespondToCompareSceneView", flags);
            Assert.That(respond, Is.Not.Null);
            string directory = Path.Combine(
                Path.GetTempPath(), "OmniCompareSceneView-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string blank = WriteSolidPng(Path.Combine(directory, "blank.png"), new UnityEngine.Color32(49, 77, 121, 255));
                string mask = WriteSolidPng(Path.Combine(directory, "mask.png"), new UnityEngine.Color32(255, 255, 255, 255));
                const string requestId = "omni-open-editor-compare-sceneview-mask-regression";
                m_ResponseWrittenByTestRequestId = requestId;

                respond.Invoke(null, new object[]
                {
                    requestId,
                    "compare-sceneview:" + blank + "|" + blank + "|" + mask,
                });

                string response = File.ReadAllText(m_ResponsePath).Replace("\r", string.Empty);
                string[] lines = response.Split(new[] { '\n' }, 3);
                Assert.That(lines[0], Is.EqualTo(requestId + "|ERROR"), response);
                Assert.That(OmniObservationReport.TryParseMarkerLine(
                    lines[1], out OmniObservationOutcome outcome, out string[] reasons), Is.True, lines[1]);
                Assert.That(outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
                Assert.That(reasons, Does.Contain(nameof(OmniObservationReason.BackgroundOnly)));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static string WriteSolidPng(string path, UnityEngine.Color32 colour)
        {
            var texture = new UnityEngine.Texture2D(4, 4, UnityEngine.TextureFormat.RGBA32, false, false);
            try
            {
                var pixels = new UnityEngine.Color32[16];
                for (int index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = colour;
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                File.WriteAllBytes(path, UnityEngine.ImageConversion.EncodeToPNG(texture));
                return path;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// 外部ランナーが応答の1行目のマーカーを読み、終了コード0/1/2を返す契約を文字列で固定します。
        /// Tools は git 追跡外なので、clone や worktree ではこのテストは失敗します（既存の ps1 契約テストと同じ前提）。
        /// </summary>
        [Test]
        public void OpenEditorCommandPowerShell_ParsesObservationMarkerAndExitsWithOutcome()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string helper = File.ReadAllText(Path.Combine(
                projectRoot, "Tools", "OmniObservationOutcome.ps1"));
            foreach (string scriptName in new[]
                     {
                         "Invoke-OmniOpenEditorCommand.ps1",
                         "Invoke-OmniGalaxyExternalInput.ps1",
                     })
            {
                string script = File.ReadAllText(Path.Combine(projectRoot, "Tools", scriptName));
                StringAssert.Contains(
                    ". (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')", script, scriptName);
                StringAssert.Contains("ConvertFrom-OmniAutomationResponse", script, scriptName);
                StringAssert.Contains("exit $parsed.ExitCode", script, scriptName);
            }

            string command = File.ReadAllText(Path.Combine(
                projectRoot, "Tools", "Invoke-OmniOpenEditorCommand.ps1"));
            StringAssert.Contains("'observation-preconditions'", command);
            StringAssert.Contains("RequestNotAccepted", command);
            StringAssert.Contains("function ConvertFrom-OmniAutomationResponse", helper);
            StringAssert.Contains("function Get-OmniAggregateExitCode", helper);
            StringAssert.Contains("omni-observation-outcome=", helper);
        }

        /// <summary>
        /// 一括実行のランナーが、0件・未実行・名前の不一致を合格にせず、集計の終了コードを返すことを固定します。
        /// </summary>
        [Test]
        public void RunTestsPowerShell_TreatsZeroTotalAsUnavailable()
        {
            string projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            string script = File.ReadAllText(Path.Combine(projectRoot, "Tools", "run_tests.ps1"));

            StringAssert.Contains(". (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')", script);
            StringAssert.Contains("Get-OmniAggregateExitCode", script);
            StringAssert.Contains("ZeroTests", script);
            StringAssert.Contains("NoTestExecuted", script);
            StringAssert.Contains("UnmatchedTestFilter", script);
            StringAssert.Contains("NoNewResult", script);
            StringAssert.Contains("exit $aggregateExitCode", script);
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
                "Assets", "Omni", "Development",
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
                "Omni", "Core", "Editor",
                "Diagnostics",
                "OmniSceneViewVerification.cs"));
            string verifier = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni", "Core", "Editor",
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
                Does.Contain("Galaxy、Scale、GardenまたはTerminal"));
        }

        [TestCase("manager-editmode", "TestResults.Manager.EditMode.xml")]
        [TestCase("galaxy-editmode", "TestResults.Galaxy.EditMode.xml")]
        public void SuiteTestResultsPath_UsesDistinctStableXmlName(
            string suiteKey,
            string expectedFileName)
        {
            string path = (string)m_GetSuiteTestResultsPath.Invoke(
                null, new object[] { suiteKey });

            Assert.That(Path.GetFileName(path), Is.EqualTo(expectedFileName));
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
                "galaxy-editmode",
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
                "galaxy-editmode",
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
                "galaxy-editmode",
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
