using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniApproachDriver"/>の回帰テストです。
    /// </summary>
    public sealed class OmniApproachDriverTests
    {
        private GameObject m_Target;
        private SceneView m_SceneView;
        private GameObject m_RadialRenderer;
        private GameObject m_RadialCameraObject;
        private Material m_RadialMaterial;
        private GameObject m_PreviousSelection;
        private float m_PreviousSafeCeilingOverride;

        [SetUp]
        public void SetUp()
        {
            m_PreviousSelection = Selection.activeGameObject;
            m_PreviousSafeCeilingOverride =
                Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting;
        }

        [TearDown]
        public void TearDown()
        {
            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                m_PreviousSafeCeilingOverride;
            Selection.activeGameObject = m_PreviousSelection;

            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            if (m_RadialRenderer != null)
            {
                Object.DestroyImmediate(m_RadialRenderer);
            }

            if (m_RadialCameraObject != null)
            {
                Object.DestroyImmediate(m_RadialCameraObject);
            }

            if (m_RadialMaterial != null)
            {
                Object.DestroyImmediate(m_RadialMaterial);
            }

            if (m_RadialRenderer != null || m_Target != null)
            {
                // 破棄したRendererを対象一覧から追い出します（次テストへの汚染防止）。
                RadialGlobalRenderSystem.MarkDirty();
            }

            if (m_SceneView != null)
            {
                Object.DestroyImmediate(m_SceneView);
            }
        }

        [Test]
        public void CameraDistanceSafeCeilingOverrideForTesting_OnlyTightensProductLimit()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                float.NaN;
            float resolvedMaximum =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView);
            Assert.That(resolvedMaximum, Is.GreaterThan(0.0f));

            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                resolvedMaximum * 0.5f;
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView),
                Is.EqualTo(resolvedMaximum * 0.5f));

            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                resolvedMaximum * 2.0f;
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView),
                Is.EqualTo(resolvedMaximum),
                "検証用Overrideは製品の安全上限を拡大してはいけません。");
        }

        [Test]
        public void RadialCameraDistanceProxy_UsesOnlyIdentityRangeOrFixedSmoothProxy()
        {
            var threshold = new RadialSettings(
                RadialMode.ThresholdLinearLog, 8.0f, 12.0f);
            var smoothSmall = new RadialSettings(
                RadialMode.SmoothLinearLog, 1.0f, 12.0f);
            var smoothLarge = new RadialSettings(
                RadialMode.SmoothLinearLog, 1000.0f, 12.0f);

            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveRadialCameraDistanceProxyCeiling(
                    in threshold, 250000.0f),
                Is.EqualTo(12.0f));
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveRadialCameraDistanceProxyCeiling(
                    in smoothSmall, 250000.0f),
                Is.EqualTo(
                    Omni.Logical.SceneViewViewportController.SmoothLinearLogCameraDistanceProxy));
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveRadialCameraDistanceProxyCeiling(
                    in smoothLarge, 250000.0f),
                Is.EqualTo(
                    Omni.Logical.SceneViewViewportController.SmoothLinearLogCameraDistanceProxy),
                "SmoothLinearLogのSを論理注視距離としてcameraDistanceへ流用してはいけません。");
            Assert.That(
                Omni.Logical.SceneViewViewportController.ResolveRadialCameraDistanceProxyCeiling(
                    in threshold, 5.0f),
                Is.EqualTo(5.0f),
                "曲線の範囲がfloat安全上限を拡大してはいけません。");
        }

        [Test]
        public void CameraDistanceClamp_MovesPivotByRemovedOffsetAndPreservesEye()
        {
            Quaternion rotation = Quaternion.Euler(17.0f, 41.0f, 0.0f);
            const float oldDistance = 250000.0f;
            const float newDistance = 10.0f;
            const float oldSize = 125000.0f;

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryResolveCameraDistanceClamp(
                    oldDistance, oldSize, newDistance, rotation,
                    out float clampedSize, out Vector3 pivotDelta),
                Is.True);

            Vector3 oldOffset = rotation * Vector3.back * oldDistance;
            Vector3 newOffset = rotation * Vector3.back * newDistance;
            Vector3 oldEye = oldOffset;
            Vector3 newEye = pivotDelta + newOffset;
            Assert.That((newEye - oldEye).magnitude, Is.LessThan(0.05f));
            Assert.That(clampedSize, Is.EqualTo(5.0f).Within(0.0001f));
        }

        [Test]
        public void NearFrameDistance_StaysOutsideTargetSurface()
        {
            Omni.Logical.Scalar radius = Parse("4");
            Omni.Logical.Scalar legacyInsideDistance = Parse("2.4");

            Assert.That(
                Omni.Logical.SceneViewViewportController.TryKeepNearFrameOutsideSurface(
                    radius, legacyInsideDistance, out Omni.Logical.Scalar adjusted),
                Is.True);
            Assert.That(adjusted, Is.GreaterThan(radius));
            Assert.That(
                Omni.Logical.Scalar.TrySubtract(adjusted, radius, out Omni.Logical.Scalar clearance),
                Is.True);
            Assert.That(clearance, Is.GreaterThan(Omni.Logical.Scalar.Zero));
        }

        [Test]
        public void TryResolveApproachFocus()
        {
            {
                //LogicalTransformを持つ選択対象は、正確な論理位置と合成スケールの半分を
                //半径として返すことのテスト
                m_Target = new GameObject("Approach focus with LogicalTransform");
                Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("1e10", "2e10", "3e10");
                logical.LocalScale = Vector("8", "8", "8");

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out Omni.Logical.Position3 focus, out Omni.Logical.Scalar radius);

                Assert.That(ok, Is.True);
                Assert.That(focus.Value.X, Is.EqualTo(Parse("1e10")));
                Assert.That(focus.Value.Y, Is.EqualTo(Parse("2e10")));
                Assert.That(focus.Value.Z, Is.EqualTo(Parse("3e10")));
                Assert.That(radius, Is.EqualTo(Parse("4")));

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //LogicalTransformを持たずRendererのみの対象は、ローカルBoundsから
                //半径を導出することのテスト（Rayを使わない簡略化の直接確認）
                m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m_Target.transform.position = new Vector3(10.0f, 0.0f, 0.0f);
                m_Target.transform.localScale = Vector3.one * 2.0f;

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out Omni.Logical.Position3 _, out Omni.Logical.Scalar radius);

                Assert.That(ok, Is.True);
                Assert.That(radius, Is.GreaterThan(Omni.Logical.Scalar.Zero));

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //選択なし(null)なら失敗することのテスト
                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    null, out Omni.Logical.Position3 _, out Omni.Logical.Scalar _);

                Assert.That(ok, Is.False);
            }
            {
                //LogicalTransformもRendererも持たない対象は失敗することのテスト
                m_Target = new GameObject("Approach focus with nothing resolvable");

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out Omni.Logical.Position3 _, out Omni.Logical.Scalar _);

                Assert.That(ok, Is.False);
            }
        }

        /// <summary>
        /// cameraDistanceの安全上限を大きく超える後退を1回要求すると、cameraDistance自体は
        /// 上限付近に留まったまま、正本(<c>state.LogicalPivot</c>)が視線後方（対象から
        /// 遠ざかる方向）へ押し出されることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 実機で報告された「実距離がちょうどcameraDistanceの安全上限(既定250,000m)に達すると
        /// ホイール後退が完全に効かなくなる」不具合の直接の回帰です。修正前は
        /// <c>SceneViewLogicalViewportController</c>のClampCameraDistanceが毎フレーム
        /// <c>sceneView.size</c>を上限へ書き戻すため、この検証は失敗するはずです。
        /// </para>
        /// <para>
        /// <c>SceneViewLogicalViewportController.TryGetLogicalCameraPosition</c>は
        /// <c>camera.transform.position</c>を読みますが、これはUnityの実描画サイクルでしか
        /// <c>pivot</c>から再計算されずヘッドレスなEditModeテストでは更新されないため
        /// （本セッションで既知の制約）、検証は正本(<c>state.LogicalPivot</c>)を直接
        /// リフレクションで読む形にしています。同じ理由で、複数ノッチを繰り返すループではなく
        /// 1回の呼び出しで大きく後退を要求し、内部の再測定に依存しない形にしています。
        /// </para>
        /// </remarks>
        [Test]
        public void ApplyApproachStep_RetreatBeyondCameraDistanceCeilingPushesPivotInstead()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.rotation = Quaternion.identity;

            m_Target = new GameObject("ApplyApproachStep ceiling test target");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("0", "0", "1000");
            logical.LocalScale = Vector("1", "1", "1");
            Selection.activeGameObject = m_Target;

            Omni.Logical.Position3 focus = Position("0", "0", "1000");
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, 10f),
                Is.True);

            float ceiling =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(m_SceneView);

            // 1回で残り距離を大きく伸ばし、確実に上限を超えさせる
            // （newDistance = currentDistance × ratio^(-steps)、ratio≒1.4286なので
            // steps=-40で1000m規模から余裕を持って250,000m超まで届く）。
            OmniApproachDriver.ApplyApproachStep(m_SceneView, -40);

            Assert.That(
                m_SceneView.cameraDistance,
                Is.LessThanOrEqualTo(ceiling * 1.02f),
                "cameraDistanceが安全上限を超えて書き込まれています。");

            Omni.Logical.Position3 pivotAfter = GetPivotViaReflection(m_SceneView);
            Assert.That(
                Omni.Logical.Position3.TryDifference(focus, pivotAfter, out Omni.Logical.Vector3 pushed),
                Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(pushed, out Omni.Logical.Scalar pushedDistance), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(ceiling * 0.5f, out Omni.Logical.Scalar minimumPushedDistance), Is.True);

            Assert.That(
                pushedDistance, Is.GreaterThan(minimumPushedDistance),
                "正本(Pivot)が視線後方へほとんど押し出されていません" +
                "（本不具合の直接の回帰）。");

            // 視線(+Z, rotation=identity)の後方＝-Z方向へ押し出されているはず。
            Assert.That(pivotAfter.Value.Z, Is.LessThan(focus.Value.Z));
        }

        private static Omni.Logical.Position3 GetPivotViaReflection(SceneView sceneView)
        {
            System.Reflection.FieldInfo statesField = typeof(Omni.Logical.SceneViewViewportController)
                .GetField(
                    "States",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.That(statesField, Is.Not.Null, "States フィールドが見つかりません。");

            var states = (System.Collections.IDictionary)statesField.GetValue(null);
            EntityId id = sceneView.GetEntityId();
            Assert.That(states.Contains(id), Is.True,
                "先にResolveRenderContextを呼び、ViewportStateを作成しておく必要があります。");

            object viewportState = states[id];
            System.Reflection.FieldInfo pivotField = viewportState.GetType().GetField(
                "Pivot",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.That(pivotField, Is.Not.Null, "Pivot フィールドが見つかりません。");

            return (Omni.Logical.Position3)pivotField.GetValue(viewportState);
        }

        private static Omni.Logical.Position3 GetFocusPivot(SceneView sceneView)
        {
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot),
                Is.True);
            return snapshot.FocusPivot;
        }

        /// <summary>
        /// 通常サイズの対象・通常距離では、精度上限が効かず従来どおりcameraDistanceだけで
        /// 表現される（＝LogicalPivotが対象の中心のまま動かない）ことを確認します。
        /// </summary>
        /// <remarks>
        /// 今回の修正が「必要なときしか効かない」ことの回帰テストです。ここが崩れると、
        /// 通常の編集操作でオービット中心が対象からずれる副作用が出ます。
        /// </remarks>
        [Test]
        public void ApplyApproachStep_NormalDistanceKeepsPivotOnFocus()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            m_RadialCameraObject =
                new GameObject("ApplyApproachStep threshold identity camera");
            Camera radialCamera = m_RadialCameraObject.AddComponent<Camera>();
            RadialCamera radialDriver =
                m_RadialCameraObject.AddComponent<RadialCamera>();
            radialDriver.mode = RadialMode.ThresholdLinearLog;
            radialDriver.linearRadius = 100.0f;
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.UseGameCameraAsWarpCenter = true;
            viewState.WarpCameraOverride = radialCamera;
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.rotation = Quaternion.identity;

            m_Target = new GameObject("ApplyApproachStep normal distance test target");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("0", "0", "10");
            logical.LocalScale = Vector("1", "1", "1");
            Selection.activeGameObject = m_Target;

            Omni.Logical.Position3 focus = Position("0", "0", "10");
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                    m_SceneView, focus, 10f),
                Is.True);
            // TryRecenterLogicalPivotは実Scene View向けに滑らかなLookAtを使います。非表示の
            // ScriptableObject SceneViewではアニメーション更新が無いため、同じ最終姿勢を
            // instantで確定し、古いcameraDistanceを「通常距離」と誤認しないようにします。
            m_SceneView.LookAt(
                Vector3.zero, m_SceneView.rotation, 10f,
                m_SceneView.orthographic, true);

            OmniApproachDriver.ApplyApproachStep(m_SceneView, 1);

            Omni.Logical.Position3 pivotAfter = GetPivotViaReflection(m_SceneView);
            Assert.That(
                Omni.Logical.Position3.TryDifference(focus, pivotAfter, out Omni.Logical.Vector3 drift),
                Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(drift, out Omni.Logical.Scalar driftMetres), Is.True);
            Assert.That(
                driftMetres, Is.EqualTo(Omni.Logical.Scalar.Zero),
                "通常距離では正本(Pivot)が対象の中心から動いてはいけません。");
        }

        /// <summary>
        /// 軸整列に見える回転が持つ1e-7～1e-8オーダーの浮動小数点残差が、
        /// フォールバック方向へそのまま漏れ出さないことを確認します。
        /// </summary>
        /// <remarks>
        /// 無選択でホイールを操作し続けて基準アンカーへ到達した（<c>centreDistance &lt;= 0</c>）
        /// ときのフォールバック方向がこの経路です。丸めずに使うと、見た目上軸が揃っている
        /// はずの後退・接近でも別軸へわずかに動いてしまいます（実機で確認済みの不具合）。
        /// </remarks>
        [Test]
        public void TrySnapAndNormalize_RemovesSubEpsilonAxisResidual()
        {
            {
                // 支配軸(Y)に対して1e-7オーダーの残差を持つX/Zは、丸められて厳密なゼロになる。
                // 残差を丸めずに使うと、この後の正規化・スケールでX/Zへその比率がそのまま漏れる。
                var withResidual = new Vector3(1e-7f, 0.9999999f, -3e-8f);
                Assert.That(
                    OmniApproachDriver.TrySnapAndNormalizeForTesting(
                        withResidual, out Omni.Logical.Vector3 snapped),
                    Is.True);
                Assert.That(snapped.X, Is.EqualTo(Omni.Logical.Scalar.Zero),
                    "支配軸の1e-7残差はドリー方向として丸めてゼロにするべきです。");
                Assert.That(snapped.Z, Is.EqualTo(Omni.Logical.Scalar.Zero),
                    "支配軸の3e-8残差はドリー方向として丸めてゼロにするべきです。");
                Assert.That(snapped.Y.TryToFloat(out float snappedY), Is.True);
                Assert.That(snappedY, Is.EqualTo(1f).Within(1e-5f));
            }
            {
                // 閾値を明確に超える成分（意図した斜め方向）は丸めず、そのまま正規化される。
                var diagonal = new Vector3(1f, 1f, 0f);
                Assert.That(
                    OmniApproachDriver.TrySnapAndNormalizeForTesting(
                        diagonal, out Omni.Logical.Vector3 normalizedDiagonal),
                    Is.True);
                Assert.That(normalizedDiagonal.Z, Is.EqualTo(Omni.Logical.Scalar.Zero));
                Assert.That(
                    Omni.Logical.Vector3.TryLength(
                        normalizedDiagonal, out Omni.Logical.Scalar diagonalLength),
                    Is.True);
                Assert.That(diagonalLength.TryToFloat(out float diagonalLengthFloat), Is.True);
                Assert.That(diagonalLengthFloat, Is.EqualTo(1f).Within(1e-5f),
                    "意図した斜め方向は丸めずにそのまま正規化するべきです。");
            }
        }

        [Test]
        public void FocusKeyContract_IsIndependentFromNavigatorOverlayAndRespectsGuiOwnership()
        {
            var focus = new Event { type = EventType.KeyDown, keyCode = KeyCode.F };

            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    focus, editingTextField: false, hotControl: 0),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    focus, editingTextField: true, hotControl: 0),
                Is.False);
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    focus, editingTextField: false, hotControl: 17),
                Is.False);

            // Unity標準Frame Selectedが先に消費してもrawTypeはKeyDownのままです。
            // duringSceneGuiへUsedとして届いたFも、論理フレーミングで最終確定する契約です。
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldHandleFocusKeyForTesting(
                    EventType.Used, EventType.KeyDown, KeyCode.F,
                    EventModifiers.None, editingTextField: false, hotControl: 0),
                Is.True);

            // 同じOS KeyDownがbeforeSceneGui・Shortcut・duringSceneGuiの複数入口へ届いても、
            // 遠/近を1入力中に2回切り替えて元へ戻してはいけません。
            Omni.Logical.SceneViewViewportController.ResetFocusKeyInvocationForTesting();
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryBeginFocusKeyInvocationForTesting(),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryBeginFocusKeyInvocationForTesting(),
                Is.False);
            Omni.Logical.SceneViewViewportController.ResetFocusKeyInvocationForTesting();
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryBeginFocusKeyInvocationForTesting(),
                Is.True,
                "次の独立したF入力は必ず受理します。");
            Omni.Logical.SceneViewViewportController.ResetFocusKeyInvocationForTesting();
        }

        [Test]
        public void FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            Omni.Logical.SceneViewViewportController.ResolveRenderContext(m_SceneView.camera);
            m_SceneView.rotation = Quaternion.Euler(11.0f, 37.0f, 0.0f);

            m_Target = new GameObject("FocusSelection logical bounds root");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("1e10", "2e10", "3e10");
            logical.LocalScale = Vector("1", "1", "1");
            GameObject child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            child.transform.SetParent(m_Target.transform, false);
            child.transform.localPosition = new Vector3(12.0f, -3.0f, 2.0f);
            child.transform.localScale = new Vector3(8.0f, 4.0f, 2.0f);
            Selection.activeGameObject = m_Target;

            Assert.That(
                OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out Omni.Logical.Position3 expectedFocus, out Omni.Logical.Scalar _),
                Is.True);
            Quaternion rotationBefore = m_SceneView.rotation;

            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            Omni.Logical.Position3 firstPivot = GetPivotViaReflection(m_SceneView);
            Omni.Logical.Position3 firstFocus = GetFocusPivot(m_SceneView);
            float firstSize = m_SceneView.size;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                    m_SceneView, out GameObject firstTarget, out bool firstNear),
                Is.True);
            // GPU PickerはAuthoring rootではなく、実際に描画した子Rendererを返すことがあります。
            // 同じ論理Boundsを指すroot→childの選択変化を「別対象の最初のF」と誤認してはいけません。
            Selection.activeGameObject = child;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            Omni.Logical.Position3 secondPivot = GetPivotViaReflection(m_SceneView);
            Omni.Logical.Position3 secondFocus = GetFocusPivot(m_SceneView);
            float secondSize = m_SceneView.size;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                    m_SceneView, out GameObject secondTarget, out bool secondNear),
                Is.True);
            Selection.activeGameObject = m_Target;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView), Is.True);
            Omni.Logical.Position3 thirdPivot = GetPivotViaReflection(m_SceneView);
            Omni.Logical.Position3 thirdFocus = GetFocusPivot(m_SceneView);
            float thirdSize = m_SceneView.size;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                    m_SceneView, out GameObject thirdTarget, out bool thirdNear),
                Is.True);

            Assert.That(firstFocus.Value.X, Is.EqualTo(expectedFocus.Value.X));
            Assert.That(firstFocus.Value.Y, Is.EqualTo(expectedFocus.Value.Y));
            Assert.That(firstFocus.Value.Z, Is.EqualTo(expectedFocus.Value.Z));
            Assert.That(secondFocus.Value.X, Is.EqualTo(firstFocus.Value.X));
            Assert.That(secondFocus.Value.Y, Is.EqualTo(firstFocus.Value.Y));
            Assert.That(secondFocus.Value.Z, Is.EqualTo(firstFocus.Value.Z));
            Assert.That(firstTarget, Is.SameAs(m_Target));
            Assert.That(firstNear, Is.False);
            Assert.That(
                secondTarget, Is.SameAs(m_Target),
                "GPU Pickerが子Rendererを返してもF状態の正本はLogicalTransform所有者です。");
            Assert.That(
                secondNear, Is.False,
                "同じ論理Boundsへの2回目Fは同じフレームを維持します。");
            Assert.That(thirdFocus.Value.X, Is.EqualTo(firstFocus.Value.X));
            Assert.That(thirdFocus.Value.Y, Is.EqualTo(firstFocus.Value.Y));
            Assert.That(thirdFocus.Value.Z, Is.EqualTo(firstFocus.Value.Z));
            Assert.That(
                firstPivot != firstFocus || secondPivot != secondFocus || thirdPivot != thirdFocus,
                Is.True,
                "物理cameraDistanceの超過分は注視点ではなくproxy Pivotへ分離される必要があります。");
            Assert.That(thirdTarget, Is.SameAs(m_Target));
            Assert.That(
                thirdNear, Is.False,
                "3回目Fも同じフレームを維持します。");
            Assert.That(secondSize, Is.EqualTo(firstSize));
            Assert.That(thirdSize, Is.EqualTo(firstSize));
            Assert.That(firstSize, Is.GreaterThan(0.0f));
            Assert.That(secondSize, Is.GreaterThan(0.0f));
            Assert.That(thirdSize, Is.GreaterThan(0.0f));
            Assert.That(m_SceneView.rotation, Is.EqualTo(rotationBefore));
            Assert.That(Selection.activeGameObject, Is.SameAs(m_Target));
        }

        private void CreateHiddenSceneView()
        {
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.SupportsSceneViewViewport"/>を確実に
        /// trueにします（<c>SceneViewLogicalRenderContextCacheTests</c>と同じパターン）。
        /// </summary>
        private void EnsureRadialViewportSupport()
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null,
                "Omni/RadialGlobalLit が見つかりません。Generate All SRP Shaders " +
                "を実行済みか確認してください。");

            m_RadialMaterial = new Material(shader);
            m_RadialRenderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_RadialRenderer.name = "OmniApproachDriverTests Radial Renderer";
            m_RadialRenderer.GetComponent<MeshRenderer>().sharedMaterial = m_RadialMaterial;
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True,
                "自前で用意したRadialレンダラーでもSupportsSceneViewLogicalViewportがfalseでした。");
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z)
        {
            return new Omni.Logical.Vector3(Parse(x), Parse(y), Parse(z));
        }

        private static Omni.Logical.Position3 Position(string x, string y, string z)
        {
            return new Omni.Logical.Position3(Vector(x, y, z));
        }

        private static Omni.Logical.Scalar Parse(string value)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(value, out Omni.Logical.Scalar result), Is.True);
            return result;
        }
    }
}
