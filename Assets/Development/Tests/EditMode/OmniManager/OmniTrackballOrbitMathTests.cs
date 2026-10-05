using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using UnityEngine;
using Unity.Mathematics;
using UnityEditor;
using Omni.Editor.State;
using Omni.Editor.Viewport;
using Controller = Omni.Logical.SceneViewViewportController;
using Scalar = Omni.Logical.Scalar;
using Position = Omni.Logical.Position3;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>CameraCombinationVerificationの16量子Sphereを隠しSceneViewで回し、表示の連続性を検証します。</summary>
    public sealed class OmniPresentationOrbitTests
    {
        private SceneView view;
        private GameObject sphere;
        private GameObject settingsSource;
        private Material material;
        private Object[] selection;
        private RenderTexture canvas;
        /// <summary>Logical の最小の量子（Q95.96 の 2^-96 m）。</summary>
        private static readonly double Quantum = System.Math.Pow(2.0, -Omni.Logical.Precision.FractionalBits);

        [SetUp]
        public void SetUp()
        {
            selection = Selection.objects;
            view = ScriptableObject.CreateInstance<SceneView>();
            canvas = new RenderTexture(800, 600, 24);
            canvas.Create();
            view.camera.targetTexture = canvas;
            view.LookAtDirect(Vector3.zero, Quaternion.identity, 5f);
            settingsSource = new GameObject("Orbit Radial Settings Source");
            Camera settingsCamera = settingsSource.AddComponent<Camera>();
            settingsCamera.enabled = false;
            RadialCamera settingsDriver = settingsSource.AddComponent<RadialCamera>();
            settingsDriver.nearClip = Number(Quantum);
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.OverlayHidden = false;
            state.SceneViewMode = SceneViewWarpMode.Radial;
            state.WarpCameraOverride = settingsCamera;
            state.ExploreFromSceneView = true;
            state.NearClip = Number(Quantum);
            sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            material = new Material(Shader.Find("Omni/RadialGlobalLit"));
            sphere.GetComponent<Renderer>().sharedMaterial = material;
            sphere.AddComponent<Omni.Logical.Transform>();
            Selection.activeGameObject = sphere;
            RadialGlobalRenderSystem.MarkDirty();
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True,
                "検証用Sphereを通常のRadial描画対象へ登録すること。");
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = selection;
            if (view != null)
            {
                RadialGlobalRenderSystem.RestoreCameraOverrides(view.camera);
                view.camera.targetTexture = null;
                Object.DestroyImmediate(view);
            }
            if (sphere != null) Object.DestroyImmediate(sphere);
            if (settingsSource != null) Object.DestroyImmediate(settingsSource);
            if (material != null) Object.DestroyImmediate(material);
            if (canvas != null) Object.DestroyImmediate(canvas);
            RadialGlobalRenderSystem.MarkDirty();
        }

        [TestCase(16, 25)]
        [TestCase(256, 385)]
        public void OrbitAcrossQuantumBoundaries_KeepsTargetAndOutlineContinuous(int diameter, int distance)
        {
            Prepare(diameter, distance, out Position center, out Position startEye);
            var start = Controller.CaptureOrbitPresentation(view, center, startEye);
            Assert.That(start.Enabled, Is.True);
            // Q95.32（量子 2^-32）のころの log2(M) = 40 と同じ写像の位置になるよう、量子が 2^-64 倍になった分だけ M を 2^64 倍にします。
            var curve = new RadialSettings(40 + Omni.Logical.Precision.FractionalBits - 32);
            var mapped = new System.Collections.Generic.List<float3>();
            var valid = new System.Collections.Generic.List<bool>();
            var points = new[] { Vector3.zero, new Vector3(0.25f, 0, 0) };
            Vector2 previous = Vector2.zero;
            int distinctEyes = 0;
            Position lastEye = startEye;
            for (int step = 0; step <= 180; step++)
            {
                Quaternion rotation = Quaternion.Euler(step * 0.07f, step * 0.2f, 0);
                Assert.That(Controller.TryApplyTrackballOrbitAroundTarget(view,
                    TrackballOrbitTargetMode.ActiveSelection, center, startEye, Quaternion.identity,
                    view.cameraDistance, rotation, start, out _), Is.True);
                view.camera.transform.rotation = view.rotation;
                view.camera.ResetWorldToCameraMatrix();
                view.camera.projectionMatrix = Matrix4x4.Perspective(60, 800f / 600f, 0.01f, 10000f);
                var context = Controller.ResolveRenderContext(view.camera);
                Assert.That(context.IsActive, Is.True);
                Assert.That(context.TryGetCameraPosition(view.camera.transform, out Position eye), Is.True);
                if (eye != lastEye) distinctEyes++;
                lastEye = eye;
                Assert.That(OmniSelectionOutline.TryFillCameraRelativeVertices(
                    sphere, eye, curve, true, points, mapped, valid, context), Is.True);
                Assert.That(valid.TrueForAll(v => v), Is.True);
                Assert.That(OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(view.camera,
                    new Rect(0, 0, 800, 600), mapped[0], out Vector2 gui, out _), Is.True);
                Assert.That(Vector2.Distance(gui, new Vector2(400, 300)), Is.LessThan(0.25f));
                if (step > 0) Assert.That(Vector2.Distance(gui, previous), Is.LessThan(1f));
                previous = gui;
                // Mesh表面も同じ連続Eyeに対する写像になることを、doubleの相対式で独立に照合します。
                double3 localOffset = new double3(diameter * Quantum * 0.25, 0, 0);
                double3 idealRelative = -(double3)(float3)(rotation * (Vector3)(float3)start.Relative) + localOffset;
                Assert.That(curve.TryMapRelativeExponent((float3)(idealRelative / Quantum), -Omni.Logical.Precision.FractionalBits, out float3 expected), Is.True);
                Assert.That(math.distance(mapped[1], expected) / math.length(expected), Is.LessThan(2e-5));
                var frozenResidual = context.EyePresentationResidual;
                Assert.That(Controller.ResolveRenderContext(view.camera).EyePresentationResidual, Is.EqualTo(frozenResidual));
            }
            Assert.That(distinctEyes, Is.GreaterThan(5), "実際に量子境界を跨いで検証すること。");
            Assert.That(Controller.TryGetCameraPosition(view, out var endEye), Is.True);
            var next = Controller.CaptureOrbitPresentation(view, center, endEye);
            Quaternion endRotation = view.rotation;
            Assert.That(Controller.TryApplyTrackballOrbitAroundTarget(view, TrackballOrbitTargetMode.ActiveSelection,
                center, endEye, endRotation, view.cameraDistance, endRotation, next, out _), Is.True);
            Assert.That(Controller.TryGetCameraPosition(view, out var restartedEye), Is.True);
            Assert.That(restartedEye, Is.EqualTo(endEye), "次Orbitのゼロ入力で位置を丸め直さないこと。");
            Assert.That(Controller.TryMoveCamera(view, endEye, endRotation), Is.True);
            Assert.That(Controller.ResolveRenderContext(view.camera).EyePresentationResidual, Is.EqualTo(double3.zero));
        }

        [Test]
        public void OrbitReturningToStart_RestoresEyeAndResidual()
        {
            Prepare(16, 25, out var center, out var eye);
            var start = Controller.CaptureOrbitPresentation(view, center, eye);
            foreach (float angle in new[] { 2f, 13f, 5f, 0f })
                Assert.That(Controller.TryApplyTrackballOrbitAroundTarget(view, TrackballOrbitTargetMode.ActiveSelection,
                    center, eye, Quaternion.identity, view.cameraDistance, Quaternion.Euler(0, angle, 0), start, out _), Is.True);
            Assert.That(Controller.TryGetCameraPosition(view, out var returned), Is.True);
            Assert.That(returned, Is.EqualTo(eye));
            Assert.That(Controller.ResolveRenderContext(view.camera).EyePresentationResidual, Is.EqualTo(start.Residual));
        }

        [Test]
        public void GpuPickingPass_OrbitResidualKeepsSphereCentered()
        {
            Prepare(16, 25, out var center, out var eye);
            var start = Controller.CaptureOrbitPresentation(view, center, eye);
            var driverObject = new GameObject("Orbit GPU reference");
            driverObject.AddComponent<Camera>().enabled = false;
            var driver = driverObject.AddComponent<RadialCamera>();
            var picker = new Material(Shader.Find("Hidden/Omni/RadialGpuPicker"));
            var pixels = new Texture2D(800, 600, TextureFormat.RGBA32, false);
            var command = new UnityEngine.Rendering.CommandBuffer();
            var previousTarget = RenderTexture.active;
            var projection = GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(60, 800f / 600f, 0.01f, 10000f), true);
            try
            {
                ShaderUtil.CompilePass(picker, 0, true);
                Assert.That(ShaderUtil.IsPassCompiled(picker, 0), Is.True);
                Assert.That(ShaderUtil.ShaderHasError(picker.shader), Is.False);
                for (int pass = 0; pass < material.passCount; pass++) ShaderUtil.CompilePass(material, pass, true);
                Assert.That(ShaderUtil.ShaderHasError(material.shader), Is.False);
                for (int index = 1; index <= 12; index++)
                {
                    Quaternion rotation = Quaternion.Euler(index * 0.7f, index * 2.3f, 0);
                    Assert.That(Controller.TryApplyTrackballOrbitAroundTarget(view, TrackballOrbitTargetMode.ActiveSelection,
                        center, eye, Quaternion.identity, view.cameraDistance, rotation, start, out _), Is.True);
                    view.camera.transform.rotation = rotation;
                    view.camera.ResetWorldToCameraMatrix();
                    var context = Controller.ResolveRenderContext(view.camera);
                    var source = RadialWarpSource.SelfCentered(driver, true);
                    Assert.That(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                        view.camera, source, context, false, out var parameters), Is.True);
                    Assert.That(parameters.EyeRelative.w, Is.EqualTo(1), "GPUが残差を写像前に適用する印を保持すること。");
                    var shared = new RadialGlobalRenderSystem.SharedCameraPacket(true, true, parameters, Vector4.zero);
                    Assert.That(shared.State.z, Is.EqualTo(1), "BRG/shared描画も同じ意味を引き継ぐこと。");
                    Assert.That(context.TryEncodeEyePresentationResidual(out float3 residual, out float exponent), Is.True);
                    Assert.That(parameters.EyeRelativeExponent, Is.EqualTo(exponent));
                    Assert.That(parameters.EyeRelative.x, Is.EqualTo(residual.x));
                    // 強い非線形写像でも、GPUがmap(object - residual)を使用することを画像で検証します。
                    parameters.RadialScale = 1;
                    parameters.Mode = 0f;
                    parameters.LinearRadius = 0;
                    parameters.Log2ViewScale = 40;
                    Assert.That(RadialGlobalRenderSystem.TryCreateCameraScopedRadialTransform(
                        view.camera, source, context, sphere.transform, out var transform), Is.True);
                    var block = new MaterialPropertyBlock();
                    RadialGlobalRenderSystem.WriteWarpParameters(block, parameters);
                    RadialGlobalRenderSystem.WriteRadialTransformParameters(block, transform);
                    block.SetVector("_SelectionID", new Vector4(1, 0, 0, 1));
                    command.Clear();
                    command.SetRenderTarget(canvas);
                    command.ClearRenderTarget(true, true, Color.black);
                    command.SetGlobalMatrix("_OmniPickerProjection", projection);
                    command.SetViewProjectionMatrices(view.camera.worldToCameraMatrix, projection);
                    command.DrawMesh(sphere.GetComponent<MeshFilter>().sharedMesh, Matrix4x4.identity, picker, 0, 0, block);
                    Graphics.ExecuteCommandBuffer(command);
                    RenderTexture.active = canvas;
                    pixels.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
                    pixels.Apply();
                    Assert.That(pixels.GetPixel(400, 300).r, Is.GreaterThan(0.9f), "回転中もSphere中心をGPUで選択できること。");
                    int minX = 800, maxX = -1, minY = 600, maxY = -1;
                    Color32[] colors = pixels.GetPixels32();
                    for (int pixel = 0; pixel < colors.Length; pixel++)
                    {
                        if (colors[pixel].r < 128) continue;
                        int px = pixel % 800, py = pixel / 800;
                        minX = System.Math.Min(minX, px); maxX = System.Math.Max(maxX, px);
                        minY = System.Math.Min(minY, py); maxY = System.Math.Max(maxY, py);
                    }
                    Assert.That((minX + maxX) * 0.5, Is.EqualTo(399.5).Within(1));
                    Assert.That((minY + maxY) * 0.5, Is.EqualTo(299.5).Within(1));
                    Assert.That(maxX - minX, Is.GreaterThan(50), "中心一点だけでなくSphereの面積を描くこと。");
                }
                System.IO.Directory.CreateDirectory("Logs/SceneViewNavigation/OrbitResidual");
                System.IO.File.WriteAllBytes("Logs/SceneViewNavigation/OrbitResidual/gpu-picker.png", pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previousTarget;
                command.Dispose();
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(picker);
                Object.DestroyImmediate(driverObject);
            }
        }

        [Test]
        public void NonSelfCenteredModes_DoNotCaptureResidual()
        {
            Prepare(16, 25, out var center, out var eye);
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.OverlayHidden = true;
            Assert.That(Controller.CaptureOrbitPresentation(view, center, eye).Enabled, Is.False);
            state.OverlayHidden = false;
            view.orthographic = true;
            view.camera.orthographic = true;
            Assert.That(Controller.CaptureOrbitPresentation(view, center, eye).Enabled, Is.False);
        }

        private void Prepare(int diameter, int distance, out Position center, out Position eye)
        {
            var logical = sphere.GetComponent<Omni.Logical.Transform>();
            logical.LocalScale = new Omni.Logical.Vector3(Number(diameter * Quantum), Number(diameter * Quantum), Number(diameter * Quantum));
            logical.LocalPosition = new Omni.Logical.Vector3(Scalar.Zero, Scalar.Zero, Number(distance * Quantum));
            center = new Position(logical.LocalPosition);
            Assert.That(Controller.FocusSelection(view), Is.True);
            Assert.That(Controller.FocusSelection(view), Is.True);
            Assert.That(Controller.TryGetCameraPosition(view, out eye), Is.True);
        }

        private static Scalar Number(double value)
        {
            Assert.That(Scalar.TryFromDouble(value, out Scalar result), Is.True);
            return result;
        }
    }

    /// <summary>
    /// Trackball Orbitの座標投影と絶対Quaternion計算の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniTrackballOrbitMathTests
    {
        [Test]
        public void ProjectCenterAndAspectRatioUseTheSameVirtualSphere()
        {
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(900.0f, 400.0f), 1600.0f, 800.0f, out Vector3 wide), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(450.0f, 200.0f), 800.0f, 400.0f, out Vector3 narrow), Is.True);
            Assert.That(wide.x, Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(wide.x, Is.EqualTo(narrow.x).Within(1e-6f));
            Assert.That(wide.y, Is.EqualTo(narrow.y).Within(1e-6f));
            Assert.That(wide.z, Is.EqualTo(narrow.z).Within(1e-6f));
        }

        [Test]
        public void SphereAndHyperbolicSheetMeetContinuously()
        {
            float boundary = Mathf.Sqrt(0.5f) * 500.0f;
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(500.0f + boundary - 0.01f, 500.0f),
                    1000.0f, 1000.0f, out Vector3 inside), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(500.0f + boundary + 0.01f, 500.0f),
                    1000.0f, 1000.0f, out Vector3 outside), Is.True);
            Assert.That(Vector3.Distance(inside, outside), Is.LessThan(1e-3f));
        }

        [Test]
        public void AbsoluteCalculationIsIndependentOfEventSplitting()
        {
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(400.0f, 300.0f), 800.0f, 600.0f, out Vector3 start), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(520.0f, 220.0f), 800.0f, 600.0f, out Vector3 middle), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(650.0f, 180.0f), 800.0f, 600.0f, out Vector3 end), Is.True);

            // 中間イベントで一度計算しても、最終イベントは開始ベクトルから絶対計算します。
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, middle, out Quaternion _, out Vector3 _, out float _), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, end, out Quaternion direct, out Vector3 _, out float _), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, end, out Quaternion split, out Vector3 _, out float _), Is.True);
            AssertQuaternionEquivalent(direct, split);
        }

        [Test]
        public void DiagonalDragProducesACombinedTrackballAxis()
        {
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.forward, new Vector3(0.5f, 0.5f, 0.70710677f),
                    out Quaternion _, out Vector3 axis, out float angle), Is.True);

            Assert.That(angle, Is.GreaterThan(0.0f));
            Assert.That(Mathf.Abs(axis.x), Is.GreaterThan(0.1f));
            Assert.That(Mathf.Abs(axis.y), Is.GreaterThan(0.1f));
            Assert.That(Mathf.Abs(axis.z), Is.LessThan(1e-5f));
        }

        [Test]
        public void OppositeVectorsUseADeterministicFallbackAxis()
        {
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.forward, Vector3.back,
                    out Quaternion first, out Vector3 firstAxis, out float firstAngle), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.forward, Vector3.back,
                    out Quaternion second, out Vector3 secondAxis, out float secondAngle), Is.True);

            Assert.That(firstAngle, Is.EqualTo(180.0f).Within(1e-5f));
            Assert.That(secondAngle, Is.EqualTo(firstAngle).Within(1e-5f));
            Assert.That(Vector3.Distance(firstAxis, secondAxis), Is.LessThan(1e-6f));
            AssertQuaternionEquivalent(first, second);
        }

        [Test]
        public void ReturningToTheStartReturnsToTheIdentityDelta()
        {
            Vector3 start = new Vector3(0.1f, -0.2f, 0.97f).normalized;
            Vector3 end = new Vector3(-0.45f, 0.35f, 0.82f).normalized;
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, end, out Quaternion forward, out Vector3 _, out float _), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    end, start, out Quaternion backward, out Vector3 _, out float _), Is.True);

            AssertQuaternionEquivalent(backward * forward, Quaternion.identity);
        }

        [Test]
        public void ExplicitScreenCenterMakesEdgeAndCenterDragsEquivalent()
        {
            Vector2 centerA = new Vector2(400.0f, 300.0f);
            Vector2 centerB = new Vector2(700.0f, 300.0f);
            Vector2 startA = centerA + new Vector2(-80.0f, 40.0f);
            Vector2 endA = centerA + new Vector2(120.0f, -60.0f);
            Vector2 startB = centerB + new Vector2(-80.0f, 40.0f);
            Vector2 endB = centerB + new Vector2(120.0f, -60.0f);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(startA, centerA, 1200.0f, 800.0f, out Vector3 a0), Is.True);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(endA, centerA, 1200.0f, 800.0f, out Vector3 a1), Is.True);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(startB, centerB, 1200.0f, 800.0f, out Vector3 b0), Is.True);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(endB, centerB, 1200.0f, 800.0f, out Vector3 b1), Is.True);
            AssertQuaternionEquivalent(BuildRotation(a0, a1), BuildRotation(b0, b1));
        }

        [Test]
        public void UnprojectSpherePointRoundTripsWithAnExternalCenter()
        {
            const float viewportWidth = 1600.0f;
            const float viewportHeight = 900.0f;
            Vector2 center = new Vector2(1230.25f, 172.75f);
            Vector2 sourceMousePosition = center + new Vector2(-120.0f, 145.0f);

            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    sourceMousePosition, center, viewportWidth, viewportHeight, out Vector3 vector),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    vector, center, viewportWidth, viewportHeight, out Vector2 roundTripMousePosition),
                Is.True);

            Assert.That(roundTripMousePosition.x, Is.EqualTo(sourceMousePosition.x).Within(1e-4f));
            Assert.That(roundTripMousePosition.y, Is.EqualTo(sourceMousePosition.y).Within(1e-4f));
        }

        [Test]
        public void UnprojectHyperbolicPointRoundTripsWithAnExternalCenter()
        {
            const float viewportWidth = 1600.0f;
            const float viewportHeight = 900.0f;
            Vector2 center = new Vector2(-310.5f, 1180.25f);
            Vector2 sourceMousePosition = center + new Vector2(960.0f, -540.0f);

            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    sourceMousePosition, center, viewportWidth, viewportHeight, out Vector3 vector),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    vector, center, viewportWidth, viewportHeight, out Vector2 roundTripMousePosition),
                Is.True);

            Assert.That(roundTripMousePosition.x, Is.EqualTo(sourceMousePosition.x).Within(1e-3f));
            Assert.That(roundTripMousePosition.y, Is.EqualTo(sourceMousePosition.y).Within(1e-3f));
        }

        [Test]
        public void UnprojectInvalidVectorsAndViewportFailSafely()
        {
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.zero, Vector2.zero, 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    new Vector3(float.NaN, 0.0f, 1.0f), Vector2.zero, 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.back, Vector2.zero, 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.forward, new Vector2(float.PositiveInfinity, 0.0f), 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.forward, Vector2.zero, 0.0f, 100.0f, out Vector2 _),
                Is.False);
        }

        [Test]
        public void InvalidViewportAndVectorsFailSafely()
        {
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    Vector2.zero, 0.0f, 100.0f, out Vector3 _), Is.False);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(float.NaN, 0.0f), 100.0f, 100.0f, out Vector3 _), Is.False);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.zero, Vector3.forward, out Quaternion _, out Vector3 _, out float _),
                Is.False);
        }

        private static Quaternion BuildRotation(Vector3 from, Vector3 to)
        {
            Assert.That(OmniNavigationMath.TryBuildTrackballRotation(
                from, to, out Quaternion rotation, out Vector3 _, out float _), Is.True);
            return rotation;
        }

        private static void AssertQuaternionEquivalent(Quaternion actual, Quaternion expected)
        {
            float absoluteDot = Mathf.Abs(Quaternion.Dot(actual, expected));
            Assert.That(absoluteDot, Is.EqualTo(1.0f).Within(1e-5f));
        }
    }
}
