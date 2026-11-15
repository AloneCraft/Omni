using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 観測の前提ゲートの純粋関数を、偽の Editor 環境で固定します。履歴上の空振り合格・誤判定
    /// （他 Scene の写り込み、BRG の未前進、遮蔽、0 件実行と存在しない名前、背景だけの画像、
    /// 他セッションの Play・コンパイル・更新、背面の Editor、期待どおりでない対照）が、計測の合否に
    /// よらず Unavailable になり、前提が満たされたときは元の Passed / Failed が保たれることを確かめます。
    /// </summary>
    [TestFixture]
    public sealed class OmniObservationPreconditionsTests
    {
        private const string Observer = "test-observer";
        private const string StageScene =
            "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/S01_LogicalNear.unity";
        private const string OtherScene = "Assets/Omni/Demos/Other/Other.unity";

        private static OmniObservationEnvironment HealthyEnvironment()
        {
            return new OmniObservationEnvironment
            {
                activeScenePath = StageScene,
                loadedScenePaths = new[] { StageScene },
                dirtyScenePaths = Array.Empty<string>(),
                foreground = OmniForegroundState.Foreground,
                foregroundLossCount = 3,
                hasSceneView = true,
                floatingWindowsOverSceneView = Array.Empty<string>(),
            };
        }

        private static OmniObservationRequirements StrictRequirements()
        {
            return new OmniObservationRequirements
            {
                expectedScenePaths = new[] { StageScene },
                requireForeground = true,
                requireCleanScenes = true,
                requireSceneView = true,
                requireNoOcclusion = true,
            };
        }

        private static OmniObservationWindowSample ForegroundSample(int lossCount, long frames)
        {
            return new OmniObservationWindowSample
            {
                foregroundLossCount = lossCount,
                applicationActive = true,
                observedFrames = frames,
            };
        }

        private static void AssertUnavailable(
            OmniObservationReport report, params OmniObservationReason[] expected)
        {
            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable), report.detail);
            Assert.That(report.ExitCode, Is.EqualTo(2));
            Assert.That(report.IsPassed, Is.False);
            foreach (OmniObservationReason reason in expected)
            {
                Assert.That(report.reasons, Does.Contain(reason.ToString()), report.detail);
            }
        }

        [Test]
        public void Evaluate_AllPreconditionsHold_ReturnsPassedWithoutReasons()
        {
            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, HealthyEnvironment(), StrictRequirements());

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
            Assert.That(report.reasons, Is.Empty);
            Assert.That(report.observer, Is.EqualTo(Observer));
            Assert.That(report.environment.loadedScenePaths, Is.EqualTo(new[] { StageScene }));
        }

        [Test]
        public void Evaluate_ExtraSceneLoaded_ReturnsUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.loadedScenePaths = new[] { StageScene, OtherScene };

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, OmniObservationReason.ExtraSceneLoaded);
            Assert.That(report.reasons, Does.Not.Contain(nameof(OmniObservationReason.ExpectedSceneMissing)));
            Assert.That(report.detail, Does.Contain(OtherScene));
        }

        [Test]
        public void Evaluate_ExpectedSceneMissing_ReturnsUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.loadedScenePaths = new[] { OtherScene };

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(
                report,
                OmniObservationReason.ExpectedSceneMissing,
                OmniObservationReason.ExtraSceneLoaded);
            Assert.That(report.detail, Does.Contain(StageScene));
        }

        /// <summary>境界: 何も読み込まれていない（Scene 集合が空）なら期待 Scene の欠落です。</summary>
        [Test]
        public void Evaluate_EmptyLoadedSceneSet_ReturnsExpectedSceneMissing()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.loadedScenePaths = null;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, OmniObservationReason.ExpectedSceneMissing);
            Assert.That(report.reasons, Does.Not.Contain(nameof(OmniObservationReason.ExtraSceneLoaded)));
        }

        /// <summary>境界: 期待集合が空配列なら、何も読み込まれていないことを要求します。null は照合しません。</summary>
        [Test]
        public void Evaluate_EmptyExpectedSceneSet_RequiresNoLoadedScene()
        {
            OmniObservationRequirements requirements = StrictRequirements();
            requirements.expectedScenePaths = Array.Empty<string>();
            OmniObservationReport strict = OmniObservationPreconditions.Evaluate(
                Observer, HealthyEnvironment(), requirements);
            requirements.expectedScenePaths = null;
            OmniObservationReport notCompared = OmniObservationPreconditions.Evaluate(
                Observer, HealthyEnvironment(), requirements);

            AssertUnavailable(strict, OmniObservationReason.ExtraSceneLoaded);
            Assert.That(notCompared.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void Evaluate_DirtySceneWhenCleanRequired_ReturnsUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.dirtyScenePaths = new[] { StageScene };
            OmniObservationRequirements requirements = StrictRequirements();

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, requirements);
            requirements.requireCleanScenes = false;
            OmniObservationReport allowed = OmniObservationPreconditions.Evaluate(
                Observer, environment, requirements);

            AssertUnavailable(report, OmniObservationReason.DirtySceneLoaded);
            Assert.That(allowed.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [TestCase(OmniObservationReason.PlayModeActive)]
        [TestCase(OmniObservationReason.Compiling)]
        [TestCase(OmniObservationReason.AssetDatabaseUpdating)]
        [TestCase(OmniObservationReason.ScriptCompilationFailed)]
        [TestCase(OmniObservationReason.TestRunActive)]
        [TestCase(OmniObservationReason.RefreshPending)]
        public void Evaluate_EditorBusyState_ReturnsUnavailable(OmniObservationReason reason)
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            switch (reason)
            {
                case OmniObservationReason.PlayModeActive:
                    environment.isPlayingOrWillChangePlaymode = true;
                    break;
                case OmniObservationReason.Compiling:
                    environment.isCompiling = true;
                    break;
                case OmniObservationReason.AssetDatabaseUpdating:
                    environment.isUpdating = true;
                    break;
                case OmniObservationReason.ScriptCompilationFailed:
                    environment.scriptCompilationFailed = true;
                    break;
                case OmniObservationReason.TestRunActive:
                    environment.testRunActive = true;
                    break;
                case OmniObservationReason.RefreshPending:
                    environment.refreshPending = true;
                    break;
            }

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, reason);
            Assert.That(report.reasons.Length, Is.EqualTo(1));
        }

        [Test]
        public void Evaluate_PlayModeAllowed_DoesNotReportPlayMode()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.isPlaying = true;
            environment.isPlayingOrWillChangePlaymode = true;
            OmniObservationRequirements requirements = StrictRequirements();
            requirements.allowPlayMode = true;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, requirements);

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void Evaluate_ForegroundRequiredButBackground_ReturnsUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.foreground = OmniForegroundState.Background;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, OmniObservationReason.EditorNotForeground);
        }

        [Test]
        public void Evaluate_ForegroundRequiredButUnknown_ReturnsUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.foreground = OmniForegroundState.Unknown;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, OmniObservationReason.ForegroundUnknown);
        }

        [Test]
        public void Evaluate_ForegroundNotRequired_BackgroundIsReportedOnlyInEnvironment()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.foreground = OmniForegroundState.Background;
            OmniObservationRequirements requirements = StrictRequirements();
            requirements.requireForeground = false;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, requirements);

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(report.environment.foreground, Is.EqualTo(OmniForegroundState.Background));
        }

        [Test]
        public void Evaluate_SceneViewMissing_ReturnsUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.hasSceneView = false;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, OmniObservationReason.SceneViewUnavailable);
        }

        [Test]
        public void Evaluate_OverlayExpanded_ReturnsOccludedByOverlay()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.omniOverlayExpanded = true;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            AssertUnavailable(report, OmniObservationReason.OccludedByOverlay);
        }

        /// <summary>
        /// Scene View と重なるだけの浮いたウィンドウは診断用で、前提にしません（UB-056: 面に重ならない浮いた
        /// ウィンドウが残っていても正しく合格した）。測定領域との重なりは EvaluateRegionOcclusion で判定します。
        /// </summary>
        [Test]
        public void Evaluate_FloatingWindowOverSceneView_IsDiagnosticOnly()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.floatingWindowsOverSceneView = new[] { "GameView(x:10.00, y:10.00, width:300.00, height:200.00)" };

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
            Assert.That(report.environment.floatingWindowsOverSceneView, Has.Length.EqualTo(1));
        }

        [Test]
        public void EvaluateRegionOcclusion_OccluderOverMeasuredPixels_ReturnsOccludedByFloatingWindow()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateRegionOcclusion(
                Observer,
                new RectInt(100, 100, 50, 40),
                new[] { new OmniScreenOccluder("GameView", new RectInt(140, 130, 300, 200)) });

            AssertUnavailable(report, OmniObservationReason.OccludedByFloatingWindow);
            Assert.That(report.detail, Does.Contain("GameView"));
            Assert.That(report.detail, Does.Contain("(100,100,50x40)"));
        }

        [TestCase(0, 0, 100, 100, TestName = "OutsideRegion")]
        [TestCase(150, 100, 10, 10, TestName = "TouchingRightEdge")]
        [TestCase(100, 140, 10, 10, TestName = "TouchingBottomEdge")]
        [TestCase(120, 120, 0, 10, TestName = "ZeroWidthOccluder")]
        public void EvaluateRegionOcclusion_OccluderNotOverMeasuredPixels_ReturnsPassed(
            int x, int y, int width, int height)
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateRegionOcclusion(
                Observer,
                new RectInt(100, 100, 50, 40),
                new[] { new OmniScreenOccluder("GameView", new RectInt(x, y, width, height)) });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
        }

        [Test]
        public void EvaluateRegionOcclusion_EmptyRegionOrNoOccluders_ReturnsPassed()
        {
            var occluder = new OmniScreenOccluder("GameView", new RectInt(0, 0, 1000, 1000));

            Assert.That(
                OmniObservationPreconditions.EvaluateRegionOcclusion(
                    Observer, new RectInt(10, 10, 0, 5), new[] { occluder }).Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(
                OmniObservationPreconditions.EvaluateRegionOcclusion(
                    Observer, new RectInt(10, 10, 5, 5), null).Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void Evaluate_OcclusionNotRequired_IgnoresOverlayAndFloatingWindows()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.omniOverlayExpanded = true;
            environment.floatingWindowsOverSceneView = new[] { "GameView" };
            OmniObservationRequirements requirements = StrictRequirements();
            requirements.requireNoOcclusion = false;

            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, requirements);

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void EvaluateWindow_ForegroundLostDuringWindow_ReturnsUnavailable()
        {
            var requirements = new OmniObservationWindowRequirements { requireForegroundThroughout = true };

            OmniObservationReport lost = OmniObservationPreconditions.EvaluateWindow(
                Observer, ForegroundSample(3, 0), ForegroundSample(4, 0), requirements);
            OmniObservationWindowSample inactiveEnd = ForegroundSample(3, 0);
            inactiveEnd.applicationActive = false;
            OmniObservationReport inactive = OmniObservationPreconditions.EvaluateWindow(
                Observer, ForegroundSample(3, 0), inactiveEnd, requirements);

            AssertUnavailable(lost, OmniObservationReason.ForegroundLostDuringObservation);
            AssertUnavailable(inactive, OmniObservationReason.ForegroundLostDuringObservation);
        }

        /// <summary>
        /// 外部ランナーは要求の時点で初めて Unity を前面にするため、窓の開始時点で背面だったことは問いません。
        /// </summary>
        [Test]
        public void EvaluateWindow_BackgroundAtBeginButKeptAfterwards_ReturnsPassed()
        {
            OmniObservationWindowSample begin = ForegroundSample(3, 0);
            begin.applicationActive = false;

            OmniObservationReport report = OmniObservationPreconditions.EvaluateWindow(
                Observer,
                begin,
                ForegroundSample(3, 0),
                new OmniObservationWindowRequirements { requireForegroundThroughout = true });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void EvaluateWindow_FramesDidNotAdvance_ReturnsUnavailable()
        {
            var requirements = new OmniObservationWindowRequirements { minimumObservedFrames = 1 };

            OmniObservationReport zero = OmniObservationPreconditions.EvaluateWindow(
                Observer, ForegroundSample(0, 0), ForegroundSample(0, 0), requirements);
            OmniObservationReport advanced = OmniObservationPreconditions.EvaluateWindow(
                Observer, ForegroundSample(0, 5), ForegroundSample(0, 6), requirements);
            OmniObservationReport notChecked = OmniObservationPreconditions.EvaluateWindow(
                Observer,
                ForegroundSample(0, 0),
                ForegroundSample(0, 0),
                new OmniObservationWindowRequirements());

            AssertUnavailable(zero, OmniObservationReason.FramesDidNotAdvance);
            Assert.That(advanced.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(notChecked.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [TestCase(4, 10, 4, 11, true)]
        [TestCase(4, 10, 4, 10, false)]
        [TestCase(4, 10, 5, 1, true)]
        [TestCase(4, 10, 5, 0, false)]
        [TestCase(5, 10, 4, 99, false)]
        public void HasBrgAdvanced_FollowsGenerationAndSequenceContract(
            int beginGeneration, int beginSequence, int endGeneration, int endSequence, bool expected)
        {
            Assert.That(
                OmniObservationPreconditions.HasBrgAdvanced(
                    beginGeneration, beginSequence, endGeneration, endSequence),
                Is.EqualTo(expected));
        }

        [Test]
        public void EvaluateWindow_BrgSampleMissingOrStale_ReturnsBrgSequenceDidNotAdvance()
        {
            var requirements = new OmniObservationWindowRequirements { requireBrgAdvance = true };
            OmniObservationWindowSample begin = ForegroundSample(0, 0);
            begin.hasBrgSample = true;
            begin.brgBackendGeneration = 2;
            begin.brgCullingSequence = 7;
            OmniObservationWindowSample stale = begin;
            OmniObservationWindowSample missing = begin;
            missing.hasBrgSample = false;
            missing.brgCullingSequence = 8;
            OmniObservationWindowSample advanced = begin;
            advanced.brgCullingSequence = 8;

            AssertUnavailable(
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, stale, requirements),
                OmniObservationReason.BrgSequenceDidNotAdvance);
            AssertUnavailable(
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, missing, requirements),
                OmniObservationReason.BrgSequenceDidNotAdvance);
            Assert.That(
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, advanced, requirements).Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
        }

        /// <summary>
        /// 描画が進んだのに BRG の culling が進まなかった窓は、前提の崩れではなく製品の失敗の証拠なので Failed です。
        /// 描画も進まなかった窓は、BRG の未前進を併記した Unavailable です。
        /// </summary>
        [Test]
        public void EvaluateWindow_RenderedWithoutBrgAdvance_IsFailed()
        {
            var requirements = new OmniObservationWindowRequirements
            {
                minimumObservedFrames = 1,
                requireBrgAdvance = true,
            };
            OmniObservationWindowSample begin = ForegroundSample(0, 4);
            begin.hasBrgSample = true;
            begin.brgBackendGeneration = 2;
            begin.brgCullingSequence = 9;
            OmniObservationWindowSample rendered = begin;
            rendered.observedFrames = 6;
            OmniObservationWindowSample renderedWithBrg = rendered;
            renderedWithBrg.brgCullingSequence = 10;

            OmniObservationReport failed =
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, rendered, requirements);
            OmniObservationReport neither =
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, begin, requirements);
            OmniObservationReport advanced =
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, renderedWithBrg, requirements);

            Assert.That(failed.Outcome, Is.EqualTo(OmniObservationOutcome.Failed), failed.detail);
            Assert.That(
                failed.GetReasons(), Is.EqualTo(new[] { OmniObservationReason.BrgSequenceDidNotAdvance }));
            StringAssert.Contains("BRG did not cull", failed.detail);
            AssertUnavailable(
                neither,
                OmniObservationReason.FramesDidNotAdvance,
                OmniObservationReason.BrgSequenceDidNotAdvance);
            Assert.That(advanced.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), advanced.detail);
            Assert.Throws<ArgumentException>(() => OmniObservationPreconditions.Merge(Observer, failed));
            Assert.That(
                OmniObservationPreconditions.Combine(failed, true, "measured pass").Outcome,
                Is.EqualTo(OmniObservationOutcome.Failed));
        }

        [Test]
        public void ClassifyTestRun_ZeroTotal_ReturnsUnavailableZeroTests()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRun(
                Observer, new OmniTestRunCounts(), null, Array.Empty<OmniTestNode>());

            AssertUnavailable(report, OmniObservationReason.ZeroTests);
        }

        [Test]
        public void ClassifyTestRun_AllSkippedOrInconclusive_ReturnsUnavailableNoTestExecuted()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRun(
                Observer,
                new OmniTestRunCounts { skipped = 2, inconclusive = 1 },
                null,
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 0) });

            AssertUnavailable(report, OmniObservationReason.NoTestExecuted);
        }

        [Test]
        public void ClassifyTestRun_UnmatchedFilter_ReturnsUnavailableEvenWithPasses()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRun(
                Observer,
                new OmniTestRunCounts { passed = 4 },
                new[] { "Omni.A.Tests.Fixture", "Omni.A.Tests.DoesNotExistTests" },
                new[]
                {
                    new OmniTestNode("Omni.A.Tests", 4),
                    new OmniTestNode("Omni.A.Tests.Fixture", 4),
                    new OmniTestNode("Omni.A.Tests.Fixture.Method", 1),
                });

            AssertUnavailable(report, OmniObservationReason.UnmatchedTestFilter);
            Assert.That(report.detail, Does.Contain("Omni.A.Tests.DoesNotExistTests"));
            Assert.That(report.detail, Does.Not.Contain("unmatched=Omni.A.Tests.Fixture|"));
        }

        [Test]
        public void ClassifyTestRun_FailuresWithMatchedFilters_ReturnsFailed()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRun(
                Observer,
                new OmniTestRunCounts { passed = 3, failed = 1 },
                new[] { "Omni.A.Tests.Fixture" },
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 4) });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(report.ExitCode, Is.EqualTo(1));
            Assert.That(report.reasons, Is.Empty);
        }

        /// <summary>実行されたテストの本物の不合格は、別のフィルターの不一致で Unavailable に隠しません。</summary>
        [Test]
        public void ClassifyTestRun_FailuresWithUnmatchedFilter_ReturnsFailedWithReasons()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRun(
                Observer,
                new OmniTestRunCounts { passed = 3, failed = 1 },
                new[] { "Omni.A.Tests.Fixture", "Omni.A.Tests.Renamed" },
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 4) });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(report.reasons, Does.Contain(nameof(OmniObservationReason.UnmatchedTestFilter)));
            Assert.That(report.ToMarkerLine(), Is.EqualTo(
                "omni-observation-outcome=Failed; reasons=UnmatchedTestFilter"));
        }

        [Test]
        public void ClassifyTestRun_PassesWithSkips_ReturnsPassed()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRun(
                Observer,
                new OmniTestRunCounts { passed = 5, skipped = 2 },
                new[] { "Omni.A.Tests.Fixture" },
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 5) });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
            Assert.That(report.reasons, Is.Empty);
        }

        /// <summary>要求したテスト名を読めないときは、不合格が無ければ合格にしません（全件か名前付きかを区別できないため）。</summary>
        [Test]
        public void ClassifyTestRunWithFilterState_UnknownFilters_PassedRunIsUnavailable()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRunWithFilterState(
                Observer,
                new OmniTestRunCounts { passed = 4 },
                false,
                null,
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 4) });

            AssertUnavailable(report, OmniObservationReason.TestFilterStateUnknown);
        }

        [Test]
        public void ClassifyTestRunWithFilterState_UnknownFilters_FailureStaysFailed()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRunWithFilterState(
                Observer,
                new OmniTestRunCounts { passed = 3, failed = 1 },
                false,
                null,
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 4) });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(report.reasons, Does.Contain(nameof(OmniObservationReason.TestFilterStateUnknown)));
        }

        [Test]
        public void ClassifyTestRunWithFilterState_KnownFullRun_PassesWithoutNameCheck()
        {
            OmniObservationReport report = OmniObservationPreconditions.ClassifyTestRunWithFilterState(
                Observer,
                new OmniTestRunCounts { passed = 4 },
                true,
                null,
                new[] { new OmniTestNode("Omni.A.Tests.Fixture", 4) });

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
            Assert.That(report.reasons, Is.Empty);
        }

        [TestCase("Omni.A.Tests.Fixture", true, TestName = "IsFilterMatched_ExactFixtureName")]
        [TestCase("Omni.A.Tests.Fixture.Method", true, TestName = "IsFilterMatched_ExactMethodName")]
        [TestCase("Omni.A.Tests.Fixture.Param", true, TestName = "IsFilterMatched_ParameterizedMethodWithNamedCases")]
        [TestCase("Omni.A.Tests.Fixture.Param(0,True)", true, TestName = "IsFilterMatched_ParameterizedCase")]
        [TestCase("Omni.A.Tests", true, TestName = "IsFilterMatched_Namespace")]
        [TestCase("Omni.A.Tests.FixtureExtra", false, TestName = "IsFilterMatched_PrefixIsNotAMatch")]
        [TestCase("Omni.A.Tests.Fix", false, TestName = "IsFilterMatched_PartialNameIsNotAMatch")]
        [TestCase("Omni.A.Tests.Fixture.Skipped", false, TestName = "IsFilterMatched_OnlySkippedTestsIsNotAMatch")]
        [TestCase("", false, TestName = "IsFilterMatched_EmptyFilterIsNotAMatch")]
        public void IsFilterMatched_AcceptsExactNodeNamesOnly(string filter, bool expected)
        {
            // [TestCase(TestName=...)] の子は "Fixture.<TestName>" になり、親メソッドの名前で始まらないことがあります。
            var nodes = new[]
            {
                new OmniTestNode("Omni.A.Tests", 4),
                new OmniTestNode("Omni.A.Tests.Fixture", 4),
                new OmniTestNode("Omni.A.Tests.Fixture.Method", 1),
                new OmniTestNode("Omni.A.Tests.Fixture.Param", 2),
                new OmniTestNode("Omni.A.Tests.Fixture.Param(0,True)", 1),
                new OmniTestNode("Omni.A.Tests.Fixture.NamedCase", 1),
                new OmniTestNode("Omni.A.Tests.Fixture.Skipped", 0),
                new OmniTestNode("Omni.A.Tests.FixtureExtraOther", 1),
            };

            Assert.That(OmniObservationPreconditions.IsFilterMatched(filter, nodes), Is.EqualTo(expected));
        }

        [Test]
        public void MeasureImage_CountsMaskedAndNonBackgroundPixels()
        {
            var background = new Color32(49, 77, 121, 255);
            var target = new Color32(200, 200, 200, 255);
            var nearBackground = new Color32(52, 77, 121, 255);
            Color32[] pixels = { background, target, nearBackground, target };
            byte[] mask = { 1, 1, 0, 0 };

            OmniImageEvidence masked = OmniObservationPreconditions.MeasureImage(
                pixels, mask, background, 12);
            OmniImageEvidence unmasked = OmniObservationPreconditions.MeasureImage(
                pixels, null, background, 3);

            Assert.That(masked.hasTargetMask, Is.True);
            Assert.That(masked.totalPixels, Is.EqualTo(4));
            Assert.That(masked.targetPixels, Is.EqualTo(2));
            Assert.That(masked.nonBackgroundPixels, Is.EqualTo(1));
            Assert.That(unmasked.hasTargetMask, Is.False);
            Assert.That(unmasked.targetPixels, Is.EqualTo(4));
            Assert.That(unmasked.nonBackgroundPixels, Is.EqualTo(3));
            Assert.Throws<ArgumentException>(() =>
                OmniObservationPreconditions.MeasureImage(pixels, new byte[3], background, 12));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                OmniObservationPreconditions.MeasureImage(pixels, null, background, 0));
        }

        [Test]
        public void EvaluateImage_EmptyMask_ReturnsForegroundPixelsZero()
        {
            var background = new Color32(0, 0, 0, 255);
            Color32[] pixels = { background, new Color32(255, 0, 0, 255) };
            OmniImageEvidence evidence = OmniObservationPreconditions.MeasureImage(
                pixels, new byte[] { 0, 0 }, background, 12);

            OmniObservationReport report = OmniObservationPreconditions.EvaluateImage(
                Observer, evidence, 1);

            AssertUnavailable(report, OmniObservationReason.ForegroundPixelsZero);
        }

        [Test]
        public void EvaluateImage_UniformBackground_ReturnsBackgroundOnly()
        {
            var background = new Color32(49, 77, 121, 255);
            Color32[] pixels = Enumerable.Repeat(background, 16).ToArray();
            OmniImageEvidence evidence = OmniObservationPreconditions.MeasureImage(
                pixels, null, background, 12);

            OmniObservationReport report = OmniObservationPreconditions.EvaluateImage(
                Observer, evidence, 1);
            OmniObservationReport visible = OmniObservationPreconditions.EvaluateImage(
                Observer,
                new OmniImageEvidence
                {
                    hasTargetMask = true, totalPixels = 16, targetPixels = 64, nonBackgroundPixels = 64,
                },
                64);

            AssertUnavailable(report, OmniObservationReason.BackgroundOnly);
            Assert.That(visible.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void EvaluateControl_Mismatch_ReturnsControlMismatch()
        {
            AssertUnavailable(
                OmniObservationPreconditions.EvaluateControl(Observer, false, "control differs"),
                OmniObservationReason.ControlMismatch);
            Assert.That(
                OmniObservationPreconditions.EvaluateControl(Observer, true, "control ok").Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
        }

        [Test]
        public void Combine_UnavailablePreconditionOverridesMeasurementPass()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.loadedScenePaths = new[] { StageScene, OtherScene };
            OmniObservationReport preconditions = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            OmniObservationReport passed = OmniObservationPreconditions.Combine(
                preconditions, true, "measured ok");
            OmniObservationReport failed = OmniObservationPreconditions.Combine(
                preconditions, false, "measured bad");

            AssertUnavailable(passed, OmniObservationReason.ExtraSceneLoaded);
            AssertUnavailable(failed, OmniObservationReason.ExtraSceneLoaded);
            Assert.That(passed.detail, Does.Contain("measurement=Passed"));
            Assert.That(failed.detail, Does.Contain("measurement=Failed"));
        }

        [TestCase(true, OmniObservationOutcome.Passed)]
        [TestCase(false, OmniObservationOutcome.Failed)]
        public void Combine_ValidPreconditionsKeepMeasurementOutcome(
            bool measurementPassed, OmniObservationOutcome expected)
        {
            OmniObservationReport preconditions = OmniObservationPreconditions.Evaluate(
                Observer, HealthyEnvironment(), StrictRequirements());

            OmniObservationReport combined = OmniObservationPreconditions.Combine(
                preconditions, measurementPassed, "measurement detail");

            Assert.That(combined.Outcome, Is.EqualTo(expected));
            Assert.That(combined.reasons, Is.Empty);
        }

        /// <summary>
        /// 履歴上の空振り合格 (1)〜(8) を偽の環境で再現し、計測が合格でも全て Unavailable になることを固定します。
        /// </summary>
        [TestCaseSource(nameof(HistoricalFalsePasses))]
        public void HistoricalFalsePass_IsUnavailableEvenWhenMeasurementPassed(
            string history, Func<OmniObservationReport> preconditions, OmniObservationReason expected)
        {
            OmniObservationReport combined = OmniObservationPreconditions.Combine(
                preconditions(), true, "the measurement itself passed");

            AssertUnavailable(combined, expected);
            Assert.That(combined.IsPassed, Is.False, history);
        }

        private static IEnumerable<TestCaseData> HistoricalFalsePasses()
        {
            yield return new TestCaseData(
                "1 other scene loaded while capturing",
                (Func<OmniObservationReport>)(() =>
                {
                    OmniObservationEnvironment environment = HealthyEnvironment();
                    environment.loadedScenePaths = new[] { StageScene, OtherScene };
                    return OmniObservationPreconditions.Evaluate(Observer, environment, StrictRequirements());
                }),
                OmniObservationReason.ExtraSceneLoaded).SetName("History1_OtherSceneLoaded");
            yield return new TestCaseData(
                "2 BRG frame did not advance",
                (Func<OmniObservationReport>)(() =>
                {
                    OmniObservationWindowSample begin = ForegroundSample(0, 0);
                    begin.hasBrgSample = true;
                    begin.brgBackendGeneration = 1;
                    begin.brgCullingSequence = 3;
                    return OmniObservationPreconditions.EvaluateWindow(
                        Observer,
                        begin,
                        begin,
                        new OmniObservationWindowRequirements { requireBrgAdvance = true });
                }),
                OmniObservationReason.BrgSequenceDidNotAdvance).SetName("History2_BrgDidNotAdvance");
            yield return new TestCaseData(
                "3 overlay occluded the target",
                (Func<OmniObservationReport>)(() =>
                {
                    OmniObservationEnvironment environment = HealthyEnvironment();
                    environment.omniOverlayExpanded = true;
                    return OmniObservationPreconditions.Evaluate(Observer, environment, StrictRequirements());
                }),
                OmniObservationReason.OccludedByOverlay).SetName("History3_OccludedByOverlay");
            yield return new TestCaseData(
                "3 floating window occluded the measured pixels",
                (Func<OmniObservationReport>)(() => OmniObservationPreconditions.EvaluateRegionOcclusion(
                    Observer,
                    new RectInt(0, 0, 10, 10),
                    new[] { new OmniScreenOccluder("GameView", new RectInt(5, 5, 100, 100)) })),
                OmniObservationReason.OccludedByFloatingWindow).SetName("History3_OccludedByFloatingWindow");
            yield return new TestCaseData(
                "4 zero tests or a test name that does not exist",
                (Func<OmniObservationReport>)(() => OmniObservationPreconditions.ClassifyTestRun(
                    Observer,
                    new OmniTestRunCounts(),
                    new[] { "Omni.A.Tests.DoesNotExistTests" },
                    Array.Empty<OmniTestNode>())),
                OmniObservationReason.ZeroTests).SetName("History4_ZeroTests");
            yield return new TestCaseData(
                "5 only background pixels compared",
                (Func<OmniObservationReport>)(() => OmniObservationPreconditions.EvaluateImage(
                    Observer,
                    new OmniImageEvidence { hasTargetMask = true, totalPixels = 100 },
                    1)),
                OmniObservationReason.ForegroundPixelsZero).SetName("History5_BackgroundOnly");
            yield return new TestCaseData(
                "6 another session was in Play Mode",
                (Func<OmniObservationReport>)(() =>
                {
                    OmniObservationEnvironment environment = HealthyEnvironment();
                    environment.isPlaying = true;
                    return OmniObservationPreconditions.Evaluate(Observer, environment, StrictRequirements());
                }),
                OmniObservationReason.PlayModeActive).SetName("History6_OtherSessionPlaying");
            yield return new TestCaseData(
                "7 the Editor was not in front",
                (Func<OmniObservationReport>)(() =>
                {
                    OmniObservationEnvironment environment = HealthyEnvironment();
                    environment.foreground = OmniForegroundState.Background;
                    return OmniObservationPreconditions.Evaluate(Observer, environment, StrictRequirements());
                }),
                OmniObservationReason.EditorNotForeground).SetName("History7_EditorInBackground");
            yield return new TestCaseData(
                "7 the OS refused to bring the Editor to the front for an external request",
                (Func<OmniObservationReport>)(() =>
                {
                    var window = new OmniExternalInputObservationWindow();
                    window.Record(RefusedForegroundRecord(), ForegroundSample(0, 0));
                    return window.Evaluate(Observer, ForegroundSample(0, 0));
                }),
                OmniObservationReason.EditorNotForeground).SetName("History7_ForegroundRefusedByOs");
            yield return new TestCaseData(
                "8 the control did not match its known answer",
                (Func<OmniObservationReport>)(() =>
                    OmniObservationPreconditions.EvaluateControl(Observer, false, "control")),
                OmniObservationReason.ControlMismatch).SetName("History8_ControlMismatch");
        }

        [Test]
        public void Merge_UnionsReasonsAndRejectsFailedReports()
        {
            OmniObservationReport merged = OmniObservationPreconditions.Merge(
                Observer,
                OmniObservationPreconditions.EvaluateControl(Observer, false, "a"),
                null,
                OmniObservationPreconditions.EvaluateControl(Observer, true, "b"),
                OmniObservationReport.Create(
                    Observer,
                    OmniObservationOutcome.Unavailable,
                    new[] { OmniObservationReason.ForegroundLostDuringObservation },
                    "lost"));
            OmniObservationReport empty = OmniObservationPreconditions.Merge(Observer);

            Assert.That(merged.reasons, Is.EqualTo(new[]
            {
                nameof(OmniObservationReason.ForegroundLostDuringObservation),
                nameof(OmniObservationReason.ControlMismatch),
            }));
            Assert.That(empty.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.Throws<ArgumentException>(() => OmniObservationPreconditions.Merge(
                Observer,
                OmniObservationReport.Create(Observer, OmniObservationOutcome.Failed, null, "x")));
        }

        [Test]
        public void Aggregate_FailedDominatesUnavailableAndEmptyIsUnavailable()
        {
            Assert.That(
                OmniObservationPreconditions.Aggregate(new[]
                {
                    OmniObservationOutcome.Passed, OmniObservationOutcome.Passed,
                }),
                Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(
                OmniObservationPreconditions.Aggregate(new[]
                {
                    OmniObservationOutcome.Passed, OmniObservationOutcome.Unavailable,
                }),
                Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(
                OmniObservationPreconditions.Aggregate(new[]
                {
                    OmniObservationOutcome.Unavailable, OmniObservationOutcome.Failed,
                }),
                Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(
                OmniObservationPreconditions.Aggregate(Array.Empty<OmniObservationOutcome>()),
                Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(
                OmniObservationPreconditions.Aggregate(null),
                Is.EqualTo(OmniObservationOutcome.Unavailable));
        }

        [Test]
        public void Report_JsonRoundTrip_PreservesOutcomeReasonsAndEnvironment()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.loadedScenePaths = new[] { StageScene, OtherScene };
            environment.foreground = OmniForegroundState.Background;
            OmniObservationReport report = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());

            bool parsed = OmniObservationReport.TryFromJson(report.ToJson(), out OmniObservationReport restored);

            Assert.That(parsed, Is.True);
            Assert.That(restored.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(restored.reasons, Is.EqualTo(report.reasons));
            Assert.That(restored.observer, Is.EqualTo(Observer));
            Assert.That(restored.environment.loadedScenePaths, Is.EqualTo(new[] { StageScene, OtherScene }));
            Assert.That(restored.environment.foreground, Is.EqualTo(OmniForegroundState.Background));
            Assert.That(OmniObservationReport.TryFromJson("{\"schemaVersion\":1,\"outcome\":\"Maybe\"}", out _), Is.False);
            Assert.That(OmniObservationReport.TryFromJson("not json", out _), Is.False);
        }

        [Test]
        public void Report_MarkerLine_RoundTripsAndRejectsMalformedLines()
        {
            OmniObservationReport report = OmniObservationReport.Create(
                Observer,
                OmniObservationOutcome.Unavailable,
                new[] { OmniObservationReason.ZeroTests, OmniObservationReason.ExtraSceneLoaded },
                "detail");
            string marker = report.ToMarkerLine();

            Assert.That(marker, Is.EqualTo(
                "omni-observation-outcome=Unavailable; reasons=ExtraSceneLoaded,ZeroTests"));
            Assert.That(
                OmniObservationReport.TryParseMarkerLine(marker, out OmniObservationOutcome outcome, out string[] reasons),
                Is.True);
            Assert.That(outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(reasons, Is.EqualTo(new[] { "ExtraSceneLoaded", "ZeroTests" }));
            Assert.That(OmniObservationReport.TryParseMarkerLine(
                "omni-observation-outcome=Passed; reasons=none\r", out outcome, out reasons), Is.True);
            Assert.That(outcome, Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(reasons, Is.Empty);
            Assert.That(OmniObservationReport.TryParseMarkerLine(
                "omni-observation-outcome=Maybe; reasons=none", out _, out _), Is.False);
            Assert.That(OmniObservationReport.TryParseMarkerLine(
                "omni-observation-outcome=Passed", out _, out _), Is.False);
            Assert.That(OmniObservationReport.TryParseMarkerLine(
                " omni-observation-outcome=Passed; reasons=none", out _, out _), Is.False);
            Assert.That(OmniObservationReport.TryParseMarkerLine(null, out _, out _), Is.False);

            string body = report.PrependMarker("first\nsecond");
            Assert.That(body, Is.EqualTo(marker + "\nfirst\nsecond"));
            OmniObservationReport passed = OmniObservationReport.Create(
                Observer, OmniObservationOutcome.Passed, null, string.Empty);
            Assert.That(passed.PrependMarker(body), Is.EqualTo(
                "omni-observation-outcome=Passed; reasons=none\nfirst\nsecond"));
        }

        [Test]
        public void Report_Create_RejectsPassedWithReasonsAndUnavailableWithoutReasons()
        {
            Assert.Throws<ArgumentException>(() => OmniObservationReport.Create(
                Observer,
                OmniObservationOutcome.Passed,
                new[] { OmniObservationReason.ZeroTests },
                string.Empty));
            Assert.Throws<ArgumentException>(() => OmniObservationReport.Create(
                Observer, OmniObservationOutcome.Unavailable, null, string.Empty));
            Assert.Throws<ArgumentException>(() => OmniObservationReport.Create(
                Observer,
                OmniObservationOutcome.Unavailable,
                Array.Empty<OmniObservationReason>(),
                string.Empty));
            OmniObservationReport duplicate = OmniObservationReport.Create(
                Observer,
                OmniObservationOutcome.Unavailable,
                new[] { OmniObservationReason.ZeroTests, OmniObservationReason.ZeroTests },
                string.Empty);
            Assert.That(duplicate.reasons, Is.EqualTo(new[] { nameof(OmniObservationReason.ZeroTests) }));
        }

        [Test]
        public void Outcome_NumericValuesMatchExitCodes()
        {
            Assert.That((int)OmniObservationOutcome.Passed, Is.EqualTo(0));
            Assert.That((int)OmniObservationOutcome.Failed, Is.EqualTo(1));
            Assert.That((int)OmniObservationOutcome.Unavailable, Is.EqualTo(2));
            var unknown = new OmniObservationReport { outcome = "Maybe" };
            Assert.That(unknown.Outcome, Is.EqualTo(OmniObservationOutcome.Failed),
                "読めない結果は成功側へ倒しません。");
        }

        private const long UnityMainWindow = 0x1001;
        private const long OtherAppWindow = 0x2002;

        private static OmniExternalInputResponse Response(
            bool succeeded, long foreground, bool ownedByUnity = false, long main = UnityMainWindow)
        {
            return new OmniExternalInputResponse
            {
                protocolVersion = 1,
                succeeded = succeeded,
                failure = succeeded ? string.Empty : "Unity main window is not foreground.",
                requestedMainWindowHandle = main,
                foregroundWindowHandle = foreground,
                foregroundOwnedByUnityAtStart = ownedByUnity,
            };
        }

        private static OmniExternalInputCompletionRecord RefusedForegroundRecord()
        {
            return OmniExternalInputBridge.CreateCompletionRecord(
                succeeded: false,
                lostForeground: false,
                Response(false, OtherAppWindow),
                OmniExternalInputKind.KeyDown,
                applicationActive: false,
                lossDescription: "none");
        }

        private static OmniExternalInputCompletionRecord OwnedForegroundRecord()
        {
            return OmniExternalInputBridge.CreateCompletionRecord(
                succeeded: true,
                lostForeground: false,
                Response(true, UnityMainWindow),
                OmniExternalInputKind.KeyDown,
                applicationActive: true,
                lossDescription: "none");
        }

        /// <summary>
        /// 外部ランナーの成否の判定と同じ規則で Unity が前面に無く、完了時も Unity が非アクティブな失敗だけを
        /// 「前面の拒否」にします。Unity 自身の別ウィンドウが前面だった失敗は製品の失敗の可能性があるので含めません。
        /// </summary>
        [TestCase("KeyDown", OtherAppWindow, false, false, true, TestName = "OtherAppInFront_Refused")]
        [TestCase("KeyDown", 0L, false, false, true, TestName = "NoForegroundWindowForKey_Refused")]
        [TestCase("CaptureSceneView", OtherAppWindow, false, false, true, TestName = "CaptureWithOtherAppInFront_Refused")]
        [TestCase("KeyDown", OtherAppWindow, false, true, false, TestName = "UnityStillActive_NotRefused")]
        [TestCase("KeyDown", UnityMainWindow, false, false, false, TestName = "UnityInFrontButFailed_NotRefused")]
        [TestCase("MouseRightDrag", OtherAppWindow, true, false, false, TestName = "RightDragOwnedByUnityProcess_NotRefused")]
        [TestCase("MouseClick", 0L, false, false, false, TestName = "ClickWithoutForegroundWindow_NotRefused")]
        public void CreateCompletionRecord_ForegroundRefusedFollowsRunnerRule(
            string kindName,
            long foreground,
            bool ownedByUnity,
            bool applicationActive,
            bool expectedRefused)
        {
            var kind = (OmniExternalInputKind)Enum.Parse(typeof(OmniExternalInputKind), kindName);
            OmniExternalInputCompletionRecord record =
                OmniExternalInputBridge.CreateCompletionRecord(
                    succeeded: false,
                    lostForeground: false,
                    Response(false, foreground, ownedByUnity),
                    kind,
                    applicationActive,
                    "none");

            Assert.That(record.ForegroundRefused, Is.EqualTo(expectedRefused), record.Detail);
            Assert.That(record.OwnedForeground, Is.False);
            if (expectedRefused)
            {
                Assert.That(record.Detail, Does.Contain("foreground-refused"));
            }
        }

        [Test]
        public void CreateCompletionRecord_TimeoutOrRunnerExceptionIsNotForegroundRefusal()
        {
            OmniExternalInputCompletionRecord timeout =
                OmniExternalInputBridge.CreateCompletionRecord(
                    false, false, null, OmniExternalInputKind.KeyDown, false, "none");
            OmniExternalInputCompletionRecord runnerException =
                OmniExternalInputBridge.CreateCompletionRecord(
                    false, false, Response(false, 0, main: 0), OmniExternalInputKind.KeyDown, false, "none");

            Assert.That(timeout.ForegroundRefused, Is.False);
            Assert.That(timeout.OwnedForeground, Is.False);
            Assert.That(runnerException.ForegroundRefused, Is.False);
        }

        [TestCase("KeyDown", UnityMainWindow, false, true, TestName = "MainWindowInFront_Owned")]
        [TestCase("MouseRightDrag", OtherAppWindow, true, true, TestName = "UnityProcessInFront_Owned")]
        [TestCase("MouseClick", 0L, false, false, TestName = "ClickWithoutForegroundWindow_NotOwned")]
        public void CreateCompletionRecord_OwnedForegroundOnlyForSucceededUnityForeground(
            string kindName, long foreground, bool ownedByUnity, bool expectedOwned)
        {
            var kind = (OmniExternalInputKind)Enum.Parse(typeof(OmniExternalInputKind), kindName);
            OmniExternalInputCompletionRecord record =
                OmniExternalInputBridge.CreateCompletionRecord(
                    true, false, Response(true, foreground, ownedByUnity), kind, true, "none");

            Assert.That(record.OwnedForeground, Is.EqualTo(expectedOwned));
            Assert.That(record.ForegroundRefused, Is.False);
        }

        [Test]
        public void CreateCompletionRecord_LostForegroundKeepsTheTaker()
        {
            OmniExternalInputCompletionRecord record =
                OmniExternalInputBridge.CreateCompletionRecord(
                    false, true, Response(true, UnityMainWindow), OmniExternalInputKind.KeyDown, true,
                    "Player.exe");

            Assert.That(record.LostForeground, Is.True);
            Assert.That(record.OwnedForeground, Is.False, "前面を失った要求は窓の開始点にしません。");
            Assert.That(record.Detail, Does.Contain("Player.exe"));
        }

        /// <summary>
        /// Editor が一度も前面にならなかった実行（OS が前面化を拒否した）は、窓が始まらなくても計測の失敗を
        /// Failed にせず Unavailable（EditorNotForeground）にします。
        /// </summary>
        [Test]
        public void ObservationWindow_NeverForeground_MakesMeasurementFailureUnavailable()
        {
            var window = new OmniExternalInputObservationWindow();
            window.Record(RefusedForegroundRecord(), ForegroundSample(0, 0));

            OmniObservationReport combined = OmniObservationPreconditions.Combine(
                window.Evaluate(Observer, ForegroundSample(0, 0)), false, "F did not focus");

            Assert.That(window.Started, Is.False);
            AssertUnavailable(combined, OmniObservationReason.EditorNotForeground);
            Assert.That(combined.detail, Does.Contain("foreground-refused"));
        }

        [Test]
        public void ObservationWindow_ForegroundLostAfterStart_IsUnavailable()
        {
            var window = new OmniExternalInputObservationWindow();
            window.Record(OwnedForegroundRecord(), ForegroundSample(4, 0));

            OmniObservationReport report = window.Evaluate(Observer, ForegroundSample(5, 0));

            Assert.That(window.Started, Is.True);
            AssertUnavailable(report, OmniObservationReason.ForegroundLostDuringObservation);
        }

        [Test]
        public void ObservationWindow_RequestLostForeground_IsUnavailable()
        {
            var window = new OmniExternalInputObservationWindow();
            window.Record(
                OmniExternalInputBridge.CreateCompletionRecord(
                    false, true, Response(true, UnityMainWindow), OmniExternalInputKind.KeyDown, true,
                    "Player.exe"),
                ForegroundSample(1, 0));

            OmniObservationReport report = window.Evaluate(Observer, ForegroundSample(1, 0));

            AssertUnavailable(report, OmniObservationReason.ForegroundLostDuringObservation);
            Assert.That(report.detail, Does.Contain("Player.exe"));
        }

        /// <summary>前面の前提が保たれた実行と、前面と無関係な失敗では、計測の合否がそのまま残ります。</summary>
        [Test]
        public void ObservationWindow_ForegroundKeptOrUnrelatedFailure_KeepsMeasurementOutcome()
        {
            var kept = new OmniExternalInputObservationWindow();
            kept.Record(OwnedForegroundRecord(), ForegroundSample(2, 0));
            var unrelated = new OmniExternalInputObservationWindow();
            unrelated.Record(
                OmniExternalInputBridge.CreateCompletionRecord(
                    false, false, null, OmniExternalInputKind.KeyDown, false, "none"),
                ForegroundSample(0, 0));

            Assert.That(
                OmniObservationPreconditions.Combine(
                    kept.Evaluate(Observer, ForegroundSample(2, 0)), true, null).Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(
                OmniObservationPreconditions.Combine(
                    kept.Evaluate(Observer, ForegroundSample(2, 0)), false, null).Outcome,
                Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(
                OmniObservationPreconditions.Combine(
                    unrelated.Evaluate(Observer, ForegroundSample(0, 0)), false, null).Outcome,
                Is.EqualTo(OmniObservationOutcome.Failed));
        }

        /// <summary>
        /// 開いた窓は、観測者の callback に記録の呼び出しが無くても、ブリッジの完了を callback より前に受け取ります。
        /// 閉じた窓は受け取りません。
        /// </summary>
        [Test]
        public void ObservationWindow_Begin_ReceivesBridgeCompletionBeforeCallback()
        {
            Assert.That(OmniExternalInputBridge.IsPending, Is.False, "外部入力の要求が保留中です。");
            OmniExternalInputObservationWindow window = OmniExternalInputObservationWindow.Begin();
            OmniExternalInputObservationWindow closed = OmniExternalInputObservationWindow.Begin();
            closed.Close();
            bool? startedInCallback = null;
            try
            {
                OmniExternalInputBridge.CompleteForTesting(
                    (succeeded, _) => startedInCallback = window.Started,
                    Response(true, UnityMainWindow),
                    OmniExternalInputKind.KeyDown);
            }
            finally
            {
                window.Close();
            }

            Assert.That(startedInCallback, Is.True);
            Assert.That(closed.Started, Is.False);
            Assert.That(OmniExternalInputBridge.IsPending, Is.False);
        }

        /// <summary>実 Editor を読むだけで、Scene を開閉しません。</summary>
        [Test]
        public void Reader_Capture_ReportsLoadedScenesFromSceneManager()
        {
            var expected = new List<string>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (scene.isLoaded)
                {
                    expected.Add(string.IsNullOrEmpty(scene.path)
                        ? OmniObservationEnvironmentReader.UntitledScenePath
                        : scene.path);
                }
            }

            OmniObservationEnvironment environment =
                OmniObservationEnvironmentReader.Capture(null, includeOcclusion: false);

            Assert.That(environment.loadedScenePaths, Is.EqualTo(expected));
            Assert.That(environment.hasSceneView, Is.False);
            Assert.That(environment.testRunActive, Is.False);
            Assert.That(environment.refreshPending, Is.False);
            Assert.That(environment.floatingWindowsOverSceneView, Is.Empty);
            Assert.That(environment.foreground, Is.Not.EqualTo(OmniForegroundState.Unknown));
            Assert.That(
                environment.scriptCompilationFailed,
                Is.EqualTo(UnityEditor.EditorUtility.scriptCompilationFailed));
        }

        /// <summary>
        /// Combine は理由の一覧ではなく前提の報告の結果で判定します。前提の報告として読めないもの（Failed、理由を持つ
        /// Passed、既知の理由を持たない Unavailable）は、計測が合格でも成功側へ倒さず Failed です。
        /// </summary>
        [Test]
        public void Combine_UnusablePreconditionReports_FailClosed()
        {
            OmniObservationReport failedWithoutReasons = OmniObservationReport.Create(
                Observer, OmniObservationOutcome.Failed, null, "precondition evaluation failed");
            var passedWithReasons = new OmniObservationReport
            {
                observer = Observer,
                outcome = nameof(OmniObservationOutcome.Passed),
                reasons = new[] { nameof(OmniObservationReason.ZeroTests) },
            };
            var unavailableWithUnknownReason = new OmniObservationReport
            {
                observer = Observer,
                outcome = nameof(OmniObservationOutcome.Unavailable),
                reasons = new[] { "ReasonFromANewerVersion" },
            };

            foreach (OmniObservationReport preconditions in new[]
                     {
                         failedWithoutReasons, passedWithReasons, unavailableWithUnknownReason,
                     })
            {
                OmniObservationReport combined = OmniObservationPreconditions.Combine(
                    preconditions, true, "measured ok");

                Assert.That(
                    combined.Outcome,
                    Is.EqualTo(OmniObservationOutcome.Failed),
                    preconditions.outcome + "/" + string.Join(",", preconditions.reasons));
                Assert.That(combined.detail, Does.Contain("precondition report is not usable"));
            }
        }

        [Test]
        public void Combine_UnavailableWithKnownAndUnknownReasons_StaysUnavailable()
        {
            var preconditions = new OmniObservationReport
            {
                observer = Observer,
                outcome = nameof(OmniObservationOutcome.Unavailable),
                reasons = new[] { nameof(OmniObservationReason.ExtraSceneLoaded), "ReasonFromANewerVersion" },
            };

            AssertUnavailable(
                OmniObservationPreconditions.Combine(preconditions, true, "measured ok"),
                OmniObservationReason.ExtraSceneLoaded);
        }

        [Test]
        public void Merge_RejectsReportsWhoseOutcomeAndReasonsDisagree()
        {
            var unavailableWithUnknownReason = new OmniObservationReport
            {
                observer = Observer,
                outcome = nameof(OmniObservationOutcome.Unavailable),
                reasons = new[] { "ReasonFromANewerVersion" },
            };
            var passedWithReasons = new OmniObservationReport
            {
                observer = Observer,
                outcome = nameof(OmniObservationOutcome.Passed),
                reasons = new[] { nameof(OmniObservationReason.ZeroTests) },
            };

            Assert.Throws<ArgumentException>(() =>
                OmniObservationPreconditions.Merge(Observer, unavailableWithUnknownReason));
            Assert.Throws<ArgumentException>(() =>
                OmniObservationPreconditions.Merge(Observer, passedWithReasons));
        }

        /// <summary>
        /// 後始末（復元）に失敗した観測と、前提を評価できなかった観測は、前提が崩れていても Failed です。
        /// 崩れた前提の理由は併記します。どちらも無ければ Combine と同じです。
        /// </summary>
        [Test]
        public void Conclude_RestoreOrEvaluationFailureIsFailedEvenWhenUnavailable()
        {
            OmniObservationEnvironment environment = HealthyEnvironment();
            environment.loadedScenePaths = new[] { StageScene, OtherScene };
            OmniObservationReport unavailable = OmniObservationPreconditions.Evaluate(
                Observer, environment, StrictRequirements());
            OmniObservationReport healthy = OmniObservationPreconditions.Evaluate(
                Observer, HealthyEnvironment(), StrictRequirements());

            OmniObservationReport restoreFailed = OmniObservationPreconditions.Conclude(
                Observer, unavailable, null, true, "System.InvalidOperationException: restore\n at X");
            OmniObservationReport notEvaluated = OmniObservationPreconditions.Conclude(
                Observer, null, "System.Exception: reader threw", true, null);
            OmniObservationReport kept = OmniObservationPreconditions.Conclude(
                Observer, unavailable, null, false, null);
            OmniObservationReport passed = OmniObservationPreconditions.Conclude(
                Observer, healthy, null, true, null);

            Assert.That(restoreFailed.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(restoreFailed.reasons, Does.Contain(nameof(OmniObservationReason.ExtraSceneLoaded)));
            Assert.That(restoreFailed.detail, Does.Contain("restore failed: System.InvalidOperationException: restore"));
            Assert.That(restoreFailed.detail, Does.Not.Contain(" at X"));
            Assert.That(notEvaluated.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(notEvaluated.detail, Does.Contain("reader threw"));
            AssertUnavailable(kept, OmniObservationReason.ExtraSceneLoaded);
            Assert.That(passed.Outcome, Is.EqualTo(OmniObservationOutcome.Passed));
        }

        /// <summary>
        /// 開始の時点で対象の View の culling がまだ無い（backend を作り直した直後など）場合は、その世代の順番 0 として
        /// 扱います。終了の時点に culling があれば進んでおり、終了にも無ければ進んでいません。
        /// </summary>
        [Test]
        public void EvaluateWindow_BrgSampleMissingAtBegin_CountsFromSequenceZero()
        {
            var requirements = new OmniObservationWindowRequirements { requireBrgAdvance = true };
            OmniObservationWindowSample begin = ForegroundSample(0, 0);
            begin.hasBrgSample = false;
            begin.brgBackendGeneration = 6;
            OmniObservationWindowSample culled = begin;
            culled.hasBrgSample = true;
            culled.brgCullingSequence = 1;
            OmniObservationWindowSample stillMissing = begin;

            Assert.That(
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, culled, requirements).Outcome,
                Is.EqualTo(OmniObservationOutcome.Passed));
            AssertUnavailable(
                OmniObservationPreconditions.EvaluateWindow(Observer, begin, stillMissing, requirements),
                OmniObservationReason.BrgSequenceDidNotAdvance);
        }

        [Test]
        public void ObservationWindow_CountsOnlySucceededCompletions()
        {
            var window = new OmniExternalInputObservationWindow();
            window.Record(RefusedForegroundRecord(), ForegroundSample(0, 0));
            Assert.That(window.SucceededCompletionCount, Is.EqualTo(0));

            window.Record(OwnedForegroundRecord(), ForegroundSample(0, 0));

            Assert.That(window.SucceededCompletionCount, Is.EqualTo(1));
        }

        /// <summary>窓は前面の値を、渡された読み取りから読みます（記録の時点と終了の時点の両方）。</summary>
        [Test]
        public void ObservationWindow_ReadsForegroundFromItsSampler()
        {
            bool active = true;
            var sampler = new OmniObservationSampler(
                (sceneView, includeOcclusion) => default,
                (camera, frames) => new OmniObservationWindowSample { applicationActive = active });
            OmniExternalInputObservationWindow window = OmniExternalInputObservationWindow.Begin(sampler);
            try
            {
                OmniExternalInputBridge.CompleteForTesting(
                    (succeeded, _) => { },
                    Response(true, UnityMainWindow),
                    OmniExternalInputKind.KeyDown);
                active = false;

                AssertUnavailable(
                    window.Evaluate(Observer),
                    OmniObservationReason.ForegroundLostDuringObservation);
            }
            finally
            {
                window.Close();
            }
        }

        [Test]
        public void RenderCounter_CountsOnlyItsCameraAndLeavesNoSubscription()
        {
            var targetObject = new GameObject("OmniObservationRenderCounterTarget");
            var otherObject = new GameObject("OmniObservationRenderCounterOther");
            try
            {
                Camera target = targetObject.AddComponent<Camera>();
                Camera other = otherObject.AddComponent<Camera>();
                OmniObservationRenderCounter counter = OmniObservationRenderCounter.Begin(target);
                Assert.That(counter.IsSubscribed, Is.True);

                counter.Observe(target);
                counter.Observe(other);
                counter.Observe(null);
                counter.Observe(target);
                counter.Close();
                counter.Close();

                Assert.That(counter.Count, Is.EqualTo(2));
                Assert.That(counter.IsSubscribed, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(targetObject);
                UnityEngine.Object.DestroyImmediate(otherObject);
            }
        }

        /// <summary>
        /// mask 付きの compare-sceneview は比較型の観測です。参照（expected）の対象の画素が背景だけ・mask が空の比較は
        /// Unavailable、参照に対象が写っていれば差分率で Passed / Failed です（履歴 (5)）。actual だけが背景になった
        /// （対象が描画されない）比較は、前提の崩れではなく計測の不合格なので Failed です。
        /// </summary>
        [Test]
        public void CompareWithTargetMask_BackgroundOnlyOrEmptyMaskIsUnavailable()
        {
            string directory = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "OmniObservationCompare-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            try
            {
                var background = new Color32(49, 77, 121, 255);
                var target = new Color32(200, 40, 40, 255);
                string blank = WritePng(directory, "blank.png", 8, 8, (x, y) => background);
                string withTarget = WritePng(
                    directory, "target.png", 8, 8, (x, y) => x >= 2 && x < 5 && y >= 2 && y < 5 ? target : background);
                string movedTarget = WritePng(
                    directory, "moved.png", 8, 8, (x, y) => x >= 4 && x < 7 && y >= 4 && y < 7 ? target : background);
                string mask = WritePng(
                    directory, "mask.png", 8, 8,
                    (x, y) => x >= 1 && x < 6 && y >= 1 && y < 6
                        ? new Color32(255, 255, 255, 255)
                        : new Color32(0, 0, 0, 255));
                string emptyMask = WritePng(directory, "empty-mask.png", 8, 8, (x, y) => new Color32(0, 0, 0, 255));

                OmniObservationReport backgroundOnly =
                    OmniSceneViewCapture.CompareWithTargetMask(blank, blank, mask);
                OmniObservationReport noTarget =
                    OmniSceneViewCapture.CompareWithTargetMask(withTarget, withTarget, emptyMask);
                OmniObservationReport same =
                    OmniSceneViewCapture.CompareWithTargetMask(withTarget, withTarget, mask);
                OmniObservationReport different =
                    OmniSceneViewCapture.CompareWithTargetMask(withTarget, movedTarget, mask);
                OmniObservationReport targetVanished =
                    OmniSceneViewCapture.CompareWithTargetMask(withTarget, blank, mask);

                AssertUnavailable(backgroundOnly, OmniObservationReason.BackgroundOnly);
                Assert.That(backgroundOnly.detail, Does.Contain("pass=true"));
                AssertUnavailable(noTarget, OmniObservationReason.ForegroundPixelsZero);
                Assert.That(same.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), same.detail);
                Assert.That(different.Outcome, Is.EqualTo(OmniObservationOutcome.Failed), different.detail);
                Assert.That(different.detail, Does.Contain("pass=false"));
                Assert.That(targetVanished.Outcome, Is.EqualTo(OmniObservationOutcome.Failed), targetVanished.detail);
                Assert.That(targetVanished.reasons, Is.Empty, targetVanished.detail);
                Assert.That(targetVanished.detail, Does.Contain("actualNonBackgroundInMask=0"));
            }
            finally
            {
                System.IO.Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// mask 付きの比較の差分率は mask の中の画素だけで数えます。画像全体に比べて小さな対象が変わっても、
        /// 画像全体の画素数で薄まって合格にはなりません。mask の外の違いは数えません。
        /// </summary>
        [Test]
        public void CompareWithTargetMask_CountsDifferencesOnlyInsideTheMask()
        {
            string directory = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "OmniObservationCompare-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            try
            {
                const int size = 200;
                var background = new Color32(49, 77, 121, 255);
                var target = new Color32(200, 40, 40, 255);
                var recoloured = new Color32(40, 200, 40, 255);
                string expected = WritePng(
                    directory, "small-target.png", size, size,
                    (x, y) => x >= 100 && x < 102 && y >= 100 && y < 102 ? target : background);
                string recolouredTarget = WritePng(
                    directory, "small-recoloured.png", size, size,
                    (x, y) => x >= 100 && x < 102 && y >= 100 && y < 102 ? recoloured : background);
                string changedOutsideMask = WritePng(
                    directory, "small-outside.png", size, size,
                    (x, y) => x >= 100 && x < 102 && y >= 100 && y < 102
                        ? target
                        : x < 50 ? recoloured : background);
                string mask = WritePng(
                    directory, "small-mask.png", size, size,
                    (x, y) => x >= 99 && x < 103 && y >= 99 && y < 103
                        ? new Color32(255, 255, 255, 255)
                        : new Color32(0, 0, 0, 255));

                // 4 画素の変化は画像全体（40000 画素）の 0.01% で、全画素で数えれば合格になる大きさです。
                Assert.That(
                    OmniSceneViewCapture.Compare(expected, recolouredTarget), Does.Contain("pass=true"));
                OmniObservationReport recolouredReport =
                    OmniSceneViewCapture.CompareWithTargetMask(expected, recolouredTarget, mask);
                OmniObservationReport outsideReport =
                    OmniSceneViewCapture.CompareWithTargetMask(expected, changedOutsideMask, mask);

                Assert.That(
                    recolouredReport.Outcome, Is.EqualTo(OmniObservationOutcome.Failed), recolouredReport.detail);
                Assert.That(recolouredReport.detail, Does.Contain("differentPixels=4, maskPixels=16"));
                Assert.That(
                    outsideReport.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), outsideReport.detail);
            }
            finally
            {
                System.IO.Directory.Delete(directory, true);
            }
        }

        [Test]
        public void ResolveBackgroundColour_UsesMostCommonColourOutsideTheMask()
        {
            var background = new Color32(10, 20, 30, 255);
            var target = new Color32(250, 0, 0, 255);
            Color32[] pixels = { target, target, target, background, background };
            byte[] mask = { 1, 1, 1, 0, 0 };

            Color32 resolved = OmniSceneViewCapture.ResolveBackgroundColour(pixels, mask);
            Color32 wholeImage = OmniSceneViewCapture.ResolveBackgroundColour(pixels, new byte[] { 1, 1, 1, 1, 1 });

            Assert.That(resolved, Is.EqualTo(background));
            Assert.That(wholeImage, Is.EqualTo(target));
        }

        /// <summary>
        /// verify-sceneview の連結（区間ごとの合否）は Aggregate で合成します。不合格の区間が 1 つでもあれば Failed、
        /// 区間の外の打ち切りも Failed、全区間が合格なら Passed です。
        /// </summary>
        [Test]
        public void SceneViewVerification_AggregatesSectionOutcomes()
        {
            Assert.That(
                OmniSceneViewVerification.AggregateSections(3, new HashSet<int>(), false),
                Is.EqualTo(OmniObservationOutcome.Passed));
            Assert.That(
                OmniSceneViewVerification.AggregateSections(3, new HashSet<int> { 2 }, false),
                Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(
                OmniSceneViewVerification.AggregateSections(3, new HashSet<int> { 0 }, false),
                Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(
                OmniSceneViewVerification.AggregateSections(3, new HashSet<int>(), true),
                Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(
                OmniSceneViewVerification.AggregateSections(0, new HashSet<int>(), false),
                Is.EqualTo(OmniObservationOutcome.Passed));
        }

        private static OmniInputDeliveryEvidence Delivery(
            int delivered,
            long dropped = 0,
            bool sessionMatched = true,
            bool assemblyReloaded = false,
            bool testRun = false,
            int otherRequests = 0)
        {
            return new OmniInputDeliveryEvidence
            {
                sessionMatched = sessionMatched,
                assemblyReloaded = assemblyReloaded,
                deliveredEventCount = delivered,
                droppedEventCount = dropped,
                testRunDuringSession = testRun,
                otherAutomationRequestsDuringSession = otherRequests,
            };
        }

        [Test]
        public void EvaluateInputDelivery_ZeroEvents_IsUnavailableInputNotDelivered()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(0));

            AssertUnavailable(report, OmniObservationReason.InputNotDelivered);
            Assert.That(
                report.ToMarkerLine(),
                Is.EqualTo("omni-observation-outcome=Unavailable; reasons=InputNotDelivered"));
            Assert.That(report.ExitCode, Is.EqualTo(2));
        }

        [Test]
        public void EvaluateInputDelivery_OneEvent_IsPassed()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(1));

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
            Assert.That(report.reasons, Is.Empty);
        }

        [Test]
        public void EvaluateInputDelivery_DroppedButNoneSince_IsUnavailable()
        {
            // 捨てた記録は到達の証拠にしない。
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(0, dropped: 40));

            AssertUnavailable(report, OmniObservationReason.InputNotDelivered);
            Assert.That(report.detail, Does.Contain("dropped=40"));
        }

        [Test]
        public void EvaluateInputDelivery_AssemblyReloaded_IsInterruptedEvenWithEvents()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(5, assemblyReloaded: true));

            AssertUnavailable(report, OmniObservationReason.AssemblyReloadInterrupted);
            Assert.That(report.GetReasons(), Is.EqualTo(new[] { OmniObservationReason.AssemblyReloadInterrupted }));
        }

        [Test]
        public void EvaluateInputDelivery_SessionLost_IsFailedWithoutReasons()
        {
            // 無効化の証拠が無い喪失を Unavailable に隠さない。
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(0, sessionMatched: false));

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Failed), report.detail);
            Assert.That(report.GetReasons(), Is.Empty);
            Assert.That(report.ExitCode, Is.EqualTo(1));
        }

        [Test]
        public void EvaluateInputDelivery_NegativeCount_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OmniObservationPreconditions.EvaluateInputDelivery(Observer, Delivery(-1)));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OmniObservationPreconditions.EvaluateInputDelivery(Observer, Delivery(0, dropped: -1)));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OmniObservationPreconditions.EvaluateInputDelivery(Observer, Delivery(0, otherRequests: -1)));
        }

        [Test]
        public void EvaluateInputDelivery_TestRunDuringSession_IsUnavailableEvenWithEvents()
        {
            // 実行中のテストは Scene View へ合成イベントを送ることがあり、届いた入力と区別できない。
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(3, testRun: true));

            Assert.That(report.GetReasons(), Is.EqualTo(new[] { OmniObservationReason.TestRunActive }));
            AssertUnavailable(report);
        }

        [Test]
        public void EvaluateInputDelivery_OtherAutomationRequest_IsUnavailableConcurrent()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(3, otherRequests: 1));

            Assert.That(
                report.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.ConcurrentAutomationRequest }));
            AssertUnavailable(report);
        }

        [Test]
        public void EvaluateInputDelivery_ConcurrentAndZeroEvents_ReportsEveryReason()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(0, testRun: true, otherRequests: 2));

            // 理由の並びは追加順ではなく enum の値の順（NormalizeReasons）。InputNotDelivered と
            // ConcurrentAutomationRequest の値の前後は固定しない契約なので、集合と正規化の順だけを確かめる。
            OmniObservationReason[] reasons = report.GetReasons();
            Assert.That(
                reasons,
                Is.EquivalentTo(new[]
                {
                    OmniObservationReason.TestRunActive,
                    OmniObservationReason.ConcurrentAutomationRequest,
                    OmniObservationReason.InputNotDelivered,
                }));
            Assert.That(reasons, Is.Ordered);
            AssertUnavailable(report);
        }

        [Test]
        public void EvaluateInputDelivery_SessionLostWithTestRun_StaysFailed()
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateInputDelivery(
                Observer, Delivery(0, sessionMatched: false, testRun: true, otherRequests: 1));

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(report.GetReasons(), Is.Empty);
        }

        [Test]
        public void InputDeliveryReasons_AreAppendedWithoutChangingExistingValues()
        {
            // 追加順は他の理由の追加と前後し得るので、位置は固定せず、既存の値と名前の往復だけを確かめる。
            Assert.That((int)OmniObservationReason.ExtraSceneLoaded, Is.EqualTo(0));
            Assert.That((int)OmniObservationReason.AssemblyReloadInterrupted, Is.EqualTo(26));
            Assert.That(
                (int)OmniObservationReason.InputNotDelivered,
                Is.GreaterThan((int)OmniObservationReason.AssemblyReloadInterrupted));
            Assert.That(
                (int)OmniObservationReason.ConcurrentAutomationRequest,
                Is.GreaterThan((int)OmniObservationReason.AssemblyReloadInterrupted));

            OmniObservationReport report = OmniObservationReport.Create(
                Observer,
                OmniObservationOutcome.Unavailable,
                new[]
                {
                    OmniObservationReason.InputNotDelivered,
                    OmniObservationReason.ConcurrentAutomationRequest,
                },
                string.Empty);
            Assert.That(OmniObservationReport.TryFromJson(report.ToJson(), out OmniObservationReport roundTripped), Is.True);
            Assert.That(roundTripped.GetReasons(), Is.EqualTo(report.GetReasons()));
            Assert.That(
                OmniObservationReport.TryParseMarkerLine(
                    report.ToMarkerLine(), out OmniObservationOutcome outcome, out string[] reasons),
                Is.True);
            Assert.That(outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(reasons, Is.EquivalentTo(new[] { "InputNotDelivered", "ConcurrentAutomationRequest" }));
        }

        private static string WritePng(
            string directory, string fileName, int width, int height, Func<int, int, Color32> colour)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                var pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        pixels[(y * width) + x] = colour(x, y);
                    }
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                string path = System.IO.Path.Combine(directory, fileName);
                System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
                return path;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}
