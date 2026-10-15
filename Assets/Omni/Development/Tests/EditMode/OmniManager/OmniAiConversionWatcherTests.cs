using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 変換依頼の見張り（<see cref="OmniAiWatcherCore"/> と、その純粋な部品）のテストです。
    /// 時刻は環境（<see cref="FakeAiEnvironment.Time"/>）から渡すので、待ち時間は実際には待ちません。
    /// </summary>
    public sealed class OmniAiConversionWatcherTests
    {
        private const string Path = AiTestProject.ShaderPath;
        private const string IncludePath = AiTestProject.IncludePath;

        // ── 規則 ─────────────────────────────────────────────

        [TestCase("Assets/Radial/Custom/Water.shader", true)]
        [TestCase("Assets/Radial", true)]
        [TestCase("assets/radial/x.hlsl", true)]
        [TestCase("Assets/Custom/Water.shader.meta", true)]
        [TestCase("ProjectSettings/ProjectSettings.asset", true)]
        [TestCase("", true)]
        [TestCase(null, true)]
        [TestCase("Assets/Custom/Water.shader", false)]
        [TestCase("Assets/RadialOther/Water.shader", false)]
        [TestCase("Packages/com.example.water/Water.shader", false)]
        public void ShouldIgnore_SkipsGeneratedAssetsMetaAndForeignPaths(string path, bool expected)
        {
            Assert.That(OmniAiWatcherRules.ShouldIgnore(path), Is.EqualTo(expected));
        }

        [Test]
        public void Matches_AcceptsTheSourceWatchedFilesAndNewFilesNextToTheSource()
        {
            var request = new OmniAiRequest
            {
                source = Path,
                watchedPaths = new List<string> { Path, IncludePath },
            };
            Assert.That(OmniAiWatcherRules.Matches(request, Path), Is.True);
            Assert.That(OmniAiWatcherRules.Matches(request, "Assets\\Custom\\Water.hlsl"), Is.True, "separators are normalized");
            Assert.That(OmniAiWatcherRules.Matches(request, "Assets/Custom/Added.hlsl"), Is.True, "a file the AI may create next to the source");
            Assert.That(OmniAiWatcherRules.Matches(request, "Assets/Custom/Sub/Deep.hlsl"), Is.False, "only the source's own folder");
            Assert.That(OmniAiWatcherRules.Matches(request, "Assets/Custom/Texture.png"), Is.False, "not an allowed extension");
            Assert.That(OmniAiWatcherRules.Matches(request, "Assets/Other/Other.shader"), Is.False);
            Assert.That(OmniAiWatcherRules.Matches(request, "Assets/Radial/Custom/Water.shader"), Is.False, "generated output is never watched");
            Assert.That(OmniAiWatcherRules.Matches(null, Path), Is.False);
        }

        [Test]
        public void Debounce_WaitsForQuiet_RestartsOnEveryChange_AndHoldsWhileTheEditorIsBusy()
        {
            var debounce = new OmniAiDebounce();
            var ready = new List<string>();

            debounce.Touch("a", 100.0);
            debounce.TakeReady(102.9, 3.0, true, ready);
            Assert.That(ready, Is.Empty);

            debounce.Touch("a", 102.5);
            debounce.TakeReady(105.0, 3.0, true, ready);
            Assert.That(ready, Is.Empty, "the second change restarted the wait");

            debounce.TakeReady(110.0, 3.0, false, ready);
            Assert.That(ready, Is.Empty, "busy: nothing is taken, the entry stays");
            Assert.That(debounce.IsPending("a"), Is.True);

            debounce.TakeReady(110.0, 3.0, true, ready);
            Assert.That(ready, Is.EqualTo(new[] { "a" }));
            Assert.That(debounce.PendingCount, Is.EqualTo(0));
        }

        [Test]
        public void Debounce_KeepsKeysIndependent()
        {
            var debounce = new OmniAiDebounce();
            debounce.Touch("a", 100.0);
            debounce.Touch("b", 104.0);
            var ready = new List<string>();
            debounce.TakeReady(104.5, 3.0, true, ready);
            Assert.That(ready, Is.EqualTo(new[] { "a" }));
            Assert.That(debounce.IsPending("b"), Is.True);
        }

        [Test]
        public void ResultPoller_IngestsOnlyAfterTheTimestampStopsChanging()
        {
            var poller = new OmniAiResultPoller();
            DateTime t1 = new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);
            Assert.That(poller.Observe(null), Is.False, "no file");
            Assert.That(poller.Observe(t1), Is.False, "first sight: maybe still being written");
            Assert.That(poller.Observe(t1.AddSeconds(1)), Is.False, "changed again");
            Assert.That(poller.Observe(t1.AddSeconds(1)), Is.True, "stable for one poll: read it");
            Assert.That(poller.Observe(t1.AddSeconds(1)), Is.False, "read once only");
            Assert.That(poller.Observe(t1.AddSeconds(5)), Is.False, "a rewrite starts the cycle again");
            Assert.That(poller.Observe(t1.AddSeconds(5)), Is.True);
            Assert.That(poller.Observe(null), Is.False);
            Assert.That(poller.Observe(t1.AddSeconds(9)), Is.False, "a new file after the old one was archived");
        }

        // ── 本体 ─────────────────────────────────────────────

        private static AiTestProject NewRequestedProject()
        {
            var project = new AiTestProject();
            project.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            project.Env.JudgeFunc = p => FakeAiEnvironment.Fail("J2", "still failing");
            project.RefreshAndSettle();
            Assert.That(project.Request(OmniAiRequest.ModeAgent).Ok);
            return project;
        }

        [Test]
        public void AChangeToAWatchedFile_QueuesAFullJudgement_OnlyAfterThreeQuietSeconds()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                p.Env.Time = 100.0;
                p.Env.WriteFile(Path, "Shader \"Custom/Water\" { /* AI edit */ }");
                core.OnAssetsChanged(new[] { Path });
                Assert.That(core.PendingDebounceCount, Is.EqualTo(1));

                p.Env.Time = 102.0;
                core.Tick();
                Assert.That(p.Coordinator.HasPendingWork, Is.False, "not quiet yet");

                p.Env.Time = 103.5;
                core.Tick();
                Assert.That(p.Coordinator.HasPendingWork, Is.True);
                Assert.That(core.PendingDebounceCount, Is.EqualTo(0));

                p.Coordinator.ProcessPending(10, 1e9);
                Assert.That(p.Env.JudgeCalls, Is.EqualTo(1));
                Assert.That(p.View.Status, Is.EqualTo(OmniAiConversionStatus.AiFailedAgain));
            }
        }

        [Test]
        public void ASaveThatDoesNotChangeTheContent_DoesNotStartAJudgement()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                // 依頼のあとに一度、現在の内容で完全な判定を済ませておく。
                p.Env.WriteFile(Path, "Shader \"Custom/Water\" { /* AI edit */ }");
                p.Coordinator.RunJudgeNow(Path);
                int judged = p.Env.JudgeCalls;

                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                p.Env.Time = 200.0;
                core.OnAssetsChanged(new[] { Path });
                p.Env.Time = 210.0;
                core.Tick();
                p.Coordinator.ProcessPending(10, 1e9);
                Assert.That(p.Env.JudgeCalls, Is.EqualTo(judged));
            }
        }

        [Test]
        public void ChangesAreHeldWhileTheEditorIsCompilingOrUpdating()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                p.Env.Time = 100.0;
                p.Env.WriteFile(Path, "AI edit");
                core.OnAssetsChanged(new[] { Path });

                p.Env.CanRun = false;
                p.Env.Time = 120.0;
                core.Tick();
                Assert.That(core.PendingDebounceCount, Is.EqualTo(1), "still waiting");
                Assert.That(p.Coordinator.HasPendingWork, Is.False);

                p.Env.CanRun = true;
                core.Tick();
                Assert.That(p.Coordinator.HasPendingWork, Is.True);
            }
        }

        [Test]
        public void GeneratedAssetsAndUnrelatedFiles_AreIgnored()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                core.OnAssetsChanged(new[]
                {
                    "Assets/Radial/Custom/Water.shader",
                    "Assets/Elsewhere/Other.shader",
                    "Assets/Custom/Water.shader.meta",
                });
                Assert.That(core.PendingDebounceCount, Is.EqualTo(0));
            }
        }

        [Test]
        public void ANewFileNextToTheSource_IsWatched()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                core.OnAssetsChanged(new[] { "Assets/Custom/Added.hlsl" });
                Assert.That(core.PendingDebounceCount, Is.EqualTo(1));
            }
        }

        [Test]
        public void WithoutAnyRequest_NothingIsWatched()
        {
            using (var p = new AiTestProject())
            {
                p.RefreshAndSettle();
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                core.OnAssetsChanged(new[] { Path });
                Assert.That(core.PendingDebounceCount, Is.EqualTo(0));
                p.Env.Time = 500.0;
                Assert.DoesNotThrow(core.Tick);
            }
        }

        [Test]
        public void WhenUnityIsInTheBackground_ChangedWatchedFilesAreImportedOneByOne()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                DateTime baseTime = new DateTime(2026, 10, 10, 9, 0, 0, DateTimeKind.Utc);
                p.Env.SetWriteTime(Path, baseTime);
                p.Env.SetWriteTime(IncludePath, baseTime);
                p.Env.Active = false;

                p.Env.Time = 100.0;
                core.Tick();
                Assert.That(p.Env.Imported, Is.Empty, "the first poll only records the timestamps");

                p.Env.WriteFile(IncludePath, "// include v2");
                p.Env.SetWriteTime(IncludePath, baseTime.AddMinutes(1));
                p.Env.Time = 101.5;
                core.Tick();
                Assert.That(p.Env.Imported, Is.EqualTo(new[] { IncludePath }), "only the changed file");
                Assert.That(core.PendingDebounceCount, Is.EqualTo(1), "and the judgement is scheduled");

                p.Env.Time = 103.0;
                core.Tick();
                Assert.That(p.Env.Imported, Is.EqualTo(new[] { IncludePath }), "unchanged files are not imported again");
            }
        }

        [Test]
        public void WhenUnityIsInTheForeground_ItImportsByItself_SoTheWatcherDoesNot()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                DateTime baseTime = new DateTime(2026, 10, 10, 9, 0, 0, DateTimeKind.Utc);
                p.Env.SetWriteTime(IncludePath, baseTime);
                p.Env.Active = true;
                p.Env.Time = 100.0;
                core.Tick();
                p.Env.WriteFile(IncludePath, "// include v2");
                p.Env.SetWriteTime(IncludePath, baseTime.AddMinutes(1));
                p.Env.Time = 101.5;
                core.Tick();
                Assert.That(p.Env.Imported, Is.Empty);
                Assert.That(core.PendingDebounceCount, Is.EqualTo(1), "the change is still noticed");
            }
        }

        [Test]
        public void ResultJson_IsIngestedAfterItStopsChanging_AndOnlyWhileTheResultIsMissing()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                p.Env.Time = 100.0;
                core.Tick();
                Assert.That(p.View.Result, Is.Null);

                p.Store.SaveResult(p.Guid, AiTestProject.MakeResult(Path, 1, "none"));
                p.Env.Time = 101.1;
                core.Tick();
                Assert.That(p.View.Result, Is.Null, "first sight of the file: it may still be written");

                p.Env.Time = 102.2;
                core.Tick();
                Assert.That(p.View.Result, Is.Not.Null);
                Assert.That(p.View.Status, Is.EqualTo(OmniAiConversionStatus.AiNotApplicable));
            }
        }

        [Test]
        public void AnInvalidResultJson_IsReportedOnTheView_NotThrown()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                p.Store.SaveResult(p.Guid, AiTestProject.MakeResult("Assets/Other/Other.shader", 1, "none"));
                p.Env.Time = 100.0;
                core.Tick();
                p.Env.Time = 101.2;
                Assert.DoesNotThrow(core.Tick);
                Assert.That(p.View.Result, Is.Null);
                Assert.That(p.View.ResultError, Is.Not.Empty);
            }
        }

        [Test]
        public void AJudgementIsCancelledWhenAWatchedFileChangesDuringIt_AndTheChangeIsQueuedAgain()
        {
            using (AiTestProject p = NewRequestedProject())
            {
                var core = new OmniAiWatcherCore(p.Coordinator, p.Env);
                p.Env.Time = 100.0;
                p.Env.WriteFile(Path, "AI edit 1");
                core.OnAssetsChanged(new[] { Path });
                p.Env.Time = 104.0;
                core.Tick();
                Assert.That(p.Coordinator.HasPendingWork, Is.True);

                DateTime later = DateTime.UtcNow.AddHours(1);
                // 判定の依頼を積んだ時点の更新時刻と、判定の途中の更新時刻を比べる。途中で変わったら中断する。
                p.Env.OnJudge = () =>
                {
                    p.Env.WriteFile(Path, "AI edit 2");
                    p.Env.SetWriteTime(Path, later);
                };
                p.Coordinator.ProcessPending(10, 1e9);
                Assert.That(p.View.Message, Is.Not.Empty, "cancelled: the result is unknown, not a failure");
                Assert.That(core.PendingDebounceCount, Is.EqualTo(1), "the new change waits for the next quiet time");
                Assert.That(p.View.Report.passed, Is.False, "the earlier report is kept");
            }
        }
    }
}
