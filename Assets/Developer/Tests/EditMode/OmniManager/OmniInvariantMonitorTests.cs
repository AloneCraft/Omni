using NUnit.Framework;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.State;
using Omni.Localization;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniInvariantMonitor"/>の回帰テストです。
    /// </summary>
    /// <remarks>
    /// この監視機構の存在理由は「RMBドラッグ中だけ症状が出て、マウスを離すと消えて二度と
    /// 再現しない」種類の不具合を捕まえることなので、<b>ラッチが確実に効くこと</b>と、
    /// <b>意図的に緩む区間で誤検出しないこと</b>が最重要の検証対象です。
    /// </remarks>
    [TestFixture]
    public sealed class OmniInvariantMonitorTests
    {
        private string m_PreviousLocale;
        private bool m_PreviousLogInvariantViolations;

        [SetUp]
        public void SetUp()
        {
            // Detailの文言はTr()経由でロケール依存になったため、実行環境のEditor言語に
            // 関わらず結果が安定するよう、テスト中は明示的に英語へ固定します。
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");
            m_PreviousLogInvariantViolations =
                OmniEditorSettings.instance.LogInvariantViolations;
            OmniEditorSettings.instance.LogInvariantViolations = true;
            OmniInvariantMonitor.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            // 記録は静的なので、次のテストへ持ち越さないよう必ず消します。
            OmniInvariantMonitor.Clear();
            OmniEditorSettings.instance.LogInvariantViolations =
                m_PreviousLogInvariantViolations;
            OmniL10n.SetLocale(m_PreviousLocale);
        }

        /// <summary>
        /// OmniのOrbit／Panではアンカーまでの距離を旋回半径に使い、遠方天体の周りの正当な移動を破れにしないことを固定します。
        /// </summary>
        /// <remarks>
        /// UB-006: 自己中心Radialでは物理Pivotが視点の約1m手前にあり、上界が8mになっていた。
        /// Mars（約1e7m先）の周りをAlt+左ドラッグでOrbitするだけで「Move within bound」が20回記録された。
        /// </remarks>
        [Test]
        public void ResolveCameraMoveOrbitRadius()
        {
            var frameState = new OmniInvariantViewFrameState();
            Assert.That(Omni.Logical.Scalar.TryFromFloat(1f, out Omni.Logical.Scalar pivotRadius), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(1.0e7f, out Omni.Logical.Scalar anchorRadius), Is.True);
            {
                // ジェスチャー通知が無いフレームはPivotまでの距離をそのまま使う
                Omni.Logical.Scalar radius =
                    OmniInvariantMonitor.ResolveCameraMoveOrbitRadius(pivotRadius, frameState);
                Assert.That(radius == pivotRadius, Is.True);
            }
            {
                // Omni Orbit／Panのフレームはアンカー距離を使い、1.5e6mの旋回移動を破れにしない
                frameState.GestureAnchorRadiusSincePreviousFrame = anchorRadius;
                frameState.HasGestureAnchorRadiusSincePreviousFrame = true;
                Omni.Logical.Scalar radius =
                    OmniInvariantMonitor.ResolveCameraMoveOrbitRadius(pivotRadius, frameState);
                Assert.That(radius == anchorRadius, Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromFloat(1.5e6f, out Omni.Logical.Scalar moved), Is.True);
                Assert.That(OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                    moved, radius, Omni.Logical.Scalar.One).Ok, Is.True);
            }
            {
                // アンカー距離の8倍を超える跳躍（テレポート）は引き続き破れとして検出する
                Assert.That(Omni.Logical.Scalar.TryFromFloat(1.0e9f, out Omni.Logical.Scalar teleport), Is.True);
                Assert.That(OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                    teleport, anchorRadius, Omni.Logical.Scalar.One).Ok, Is.False);
            }
        }

        /// <summary>
        /// 画面外（カメラ背後）の対象を選んだだけで「Selection outline presented」の破れを出さないことを固定します。
        /// </summary>
        /// <remarks>
        /// UB-003: Galaxyを開いた直後にHierarchyでEarthを選ぶと、Earthはカメラ背後にあり輪郭が0本になる。
        /// これを破れとして警告すると、通常操作でConsole／ステータスバーに黄色警告が出ていた。
        /// </remarks>
        [Test]
        public void NotifySelectionOutlinePresented_UnprojectableTargetIsSkipped()
        {
            var target = new GameObject("OutlineTarget");
            try
            {
                {
                    // 対象全体が投影できない（カメラ背後）場合は、0本が正しい結果なのでSkipにする
                    OmniInvariantMonitor.NotifySelectionOutlinePresented(
                        target, 0, highDensity: false, targetProjectable: false);
                    Assert.That(OmniInvariantMonitor.TryGetLastResult(
                        OmniInvariantId.SelectionOutlinePresented, out OmniInvariantResult skipped), Is.True);
                    Assert.That(skipped.Ok, Is.True);
                    Assert.That(skipped.Skipped, Is.True);
                    Assert.That(OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.SelectionOutlinePresented, out _), Is.False);
                }
                {
                    // 同じ対象が投影可能になっても0本なら、Skip状態の重複抑止に隠さず破れとして記録する
                    OmniInvariantMonitor.NotifySelectionOutlinePresented(
                        target, 0, highDensity: false, targetProjectable: true);
                    Assert.That(OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.SelectionOutlinePresented, out _), Is.True);
                }
                {
                    // 線分が描けた場合は、投影可否に関わらず成功として記録する
                    OmniInvariantMonitor.NotifySelectionOutlinePresented(
                        target, 12, highDensity: false, targetProjectable: true);
                    Assert.That(OmniInvariantMonitor.TryGetLastResult(
                        OmniInvariantId.SelectionOutlinePresented, out OmniInvariantResult passed), Is.True);
                    Assert.That(passed.Ok, Is.True);
                    Assert.That(passed.Skipped, Is.False);
                }
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void ViewFrameHistory_IsolatedBySceneViewAndResetBySceneGeneration()
        {
            OmniInvariantViewFrameHistory history = new();
            EntityId firstViewId = EntityId.FromULong(101UL);
            EntityId secondViewId = EntityId.FromULong(202UL);
            OmniInvariantViewFrameState first = history.GetOrCreate(firstViewId, 11UL);
            first.HasPreviousFrame = true;
            first.HasPreviousPivotWritePath = true;
            first.InputSincePreviousFrame = true;
            first.Dragging = true;
            first.FocusFrameAppliedSincePreviousFrame = true;
            first.CameraConvergence.Begin(OmniInvariantCameraConvergenceKind.Focus);
            first.ApproachFrameAppliedSincePreviousFrame = true;
            first.PreviousNativeViewportInputRevision = 99UL;
            first.HasPreviousNativeViewportInputRevision = true;

            OmniInvariantViewFrameState same = history.GetOrCreate(firstViewId, 11UL);
            Assert.That(same, Is.SameAs(first));
            Assert.That(same.HasPreviousFrame, Is.True);
            Assert.That(same.InputSincePreviousFrame, Is.True);

            OmniInvariantViewFrameState otherView = history.GetOrCreate(secondViewId, 11UL);
            Assert.That(otherView, Is.Not.SameAs(first));
            Assert.That(otherView.HasPreviousFrame, Is.False,
                "別Scene Viewの初回Repaintへ他Viewの比較基準を流用してはいけません。");
            Assert.That(first.HasPreviousFrame, Is.True,
                "別Scene Viewの追加で既存Viewの履歴を破棄してはいけません。");

            OmniInvariantViewFrameState nextScene = history.GetOrCreate(firstViewId, 12UL);
            Assert.That(nextScene, Is.SameAs(first));
            Assert.That(nextScene.HasPreviousFrame, Is.False);
            Assert.That(nextScene.HasPreviousPivotWritePath, Is.False);
            Assert.That(nextScene.InputSincePreviousFrame, Is.False);
            Assert.That(nextScene.Dragging, Is.False);
            Assert.That(nextScene.FocusFrameAppliedSincePreviousFrame, Is.False);
            Assert.That(
                nextScene.CameraConvergence.Kind,
                Is.EqualTo(OmniInvariantCameraConvergenceKind.Lifecycle));
            Assert.That(nextScene.ApproachFrameAppliedSincePreviousFrame, Is.False);
            Assert.That(nextScene.HasPreviousNativeViewportInputRevision, Is.False);
            Assert.That(nextScene.SceneHandle, Is.EqualTo(12UL));

            nextScene.HasPreviousFrame = true;
            nextScene.ResetFrameHistory(beginLifecycleConvergence: false);
            Assert.That(nextScene.HasPreviousFrame, Is.False);
            Assert.That(nextScene.CameraConvergence.Active, Is.False,
                "fixture等の明示的なカメラ置換は比較基準だけを破棄し、" +
                "Scene生成時のLifecycle収束へ偽装してはいけません。");
        }

        [Test]
        public void NativeInputRevision_OnlyAdvancesAfterEstablishedBaseline()
        {
            Assert.That(
                OmniInvariantMonitor.HasNativeInputRevisionAdvancedForTesting(
                    false, 0UL, 1UL),
                Is.False,
                "初回Repaintには比較基準が無いため、入力済みという推測をしてはいけません。");
            Assert.That(
                OmniInvariantMonitor.HasNativeInputRevisionAdvancedForTesting(
                    true, 7UL, 7UL),
                Is.False);
            Assert.That(
                OmniInvariantMonitor.HasNativeInputRevisionAdvancedForTesting(
                    true, 7UL, 8UL),
                Is.True,
                "GUI EventがUsedへ変わっても正本の単調revisionで入力を復元してください。");
        }

        [Test]
        public void CameraConvergence_RequiresTwoStableSamplesAndFailsAtHardLimit()
        {
            OmniInvariantCameraConvergenceState convergence = new();
            convergence.Begin(OmniInvariantCameraConvergenceKind.Focus);

            Assert.That(
                convergence.Observe(false, false),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling),
                "比較基準を持たない最初のRepaintは収束回数へ数えてはいけません。");
            Assert.That(convergence.ObservedRepaints, Is.Zero);
            Assert.That(
                convergence.Observe(true, true),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling),
                "1回だけ安定しても、次フレームで再び動く可能性があります。");
            Assert.That(
                convergence.Observe(true, true),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settled));
            Assert.That(convergence.Active, Is.False);

            convergence.Begin(OmniInvariantCameraConvergenceKind.Lifecycle);
            for (int i = 1; i < OmniInvariantCameraConvergenceState.MaximumObservedRepaints; i++)
            {
                Assert.That(
                    convergence.Observe(true, false),
                    Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling));
            }

            Assert.That(
                convergence.Observe(true, false),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.TimedOut));
            Assert.That(convergence.Active, Is.False,
                "収束しない状態を無期限に免除してはいけません。");
            Assert.That(
                convergence.TimedOutKind,
                Is.EqualTo(OmniInvariantCameraConvergenceKind.Lifecycle));
        }

        [Test]
        public void CameraConvergence_GizmoAnimationSettlesAfterRotationStopsAndFailsAfterTimeLimit()
        {
            //UB-010。軸ギズモのクリックで始まるUnity標準の姿勢アニメーション（約0.5秒、約37 Repaint）の間は、
            //10 Repaintを超えても時間内ならSettlingのままで、止まったらSettledになる。
            OmniInvariantCameraConvergenceState convergence = new();
            convergence.Begin(OmniInvariantCameraConvergenceKind.GizmoAnimation, 100.0);
            for (int i = 1; i <= 40; i++)
            {
                Assert.That(
                    convergence.Observe(true, false, 100.0 + i * 0.015),
                    Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling),
                    "repaint " + i);
            }

            Assert.That(
                convergence.Observe(true, true, 100.70),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling));
            Assert.That(
                convergence.Observe(true, true, 100.72),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settled));
            Assert.That(convergence.Active, Is.False);

            //上限の時間を超えて動き続けるなら、無期限に免除せずTimedOutにする。
            convergence.Begin(OmniInvariantCameraConvergenceKind.GizmoAnimation, 200.0);
            Assert.That(
                convergence.Observe(true, false, 200.0 +
                    OmniInvariantCameraConvergenceState.GizmoAnimationMaximumSettlingSeconds + 0.01),
                Is.EqualTo(OmniInvariantCameraConvergenceStatus.TimedOut));
            Assert.That(
                convergence.TimedOutKind,
                Is.EqualTo(OmniInvariantCameraConvergenceKind.GizmoAnimation));

            //時刻が進まなくても、回数の上限で必ず終わる。
            convergence.Begin(OmniInvariantCameraConvergenceKind.GizmoAnimation, 300.0);
            OmniInvariantCameraConvergenceStatus status = OmniInvariantCameraConvergenceStatus.Settling;
            int observed = 0;
            while (status == OmniInvariantCameraConvergenceStatus.Settling && observed < 100000)
            {
                status = convergence.Observe(true, false, 300.0);
                observed++;
            }

            Assert.That(status, Is.EqualTo(OmniInvariantCameraConvergenceStatus.TimedOut));
            Assert.That(
                observed,
                Is.EqualTo(OmniInvariantCameraConvergenceState.FocusMaximumObservedRepaints));
        }

        [Test]
        public void CameraConvergenceGate_GizmoAnimationSkipsWhileSettlingAndFailsWithSecondsOnTimeout()
        {
            OmniInvariantResult settling = OmniInvariantMonitor.EvaluateCameraConvergenceGateForTesting(
                OmniInvariantCameraConvergenceStatus.Settling,
                OmniInvariantCameraConvergenceKind.GizmoAnimation);
            Assert.That(settling.Skipped, Is.True);

            OmniInvariantResult timedOut = OmniInvariantMonitor.EvaluateCameraConvergenceGateForTesting(
                OmniInvariantCameraConvergenceStatus.TimedOut,
                OmniInvariantCameraConvergenceKind.GizmoAnimation);
            Assert.That(timedOut.Ok, Is.False);
            StringAssert.Contains("seconds", timedOut.Detail);
            StringAssert.DoesNotContain("Repaints", timedOut.Detail);
        }

        [Test]
        public void CameraConvergence_FocusKeepsSettlingForAnimationDurationAndFailsAfterTimeLimit()
        {
            OmniInvariantCameraConvergenceState convergence = new();
            {
                //UB-041。Unity標準の補間（実機で約0.5秒・約37 Repaint）の間は、10 Repaintを超えても時間内ならSettlingのままのテスト
                convergence.Begin(OmniInvariantCameraConvergenceKind.Focus, 100.0);
                for (int i = 1; i <= 40; i++)
                {
                    Assert.That(
                        convergence.Observe(true, false, 100.0 + i * 0.015),
                        Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling),
                        "repaint " + i);
                }

                Assert.That(
                    convergence.Observe(true, true, 100.70),
                    Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling));
                Assert.That(
                    convergence.Observe(true, true, 100.72),
                    Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settled));
            }
            {
                //時間の上限を超えても動き続けるならTimedOutにし、無期限に免除しないテスト
                convergence.Begin(OmniInvariantCameraConvergenceKind.Focus, 200.0);
                Assert.That(
                    convergence.Observe(true, false, 200.5),
                    Is.EqualTo(OmniInvariantCameraConvergenceStatus.Settling));
                Assert.That(
                    convergence.Observe(
                        true, false,
                        200.0 + OmniInvariantCameraConvergenceState.FocusMaximumSettlingSeconds + 0.01),
                    Is.EqualTo(OmniInvariantCameraConvergenceStatus.TimedOut));
                Assert.That(
                    convergence.TimedOutKind,
                    Is.EqualTo(OmniInvariantCameraConvergenceKind.Focus));
            }
            {
                //時刻が進まない場合も回数の上限で必ず終わるテスト
                convergence.Begin(OmniInvariantCameraConvergenceKind.Focus, 300.0);
                OmniInvariantCameraConvergenceStatus status = OmniInvariantCameraConvergenceStatus.Settling;
                int observed = 0;
                while (status == OmniInvariantCameraConvergenceStatus.Settling && observed < 100000)
                {
                    status = convergence.Observe(true, false, 300.0);
                    observed++;
                }

                Assert.That(status, Is.EqualTo(OmniInvariantCameraConvergenceStatus.TimedOut));
                Assert.That(
                    observed,
                    Is.EqualTo(OmniInvariantCameraConvergenceState.FocusMaximumObservedRepaints));
            }
        }

        [Test]
        public void CameraConvergenceGate_SettlesWithoutHidingTimeout()
        {
            OmniInvariantResult settling =
                OmniInvariantMonitor.EvaluateCameraConvergenceGateForTesting(
                    OmniInvariantCameraConvergenceStatus.Settling,
                    OmniInvariantCameraConvergenceKind.Focus);
            Assert.That(settling.Ok, Is.True);
            Assert.That(settling.Skipped, Is.True);

            OmniInvariantResult timedOut =
                OmniInvariantMonitor.EvaluateCameraConvergenceGateForTesting(
                    OmniInvariantCameraConvergenceStatus.TimedOut,
                    OmniInvariantCameraConvergenceKind.Focus);
            Assert.That(timedOut.Ok, Is.False,
                "上限後もSkipすると本物のカメラ振動を永久に隠してしまいます。");
            //UB-041。Focusは経過時間で打ち切るので、説明は時間の上限を示すテスト
            Assert.That(timedOut.Detail, Does.Contain("seconds"));

            OmniInvariantResult lifecycleTimedOut =
                OmniInvariantMonitor.EvaluateCameraConvergenceGateForTesting(
                    OmniInvariantCameraConvergenceStatus.TimedOut,
                    OmniInvariantCameraConvergenceKind.Lifecycle);
            Assert.That(lifecycleTimedOut.Ok, Is.False);
            Assert.That(lifecycleTimedOut.Detail, Does.Contain("10 Repaints"));

            OmniInvariantResult inactive =
                OmniInvariantMonitor.EvaluateCameraConvergenceGateForTesting(
                    OmniInvariantCameraConvergenceStatus.Inactive,
                    OmniInvariantCameraConvergenceKind.None);
            Assert.That(inactive.Ok, Is.True);
            Assert.That(inactive.Skipped, Is.False);
        }

        [Test]
        public void CameraConvergenceOwnership_LifecycleYieldsToInputButFocusKeepsApplyFrame()
        {
            Assert.That(
                OmniInvariantMonitor.ShouldCancelCameraConvergenceForTesting(
                    OmniInvariantCameraConvergenceKind.Lifecycle,
                    focusFrameApplied: false,
                    inputSincePreviousFrame: true,
                    nativeInputRevisionAdvanced: false,
                    flying: false,
                    approachFrameApplied: false),
                Is.True,
                "初回revision基準の前でも、実Eventを受けたLifecycle初期化は所有権を手放します。");
            Assert.That(
                OmniInvariantMonitor.ShouldCancelCameraConvergenceForTesting(
                    OmniInvariantCameraConvergenceKind.Focus,
                    focusFrameApplied: true,
                    inputSincePreviousFrame: true,
                    nativeInputRevisionAdvanced: true,
                    flying: false,
                    approachFrameApplied: false),
                Is.False,
                "Fを適用した同じ入力フレームでFocus収束を自分自身が取り消してはいけません。");
            Assert.That(
                OmniInvariantMonitor.ShouldCancelCameraConvergenceForTesting(
                    OmniInvariantCameraConvergenceKind.Focus,
                    focusFrameApplied: false,
                    inputSincePreviousFrame: false,
                    nativeInputRevisionAdvanced: true,
                    flying: false,
                    approachFrameApplied: false),
                Is.True,
                "F後に別の実入力が始まったらFocus収束は所有権を手放します。");
        }

        [Test]
        public void Record_FirstViolation_DefersConsoleLogOutsideCurrentGuiEvent()
        {
            int synchronousWarnings = 0;
            void CountWarning(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition.Contains("Detected an invariant violation"))
                {
                    synchronousWarnings++;
                }
            }

            Application.logMessageReceived += CountWarning;
            try
            {
                OmniInvariantMonitor.Record(
                    OmniInvariantId.CameraMoveBounded,
                    OmniInvariantResult.Fail("intentional test violation"),
                    "test context");

                Assert.That(
                    synchronousWarnings, Is.Zero,
                    "Repaint/OnGUI中の同期ConsoleログはScene View IMGUIへ再入します。");
                Assert.That(
                    OmniInvariantMonitor.PendingViolationLogCountForTesting,
                    Is.EqualTo(1),
                    "初回違反の診断は捨てず、delayCallへ1件だけ退避してください。");
            }
            finally
            {
                Application.logMessageReceived -= CountWarning;
                OmniInvariantMonitor.CancelDeferredViolationLogsForTesting();
            }
        }

        [Test]
        public void Record()
        {
            {
                //破れていない結果は何もラッチしないことのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.PivotMirror, OmniInvariantResult.Pass(), "ctx");

                Assert.That(OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(0));
                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.PivotMirror, out OmniInvariantViolation _),
                    Is.False);
            }
            {
                //スキップは破れとして数えないことのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.PivotMirror, OmniInvariantResult.Skip("飛行中"), "ctx");

                Assert.That(
                    OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(0),
                    "意図的に緩む区間（飛行中など）を破れとして数えてはいけません。");
                Assert.That(
                    OmniInvariantMonitor.TryGetLastResult(
                        OmniInvariantId.PivotMirror, out OmniInvariantResult skipped),
                    Is.True);
                Assert.That(skipped.Skipped, Is.True);
                Assert.That(skipped.Ok, Is.True);
            }
            {
                //初回の破れで全状態がラッチされることのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter,
                    OmniInvariantResult.Fail("初回の内訳"), "初回のコンテキスト");

                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.EyeEqualsWarpCenter, out OmniInvariantViolation first),
                    Is.True);
                Assert.That(first.Count, Is.EqualTo(1));
                Assert.That(first.FirstDetail, Is.EqualTo("初回の内訳"));
                Assert.That(first.FirstContext, Is.EqualTo("初回のコンテキスト"));
            }
            {
                //2回目以降は件数だけ増え、初回のスナップショットが上書きされないことのテスト
                //（一瞬だけ出た症状の証拠を、後続フレームで失わないための回帰テスト）
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter,
                    OmniInvariantResult.Fail("2回目の内訳"), "2回目のコンテキスト");
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter,
                    OmniInvariantResult.Fail("3回目の内訳"), "3回目のコンテキスト");

                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.EyeEqualsWarpCenter, out OmniInvariantViolation latched),
                    Is.True);
                Assert.That(latched.Count, Is.EqualTo(3));
                Assert.That(
                    latched.FirstDetail, Is.EqualTo("初回の内訳"),
                    "初回のスナップショットは後続の破れで上書きされてはいけません。");
                Assert.That(latched.FirstContext, Is.EqualTo("初回のコンテキスト"));
            }
            {
                //破れたあとに一度OKになっても、ラッチは消えないことのテスト
                OmniInvariantMonitor.Record(
                    OmniInvariantId.EyeEqualsWarpCenter, OmniInvariantResult.Pass(), "ctx");

                Assert.That(
                    OmniInvariantMonitor.TryGetViolation(
                        OmniInvariantId.EyeEqualsWarpCenter, out OmniInvariantViolation kept),
                    Is.True,
                    "マウスを離して症状が消えても、記録は残らなければ意味がありません。");
                Assert.That(kept.Count, Is.EqualTo(3));
            }
        }

        [Test]
        public void Clear()
        {
            OmniInvariantMonitor.Record(
                OmniInvariantId.CameraDistanceClamped, OmniInvariantResult.Fail("破れ"), "ctx");
            Assert.That(OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(1));

            OmniInvariantMonitor.Clear();

            Assert.That(OmniInvariantMonitor.ViolationKindCount, Is.EqualTo(0));
            Assert.That(
                OmniInvariantMonitor.TryGetViolation(
                    OmniInvariantId.CameraDistanceClamped, out OmniInvariantViolation _),
                Is.False);
            Assert.That(
                OmniInvariantMonitor.TryGetLastResult(
                    OmniInvariantId.CameraDistanceClamped, out OmniInvariantResult _),
                Is.False);
        }

        [Test]
        public void EvaluateCullingBoundsFollow()
        {
            {
                //上書きしていないときは、中心がVector3.zeroでも破れとしないことのテスト。
                //TryGetProxyDiagnosticsは上書きなしのとき中心に必ずVector3.zeroを詰めるため、
                //BoundsOverriddenを先に見ないと原点が巨大なズレとして誤検出される。
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    false, Vector3.zero, new Vector3(1.0e7f, 0.0f, 0.0f), "遠方の対象");

                Assert.That(
                    result.Ok, Is.True,
                    "上書きしていないBoundsのVector3.zeroを、巨大なズレとして誤検出してはいけません。");
            }
            {
                //上書き中で中心がカメラに追従していれば破れないことのテスト
                var camera = new Vector3(1000.0f, -2000.0f, 3000.0f);
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    true, camera, camera, "追従できている対象");

                Assert.That(result.Ok, Is.True);
            }
            {
                //2mのヒステリシス相当のズレは許容することのテスト
                var camera = new Vector3(1000.0f, 0.0f, 0.0f);
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    true, camera + new Vector3(2.0f, 0.0f, 0.0f), camera, "ヒステリシス内の対象");

                Assert.That(
                    result.Ok, Is.True,
                    "LogicalRenderProxyRegistryは2m以内ではBoundsを書き直さないため、" +
                    "その範囲のズレは正常です。");
            }
            {
                //実機で観測した規模（1.492E+07m）のズレは破れとして検出することのテスト
                var camera = new Vector3(0.0f, 0.0f, 0.0f);
                OmniInvariantResult result = OmniInvariantMonitor.EvaluateCullingBoundsFollow(
                    true, new Vector3(1.492e7f, 0.0f, 0.0f), camera, "ズレている対象");

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Skipped, Is.False);
                Assert.That(result.Detail, Does.Contain("ズレている対象"));
            }
        }

        [Test]
        public void EvaluatePivotMirrorValues()
        {
            {
                //一致していれば破れないことのテスト
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    Position("1234.5", "-67", "890"), new Vector3(1234.5f, -67.0f, 890.0f));

                Assert.That(result.Ok, Is.True);
            }
            {
                //ズレていれば破れとして検出することのテスト
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    Position("1e6", "0", "0"), Vector3.zero);

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("off by"));
            }
            {
                //原点ピン留め経路の期待値（ゼロ）に対して、pivotが原点にいなければ
                //破れとして検出することのテスト。「ピン留めのつもりなのにpivotが原点にない」は
                //Unity純正との綱引きが起きている状態そのもので、Pan入力が永久に失われる
                //不具合（9cb90ba）はまさにその状態だった
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    Omni.Logical.Position3.Zero, new Vector3(5.0f, 0.0f, 0.0f));

                Assert.That(result.Ok, Is.False);
            }
            {
                //floatの量子化そのものは破れにしないことのテスト。
                //1e11mではfloatの刻み幅が約1.2e4mあるため、固定1mの許容では
                //「書き込みは忠実なのに破れとして報告される」ことになる（Phase EのI7）
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    Position("1e11", "0", "0"), new Vector3(1.0e11f, 0.0f, 0.0f));

                Assert.That(result.Ok, Is.True);
            }
            {
                //同じ大きさでも、floatの刻み幅を大きく超えるズレは検出することのテスト。
                //許容を緩めた結果として検出力が失われていないことの確認
                OmniInvariantResult result = OmniInvariantMonitor.EvaluatePivotMirrorValues(
                    Position("1e11", "0", "0"),
                    new Vector3(1.00001e11f, 0.0f, 0.0f));

                Assert.That(result.Ok, Is.False);
            }
        }

        [Test]
        public void EvaluateCameraDistanceValue()
        {
            {
                //上限内なら破れないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraDistanceValue(1000.0f, 250000.0f);

                Assert.That(result.Ok, Is.True);
            }
            {
                //実機で観測した規模（9.9e8）は破れとして検出することのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraDistanceValue(9.9e8f, 250000.0f);

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("exceeds the limit"));
            }
            {
                //非有限も破れとして検出することのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraDistanceValue(float.NaN, 250000.0f);

                Assert.That(result.Ok, Is.False);
            }
        }

        [Test]
        public void EvaluateInputlessStabilityValues()
        {
            {
                //入力が無く、位置も回転も動いていなければ破れないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateInputlessStabilityValues(0.0f, Scalar("0"));

                Assert.That(result.Ok, Is.True);
            }
            {
                //入力が無いのに論理カメラ位置が動いたら破れとして検出することのテスト。
                //実機で観測された「1.2e7m規模でfloatのulpが約1mになり、回転しただけで
                //正本が押し出される」不具合の直接の検出条件。
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateInputlessStabilityValues(0.0f, Scalar("1"));

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("with no input"));
            }
            {
                //入力が無いのに回転が変わったら破れとして検出することのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateInputlessStabilityValues(1.0f, Scalar("0"));

                Assert.That(result.Ok, Is.False);
            }
            {
                //距離が負なら破れとして検出することのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateInputlessStabilityValues(0.0f, Scalar("-1"));

                Assert.That(result.Ok, Is.False);
            }
        }

        [Test]
        public void EvaluateCameraMoveBoundedValues()
        {
            {
                //旋回半径に対して妥当な移動量は破れないことのテスト（180度反転でも2倍）
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        Scalar("2000"), Scalar("1000"), Scalar("1000"));

                Assert.That(result.Ok, Is.True);
            }
            {
                //上界を桁で超える移動＝テレポートを検出することのテスト。
                //実機の報告値（安全域250,000mからの原点ピン留め）に相当する。
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        Scalar("250000"), Scalar("1000"), Scalar("1000"));

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("in one frame"));
            }
            {
                //判定がスケールに依らないことのテスト。半径を1000倍すれば
                //同じ比の移動量は同じく許容されなければならない。
                OmniInvariantResult small =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        Scalar("2"), Scalar("1"), Scalar("1"));
                OmniInvariantResult large =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        Scalar("2e6"), Scalar("1e6"), Scalar("1e6"));

                Assert.That(small.Ok, Is.True);
                Assert.That(large.Ok, Is.True);
            }
            {
                //旋回半径が0でも下限で守られ、微小な移動で誤検出しないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        Scalar("0.5"), Scalar("0"), Scalar("0"));

                Assert.That(result.Ok, Is.True);
            }
            {
                // Fによるフレーミングは対象距離に応じた意図的なテレポートであり、通常の
                // 1フレーム移動上界へ通してはならない。免除はそのフレームだけ消費する。
                OmniInvariantMonitor.NotifyFocusFrameApplied(
                    null, true, "test focus frame");

                Assert.That(
                    OmniInvariantMonitor.FocusFrameMoveExemptionPendingForTesting,
                    Is.True);
                OmniInvariantResult focused =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        true, Scalar("1e12"), Scalar("1"), Scalar("1"));
                Assert.That(focused.Ok, Is.True);
                Assert.That(focused.Skipped, Is.True);

                OmniInvariantMonitor.ResetTransientFrameStateForTesting();
                Assert.That(
                    OmniInvariantMonitor.FocusFrameMoveExemptionPendingForTesting,
                    Is.False,
                    "F免除を次フレームへ持ち越すと本物のテレポートを見逃します。");
                OmniInvariantResult nextFrame =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        false, Scalar("1e12"), Scalar("1"), Scalar("1"));
                Assert.That(nextFrame.Ok, Is.False);
            }
            {
                // ホイール接近は選択対象までの表面距離で決まり、Orbit半径上界を正当に超える。
                // 明示された適用フレームだけを免除し、次フレームへ持ち越さない。
                OmniInvariantMonitor.NotifyApproachFrameApplied(
                    null, "test approach frame");
                Assert.That(
                    OmniInvariantMonitor.ApproachFrameMoveExemptionPendingForTesting,
                    Is.True);

                OmniInvariantResult approached =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        false, true, Scalar("1e12"), Scalar("1"), Scalar("1"));
                Assert.That(approached.Ok, Is.True);
                Assert.That(approached.Skipped, Is.True);

                OmniInvariantMonitor.ResetTransientFrameStateForTesting();
                Assert.That(
                    OmniInvariantMonitor.ApproachFrameMoveExemptionPendingForTesting,
                    Is.False);
                OmniInvariantResult nextFrame =
                    OmniInvariantMonitor.EvaluateCameraMoveBoundedValues(
                        false, false, Scalar("1e12"), Scalar("1"), Scalar("1"));
                Assert.That(nextFrame.Ok, Is.False);
            }
        }

        [Test]
        public void EvaluatePivotPathStableValues()
        {
            {
                //経路が変わっていなければ破れないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        true,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native);

                Assert.That(result.Ok, Is.True);
            }
            {
                //ドラッグ中の経路切り替えを破れとして検出することのテスト。
                //順写像と逆写像が食い違う瞬間そのもので、テレポートの直接の前兆。
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        true,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.PinnedToOrigin);

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("mid-drag"));
            }
            {
                //操作していないときの切り替えは正常な状態遷移なので破れとしないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        false,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.PinnedToOrigin);

                Assert.That(result.Ok, Is.True);
                Assert.That(result.Skipped, Is.True);
            }
            {
                //NavigatorがLogical正本を直接所有する間は、Native→ObserverWarpedが
                //物理proxyのhandoffに過ぎない。旧I5でテレポートと誤判定しないこと。
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        true,
                        true,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.ObserverWarped);

                Assert.That(result.Ok, Is.True);
                Assert.That(result.Skipped, Is.True);
                Assert.That(result.Detail, Does.Contain("Direct logical"));
            }
            {
                //Unity生差分を吸収するドラッグでは、従来どおり経路切替を破れとして残す。
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        true,
                        false,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.ObserverWarped);

                Assert.That(result.Ok, Is.False);
            }
            {
                //UB-017。リロード後に一度も書いていない(None)状態からの最初の書き込みは経路の確立であり、
                //ドラッグ中でも経路切替として破れにしないことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        true,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.None,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native);

                Assert.That(result.Ok, Is.True);
                Assert.That(result.Skipped, Is.True);
                Assert.That(result.Detail, Does.Contain("established"));
            }
            {
                //UB-017。表現不能で未確定にした(Unrepresentable)状態からのドラッグ中の変化は、
                //未適用のNoneとは区別し、従来どおり破れとして残すことのテスト
                OmniInvariantResult result =
                    OmniInvariantMonitor.EvaluatePivotPathStableValues(
                        true,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Unrepresentable,
                        Omni.Logical.SceneViewViewportController.PivotWritePath.Native);

                Assert.That(result.Ok, Is.False);
                Assert.That(result.Detail, Does.Contain("mid-drag"));
            }
        }

        [Test]
        public void ResolveWarpCentreLabel()
        {
            {
                //UB-018。Overlay非表示中は、探索設定に関係なく標準描画（非表示中）と表示するテスト
                Assert.That(
                    OmniInvariantMonitor.ResolveWarpCentreLabel(true, true, false),
                    Is.EqualTo(OmniL10n.Tr("Standard rendering (no warp; overlay is hidden)")));
            }
            {
                //UB-018。RadialCamera未選択などでRadialが無効なら、探索ONでも「自己中心」と表示しないテスト
                Assert.That(
                    OmniInvariantMonitor.ResolveWarpCentreLabel(false, false, false),
                    Is.EqualTo(OmniL10n.Tr("Standard rendering (no warp)")));
                Assert.That(
                    OmniInvariantMonitor.ResolveWarpCentreLabel(false, false, true),
                    Is.EqualTo(OmniL10n.Tr("Standard rendering (no warp)")));
            }
            {
                //Radialが有効で探索ON（Scene View自身が圧縮基準）なら自己中心と表示するテスト
                Assert.That(
                    OmniInvariantMonitor.ResolveWarpCentreLabel(false, true, false),
                    Is.EqualTo(OmniL10n.Tr("self-centered")));
            }
            {
                //Radialが有効で探索OFF（選択した実カメラが圧縮基準）なら基準カメラと表示するテスト
                Assert.That(
                    OmniInvariantMonitor.ResolveWarpCentreLabel(false, true, true),
                    Is.EqualTo(OmniL10n.Tr("reference camera")));
            }
        }

        [Test]
        public void GetDisplayName()
        {
            //全ての不変条件に、enum名そのままではない日本語表示名があることのテスト
            foreach(OmniInvariantId id in
                System.Enum.GetValues(typeof(OmniInvariantId)))
            {
                string name = OmniInvariantMonitor.GetDisplayName(id);

                Assert.That(string.IsNullOrEmpty(name), Is.False);
                Assert.That(
                    name, Is.Not.EqualTo(id.ToString()),
                    $"{id}に日本語の表示名が割り当てられていません。");
            }
        }

        private static Omni.Logical.Scalar Scalar(string text) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(text);

        private static Omni.Logical.Position3 Position(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Position(x, y, z);
    }
}
