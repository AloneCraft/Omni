using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni.Verification;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Omni.TestSupport;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 所有する非表示SceneViewだけでSSAOを切り替え、実GPUの色・入力・IDを記録する。
    /// 主EditorのSceneView、Renderer asset、Scene保存状態は変更しない。
    /// </summary>
    public sealed class OwnedHiddenSceneViewSsaoGpuTests
    {
        private const string TerminalScenePath = "Assets/Scenes/Terminal/TerminalScene.unity";
        private const int Width = 1440;
        private const int Height = 520;

        [Test]
        public void HiddenOwnedView_RadialSsaoOnOffOn_HasTargetGpuEvidence()
        {
            EditorWindow previousFocus = EditorWindow.focusedWindow;
            SceneView previousActiveView = SceneView.lastActiveSceneView;
            Scene previousActiveScene = SceneManager.GetActiveScene();
            Scene[] originalScenes = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt).ToArray();
            bool[] originalDirty = originalScenes.Select(scene => scene.isDirty).ToArray();
            SceneView owned = null;
            Scene terminal = default;
            bool openedTerminal = false;
            FeatureSlot slot = null;
            RadialLoadedScenesScope radial = null;
            string output = Path.GetFullPath(Path.Combine("TestResults", "TerminalSsao",
                "owned-sceneview-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")));
            Directory.CreateDirectory(output);
            try
            {
                owned = ScriptableObject.CreateInstance<SceneView>();
                Camera camera = owned.camera;
                Assert.That(camera, Is.Not.Null);
                Assert.That(owned.rootVisualElement.panel, Is.Null, "診断Viewが表示された");
                Assert.That(camera.cameraType, Is.EqualTo(CameraType.SceneView));
                Assert.That(SceneView.sceneViews.Contains(owned), Is.True,
                    "SceneView cameraの逆引きが成立しない");
                Assert.That(EditorWindow.focusedWindow, Is.SameAs(previousFocus));
                Assert.That(SceneView.lastActiveSceneView,
                    Is.SameAs(previousActiveView == null ? owned : previousActiveView));

                terminal = SceneManager.GetSceneByPath(TerminalScenePath);
                if (!terminal.IsValid() || !terminal.isLoaded)
                {
                    terminal = EditorSceneManager.OpenScene(TerminalScenePath, OpenSceneMode.Additive);
                    openedTerminal = true;
                }
                if (SceneManager.GetActiveScene() != previousActiveScene)
                    Assert.That(SceneManager.SetActiveScene(previousActiveScene), Is.True);
                // TerminalSceneは標準状態で保存されているので、Radialで描くためにここで切り替えます。
                radial = RadialLoadedScenesScope.Enter(terminal);
                Camera source = terminal.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(item => item.name == "MainCamera" && item.GetComponent<RadialCamera>() != null);
                Transform ball = terminal.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(item => item.name == "UnityMaterialBall");
                Renderer[] sphere = ActiveRenderers(ball.Find("Ball"));
                Renderer[] stand = ActiveRenderers(ball.Find("Stand"));
                Renderer floor = terminal.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Single(item => HierarchyPath(item.transform) ==
                        "Root/MainRoom/Terminal_MainRoom/Floor Center Ring");
                Assert.That(floor.enabled && floor.gameObject.activeInHierarchy, Is.True);

                OmniViewState state = OmniViewStateRegistry.GetOrCreate(owned);
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = source;
                state.ExploreFromSceneView = true;
                Assert.That(RadialGlobalEditorDriver.ResolveDriverForTesting(camera).HasDriver,
                    Is.True, "所有SceneViewにRadial driverが解決されない");
                Assert.That(RadialGlobalRenderSystem.TryResolveRenderPose(
                    sphere[0], source, default, out Omni.Logical.RenderPose spherePose),
                    Is.True, "球の物理RenderPoseが解決されない");
                Assert.That(Omni.Logical.RenderPose.TryResolve(
                    source.transform, out Omni.Logical.RenderPose sourcePose),
                    Is.True, "基準Cameraの物理RenderPoseが解決されない");
                Omni.Logical.Position3 logicalEye = sourcePose.Position;
                Assert.That(spherePose.Position.TryToFloat3(
                    out Unity.Mathematics.float3 sphereFloat), Is.True,
                    "球の物理位置を有限floatへ変換できない");
                Assert.That(logicalEye.TryToFloat3(
                    out Unity.Mathematics.float3 eyeFloat), Is.True,
                    "基準Cameraの物理位置を有限floatへ変換できない");
                Vector3 sphereCenter = new(sphereFloat.x, sphereFloat.y, sphereFloat.z);
                Vector3 eye = new(eyeFloat.x, eyeFloat.y, eyeFloat.z);
                Vector3 towardsSphere = sphereCenter - eye;
                float sphereDistance = towardsSphere.magnitude;
                float forwardDistance = Vector3.Dot(towardsSphere, source.transform.forward);
                TestContext.WriteLine(
                    $"SceneView physical aim: spherePose={spherePose.Position}, " +
                    $"sourcePose={logicalEye}, sphereProxyBounds={sphere[0].bounds}, " +
                    $"distance={sphereDistance:R}, forwardDistance={forwardDistance:R}");
                Assert.That(float.IsFinite(sphereDistance) && sphereDistance > 0f &&
                    float.IsFinite(forwardDistance) && forwardDistance > 0f,
                    Is.True, "球の物理点が有限なCamera前方にない");
                Quaternion rotation = Quaternion.LookRotation(
                    towardsSphere, source.transform.up);
                // Radialの仮想ViewportはSceneView.pivotではなく論理Pivotが正本。
                // LookAtDirectを使うとRenderContextが古い論理eyeを描画してしまう。
                Assert.That(Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    owned, logicalEye, rotation), Is.True,
                    "所有SceneViewの論理eyeを更新できない");
                Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    owned, out Omni.Logical.Position3 actualEye), Is.True,
                    "所有SceneViewの論理eyeを読み戻せない");
                Assert.That(actualEye.TryToFloat3(out Unity.Mathematics.float3 actualFloat),
                    Is.True, "所有SceneViewの論理eyeを有限な物理位置へ戻せない");
                Assert.That(Vector3.Distance(eye,
                    new Vector3(actualFloat.x, actualFloat.y, actualFloat.z)),
                    Is.LessThan(0.05f), "所有SceneViewの論理eyeが要求位置と一致しない");
                // 非表示ViewはRepaintが処理されず、SceneView.rotationだけが更新されても
                // 所有Cameraの実Transform回転が古いままになる。RenderRequest用の
                // Cameraはこのテストが所有するものだけなので、正本の回転を明示反映する。
                Assert.That(owned.rootVisualElement.panel, Is.Null,
                    "表示中のSceneView Camera姿勢は直接同期しない");
                camera.transform.rotation = owned.rotation;
                Assert.That(Quaternion.Angle(camera.transform.rotation, rotation),
                    Is.LessThan(0.1f), "所有Cameraの回転が論理SceneViewと一致しない");
                camera.orthographic = false;
                camera.fieldOfView = source.fieldOfView;
                camera.nearClipPlane = source.nearClipPlane;
                camera.farClipPlane = source.farClipPlane;
                camera.cullingMask = source.cullingMask;
                camera.clearFlags = source.clearFlags;
                camera.backgroundColor = source.backgroundColor;
                camera.aspect = (float)Width / Height;

                var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                Assert.That(pipeline, Is.Not.Null, "現在のPipelineがURPではない");
                slot = new FeatureSlot(pipeline.scriptableRenderer);
                Assert.That(slot.OriginalShader, Is.Not.Empty,
                    "Rendererに接続されたSSAO shaderが不明");
                TestContext.WriteLine("SceneView SSAO shader=" + slot.OriginalShader);
                VolumeManager volumeManager = VolumeManager.instance;
                Assert.That(volumeManager.isInitialized, Is.True,
                    "URPのVolumeManagerが初期化されていない");
                VolumeStack priorStack = volumeManager.stack;
                LightingVerificationCaptureService.Capture on0;
                try
                {
                    // 最初のRenderRequest以前に共有stackがnullでも、CaptureHdrが
                    // URPの既定stackへ戻し、次のSceneView描画を壊さないことを固定する。
                    volumeManager.stack = null;
                    on0 = Take("00-on");
                    Assert.That(volumeManager.stack, Is.Not.Null,
                        "CaptureHdrが共有Volume stackをnullへ残した");
                }
                finally
                {
                    if (priorStack != null) volumeManager.stack = priorStack;
                    else volumeManager.ResetMainStack();
                }
                LogProjectionEvidence(camera, source, sphere[0], sphereCenter, on0);
                slot.Clone.SetActive(false);
                var off = Take("01-off");
                slot.Clone.SetActive(true);
                var on1 = Take("02-on-return");

                Assert.That(on0.RadialActive && off.RadialActive && on1.RadialActive,
                    Is.True, "SceneView captureのRadial packetが無効");
                Assert.That(on0.DepthPixels.Length, Is.EqualTo(Width * Height));
                Assert.That(on0.NormalPixels.Length, Is.EqualTo(Width * Height));
                Assert.That(on0.DepthPixels.SequenceEqual(off.DepthPixels), Is.True,
                    "SSAO切替だけでDepth入力が変化した");
                Assert.That(on0.NormalPixels.SequenceEqual(off.NormalPixels), Is.True,
                    "SSAO切替だけでNormal入力が変化した");
                Assert.That(off.DepthPixels.SequenceEqual(on1.DepthPixels), Is.True,
                    "SSAO復帰でDepth入力が変化した");
                Assert.That(off.NormalPixels.SequenceEqual(on1.NormalPixels), Is.True,
                    "SSAO復帰でNormal入力が変化した");

                var groups = new[]
                {
                    (Name: "sphere", Renderers: sphere),
                    (Name: "stand", Renderers: stand),
                    (Name: "floor", Renderers: new[] { floor })
                };
                int targetDifferences = 0;
                foreach (var group in groups)
                {
                    bool[] mask = LightingVerificationCaptureService.CaptureRendererGpuMask(
                        camera, group.Renderers, output, "00-on-" + group.Name, Width, Height);
                    int matched = CountMainDepthMatches(camera, on0, group.Renderers, mask);
                    Assert.That(matched, Is.GreaterThan(0),
                        group.Name + " のIDと本描画Depthが一致しない");
                    int changed = 0;
                    double meanDifference = 0;
                    for (int index = 0; index < mask.Length; index++)
                    {
                        if (!mask[index]) continue;
                        Color a = on0.Pixels[index];
                        Color b = off.Pixels[index];
                        Assert.That(Finite(a) && Finite(b), Is.True,
                            group.Name + " のHDRにNaN/Infがある");
                        float difference = Mathf.Max(Mathf.Abs(a.r - b.r),
                            Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));
                        if (difference > 1e-4f) changed++;
                        meanDifference += difference;
                    }
                    targetDifferences += changed;
                    TestContext.WriteLine($"SceneView {group.Name}: gpuId={mask.Count(value => value)}, " +
                        $"mainDepthMatched={matched}, ssaoChanged={changed}, meanDifference={meanDifference / mask.Count(value => value):R}");
                }
                Assert.That(targetDifferences, Is.GreaterThan(0),
                    "球・台座・床のどこにもSSAO On/Off差がない");
                Assert.That(EditorWindow.focusedWindow, Is.SameAs(previousFocus));
                TestContext.WriteLine("SceneView GPU output=" + output);

                LightingVerificationCaptureService.Capture Take(string stem)
                {
                    camera.GetUniversalAdditionalCameraData().resetHistory = true;
                    using (slot.UseForCapture())
                        return LightingVerificationCaptureService.CaptureHdr(
                            camera, sphere[0], output, stem, Width, Height,
                            requireInputBuffers: true, captureRendererMask: false,
                            previewDisplayColor: true);
                }
            }
            finally
            {
                slot?.Dispose();
                radial?.Dispose();
                if (owned != null)
                {
                    if (owned.rootVisualElement.panel != null) owned.Close();
                    else Object.DestroyImmediate(owned);
                }
                if (openedTerminal && terminal.IsValid() && terminal.isLoaded)
                {
                    if (previousActiveScene.IsValid() && previousActiveScene.isLoaded)
                        SceneManager.SetActiveScene(previousActiveScene);
                    EditorSceneManager.CloseScene(terminal, true);
                }
                Assert.That(SceneView.lastActiveSceneView, Is.SameAs(previousActiveView),
                    "診断後にactive SceneViewが変化した");
                Assert.That(EditorWindow.focusedWindow, Is.SameAs(previousFocus),
                    "診断後にEditorフォーカスが変化した");
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(previousActiveScene));
                Assert.That(SceneManager.sceneCount, Is.EqualTo(originalScenes.Length));
                for (int i = 0; i < originalScenes.Length; i++)
                {
                    Assert.That(SceneManager.GetSceneAt(i), Is.EqualTo(originalScenes[i]));
                    Assert.That(originalScenes[i].isDirty, Is.EqualTo(originalDirty[i]),
                        "既存Sceneのdirty状態が変化した");
                }
            }
        }

        private static Renderer[] ActiveRenderers(Transform root)
        {
            Assert.That(root, Is.Not.Null, "球の部品群が欠落");
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true)
                .Where(item => item.enabled && item.gameObject.activeInHierarchy).ToArray();
            Assert.That(renderers.Length, Is.GreaterThan(0));
            return renderers;
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new List<string>();
            for (Transform current = transform; current != null; current = current.parent)
                names.Add(current.name);
            names.Reverse();
            return string.Join("/", names);
        }

        private static bool Finite(Color color) =>
            float.IsFinite(color.r) && float.IsFinite(color.g) &&
            float.IsFinite(color.b) && float.IsFinite(color.a);

        private static void LogProjectionEvidence(Camera camera, Camera source,
            Renderer sphere, Vector3 physicalCenter,
            LightingVerificationCaptureService.Capture capture)
        {
            Vector3 viewport = camera.WorldToViewportPoint(physicalCenter);
            Vector3 cameraView = camera.worldToCameraMatrix.MultiplyPoint3x4(physicalCenter);
            var key = RadialBatchViewKey.FromCamera(camera);
            bool hasPacket = RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                camera.GetEntityId(), out var packet);
            TestContext.WriteLine(
                $"SceneView diagnostics: cameraType={camera.cameraType}, " +
                $"cameraEntity={key.Value}, sourceEntity={RadialBatchViewKey.FromCamera(source).Value}, " +
                $"backend={RadialBatchRendererRegistry.Mode}, radialPacket={hasPacket}, " +
                $"packetEnabled={(hasPacket && packet.Enabled)}, captureRadial={capture.RadialActive}, " +
                $"cameraTransform={camera.transform.position:R}, rotation={camera.transform.rotation}, " +
                $"capturePosition={capture.CameraPosition:R}, spherePhysical={physicalCenter:R}, " +
                $"sphereBounds={sphere.bounds}, layer={sphere.gameObject.layer}, " +
                $"layerInCamera={((camera.cullingMask & (1 << sphere.gameObject.layer)) != 0)}, " +
                $"active={sphere.gameObject.activeInHierarchy}, enabled={sphere.enabled}, " +
                $"forceOff={sphere.forceRenderingOff}, viewport={viewport:R}, " +
                $"cameraView={cameraView:R}, cameraCullingMask={camera.cullingMask}");
            TestContext.WriteLine(
                "SceneView matrices: cameraView=" + camera.worldToCameraMatrix.ToString("R") +
                "; cameraProjection=" + camera.projectionMatrix.ToString("R") +
                "; captureView=" + capture.ViewMatrix.ToString("R") +
                "; captureProjection=" + capture.ProjectionMatrix.ToString("R"));
            WriteClip("captureRaw", capture.ViewMatrix.MultiplyPoint3x4(physicalCenter));
            if (capture.RadialActive)
            {
                Vector3 relative = physicalCenter - capture.CameraPosition;
                bool logicalValid = Omni.Logical.Vector3.TryFromFloat3(
                    new Unity.Mathematics.float3(relative.x, relative.y, relative.z),
                    out var logical);
                Unity.Mathematics.float3 mapped = default;
                bool mappedValid = logicalValid &&
                    capture.RadialSettings.TryMap(logical, out mapped);
                TestContext.WriteLine(
                    $"SceneView sphere radial mapping: logicalValid={logicalValid}, " +
                    $"mappedValid={mappedValid}, relative={relative:R}");
                if (mappedValid)
                {
                    Vector3 mappedWorld = new(mapped.x, mapped.y, mapped.z);
                    Vector3 radialView = new(
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow0, mappedWorld),
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow1, mappedWorld),
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow2, mappedWorld));
                    WriteClip("captureRadial", radialView);
                }
            }

            void WriteClip(string label, Vector3 view)
            {
                Vector4 clip = GL.GetGPUProjectionMatrix(capture.ProjectionMatrix, true) *
                    new Vector4(view.x, view.y, view.z, 1f);
                bool valid = float.IsFinite(clip.w) && Mathf.Abs(clip.w) > 1e-8f;
                Vector3 ndc = valid
                    ? new Vector3(clip.x / clip.w, clip.y / clip.w, clip.z / clip.w)
                    : Vector3.zero;
                TestContext.WriteLine(
                    $"SceneView sphere {label}: view={view:R}, clip={clip}, " +
                    $"validW={valid}, inFront={valid && clip.w > 0f}, ndc={ndc:R}, " +
                    $"insideXY={valid && clip.w > 0f && Mathf.Abs(ndc.x) <= 1f && Mathf.Abs(ndc.y) <= 1f}");
            }
        }

        private static int CountMainDepthMatches(Camera camera,
            LightingVerificationCaptureService.Capture capture,
            IReadOnlyList<Renderer> renderers, bool[] mask)
        {
            MethodInfo intersect = typeof(HandleUtility).GetMethod("IntersectRayMesh",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { typeof(Ray), typeof(Mesh), typeof(Matrix4x4),
                    typeof(RaycastHit).MakeByRefType() }, null);
            Assert.That(intersect, Is.Not.Null, "物理Mesh交点APIが利用不可");
            Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                SceneView.sceneViews.Cast<SceneView>().Single(view => view.camera == camera),
                out Omni.Logical.Position3 logicalEye), Is.True,
                "SceneViewの論理eyeを取得できない");
            var meshes = new List<(Mesh Mesh, Matrix4x4 Matrix)>();
            foreach (Renderer renderer in renderers)
            {
                Mesh mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                Assert.That(TryBuildCameraRelativeMatrix(
                    renderer, camera, logicalEye, out Matrix4x4 matrix),
                    Is.True, renderer.name + " の物理Mesh行列が作れない");
                meshes.Add((mesh, matrix));
            }
            Assert.That(meshes.Count, Is.GreaterThan(0),
                "対象groupに物理Meshがない");
            int matched = 0;
            for (int y = 0; y < capture.Height; y += 3)
            for (int x = 0; x < capture.Width; x += 3)
            {
                int index = y * capture.Width + x;
                if (!mask[index]) continue;
                Ray ray = camera.ViewportPointToRay(new Vector3(
                    (x + .5f) / capture.Width, (y + .5f) / capture.Height));
                float nearest = float.PositiveInfinity;
                Vector3 hitPoint = default;
                foreach (var entry in meshes)
                {
                    object[] args = { ray, entry.Mesh, entry.Matrix, default(RaycastHit) };
                    if (!(bool)intersect.Invoke(null, args)) continue;
                    var hit = (RaycastHit)args[3];
                    if (hit.distance >= nearest) continue;
                    nearest = hit.distance;
                    hitPoint = hit.point;
                }
                if (!float.IsFinite(nearest)) continue;
                Vector3 view;
                if (capture.RadialActive)
                {
                    Vector3 relative = hitPoint - capture.CameraPosition;
                    if (!Omni.Logical.Vector3.TryFromFloat3(
                            new Unity.Mathematics.float3(relative.x, relative.y, relative.z),
                            out var logical) || !capture.RadialSettings.TryMap(logical, out var mapped))
                        continue;
                    Vector3 mappedWorld = new(mapped.x, mapped.y, mapped.z);
                    view = new Vector3(
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow0, mappedWorld),
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow1, mappedWorld),
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow2, mappedWorld));
                }
                else view = capture.ViewMatrix.MultiplyPoint3x4(hitPoint);
                Vector4 clip = GL.GetGPUProjectionMatrix(capture.ProjectionMatrix, true) *
                    new Vector4(view.x, view.y, view.z, 1f);
                if (!float.IsFinite(clip.w) || Mathf.Abs(clip.w) < 1e-8f) continue;
                if (LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                        mask, capture.DepthPixels, capture.Width, capture.Height,
                        x, y, clip.z / clip.w))
                    matched++;
            }
            return matched;
        }

        private static bool TryBuildCameraRelativeMatrix(
            Renderer renderer, Camera camera, in Omni.Logical.Position3 logicalEye,
            out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            Omni.Rendering.Radial.DrawTransform draw = default;
            if (!RadialGlobalRenderSystem.TryResolveRenderPose(
                    renderer, camera, default, out Omni.Logical.RenderPose pose) ||
                !Omni.Rendering.Radial.DrawTransform.TryCreate(
                    logicalEye, in pose, out draw) ||
                !Compose(Unity.Mathematics.float3.zero, out Vector3 origin) ||
                !Compose(new Unity.Mathematics.float3(1f, 0f, 0f), out Vector3 x) ||
                !Compose(new Unity.Mathematics.float3(0f, 1f, 0f), out Vector3 y) ||
                !Compose(new Unity.Mathematics.float3(0f, 0f, 1f), out Vector3 z))
                return false;
            Vector3 cameraProxy = camera.transform.position;
            matrix = new Matrix4x4(
                new Vector4(x.x - origin.x, x.y - origin.y, x.z - origin.z, 0f),
                new Vector4(y.x - origin.x, y.y - origin.y, y.z - origin.z, 0f),
                new Vector4(z.x - origin.x, z.y - origin.y, z.z - origin.z, 0f),
                new Vector4(cameraProxy.x + origin.x, cameraProxy.y + origin.y,
                    cameraProxy.z + origin.z, 1f));
            return Finite(matrix.MultiplyPoint3x4(Vector3.zero)) &&
                Finite(matrix.MultiplyVector(Vector3.one));

            bool Compose(in Unity.Mathematics.float3 local, out Vector3 point)
            {
                point = default;
                if (!draw.TryComposeLocalPoint(local,
                        out Unity.Mathematics.float3 mantissa, out float exponent))
                    return false;
                Unity.Mathematics.float3 relative =
                    mantissa * Unity.Mathematics.math.exp2(exponent);
                if (!Unity.Mathematics.math.all(
                        Unity.Mathematics.math.isfinite(relative)))
                    return false;
                point = new Vector3(relative.x, relative.y, relative.z);
                return true;
            }
        }

        private static bool Finite(Vector3 point) =>
            float.IsFinite(point.x) && float.IsFinite(point.y) && float.IsFinite(point.z);

        private sealed class FeatureSlot : IDisposable
        {
            private readonly List<ScriptableRendererFeature> features;
            private readonly ScriptableRendererFeature original;
            private readonly int index;
            public ScriptableRendererFeature Clone { get; }
            public string OriginalShader { get; }

            public FeatureSlot(ScriptableRenderer renderer)
            {
                Assert.That(UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(ScriptableRenderer).Assembly)?.version,
                    Is.EqualTo("17.6.0"), "検証済みURP 17.6.0以外では実行しない");
                FieldInfo field = typeof(ScriptableRenderer).GetField("m_RendererFeatures",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                features = field?.GetValue(renderer) as List<ScriptableRendererFeature>;
                Assert.That(features, Is.Not.Null, "URP Feature枠の形状が変化");
                original = features.Single(item => item != null &&
                    item.GetType().Name == "ScreenSpaceAmbientOcclusion");
                index = features.IndexOf(original);
                FieldInfo shaderField = original.GetType().GetField("m_RasterizationShader",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(shaderField, Is.Not.Null, "URP SSAO Shader resource形状が変化");
                Shader shader = shaderField.GetValue(original) as Shader;
                Assert.That(shader, Is.Not.Null, "SSAO shaderが未接続");
                OriginalShader = AssetDatabase.GetAssetPath(shader);
                Clone = Object.Instantiate(original);
                Clone.hideFlags = HideFlags.HideAndDontSave;
                Clone.Dispose();
                shaderField.SetValue(Clone, shader);
                Clone.Create();
                Clone.SetActive(true);
            }

            public IDisposable UseForCapture()
            {
                Assert.That(features[index], Is.SameAs(original),
                    "SSAO枠の所有者が切り替わった");
                features[index] = Clone;
                return new Restore(this);
            }

            public void Dispose()
            {
                if (features[index] == Clone) features[index] = original;
                Clone.Dispose();
                Object.DestroyImmediate(Clone);
            }

            private sealed class Restore : IDisposable
            {
                private readonly FeatureSlot owner;
                public Restore(FeatureSlot owner) { this.owner = owner; }
                public void Dispose() { owner.features[owner.index] = owner.original; }
            }
        }
    }
}
