using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 変換依頼のコーディネータ（<see cref="OmniAiConversionCoordinator"/>）の状態遷移を、判定器を差し替えた環境で確かめます。
    /// 生成・コンパイル・AssetDatabase は使いません（一時フォルダのファイルだけ）。
    /// </summary>
    public sealed class OmniAiConversionCoordinatorTests
    {
        private const string Path = AiTestProject.ShaderPath;
        private AiTestProject m_P;

        [SetUp]
        public void SetUp()
        {
            m_P = new AiTestProject();
        }

        [TearDown]
        public void TearDown()
        {
            m_P.Dispose();
        }

        // ── 対象 ─────────────────────────────────────────────

        [Test]
        public void Refresh_IgnoresShadersThatAreNotUserOwned()
        {
            m_P.Coordinator.Refresh(new[] { "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader" });
            Assert.That(m_P.Coordinator.ViewCountForTesting, Is.EqualTo(0));
            Assert.That(m_P.Env.PreJudgeCalls, Is.EqualTo(0));
        }

        [Test]
        public void Refresh_PreJudgesOncePerContent_AndAgainWhenTheSourceChanges()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PrePass;
            m_P.RefreshAndSettle();
            Assert.That(m_P.Env.PreJudgeCalls, Is.EqualTo(1));

            m_P.RefreshAndSettle();
            Assert.That(m_P.Env.PreJudgeCalls, Is.EqualTo(1), "same content: the remembered report is reused");

            m_P.Env.WriteFile(Path, "Shader \"Custom/Water\" { /* v2 */ }");
            m_P.RefreshAndSettle();
            Assert.That(m_P.Env.PreJudgeCalls, Is.EqualTo(2));
        }

        // ── 状態 ─────────────────────────────────────────────

        [Test]
        public void PreJudgePass_IsNotShownAsConverted()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PrePass;
            OmniAiShaderView view = m_P.RefreshAndSettle();
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.None));
            Assert.That(view.ReportComplete, Is.False);
            Assert.That(OmniAiPanelText.Headline(view), Does.Not.Contain("Converted"));
        }

        [Test]
        public void PreJudgeFailure_WithoutARequest_IsUnconvertible()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            OmniAiShaderView view = m_P.RefreshAndSettle();
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.Unconvertible));
            Assert.That(view.FirstFailure, Does.StartWith("J2"));
            Assert.That(view.StatusTooltip, Does.Contain("J2"));
        }

        [Test]
        public void NotConvertibleCustomShaders_AreCounted_ForTheManagerWarning()
        {
            // 切替が「完了」でも、変換不能・対応不可の自作 Shader は Radial で正しく描かれない。件数を警告の通知に使う。
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.NotConvertibleCount, Is.EqualTo(1));
            Assert.That(m_P.Coordinator.NotSupportedCount, Is.EqualTo(0));

            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PrePass;
            m_P.Env.WriteFile(Path, "Shader \"Custom/Water\" { /* v2 */ }");
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.NotConvertibleCount, Is.EqualTo(0), "a passing judge is not counted");
        }

        [Test]
        public void FullJudgePass_IsConvertedUnconfirmed_ThenConfirmed_AndLeavesConfirmedWhenTheSourceChanges()
        {
            m_P.Env.Outputs[Path] = "output-v1";
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PrePass;
            m_P.RefreshAndSettle();

            Assert.That(m_P.Coordinator.RunJudgeNow(Path).Ok);
            OmniAiShaderView view = m_P.View;
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.ConvertedUnconfirmed));
            Assert.That(m_P.Coordinator.UnconfirmedCount, Is.EqualTo(1));

            Assert.That(m_P.Coordinator.Confirm(Path).Ok);
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.Confirmed));
            Assert.That(m_P.Coordinator.UnconfirmedCount, Is.EqualTo(0));

            m_P.Env.WriteFile(Path, "Shader \"Custom/Water\" { /* v2 */ }");
            m_P.RefreshAndSettle();
            Assert.That(view.Status, Is.Not.EqualTo(OmniAiConversionStatus.Confirmed), "editing the source drops the green state");

            Assert.That(m_P.Coordinator.RunJudgeNow(Path).Ok);
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.ConvertedUnconfirmed), "blue again until it is confirmed again");
            Assert.That(OmniAiPanelText.ConfirmationHint(view), Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void Confirm_RefusesWhenTheSourceChangedAfterTheJudgement()
        {
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.RunJudgeNow(Path).Ok);
            m_P.Env.WriteFile(Path, "edited after the judgement");
            OmniAiOperationResult result = m_P.Coordinator.Confirm(Path);
            Assert.That(result.Ok, Is.False);
            Assert.That(m_P.Env.Confirmed, Is.Empty);
        }

        [Test]
        public void Unconfirm_ReturnsToConvertedUnconfirmed()
        {
            m_P.RefreshAndSettle();
            m_P.Coordinator.RunJudgeNow(Path);
            m_P.Coordinator.Confirm(Path);
            Assert.That(m_P.Coordinator.Unconfirm(Path).Ok);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.ConvertedUnconfirmed));
        }

        [Test]
        public void RecomputeAll_FollowsTheConfirmationTable_EvenWhenItChangesOutsideTheCoordinator()
        {
            m_P.RefreshAndSettle();
            m_P.Coordinator.RunJudgeNow(Path);
            OmniAiShaderView view = m_P.View;
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.ConvertedUnconfirmed));

            m_P.Env.TryComputeSourceFingerprint(Path, out string source);
            m_P.Env.Confirm(Path, "shaderlab", source, string.Empty);
            m_P.Coordinator.RecomputeAll();
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.Confirmed));

            m_P.Env.Unconfirm(Path);
            m_P.Coordinator.RecomputeAll();
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.ConvertedUnconfirmed));
        }

        [Test]
        public void SkippedCompilePass_IsNotConverted_AndIsNotSaved()
        {
            m_P.Env.JudgeFunc = FakeAiEnvironment.SkippedCompilePass;
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PrePass;
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.RunJudgeNow(Path, skipCompile: true).Ok);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.None));
            Assert.That(File.Exists(m_P.Store.JudgePath(m_P.Guid)), Is.False);
        }

        [Test]
        public void CancelledJudge_IsUnknown_NotAFailure_AndKeepsThePreviousResult()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.Unconvertible));

            m_P.Env.CancelJudge = true;
            OmniAiOperationResult result = m_P.Coordinator.RunJudgeNow(Path);
            Assert.That(result.Ok, Is.False);
            Assert.That(m_P.View.Message, Is.Not.Empty);
            Assert.That(m_P.View.Report.passed, Is.False, "the pre-judge report is still the one shown");
            Assert.That(m_P.Store.LoadJudge(m_P.Guid), Is.Null, "nothing was stored for the cancelled run");
        }

        // ── 順番待ち ─────────────────────────────────────────

        [Test]
        public void RequestJudge_RunsOnlyWhenTheEditorCanDoHeavyWork()
        {
            m_P.RefreshAndSettle();
            m_P.Env.CanRun = false;
            m_P.Coordinator.RequestJudge(Path, full: true);
            Assert.That(m_P.View.JudgeQueued, Is.True);
            Assert.That(m_P.Coordinator.ProcessPending(10, 1e9), Is.EqualTo(0));
            Assert.That(m_P.Env.JudgeCalls, Is.EqualTo(0));
            Assert.That(m_P.Env.Updates.Count, Is.EqualTo(1), "the tick stays registered while work is queued");

            m_P.Env.CanRun = true;
            Assert.That(m_P.Coordinator.ProcessPending(10, 1e9), Is.EqualTo(1));
            Assert.That(m_P.Env.JudgeCalls, Is.EqualTo(1));
            Assert.That(m_P.View.JudgeQueued, Is.False);
            Assert.That(m_P.Env.Updates.Count, Is.EqualTo(0), "the tick is removed when the queue is empty");
        }

        [Test]
        public void RequestJudge_QueuedTwice_RunsOnce()
        {
            m_P.RefreshAndSettle();
            m_P.Coordinator.RequestJudge(Path, full: true);
            m_P.Coordinator.RequestJudge(Path, full: true);
            m_P.Coordinator.ProcessPending(10, 1e9);
            Assert.That(m_P.Env.JudgeCalls, Is.EqualTo(1));
        }

        [Test]
        public void AJudgeThatThrows_DoesNotEscapeTheCoordinator()
        {
            m_P.Env.ThrowInPreJudge = true;
            LogAssert.Expect(LogType.Exception, new Regex("boom"));
            Assert.DoesNotThrow(() => m_P.Coordinator.Refresh(new[] { Path }));
            Assert.That(m_P.View.Message, Is.Not.Empty);
        }

        [Test]
        public void Changed_IsRaisedByRefreshAndByIngest()
        {
            int raised = 0;
            m_P.Coordinator.Changed += () => raised++;
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            Assert.That(raised, Is.GreaterThan(0));

            m_P.Request(OmniAiRequest.ModeAgent);
            int before = raised;
            m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult(Path, 1, "none").ToJson());
            Assert.That(raised, Is.GreaterThan(before));
        }

        // ── 依頼 ─────────────────────────────────────────────

        [Test]
        public void Request_WritesSnapshotAndRequest_AndMakesTheStatePending()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            Assert.That(m_P.Request(OmniAiRequest.ModeAgent).Ok);

            OmniAiRequest request = m_P.Store.LoadRequest(m_P.Guid);
            Assert.That(request, Is.Not.Null);
            Assert.That(request.attempt, Is.EqualTo(1));
            Assert.That(request.mode, Is.EqualTo(OmniAiRequest.ModeAgent));
            Assert.That(request.watchedPaths, Does.Contain(Path));
            Assert.That(request.watchedPaths, Does.Contain(AiTestProject.IncludePath));
            m_P.Env.TryComputeSourceFingerprint(Path, out string fingerprint);
            Assert.That(request.sourceFingerprintAtRequest, Is.EqualTo(fingerprint));

            OmniAiSnapshotManifest manifest = m_P.Store.LoadManifest(m_P.Guid, 1);
            Assert.That(manifest, Is.Not.Null);
            Assert.That(manifest.files.Count, Is.EqualTo(2));

            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiPending));
            Assert.That(m_P.Coordinator.PendingRequestCount, Is.EqualTo(1));
        }

        [Test]
        public void SecondRequest_ArchivesTheFirstResult_AndCountsUp()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);
            Assert.That(m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult(Path, 1, "none").ToJson()).Ok);
            Assert.That(File.Exists(m_P.Store.ResultPath(m_P.Guid)));

            Assert.That(m_P.Request(OmniAiRequest.ModeAgent).Ok);
            Assert.That(File.Exists(m_P.Store.ResultPath(m_P.Guid)), Is.False, "the old result no longer looks like the new request's result");
            Assert.That(File.Exists(System.IO.Path.Combine(m_P.Store.DirectoryFor(m_P.Guid), "result.1.json")));
            Assert.That(m_P.Store.LoadRequest(m_P.Guid).attempt, Is.EqualTo(2));
            Assert.That(m_P.View.Result, Is.Null);
        }

        [Test]
        public void Request_ForAShaderThatIsNotUserOwned_Fails()
        {
            OmniAiPreparedRequest prepared = m_P.Coordinator.PrepareRequest("Assets/Other/Other.shader", OmniAiRequest.ModeChat, false);
            Assert.That(prepared.Success, Is.False);
            Assert.That(prepared.Error, Is.Not.Empty);
        }

        [Test]
        public void Request_FailsAndRecordsNothing_WhenThePromptCannotBeBuilt()
        {
            m_P.Coordinator.PromptBuilder = (request, chat) => new OmniAiPrompt { Success = false, Error = "no prompt" };
            m_P.RefreshAndSettle();
            OmniAiPreparedRequest prepared = m_P.Coordinator.PrepareRequest(Path, OmniAiRequest.ModeChat, false);
            Assert.That(prepared.Success, Is.False);
            Assert.That(prepared.Error, Is.EqualTo("no prompt"));
            Assert.That(m_P.Store.LoadRequest(m_P.Guid), Is.Null);
        }

        [Test]
        public void ChatPrompt_CarriesTheFileContents_AgentPrompt_DoesNot()
        {
            OmniAiPromptRequest captured = null;
            m_P.Coordinator.PromptBuilder = (request, chat) =>
            {
                captured = request;
                return new OmniAiPrompt { Success = true, Text = "x" };
            };
            m_P.RefreshAndSettle();
            m_P.Coordinator.PrepareRequest(Path, OmniAiRequest.ModeChat, false);
            Assert.That(captured.OwnedFiles[0].Content, Does.Contain("v1"));
            Assert.That(captured.ResultJsonPath, Is.Null);

            m_P.Coordinator.PrepareRequest(Path, OmniAiRequest.ModeAgent, true);
            Assert.That(captured.OwnedFiles[0].Content, Is.Null);
            Assert.That(captured.ResultJsonPath, Does.EndWith("/result.json"));
            Assert.That(captured.ExperimentalDeferred, Is.True);
        }

        // ── Shader Graph の作業の形 ──────────────────────────

        [Test]
        public void GraphMode_FollowsTheDirectThenManualRule()
        {
            var agentDirect = new OmniAiRequest { mode = OmniAiRequest.ModeAgent, graphMode = OmniAiRequest.GraphDirect };
            var agentManual = new OmniAiRequest { mode = OmniAiRequest.ModeAgent, graphMode = OmniAiRequest.GraphManual };
            var chatManual = new OmniAiRequest { mode = OmniAiRequest.ModeChat, graphMode = OmniAiRequest.GraphManual };

            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, false, null, OmniAiConversionStatus.None), Is.Empty);
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeChat, true, null, OmniAiConversionStatus.None), Is.EqualTo("manual"));
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, true, null, OmniAiConversionStatus.None), Is.EqualTo("direct"));
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, true, agentDirect, OmniAiConversionStatus.AiFailedAgain), Is.EqualTo("manual"));
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, true, agentDirect, OmniAiConversionStatus.AiPending), Is.EqualTo("direct"));
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, true, agentDirect, OmniAiConversionStatus.AiNotApplicable), Is.EqualTo("direct"));
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, true, agentManual, OmniAiConversionStatus.AiPending), Is.EqualTo("manual"));
            Assert.That(OmniAiConversionCoordinator.DecideGraphMode(OmniAiRequest.ModeAgent, true, chatManual, OmniAiConversionStatus.AiPending), Is.EqualTo("direct"),
                "a manual chat request does not force the agent into manual mode");
        }

        // ── 状態: 依頼の後 ───────────────────────────────────

        [Test]
        public void AfterARequest_AFailureWithAChangedSource_IsFailedAgain_WithTheAttemptNumber()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.Env.JudgeFunc = p => FakeAiEnvironment.Fail("J3", "still silent");
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiPending));

            m_P.Env.WriteFile(Path, "Shader \"Custom/Water\" { /* AI edit */ }");
            Assert.That(m_P.Coordinator.RunJudgeNow(Path).Ok);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiFailedAgain));
            Assert.That(m_P.View.Attempt, Is.EqualTo(1));
            Assert.That(m_P.View.StatusTooltip, Does.Contain("1"));

            Assert.That(m_P.Request(OmniAiRequest.ModeAgent).Ok);
            Assert.That(m_P.View.Attempt, Is.EqualTo(2));
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiPending), "a new request waits for the next edit");
        }

        [Test]
        public void TheFirstJudgementAfterAnAiEdit_RecordsTheAiOutput_ButOneBeforeTheEditDoesNot()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.Env.JudgeFunc = p => FakeAiEnvironment.Fail("J2", "bad");
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);

            m_P.Coordinator.RunJudgeNow(Path);
            Assert.That(m_P.Store.LoadManifest(m_P.Guid, 1).afterAiRecorded, Is.False, "the source is still the one at request time");

            m_P.Env.WriteFile(Path, "AI edit");
            m_P.Coordinator.RunJudgeNow(Path);
            Assert.That(m_P.Store.LoadManifest(m_P.Guid, 1).afterAiRecorded, Is.True);
        }

        [Test]
        public void ExperimentalRequest_ShowsTheBetaMark_UntilTheResultSaysItDidNotUseTheExperiment()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent, experimental: true);
            Assert.That(m_P.View.ShowsBeta, Is.True);

            m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult(Path, 1, "none", "F").ToJson());
            Assert.That(m_P.View.ShowsBeta, Is.False);
        }

        // ── 結果の取り込み ───────────────────────────────────

        [TestCase("agent-auto")]
        [TestCase("agent-file")]
        [TestCase("chat")]
        public void ManualReply_WithSeventeenSteps_IsReceivedAndRestored(string route)
        {
            const string source = "Assets/Custom/ScreenBlockerDissolve_Graph.shadergraph";
            m_P.Env.WriteFile(source, "{}");
            m_P.Env.Owned.Add(source);
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.Coordinator.Refresh(new[] { source });
            m_P.Coordinator.ProcessPending(100, 1e9);
            string mode = route == "chat" ? OmniAiRequest.ModeChat : OmniAiRequest.ModeAgent;
            var prepared = m_P.Coordinator.PrepareRequest(source, mode, false);
            Assert.That(prepared.Success, Is.True, prepared.Error);
            var view = m_P.Coordinator.TryGetView(source);
            prepared.Attempt = 5;
            Assert.That(m_P.Coordinator.CommitRequest(prepared).Ok, Is.True);
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.AiPending));

            var reply = AiTestProject.MakeResult(source, 5, "none");
            reply.graph.mode = "manual";
            for (int step = 1; step <= 17; step++) reply.graph.steps.Add("操作 " + step);
            if (route == "chat")
            {
                Assert.That(m_P.Coordinator.IngestResult(source, "```json\n" + reply.ToJson() + "\n```").Ok, Is.True);
            }
            else
            {
                Assert.That(m_P.Store.SaveResult(view.Guid, reply), Is.True);
                if (route == "agent-auto")
                {
                    var watcher = new OmniAiWatcherCore(m_P.Coordinator, m_P.Env);
                    watcher.Tick();
                    m_P.Env.Time += 2;
                    watcher.Tick();
                }
                else
                {
                    Assert.That(m_P.Coordinator.IngestResult(source, null).Ok, Is.True);
                }
            }

            Assert.That(view.Result?.graph.steps, Is.EqualTo(reply.graph.steps));
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.AiInstructionsReceived));
            Assert.That(m_P.Coordinator.PendingRequestCount, Is.Zero);
            Assert.That(view.HasRepairInstructions, Is.True);
            var reloaded = new OmniAiConversionCoordinator(m_P.Store, m_P.Env);
            reloaded.EnsureRestored();
            Assert.That(reloaded.TryGetView(source).Status, Is.EqualTo(view.Status));
            Assert.That(reloaded.TryGetView(source).Result.graph.steps, Is.EqualTo(reply.graph.steps));

            string copiedText = OmniAiPanelText.RepairInstructions(reloaded.TryGetView(source).Result);
            Assert.That(copiedText, Does.StartWith("1. 操作 1").And.EndWith("17. 操作 17"));
            m_P.Env.WriteFile(source, "{\"repaired\":true}");
            m_P.Env.JudgeFunc = FakeAiEnvironment.FullPass;
            m_P.Coordinator.RunJudgeNow(source);
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.ConvertedUnconfirmed));
            Assert.That(view.HasRepairInstructions, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WrongManualReply_FromDiskIsRejectedDuringImportAndRestore(bool wrongSource)
        {
            m_P.RefreshAndSettle();
            var prepared = m_P.Coordinator.PrepareRequest(Path, OmniAiRequest.ModeAgent, false);
            Assert.That(prepared.Success, Is.True, prepared.Error);
            prepared.Attempt = 2;
            Assert.That(m_P.Coordinator.CommitRequest(prepared).Ok, Is.True);
            string source = wrongSource ? "Assets/Other/Other.shadergraph" : Path;
            var reply = AiTestProject.MakeResult(source, wrongSource ? 2 : 1, "none");
            reply.graph.mode = "manual";
            reply.graph.steps.Add("修正する");
            Assert.That(m_P.Store.SaveResult(m_P.Guid, reply), Is.True);

            Assert.That(m_P.Coordinator.IngestResult(Path, null).Ok, Is.False);
            string reason = m_P.View.ResultError;
            Assert.That(reason, wrongSource ? Does.Contain(source).And.Contain(Path) : Does.Contain("2").And.Contain("1"));
            Assert.That(m_P.View.HasRepairInstructions, Is.False);

            var reloaded = new OmniAiConversionCoordinator(m_P.Store, m_P.Env);
            reloaded.EnsureRestored();
            var view = reloaded.TryGetView(Path);
            Assert.That(view.HasRepairInstructions, Is.False);
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.AiPending));
            Assert.That(view.ResultError, Is.EqualTo(reason));
        }

        [Test]
        public void IngestedNoneResult_WhileTheJudgeFailsAndTheSourceIsUnchanged_IsNotApplicable()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);

            string pasted = "Here is my answer.\n```json\n" + AiTestProject.MakeResult(Path, 1, "none", "B").ToJson() + "\n```\n";
            Assert.That(m_P.Coordinator.IngestResult(Path, pasted).Ok);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiNotApplicable));
            Assert.That(OmniAiPanelText.NotApplicableText(m_P.View), Does.Contain("B"));
            Assert.That(File.Exists(m_P.Store.ResultPath(m_P.Guid)), "a pasted reply is saved as result.json");
        }

        [Test]
        public void Ingest_RejectsAWrongSource_AWrongAttempt_AndFilesOutsideTheRequest()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);

            Assert.That(m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult("Assets/Other/Other.shader", 1, "none").ToJson()).Ok, Is.False);
            Assert.That(m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult(Path, 2, "none").ToJson()).Ok, Is.False);
            OmniAiOperationResult outside = m_P.Coordinator.IngestResult(
                Path, AiTestProject.MakeResult(Path, 1, "modified", "A", "Assets/Elsewhere/Evil.shader").ToJson());
            Assert.That(outside.Ok, Is.False);
            Assert.That(m_P.View.ResultError, Is.Not.Empty);
            Assert.That(m_P.View.Result, Is.Null);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiPending));
        }

        [Test]
        public void Ingest_AcceptsANewFileNextToTheSource()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);
            OmniAiConversionResult result = AiTestProject.MakeResult(Path, 1, "modified", "A", Path, "Assets/Custom/Added.hlsl");
            Assert.That(m_P.Coordinator.IngestResult(Path, result.ToJson()).Ok);
        }

        [Test]
        public void Ingest_FromResultJson_ForAnAgentRequest()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);
            Assert.That(m_P.Coordinator.IngestResult(Path, null).Ok, Is.False, "no result.json yet");

            m_P.Store.SaveResult(m_P.Guid, AiTestProject.MakeResult(Path, 1, "none"));
            Assert.That(m_P.Coordinator.IngestResult(Path, null).Ok);
            Assert.That(m_P.View.Status, Is.EqualTo(OmniAiConversionStatus.AiNotApplicable));
        }

        [Test]
        public void Ingest_WithoutARequest_Fails()
        {
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.IngestResult(Path, "{}").Ok, Is.False);
        }

        [Test]
        public void ARequestAndItsResult_SurviveAReload()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);
            m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult(Path, 1, "none").ToJson());

            // ドメインの再読み込み相当: 新しいコーディネータが、保存済みの依頼から復元する。
            var reloaded = new OmniAiConversionCoordinator(m_P.Store, m_P.Env);
            reloaded.EnsureRestored();
            OmniAiShaderView view = reloaded.TryGetView(Path);
            Assert.That(view, Is.Not.Null);
            Assert.That(view.Request.attempt, Is.EqualTo(1));
            Assert.That(view.Result, Is.Not.Null);
            Assert.That(view.Status, Is.EqualTo(OmniAiConversionStatus.AiNotApplicable));
            Assert.That(reloaded.HasWatchedViews(), Is.True);
        }

        // ── 退避から戻す ─────────────────────────────────────

        [Test]
        public void Restore_PutsTheFilesBack_TrashesCreatedFiles_AndWithdrawsTheRequest()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);

            m_P.Env.WriteFile(Path, "AI edited shader");
            m_P.Env.WriteFile("Assets/Custom/New.hlsl", "created by the AI");
            Assert.That(m_P.Coordinator.IngestResult(Path,
                AiTestProject.MakeResult(Path, 1, "modified", "A", Path, "Assets/Custom/New.hlsl").ToJson()).Ok);

            System.Collections.Generic.IReadOnlyList<OmniAiRestoreItem> items = m_P.Coordinator.DescribeRestore(Path);
            Assert.That(OmniAiPanelText.CountRestorable(items), Is.EqualTo(2));
            StringAssert.Contains("New.hlsl", OmniAiPanelText.RestoreConfirmMessage(items));

            OmniAiOperationResult result = m_P.Coordinator.Restore(Path);
            Assert.That(result.Ok, Is.True, result.Message);
            Assert.That(m_P.Env.ReadText(Path), Does.Contain("v1"));
            Assert.That(m_P.Env.Trashed, Does.Contain("Assets/Custom/New.hlsl"));
            Assert.That(m_P.Env.Imported, Does.Contain(Path));
            Assert.That(File.Exists(m_P.Store.RequestPath(m_P.Guid)), Is.False);
            Assert.That(m_P.View.Request, Is.Null);
            Assert.That(m_P.Coordinator.NextAttempt(m_P.View), Is.EqualTo(2), "the attempt number keeps counting after a restore");
        }

        [Test]
        public void Restore_WarnsAboutFilesEditedByHandAfterTheAiFinished()
        {
            m_P.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_P.RefreshAndSettle();
            m_P.Request(OmniAiRequest.ModeAgent);

            m_P.Env.WriteFile(Path, "AI edited shader");
            m_P.Coordinator.IngestResult(Path, AiTestProject.MakeResult(Path, 1, "modified", "A", Path).ToJson());
            m_P.Env.WriteFile(Path, "AI edited shader, then fixed by hand");

            System.Collections.Generic.IReadOnlyList<OmniAiRestoreItem> items = m_P.Coordinator.DescribeRestore(Path);
            Assert.That(items, Has.Some.Matches<OmniAiRestoreItem>(item => item.Path == Path && item.HumanEditedAfterAi));
            StringAssert.Contains("1", OmniAiPanelText.RestoreConfirmMessage(items));
        }

        [Test]
        public void Restore_WithoutARequest_Fails()
        {
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.Restore(Path).Ok, Is.False);
            Assert.That(m_P.Coordinator.DescribeRestore(Path), Is.Null);
        }

        // ── 検出の承認 ───────────────────────────────────────

        [Test]
        public void ApprovingASilentHit_RecordsItAndQueuesAFullJudgement()
        {
            m_P.RefreshAndSettle();
            Assert.That(m_P.Coordinator.ApproveSilentHit(Path, "hit-fingerprint").Ok);
            Assert.That(m_P.Env.Approved, Does.Contain("hit-fingerprint"));
            Assert.That(m_P.Coordinator.HasPendingWork, Is.True);
            Assert.That(m_P.Coordinator.ApproveSilentHit(Path, "hit-fingerprint").Ok, Is.False, "already approved");

            m_P.Coordinator.ProcessPending(10, 1e9);
            Assert.That(m_P.Env.JudgeCalls, Is.EqualTo(1));

            Assert.That(m_P.Coordinator.RevokeSilentHit(Path, "hit-fingerprint").Ok);
            Assert.That(m_P.Env.Approved, Is.Empty);
        }

        // ── 純粋関数 ─────────────────────────────────────────

        [Test]
        public void JudgeReportRules_RecognizeOnlyAFullCompileVerifiedPass()
        {
            Assert.That(OmniAiJudgeReportRules.IsCompileVerified(FakeAiEnvironment.FullPass(Path)), Is.True);
            Assert.That(OmniAiJudgeReportRules.IsCompileVerified(FakeAiEnvironment.PrePass(Path)), Is.False);
            Assert.That(OmniAiJudgeReportRules.IsCompileVerified(FakeAiEnvironment.SkippedCompilePass(Path)), Is.False);
            Assert.That(OmniAiJudgeReportRules.IsCompileVerified(null), Is.False);

            Assert.That(OmniAiJudgeReportRules.IsDefinitive(FakeAiEnvironment.PreFail(Path)), Is.True, "a failure is final even from the pre-judge");
            Assert.That(OmniAiJudgeReportRules.IsDefinitive(FakeAiEnvironment.PrePass(Path)), Is.False);
        }

        [Test]
        public void BuildInputs_OnlyCountsAResultOfTheCurrentTargetAndAttempt()
        {
            var view = new OmniAiShaderView
            {
                Path = Path,
                Request = new OmniAiRequest { attempt = 2, sourceFingerprintAtRequest = "a" },
                Result = AiTestProject.MakeResult(Path, 1, "none"),
                CurrentSourceFingerprint = "a",
            };
            Assert.That(OmniAiConversionCoordinator.BuildInputs(view).HasResult, Is.False);
            view.Result.attempt = 2;
            Assert.That(OmniAiConversionCoordinator.BuildInputs(view).HasResult, Is.True);
            view.Result.source = "Assets/Other/Other.shader";
            Assert.That(OmniAiConversionCoordinator.BuildInputs(view).HasResult, Is.False);
        }
    }
}
