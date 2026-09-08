using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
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
        private Object[] previousSelection;
        private Material material;

        [SetUp]
        public void SetUp()
        {
            previousSelection = Selection.objects;
            view = ScriptableObject.CreateInstance<SceneView>();
            view.Show();
            view.LookAt(Vector3.zero, Quaternion.identity, 5f, false, true);
            OmniViewStateRegistry.GetOrCreate(view).SceneViewMode = SceneViewWarpMode.Radial;
            OmniViewStateRegistry.GetOrCreate(view).LogicalNearClip = L("0.3");
            target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            material = new Material(Shader.Find("Omni/RadialGlobalLit"));
            target.GetComponent<Renderer>().sharedMaterial = material;
            target.AddComponent<LogicalTransform>().LocalScale = new LogicalVector3(L("1e-9"), L("1e-9"), L("1e-9"));
            Selection.activeGameObject = target;
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = previousSelection;
            if (target != null) Object.DestroyImmediate(target);
            if (view != null) view.Close();
            if (material != null) Object.DestroyImmediate(material);
        }

        [Test]
        public void RepeatedNanoFocus_PreservesCameraPosition()
        {
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            Assert.That(SceneViewLogicalViewportController.TryGetLogicalCameraPosition(view, out var first), Is.True);
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            Assert.That(SceneViewLogicalViewportController.TryGetLogicalCameraPosition(view, out var second), Is.True);
            Assert.That(second, Is.EqualTo(first), "Fを繰り返しても極小対象から遠ざからないこと。");
        }

        private static LogicalScalar L(string value) => LogicalScalarField.FromString(value);

        [TestCase(0)]
        [TestCase(1)]
        public void ApproachBelowConfiguredMinimum_DoesNotRetreat(int steps)
        {
            Assert.That(OmniNavigationMath.TryResolveApproachDistance(
                L("1e-9"), steps, 1f / 0.7f, L("1e-6"), out var next), Is.True);
            Assert.That(next <= L("1e-9"), Is.True, "接近・ゼロ入力で元の距離より遠ざけないこと。");
            Assert.That(OmniApproachDriver.ResolveMinimumSurfaceDistance(L("1e-9"), L("1e-9")) < L("1e-10"), Is.True);
        }

        [Test]
        public void NativeProjectionToggle_PreservesNanoEyeWithoutAnotherFocus()
        {
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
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
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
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
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.True);
            var original = Eye();
            var context = SceneViewLogicalViewportController.ResolveRenderContext(view.camera);
            view.camera.transform.position = Vector3.zero;
            Assert.That(context.TryGetLogicalCameraPosition(view.camera.transform, out var renderedEye), Is.True);
            Assert.That(renderedEye, Is.EqualTo(original), "面・輪郭・選択が同じ凍結したEyeを使うこと。");
        }

        [Test]
        public void NanoRenderer_CullingBoundsContainExpandedGeometry()
        {
            target.GetComponent<LogicalTransform>().SyncUnityTransform();
            OmniViewStateRegistry.GetOrCreate(view).AutomaticLogicalNear = true;
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            view.camera.nearClipPlane = SceneViewLogicalViewportController.RadialFixedCameraNearClip;
            try
            {
                RadialGlobalRenderSystem.RefreshTargets();
                RadialGlobalRenderSystem.ApplyForCamera(view.camera);
                Assert.That(target.GetComponent<Renderer>().bounds.extents.magnitude, Is.GreaterThan(0.01f),
                    "nmのnative Boundsでは拡大後の面がCPUカリングで消えます。");
            }
            finally { RadialGlobalRenderSystem.RestoreCameraOverrides(view.camera); }
            Assert.That(target.GetComponent<Renderer>().bounds.extents.magnitude, Is.LessThan(1e-8f),
                "Camera scopeの終了後は元のBoundsへ戻すこと。");
        }

        [Test]
        public void LockedView_RejectsOrbitButAllowsDistanceButtons()
        {
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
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
            var logical = target.GetComponent<LogicalTransform>();
            logical.LocalScale = new LogicalVector3(L(scale), L(scale), L(scale));
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            double distance = Distance();
            Assert.That(L(scale).TryToDouble(out double diameter), Is.True);
            Assert.That(distance / diameter, Is.InRange(1.5, 10));
            float fov = view.camera.fieldOfView;
            Assert.That(OmniEditingShortcuts.Execute(view, "Closer"), Is.True);
            Assert.That(Distance() / distance, Is.EqualTo(1.0 / 1.2).Within(1e-5));
            Assert.That(view.camera.fieldOfView, Is.EqualTo(fov));
            Assert.That(logical.LocalScale.X, Is.EqualTo(L(scale)));
        }

        [Test]
        public void HugeOrigin_NanoFocusAndOrbitRetainLocalPrecision()
        {
            target.GetComponent<LogicalTransform>().LocalPosition = new LogicalVector3(L("1e30"), L("-1e30"), L("1e30"));
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            double distance = Distance();
            Assert.That(distance, Is.InRange(1e-9, 1e-8));
            foreach (string action in new[] { "Front", "Back", "Top", "Bottom", "Right", "Left", "OrbitUp", "OrbitLeft" })
            {
                Assert.That(OmniEditingShortcuts.Execute(view, action), Is.True, action);
                Assert.That(Distance() / distance, Is.EqualTo(1).Within(1e-5), action);
            }
        }

        [Test]
        public void IncrementalOrbit_MovesFifteenDegreesAndReturnsToOriginalView()
        {
            target.GetComponent<LogicalTransform>().LocalPosition = new LogicalVector3(L("1e30"), L("-1e30"), L("1e30"));
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            var initialEye = Eye();
            var initialRotation = view.rotation;
            double initialDistance = Distance();
            Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.True);
            Assert.That(Quaternion.Angle(initialRotation, view.rotation), Is.EqualTo(15).Within(0.001));
            for (int i = 1; i < 24; i++)
                Assert.That(OmniEditingShortcuts.Execute(view, "OrbitRight"), Is.True);
            Assert.That(Quaternion.Angle(initialRotation, view.rotation), Is.LessThan(0.01));
            Assert.That(LogicalPosition3.TryDifference(Eye(), initialEye, out var delta), Is.True);
            Assert.That(LogicalVector3.TryLength(delta, out var error), Is.True);
            Assert.That(error.TryToDouble(out double errorMeters), Is.True);
            Assert.That(errorMeters / initialDistance, Is.LessThan(1e-5));
            Assert.That(Distance() / initialDistance, Is.EqualTo(1).Within(1e-5));
        }

        [TestCase("1e-9")]
        [TestCase("1000")]
        public void ProjectionRoundTripAndOrthoOrbit_KeepLogicalEyeAndExtent(string scale)
        {
            target.GetComponent<LogicalTransform>().LocalScale = new LogicalVector3(L(scale), L(scale), L(scale));
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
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
            var next = SceneViewLogicalViewportController.ResolveEditingNear(L("0.3"), L("2e-9"), L("1e-9"), 0);
            Assert.That(next.TryToDouble(out double value), Is.True);
            Assert.That(value, Is.EqualTo(1e-11).Within(1e-17));
            var raised = SceneViewLogicalViewportController.ResolveEditingNear(next, L("1"), L("1"), 0.02);
            Assert.That(raised > next && raised < L("0.01"), Is.True);
            var floor = SceneViewLogicalViewportController.ResolveEditingNear(next, LogicalScalar.Zero, LogicalScalar.Zero, 0);
            LogicalScalar.TryScaleByPowerOfTwo(LogicalScalar.One, -LogicalPrecision.FractionalBits, out var quantum);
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
                var oldNear = otherState.LogicalNearClip;
                Assert.That(state.AutomaticLogicalNear, Is.False);
                Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
                var eye = Eye();
                state.AutomaticLogicalNear = true;
                SceneViewLogicalViewportController.UpdateAutomaticLogicalNear(view);
                Assert.That(state.LogicalNearClip < L("1e-9"), Is.True);
                Assert.That(otherState.LogicalNearClip, Is.EqualTo(oldNear));
                Assert.That(Eye(), Is.EqualTo(eye));
                Assert.That(LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state).Log2ViewScale,
                    Is.Not.EqualTo(LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(otherState).Log2ViewScale));
            }
            finally { Object.DestroyImmediate(other); }
        }

        [Test]
        public void History_RestoresPreFocusPoseAndNear()
        {
            var state = OmniViewStateRegistry.GetOrCreate(view);
            var eye = Eye();
            state.LogicalNearClip = L("0.125");
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            state.LogicalNearClip = L("1e-11");
            Assert.That(SceneViewLogicalViewportController.RestoreEditingView(view), Is.True);
            Assert.That(Eye(), Is.EqualTo(eye));
            Assert.That(state.LogicalNearClip, Is.EqualTo(L("0.125")));
        }

        private LogicalPosition3 Eye()
        {
            Assert.That(SceneViewLogicalViewportController.TryGetLogicalCameraPosition(view, out var eye), Is.True);
            return eye;
        }

        [Test]
        public void MultipleSelection_IncludesPointOnlyObjectsAndDeduplicatesRenderers()
        {
            var point = new GameObject("PointOnlySelection");
            try
            {
                point.AddComponent<LogicalTransform>().LocalPosition =
                    new LogicalVector3(L("1e-8"), LogicalScalar.Zero, LogicalScalar.Zero);
                Assert.That(SceneViewLogicalViewportController.TryResolveEditingEnvelope(
                    new[] { target, point, target }, out var focus, out var radius), Is.True);
                Assert.That(focus.Value.X.TryToDouble(out double x), Is.True);
                Assert.That(x, Is.EqualTo(4.75e-9).Within(1e-20));
                Assert.That(radius > L("5e-9"), Is.True);
                Selection.objects = new Object[] { target, point };
                Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
                Assert.That(Selection.objects.Length, Is.EqualTo(2));
            }
            finally { Object.DestroyImmediate(point); }
        }

        [Test]
        public void ProjectionPreviewAndDolly_AreLocalToTheView()
        {
            var other = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                var otherState = OmniViewStateRegistry.GetOrCreate(other);
                bool before = otherState.OrthoLogGridEnabled;
                Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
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
                b.SceneViewMode = SceneViewWarpMode.Radial;
                b.UseGameCameraAsWarpCenter = false;
                a.LogicalNearClip = L("1e-11");
                b.LogicalNearClip = L("0.25");
                foreach (var window in new[] { view, other, view })
                {
                    RadialGlobalRenderSystem.ApplyForCamera(window.camera);
                    Assert.That(RadialGlobalEditorAnchor.Current.EffectiveNearClip,
                        Is.EqualTo(OmniViewStateRegistry.GetOrCreate(window).LogicalNearClip));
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
        public void ProductionGpu_SeesFocusedObjectAndDepthAndLogicalClip(string scale)
        {
            var length = L(scale);
            var logical = target.GetComponent<LogicalTransform>();
            logical.LocalScale = new LogicalVector3(length, length, length);
            logical.LocalPosition = new LogicalVector3(L("1e30"), L("1e30"), L("1e30"));
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.AutomaticLogicalNear = true;
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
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
            camera.nearClipPlane = SceneViewLogicalViewportController.RadialFixedCameraNearClip;
            camera.farClipPlane = 10000f;
            camera.fieldOfView = view.cameraSettings.fieldOfView;
            camera.aspect = 1;
            cameraObject.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            cameraObject.AddComponent<LogicalTransform>().LocalPosition = Eye().Value;
            var driver = cameraObject.AddComponent<RadialCamera>();
            driver.nearClip = state.LogicalNearClip;
            var behind = Object.Instantiate(target);
            var blue = new Material(material);
            blue.SetColor("_EmissionColor", Color.blue);
            behind.GetComponent<Renderer>().sharedMaterial = blue;
            Assert.That(LogicalScalar.TryMultiply(length, L("2"), out var twice), Is.True);
            var behindLogical = behind.GetComponent<LogicalTransform>();
            behindLogical.LocalScale = new LogicalVector3(twice, twice, twice);
            Assert.That(LogicalVector3.TryAdd(logical.LocalPosition,
                new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, twice), out var position), Is.True);
            behindLogical.LocalPosition = position;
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
            var logical = target.GetComponent<LogicalTransform>();
            logical.LocalScale = new LogicalVector3(L(scale), L(scale), L(scale));
            logical.LocalPosition = new LogicalVector3(L("1e30"), L("-1e30"), L("1e30"));
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.AutomaticLogicalNear = true;
            Assert.That(SceneViewLogicalViewportController.FocusSelection(view), Is.True);
            Assert.That(OmniEditingShortcuts.Execute(view, "Projection"), Is.True);
            var preview = OrthoPreviewShaderProvider.GetOrCreateMaterial();
            Assert.That(preview, Is.Not.Null);
            ShaderUtil.CompilePass(preview, 0, true);
            Assert.That(ShaderUtil.IsPassCompiled(preview, 0), Is.True);
            Camera camera = view.camera;
            camera.aspect = 1;
            camera.orthographicSize = view.size;
            camera.transform.SetPositionAndRotation(
                view.pivot + SceneViewLogicalViewportController.GetPhysicalCameraOffset(view), view.rotation);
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
                state.LogicalNearClip = L("1e10");
                Assert.That(OmniOrthoLogGpuPicker.TryPick(view, state,
                    new Vector2(camera.pixelWidth * 0.55f, camera.pixelHeight * 0.5f)), Is.Null,
                    "論理Nearの手前にある面を選択しないこと。");
            }
            finally { camera.targetTexture = previousTarget; Object.DestroyImmediate(canvas); }
        }
        private double Distance()
        {
            Assert.That(SceneViewLogicalViewportController.TryGetViewportStateSnapshot(view, out var snapshot), Is.True);
            Assert.That(LogicalPosition3.TryDifference(Eye(), snapshot.LogicalFocusPivot, out var delta), Is.True);
            Assert.That(LogicalVector3.TryLength(delta, out var distance), Is.True);
            Assert.That(distance.TryToDouble(out double result), Is.True);
            return result;
        }
    }
}
