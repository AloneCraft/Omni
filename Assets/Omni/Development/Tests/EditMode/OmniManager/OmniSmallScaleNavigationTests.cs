using NUnit.Framework;
using Omni.Core;
using Omni.Editor.State;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.SceneViewOrtho;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System.IO;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Scene Viewの極小フォーカスと尺度非依存操作の回帰を検証します。</summary>
    public sealed class OmniSmallScaleNavigationTests
    {
        private SceneView view;
        private GameObject target;
        private GameObject radialCameraObject;
        private Camera radialCamera;
        private Object[] previousSelection;
        private Material material;

        [SetUp]
        public void SetUp()
        {
            previousSelection = Selection.objects;
            view = ScriptableObject.CreateInstance<SceneView>();
            view.Show();
            view.LookAt(Vector3.zero, Quaternion.identity, 5f, false, true);
            radialCameraObject = new GameObject("OmniSmallScaleNavigationTests Radial Camera");
            radialCamera = radialCameraObject.AddComponent<Camera>();
            radialCamera.enabled = false;
            radialCameraObject.AddComponent<RadialCamera>();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(view);
            viewState.OverlayHidden = false;
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            viewState.WarpCameraOverride = radialCamera;
            viewState.ExploreFromSceneView = true;
            viewState.NearClip = L("0.3");
            target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            material = new Material(Shader.Find("Omni/RadialGlobalLit"));
            target.GetComponent<Renderer>().sharedMaterial = material;
            target.AddComponent<Omni.Logical.Transform>().LocalScale = new Omni.Logical.Vector3(L("1e-9"), L("1e-9"), L("1e-9"));
            Selection.activeGameObject = target;
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = previousSelection;
            if (target != null) Object.DestroyImmediate(target);
            if (view != null) view.Close();
            if (radialCameraObject != null) Object.DestroyImmediate(radialCameraObject);
            if (material != null) Object.DestroyImmediate(material);
        }

        [Test]
        public void RepeatedNanoFocus_PreservesCameraPosition()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out var first), Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out var second), Is.True);
            Assert.That(second, Is.EqualTo(first), "Fを繰り返しても極小対象から遠ざからないこと。");
        }

        /// <summary>
        /// 同じ対象へのFは遠いフレームと近いフレームを交互にしますが、近いフレームが遠いフレームより
        /// 遠くなってはいけません。近いフレームの最小距離（固定Near Clipの余白）は対象の大きさに依らず、
        /// 小さい対象では遠いフレームの距離を超えていました。その対象では近いフレームを遠いフレームと
        /// 同じ距離にし、大きい対象では近いフレームが近づくので交互は残ります。境目（既定の画角60°で
        /// 直径＝Boundsの対角線が約4.5cm）は画角で動くので、どの画角（30°〜90°）でも同じ側に入る大きさを選んでいます。
        /// </summary>
        [TestCase("1e-9", false)]
        [TestCase("1e-3", false)]
        [TestCase("0.005", false)]
        [TestCase("0.2", true)]
        [TestCase("1", true)]
        [TestCase("1000", true)]
        public void RepeatedFocus_NearFrameNeverRetreatsFromFarFrame(string scale, bool nearFrameIsCloser)
        {
            var logical = target.GetComponent<Omni.Logical.Transform>();
            logical.LocalScale = new Omni.Logical.Vector3(L(scale), L(scale), L(scale));
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            double far = Distance();
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            double near = Distance();
            Assert.That(near, Is.LessThanOrEqualTo(far * (1 + 1e-9)),
                "2回目のF（近いフレーム）が1回目（遠いフレーム）より遠ざからないこと。");
            if (nearFrameIsCloser)
            {
                Assert.That(near, Is.LessThan(far), "大きい対象では近いフレームが近づくこと。");
            }
            else
            {
                Assert.That(near / far, Is.EqualTo(1).Within(1e-9),
                    "小さい対象では近いフレームを遠いフレームと同じ距離にすること。");
            }
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            Assert.That(Distance() / far, Is.EqualTo(1).Within(1e-6), "3回目のFは遠いフレームへ戻ること。");
        }

        [Test]
        public void MinimumQuantumFocus_DoesNotDependOnPreviousEditingSize()
        {
            Omni.Logical.Transform logical =
                target.GetComponent<Omni.Logical.Transform>();
            Omni.Logical.Scalar quantum =
                L("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625");
            logical.LocalPosition = new Omni.Logical.Vector3(
                Omni.Logical.Scalar.Zero,
                Omni.Logical.Scalar.Zero,
                L("0.00000000000000000000000000002524354896707237777317531408904915934954260592348873615264892578125"));
            logical.LocalScale = new Omni.Logical.Vector3(
                quantum, quantum, quantum);

            Assert.That(
                Omni.Logical.SceneViewViewportController.FocusSelection(view),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out var initialEye),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    view, out var initialState),
                Is.True);

            logical.LocalScale = new Omni.Logical.Vector3(
                Omni.Logical.Scalar.One,
                Omni.Logical.Scalar.One,
                Omni.Logical.Scalar.One);
            Assert.That(
                Omni.Logical.SceneViewViewportController.FocusSelection(view),
                Is.True);

            logical.LocalScale = new Omni.Logical.Vector3(
                quantum, quantum, quantum);
            Assert.That(
                Omni.Logical.SceneViewViewportController.FocusSelection(view),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out var afterLargeEye),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    view, out var afterLargeState),
                Is.True);

            Assert.That(afterLargeState.FocusPivot, Is.EqualTo(initialState.FocusPivot));
            Assert.That(
                afterLargeEye, Is.EqualTo(initialEye),
                "最小対象のフォーカス距離は以前のEditingSizeに依存してはいけません。");
        }

        private static Omni.Logical.Scalar L(string value) => Omni.Logical.ScalarField.FromString(value);

        /// <summary>製品の規則と同じ「値 × 0.01f」（floatの0.01をLogicalへ移した倍率）。</summary>
        private static bool OnePercent(Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TryFromFloat(0.01f, out var fraction) &&
                Omni.Logical.Scalar.TryMultiply(value, fraction, out result);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ApproachBelowConfiguredMinimum_DoesNotRetreat(int steps)
        {
            Assert.That(OmniNavigationMath.TryResolveApproachDistance(
                L("1e-9"), steps, 1f / 0.95f, L("1e-6"), out var next), Is.True);
            Assert.That(next <= L("1e-9"), Is.True, "接近・ゼロ入力で元の距離より遠ざけないこと。");
            // 最小の表面距離は半径の1%（最小量子以上）。Q95.96では1 nmの1%を表せるのでその値、1%が最小量子未満なら最小量子です。
            Assert.That(OnePercent(L("1e-9"), out var onePercent), Is.True);
            Assert.That(
                OmniApproachDriver.ResolveMinimumSurfaceDistance(L("1e-9"), L("1e-9")),
                Is.EqualTo(onePercent));
            Assert.That(
                OmniApproachDriver.ResolveMinimumSurfaceDistance(
                    Omni.Logical.Precision.CurrentResolution, Omni.Logical.Precision.CurrentResolution),
                Is.EqualTo(Omni.Logical.Precision.CurrentResolution));
        }

        [Test]
        public void NativeProjectionToggle_PreservesNanoEyeWithoutAnotherFocus()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            var original = Eye(); double distance = Distance();
            // 補助Projectionコマンドを通さず、Unity標準UIが変更する公開状態を変更します。
            view.orthographic = true; view.camera.orthographic = true;
            Assert.That(Eye(), Is.EqualTo(original));
            Assert.That(view.size, Is.InRange(1e-10f, 1e-8f));
            Assert.That(OmniViewStateRegistry.GetOrCreate(view).EditingOrthographicPreview, Is.True);
            view.orthographic = false; view.camera.orthographic = false;
            Assert.That(Distance() / distance, Is.EqualTo(1).Within(1e-5));
        }

        [Test]
        public void NativeAxisChange_PreservesNanoFocusDistance()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            double distance = Distance();
            foreach (var rotation in new[] { Quaternion.Euler(0, 90, 0), Quaternion.Euler(90, 0, 0), Quaternion.identity })
            {
                view.rotation = rotation;
                Assert.That(Distance() / distance, Is.EqualTo(1).Within(1e-5));
                Assert.That(Quaternion.Angle(view.rotation, rotation), Is.LessThan(0.001));
            }
        }

        [Test]
        public void RenderContext_FreezesNanoEyeBeforeNativeFloatRounding()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.True);
            var original = Eye();
            var context = Omni.Logical.SceneViewViewportController.ResolveRenderContext(view.camera);
            view.camera.transform.position = Vector3.zero;
            Assert.That(context.TryGetCameraPosition(view.camera.transform, out var renderedEye), Is.True);
            Assert.That(renderedEye, Is.EqualTo(original), "面・輪郭・選択が同じ凍結したEyeを使うこと。");
        }

        [Test]
        public void NanoRenderer_CullingBoundsContainExpandedGeometry()
        {
            target.GetComponent<Omni.Logical.Transform>().SyncUnityTransform();
            OmniViewStateRegistry.GetOrCreate(view).AutomaticNear = true;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            view.camera.nearClipPlane = Omni.Logical.SceneViewViewportController.RadialFixedCameraNearClip;
            try
            {
                RadialGlobalRenderSystem.RefreshTargets();
                RadialGlobalRenderSystem.ApplyForCamera(view.camera);
                Renderer renderer = target.GetComponent<Renderer>();
                Assert.That(renderer.bounds.extents.x, Is.GreaterThan(view.camera.nearClipPlane));
                Assert.That(renderer.bounds.extents.y, Is.GreaterThan(view.camera.nearClipPlane));
                Assert.That(renderer.bounds.extents.z, Is.GreaterThan(view.camera.nearClipPlane),
                    "nmのnative Boundsでは拡大後の面がCPUカリングで消えます。");
            }
            finally { RadialGlobalRenderSystem.RestoreCameraOverrides(view.camera); }
            Assert.That(target.GetComponent<Renderer>().bounds.extents.magnitude, Is.LessThan(1e-8f),
                "Camera scopeの終了後は元のBoundsへ戻すこと。");
        }

        [Test]
        public void LockedView_RejectsOrbitButAllowsDistanceButtons()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            var rotation = view.rotation;
            view.isRotationLocked = true;
            Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.False);
            Assert.That(view.rotation, Is.EqualTo(rotation));
            Assert.That(OmniEditingShortcuts.Execute(view, "Closer"), Is.True);
        }

        [TestCase("1e-9")]
        [TestCase("1e-6")]
        [TestCase("1")]
        [TestCase("1000")]
        public void FocusAndDolly_PreserveScaleAndFov(string scale)
        {
            var logical = target.GetComponent<Omni.Logical.Transform>();
            logical.LocalScale = new Omni.Logical.Vector3(L(scale), L(scale), L(scale));
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            double distance = Distance();
            Assert.That(L(scale).TryToDouble(out double diameter), Is.True);
            Assert.That(distance / diameter, Is.InRange(1.5, 10));
            float fov = view.camera.fieldOfView;
            Assert.That(OmniEditingShortcuts.Execute(view, "Closer"), Is.True);
            double after = Distance();
            Assert.That(Omni.Logical.Precision.CurrentResolution.TryToDouble(out double quantum), Is.True);
            Assert.That(
                global::System.Math.Abs(after - (distance * (5.0 / 6.0))),
                // 最小量子（Q95.96の2^-96）は倍精度の丸め（距離 × 2^-52）より細かいので、倍精度で測れる誤差の分を足します。
                Is.LessThanOrEqualTo((quantum * 0.5) + (distance * 4.0e-16)),
                "整数比5/6の最近接Logical量子へ丸めること。");
            Assert.That(view.camera.fieldOfView, Is.EqualTo(fov));
            Assert.That(logical.LocalScale.X, Is.EqualTo(L(scale)));
        }

        [Test]
        public void HugeOrigin_NanoFocusAndOrbitRetainLocalPrecision()
        {
            target.GetComponent<Omni.Logical.Transform>().LocalPosition = new Omni.Logical.Vector3(L("1e28"), L("-1e28"), L("1e28"));
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            double distance = Distance();
            Assert.That(distance, Is.InRange(1e-9, 1e-8));
            foreach (string action in new[] { "Front", "Back", "Top", "Bottom", "Right", "Left", "OrbitUp", "OrbitLeft" })
            {
                Assert.That(OmniEditingShortcuts.Execute(view, action), Is.True, action);
                AssertDistancePreservedWithinLogicalQuantization(distance, action);
            }
        }

        [Test]
        public void IncrementalOrbit_MovesFifteenDegreesAndReturnsToOriginalView()
        {
            target.GetComponent<Omni.Logical.Transform>().LocalPosition = new Omni.Logical.Vector3(L("1e28"), L("-1e28"), L("1e28"));
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            var initialEye = Eye();
            var initialRotation = view.rotation;
            double initialDistance = Distance();
            Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.True);
            Assert.That(Quaternion.Angle(initialRotation, view.rotation), Is.EqualTo(15).Within(0.001));
            for (int i = 1; i < 24; i++)
                Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.True);
            Assert.That(Quaternion.Angle(initialRotation, view.rotation), Is.LessThan(0.01));
            Assert.That(Omni.Logical.Position3.TryDifference(Eye(), initialEye, out var delta), Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(delta, out var error), Is.True);
            Assert.That(error.TryToDouble(out double errorMeters), Is.True);
            Assert.That(errorMeters / initialDistance, Is.LessThan(1e-5));
            Assert.That(Distance() / initialDistance, Is.EqualTo(1).Within(1e-5));
        }

        [TestCase("1e-9")]
        [TestCase("1000")]
        public void ProjectionRoundTripAndOrthoOrbit_KeepEyeAndExtent(string scale)
        {
            target.GetComponent<Omni.Logical.Transform>().LocalScale = new Omni.Logical.Vector3(L(scale), L(scale), L(scale));
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            var before = Eye();
            double distance = Distance();
            Assert.That(OmniEditingShortcuts.Execute(view, "Projection"), Is.True);
            Assert.That(view.orthographic, Is.True);
            Assert.That(Eye(), Is.EqualTo(before));
            float size = view.size;
            Assert.That(OmniEditingShortcuts.Execute(view, "Top"), Is.True);
            Assert.That(Distance() / distance, Is.EqualTo(1).Within(1e-5));
            Assert.That(view.size, Is.EqualTo(size));
            Assert.That(OmniEditingShortcuts.Execute(view, "Projection"), Is.True);
            Assert.That(Distance() / distance, Is.EqualTo(1).Within(1e-5));
        }

        [Test]
        public void AutomaticNear_LowersImmediatelyAndRaisesSmoothly()
        {
            // 自動の near は距離と大きさの小さい方の1%（最小量子以上）。
            var next = Omni.Logical.SceneViewViewportController.ResolveEditingNear(L("0.3"), L("2e-9"), L("1e-9"), 0);
            Assert.That(OnePercent(L("1e-9"), out var onePercent), Is.True);
            Assert.That(next, Is.EqualTo(onePercent));
            var raised = Omni.Logical.SceneViewViewportController.ResolveEditingNear(next, L("1"), L("1"), 0.02);
            Assert.That(raised > next && raised < L("0.01"), Is.True);
            var floor = Omni.Logical.SceneViewViewportController.ResolveEditingNear(next, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, 0);
            Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.One, -Omni.Logical.Precision.FractionalBits, out var quantum);
            Assert.That(floor, Is.EqualTo(quantum));
        }

        [Test]
        public void NearIsPerView_AndDoesNotMoveEye()
        {
            var other = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                var otherState = OmniViewStateRegistry.GetOrCreate(other);
                var state = OmniViewStateRegistry.GetOrCreate(view);
                otherState.OverlayHidden = false;
                otherState.SceneViewMode = SceneViewWarpMode.Radial;
                otherState.WarpCameraOverride = radialCamera;
                otherState.ExploreFromSceneView = true;
                otherState.NearClip = L("0.25");
                var oldNear = otherState.NearClip;
                Assert.That(state.AutomaticNear, Is.False);
                Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
                var eye = Eye();
                state.AutomaticNear = true;
                Omni.Logical.SceneViewViewportController.UpdateAutomaticNear(view);
                Assert.That(state.NearClip < L("1e-9"), Is.True);
                Assert.That(otherState.NearClip, Is.EqualTo(oldNear));
                Assert.That(Eye(), Is.EqualTo(eye));
                Assert.That(state.NearClip, Is.Not.EqualTo(otherState.NearClip),
                    "NearはRadialカーブではなくScene Viewごとの論理clip状態です。");
            }
            finally { Object.DestroyImmediate(other); }
        }

        [Test]
        public void History_RestoresPreFocusPoseAndNear()
        {
            var state = OmniViewStateRegistry.GetOrCreate(view);
            var eye = Eye();
            state.NearClip = L("0.125");
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            state.NearClip = L("1e-11");
            Assert.That(Omni.Logical.SceneViewViewportController.RestoreEditingView(view), Is.True);
            Assert.That(Eye(), Is.EqualTo(eye));
            Assert.That(state.NearClip, Is.EqualTo(L("0.125")));
        }

        private Omni.Logical.Position3 Eye()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out var eye), Is.True);
            return eye;
        }

        [Test]
        public void MultipleSelection_IncludesPointOnlyObjectsAndDeduplicatesRenderers()
        {
            var point = new GameObject("PointOnlySelection");
            try
            {
                point.AddComponent<Omni.Logical.Transform>().LocalPosition =
                    new Omni.Logical.Vector3(L("1e-8"), Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
                Assert.That(Omni.Logical.SceneViewViewportController.TryResolveEditingEnvelope(
                    new[] { target, point, target }, out var focus, out var diameter), Is.True);
                Assert.That(focus.Value.X, Is.EqualTo(L("4.75e-9")));
                Assert.That(diameter > L("5e-9"), Is.True);
                Selection.objects = new Object[] { target, point };
                Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
                Assert.That(Selection.objects.Length, Is.EqualTo(2));
            }
            finally { Object.DestroyImmediate(point); }
        }

        /// <summary>
        /// Rendererを持たず、大きさをINavigationBoundsSourceで宣言する対象（VGの惑星など）は、Fやダブルクリックで宣言した大きさに収める。
        /// 宣言を読まないと直径0の点として扱われ、巨大な天体でも中心の内側へ入った（CosmicScaleの月、2026-10-18）。
        /// </summary>
        [Test]
        public void DeclaredBoundsObject_IsFramedByItsDeclaredSize()
        {
            var planet = new GameObject("DeclaredBoundsOnlySelection");
            try
            {
                planet.AddComponent<Omni.Logical.Transform>();
                var bounds = planet.AddComponent<Omni.Logical.NavigationBounds>();
                bounds.Center = Vector3.zero;
                bounds.Size = new Vector3(3.5e6f, 3.5e6f, 3.5e6f);
                Assert.That(Omni.Logical.SceneViewViewportController.TryResolveEditingEnvelope(
                    new[] { planet }, out var focus, out var diameter), Is.True);
                Assert.That(diameter > L("3.4e6"), Is.True, "宣言した大きさが直径になる（点にならない）");
                Selection.objects = new Object[] { planet };
                Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
                Assert.That(Omni.Logical.Position3.TryDifference(Eye(), focus, out var offset), Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(offset, out var distance), Is.True);
                Assert.That(distance > L("1e6"), Is.True, "視点は天体の外（直径の程度離れた所）に置く");
            }
            finally { Object.DestroyImmediate(planet); }
        }

        [Test]
        public void ProjectionPreviewAndDolly_AreLocalToTheView()
        {
            var other = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                var otherState = OmniViewStateRegistry.GetOrCreate(other);
                bool before = otherState.OrthoLogGridEnabled;
                Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
                Assert.That(OmniEditingShortcuts.Execute(view, "Projection"), Is.True);
                Assert.That(OmniViewStateRegistry.GetOrCreate(view).OrthoLogGridEnabled, Is.True);
                Assert.That(otherState.OrthoLogGridEnabled, Is.EqualTo(before));
                var eye = Eye();
                float size = view.size;
                Assert.That(OmniEditingShortcuts.Execute(view, "Closer"), Is.True);
                Assert.That(view.size / size, Is.EqualTo(1f / 1.2f).Within(1e-6));
                Assert.That(Eye(), Is.EqualTo(eye));
            }
            finally { Object.DestroyImmediate(other); }
        }

        [Test]
        public void ShortcutGuards_IgnoreTextFieldsAndMouseDrags()
        {
            view.Focus();
            var text = new TextField("SmallScaleInput");
            view.rootVisualElement.Add(text);
            try
            {
                text.Focus();
                Assert.That(OmniEditingShortcuts.IsTextInputFocused(view), Is.True);
                Assert.That(OmniEditingShortcuts.CanNavigate(view), Is.False);
            }
            finally { text.RemoveFromHierarchy(); }
            int previousHot = GUIUtility.hotControl;
            bool previousEditing = EditorGUIUtility.editingTextField;
            try
            {
                GUIUtility.hotControl = 987654;
                Assert.That(OmniEditingShortcuts.CanNavigate(view), Is.False);
                GUIUtility.hotControl = 0;
                EditorGUIUtility.editingTextField = true;
                Assert.That(OmniEditingShortcuts.CanNavigate(view), Is.False);
            }
            finally
            {
                GUIUtility.hotControl = previousHot;
                EditorGUIUtility.editingTextField = previousEditing;
            }
        }

        [Test]
        public void InterleavedSceneRendering_UsesOwnNearAndPreservesGameCamera()
        {
            var other = ScriptableObject.CreateInstance<SceneView>();
            other.Show();
            var game = new GameObject("IndependentGameCamera");
            var camera = game.AddComponent<Camera>();
            var driver = game.AddComponent<RadialCamera>();
            driver.nearClip = L("0.125");
            try
            {
                var a = OmniViewStateRegistry.GetOrCreate(view);
                var b = OmniViewStateRegistry.GetOrCreate(other);
                b.OverlayHidden = false;
                b.SceneViewMode = SceneViewWarpMode.Radial;
                b.WarpCameraOverride = radialCamera;
                b.ExploreFromSceneView = true;
                a.NearClip = L("1e-11");
                b.NearClip = L("0.25");
                foreach (var window in new[] { view, other, view })
                {
                    RadialGlobalRenderSystem.ApplyForCamera(window.camera);
                    Assert.That(RadialGlobalEditorAnchor.Get(window.camera).EffectiveNearClip,
                        Is.EqualTo(OmniViewStateRegistry.GetOrCreate(window).NearClip));
                }
                Assert.That(driver.EffectiveNearClip, Is.EqualTo(L("0.125")));
                Assert.That(camera.nearClipPlane, Is.EqualTo(0.3f).Within(1e-6));
            }
            finally { other.Close(); Object.DestroyImmediate(game); }
        }

        [TestCase("1e-9")]
        [TestCase("1e-6")]
        [TestCase("1")]
        [TestCase("1000")]
        public void ProductionGpu_SeesFocusedObjectAndDepthAndClip(string scale)
        {
            var length = L(scale);
            var logical = target.GetComponent<Omni.Logical.Transform>();
            logical.LocalScale = new Omni.Logical.Vector3(length, length, length);
            logical.LocalPosition = new Omni.Logical.Vector3(L("1e28"), L("1e28"), L("1e28"));
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.AutomaticNear = true;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            target.layer = 31;
            material.SetColor("_BaseColor", Color.black);
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.red);
            var cameraObject = new GameObject("SmallScaleGpuCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << 31;
            camera.nearClipPlane = Omni.Logical.SceneViewViewportController.RadialFixedCameraNearClip;
            camera.farClipPlane = 10000f;
            camera.fieldOfView = view.cameraSettings.fieldOfView;
            camera.aspect = 1;
            cameraObject.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            cameraObject.AddComponent<Omni.Logical.Transform>().LocalPosition = Eye().Value;
            var driver = cameraObject.AddComponent<RadialCamera>();
            driver.nearClip = state.NearClip;
            var behind = Object.Instantiate(target);
            var blue = new Material(material);
            blue.SetColor("_EmissionColor", Color.blue);
            behind.GetComponent<Renderer>().sharedMaterial = blue;
            Assert.That(Omni.Logical.Scalar.TryMultiply(length, L("2"), out var twice), Is.True);
            var behindPose = behind.GetComponent<Omni.Logical.Transform>();
            behindPose.LocalScale = new Omni.Logical.Vector3(twice, twice, twice);
            Assert.That(Omni.Logical.Vector3.TryAdd(logical.LocalPosition,
                new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, twice), out var position), Is.True);
            behindPose.LocalPosition = position;
            var rt = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            var previousTarget = RenderTexture.active;
            try
            {
                rt.Create();
                camera.targetTexture = rt;
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = rt };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                Color ReadCenter(string suffix)
                {
                    RadialGlobalRenderSystem.RefreshTargets();
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderTexture.active = rt;
                    pixels.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                    pixels.Apply();
                    Directory.CreateDirectory("Logs/SmallScaleNavigation");
                    File.WriteAllBytes("Logs/SmallScaleNavigation/gpu-" + scale + "-" + suffix + ".png", pixels.EncodeToPNG());
                    return pixels.GetPixel(128, 128);
                }
                Color front = ReadCenter("front");
                Assert.That(front.r > 0.5f && front.r > front.b * 2, Is.True, "前面の赤Cubeが遮蔽する: " + front);
                target.GetComponent<Renderer>().enabled = false;
                Color back = ReadCenter("back");
                Assert.That(back.b > 0.5f && back.b > back.r * 2, Is.True, "後面の青Cubeが見える: " + back);
                driver.nearClip = L("1e10");
                Color clipped = ReadCenter("clip");
                Assert.That(clipped.maxColorComponent, Is.LessThan(0.05f), "論理Nearの手前を切ること。");
            }
            finally
            {
                RenderTexture.active = previousTarget;
                camera.targetTexture = null;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(behind);
                Object.DestroyImmediate(blue);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(rt);
            }
        }

        [TestCase("1e-9")]
        [TestCase("1")]
        public void OrthographicGpuPicker_SeesObjectAwayFromExactCenter(string scale)
        {
            var logical = target.GetComponent<Omni.Logical.Transform>();
            logical.LocalScale = new Omni.Logical.Vector3(L(scale), L(scale), L(scale));
            logical.LocalPosition = new Omni.Logical.Vector3(L("1e28"), L("-1e28"), L("1e28"));
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.AutomaticNear = true;
            Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
            Assert.That(OmniEditingShortcuts.Execute(view, "Projection"), Is.True);
            var preview = OrthoPreviewShaderProvider.GetOrCreateMaterial();
            Assert.That(preview, Is.Not.Null);
            ShaderUtil.CompilePass(preview, 0, true);
            Assert.That(ShaderUtil.IsPassCompiled(preview, 0), Is.True);
            Camera camera = view.camera;
            camera.aspect = 1;
            camera.orthographicSize = view.size;
            camera.transform.SetPositionAndRotation(
                view.pivot + Omni.Logical.SceneViewViewportController.GetPhysicalCameraOffset(view), view.rotation);
            camera.ResetWorldToCameraMatrix();
            camera.projectionMatrix = Matrix4x4.Ortho(-view.size, view.size, -view.size, view.size, 0, view.size * 10);
            // 本番プレビューと同じShaderのGPU IDパスです。中央一点だけでは旧0.1mm床を検出できません。
            // 新規SceneViewは最初のRepaint前にはpixelWidth/Heightが0の場合があります。
            // 同期GPU検証では寸法の確定したRTをCameraへ結び付けます。
            var previousTarget = camera.targetTexture;
            var canvas = new RenderTexture(256, 256, 24);
            try
            {
                canvas.Create();
                camera.targetTexture = canvas;
                var picked = OmniOrthoLogGpuPicker.TryPick(view, state,
                    new Vector2(camera.pixelWidth * 0.55f, camera.pixelHeight * 0.5f));
                Assert.That(picked, Is.SameAs(target), "ナノサイズでも画面中央から5%離れた点で面積を持つこと。 " +
                    OmniOrthoLogGpuPicker.LastDiagnostic);
                Assert.That(OmniOrthoLogGpuPicker.TryPick(view, state,
                    new Vector2(camera.pixelWidth * 0.98f, camera.pixelHeight * 0.5f)), Is.Null,
                    "メッシュの外側は選択しないこと。");
                state.OrthoWarpDepthOffset = view.size * 0.2f;
                Assert.That(OmniOrthoLogGpuPicker.TryPick(view, state,
                    new Vector2(camera.pixelWidth * 0.55f, camera.pixelHeight * 0.5f)), Is.SameAs(target),
                    "ワープ深度オフセットがあってもカメラ相対で選択できること。");
                state.NearClip = L("1e10");
                Assert.That(OmniOrthoLogGpuPicker.TryPick(view, state,
                    new Vector2(camera.pixelWidth * 0.55f, camera.pixelHeight * 0.5f)), Is.Null,
                    "論理Nearの手前にある面を選択しないこと。");
            }
            finally { camera.targetTexture = previousTarget; Object.DestroyImmediate(canvas); }
        }
        private double Distance()
        {
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(view, out var snapshot), Is.True);
            Assert.That(Omni.Logical.Position3.TryDifference(Eye(), snapshot.FocusPivot, out var delta), Is.True);
            Assert.That(Omni.Logical.Vector3.TryLength(delta, out var distance), Is.True);
            Assert.That(distance.TryToDouble(out double result), Is.True);
            return result;
        }

        private void AssertDistancePreservedWithinLogicalQuantization(
            double expected, string operation)
        {
            Assert.That(
                Omni.Logical.Precision.CurrentResolution.TryToDouble(
                    out double quantum),
                Is.True);
            // 回転後の各XYZ成分は最大0.5量子、最後の長さも最大0.5量子丸められるため、
            // 距離誤差の上限は sqrt(3)/2 + 1/2 < 1.37量子です。
            double tolerance = global::System.Math.Max(
                expected * 1e-5, quantum * 1.5);
            Assert.That(
                Distance(), Is.EqualTo(expected).Within(tolerance), operation);
        }
    }
}
