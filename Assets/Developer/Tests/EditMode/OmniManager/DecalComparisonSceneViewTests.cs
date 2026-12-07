using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Editor.State;
using Omni.Editor.Viewport;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Omni.TestSupport;
using static Omni.TestSupport.SceneViewTestSupport;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Scene View の客観（比較表示）で、視点 E が圧縮の中心 C から離れても、Decal Projector の模様が
    /// 床の上の足跡（Projector の体積と床の交わり）に正しく描かれることを実描画で検証します。
    /// 正解は C# 側の写像で作ります。足跡の境界を、GPU と同じ式 C + F(P − C) で写し、E から投影します
    /// （<see cref="OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket"/>）。
    /// E = C の撮影は、この予測そのものの自己検証を兼ねます。
    /// </summary>
    public sealed class DecalComparisonSceneViewTests
    {
        private const string ScenePath = "Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/Decal.unity";
        private const string CameraName = "Decal Verification Camera";
        private const string ProjectorName = "Decal Checker Projector";
        private const string ReceiverName = "Decal Checker Receiver";
        private const int EdgeSamples = 128;
        private const int MarginPixels = 4;

        [UnityTest]
        public IEnumerator ObserverEye_KeepsDecalOnItsFootprint()
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "Decal GPU test requires saved scenes before restoring the scene setup.");
            }

            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null, "A Scene View is required.");
            OmniViewState previousState = OmniViewStateRegistry.GetOrCreate(view);
            Vector3 previousPivot = view.pivot;
            Quaternion previousRotation = view.rotation;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousHidden = previousState.OverlayHidden;
            bool previousComparison = previousState.ComparisonMode;
            SceneViewWarpMode previousMode = previousState.SceneViewMode;
            Camera previousWarpCamera = previousState.WarpCameraOverride;
            bool previousExplore = previousState.ExploreFromSceneView;
            OmniMeshDisplayMode previousStandard = previousState.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = previousState.RadialDisplayMode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            bool hasPreviousEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                view, out Omni.Logical.Position3 previousEye);

            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalComparisonSceneView", runId));
            Directory.CreateDirectory(directory);
            var results = new List<FootprintResult>();
            RadialLoadedScenesScope radialScope = null;
            try
            {
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは標準状態です。このSceneだけをRadialへ切り替えます。
                radialScope = RadialLoadedScenesScope.Enter(scene);
                Camera camera = Find<Camera>(scene, CameraName);
                DecalProjector projector = Find<DecalProjector>(scene, ProjectorName);
                Transform receiver = Find<Transform>(scene, ReceiverName);
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                Assert.That(radial, Is.Not.Null);

                view = SceneViewTestHost.AcquireLastActive();
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                // 最大化はレイアウトを作り直し、無効になった他のテストのウィンドウがエラーを出すので行いません。
                view.Focus();
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = camera;
                state.ExploreFromSceneView = false;
                state.ComparisonMode = true;
                state.StandardDisplayMode = OmniMeshDisplayMode.None;
                state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                view.orthographic = false;

                // M = 2^7 では写像後の床が C から約 10 m にあり、E を 8 m 離しても床の手前に留まります。
                // M = 1 は写像後の床が C から約 4 m で、小さいずらしだけを測ります。
                var cases = new (int log2M, float offset)[]
                {
                    (7, 0f), (7, 1f), (7, 3f), (7, 8f), (0, 0f), (0, 1f)
                };
                foreach ((int log2M, float offset) in cases)
                {
                    radial.SetViewScale(Mathf.Pow(2f, log2M));
                    Assert.That(
                        Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                            state, view, Omni.Logical.SceneViewRenderContext.None,
                            out Omni.Logical.Position3 center),
                        Is.True, "The Radial center of the source camera must resolve.");
                    Assert.That(center.TryToFloat3(out float3 centerFloat), Is.True);
                    Vector3 c = new Vector3(centerFloat.x, centerFloat.y, centerFloat.z);
                    Transform cameraTransform = camera.transform;
                    Vector3 direction = (-cameraTransform.forward + cameraTransform.right + 0.3f * cameraTransform.up).normalized;
                    Vector3 eyePosition = c + direction * offset;
                    // 写像後の Decal の中心（床の中央）へ向けます。d' = log2(1 + d·M)（S = 1）。
                    Vector3 toFloor = receiver.position - c;
                    Vector3 mappedFloor = c + toFloor.normalized * Mathf.Log(1f + toFloor.magnitude * Mathf.Pow(2f, log2M), 2f);
                    Quaternion rotation = Quaternion.LookRotation(mappedFloor - eyePosition, Vector3.up);
                    Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                        new float3(eyePosition.x - c.x, eyePosition.y - c.y, eyePosition.z - c.z),
                        out Omni.Logical.Vector3 offsetVector), Is.True);
                    Assert.That(Omni.Logical.Position3.TryAdd(center, offsetVector, out Omni.Logical.Position3 eye), Is.True);
                    Assert.That(Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, eye, rotation, preferObserverWarped: true), Is.True);
                    for (int frame = 0; frame < 4; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }

                    string stem = $"m2p{log2M}-offset{offset:0}";
                    string path = Path.Combine(directory, stem + ".png");
                    yield return CaptureSceneView(path);
                    results.Add(Measure(view, projector, receiver, log2M, offset, path));
                }

                string json = JsonUtility.ToJson(new Report { runId = runId, results = results.ToArray() }, true);
                File.WriteAllText(Path.Combine(directory, "result.json"), json);
                TestContext.WriteLine(directory + "\n" + json);
                // E = C は予測そのものの自己検証です。ここが外れたら、Decal ではなくテストの写像を疑います。
                FootprintResult[] controls = results.Where(result => result.offset == 0f).ToArray();
                Assert.That(controls.All(result => result.passed), Is.True,
                    "The E = C control failed, so the footprint prediction itself is not trustworthy. Evidence: " +
                    directory + "\n" + json);
                Assert.That(results.All(result => result.passed), Is.True,
                    "The decal left its footprint in the observer view. Evidence: " + directory + "\n" + json);
            }
            finally
            {
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                SceneView restoreView = SceneViewTestHost.AcquireLastActive();
                if (restoreView != null)
                {
                    OmniViewState restore = OmniViewStateRegistry.GetOrCreate(restoreView);
                    restore.OverlayHidden = previousHidden;
                    restore.ComparisonMode = previousComparison;
                    restore.SceneViewMode = previousMode;
                    restore.WarpCameraOverride = previousWarpCamera;
                    restore.ExploreFromSceneView = previousExplore;
                    restore.StandardDisplayMode = previousStandard;
                    restore.RadialDisplayMode = previousRadial;
                    restoreView.orthographic = previousOrtho;
                    restoreView.LookAtDirect(previousPivot, previousRotation, previousSize);
                    if (hasPreviousEye)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            restoreView, previousEye, previousRotation);
                    }
                }

                radialScope?.Dispose();
                // TestRunnerは最初のケースへ保存pathのない空Sceneを渡すことがあります。
                if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        /// <summary>
        /// Standard Shading（変形前）のProxyはRendererではないDecalProjectorの対象外でした。
        /// Proxyへ重ね描きされたDecalが、Standard側の床に画素として出ることを実描画で検証します。
        /// </summary>
        [UnityTest]
        public IEnumerator StandardShading_ShowsDecalOnProxy()
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "Decal GPU test requires saved scenes before restoring the scene setup.");
            }

            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null, "A Scene View is required.");
            OmniViewState previousState = OmniViewStateRegistry.GetOrCreate(view);
            Vector3 previousPivot = view.pivot;
            Quaternion previousRotation = view.rotation;
            float previousSize = view.size;
            bool previousHidden = previousState.OverlayHidden;
            bool previousComparison = previousState.ComparisonMode;
            SceneViewWarpMode previousMode = previousState.SceneViewMode;
            Camera previousWarpCamera = previousState.WarpCameraOverride;
            bool previousExplore = previousState.ExploreFromSceneView;
            OmniMeshDisplayMode previousStandard = previousState.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = previousState.RadialDisplayMode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string directory = Path.GetFullPath(Path.Combine(
                "TestResults", "DecalComparisonSceneView", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-standard"));
            Directory.CreateDirectory(directory);
            RadialLoadedScenesScope radialScope = null;
            try
            {
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                radialScope = RadialLoadedScenesScope.Enter(scene);
                Camera camera = Find<Camera>(scene, CameraName);
                Transform receiver = Find<Transform>(scene, ReceiverName);

                view = SceneViewTestHost.AcquireLastActive();
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                view.Focus();
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = camera;
                state.ExploreFromSceneView = false;
                state.ComparisonMode = true;
                state.StandardDisplayMode = OmniMeshDisplayMode.Shading;
                state.RadialDisplayMode = OmniMeshDisplayMode.None;
                view.orthographic = false;
                view.LookAtDirect(receiver.position, Quaternion.Euler(60f, 0f, 0f), 6f);
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount, Is.GreaterThan(0),
                    "The Standard floor proxy must exist, otherwise the capture proves nothing.");
                Assert.That(Omni.Logical.LinearReferenceMeshRenderer.StandardDecalOverlayCount, Is.GreaterThan(0),
                    "The Standard floor proxy must receive a decal overlay.");

                string path = Path.Combine(directory, "standard-shading.png");
                yield return CaptureSceneView(path);
                AssertStandardProxyShowsTheDecalChecker(path, IsCyan, IsMagenta);
            }
            finally
            {
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                SceneView restoreView = SceneViewTestHost.AcquireLastActive();
                if (restoreView != null)
                {
                    OmniViewState restore = OmniViewStateRegistry.GetOrCreate(restoreView);
                    restore.OverlayHidden = previousHidden;
                    restore.ComparisonMode = previousComparison;
                    restore.SceneViewMode = previousMode;
                    restore.WarpCameraOverride = previousWarpCamera;
                    restore.ExploreFromSceneView = previousExplore;
                    restore.StandardDisplayMode = previousStandard;
                    restore.RadialDisplayMode = previousRadial;
                    restoreView.LookAtDirect(previousPivot, previousRotation, previousSize);
                }

                radialScope?.Dispose();
                if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        /// <summary>
        /// 保存済みのDecal系Sceneは標準状態です（f522e223）。標準状態のままScene Viewを比較表示（変形前＝Standard Shading）にして
        /// 何コマか描いた後で、Managerと同じ入口（<see cref="RadialLoadedScenesScope"/>）で対数へ切り替えても、
        /// Standard側の床に変形前のDecalが出ることを実描画で検証します。切替前の描画で「標準のDecalは重ね描きの対象外」と記憶した結果が、
        /// 切替後も残って出なくなっていないかを見ます。Scene を開いてすぐ切り替える<see cref="StandardShading_ShowsDecalOnProxy"/>では通る経路です。
        /// </summary>
        [UnityTest]
        public IEnumerator StandardShading_ShowsDecalAfterSwitchingARenderedStandardScene(
            [ValueSource(nameof(DecalSceneAssets))] string scenePath)
        {
            // FloorUvDemoは床のUV比較用で、DecalProjectorは無効（LegacyFloorUvDemoBuilder）。市松は床の材質そのもので、重ね描きは無い。
            bool projectorDecal = !scenePath.EndsWith("FloorUvDemo.unity", StringComparison.Ordinal);
            // Decal.unityの市松はシアンとマゼンタ、Terminalの市松（DecalOctaveDemo・FloorUvDemo）は青とオレンジ。
            bool cyanMagenta = scenePath == ScenePath;
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "Decal GPU test requires saved scenes before restoring the scene setup.");
            }

            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null, "A Scene View is required.");
            OmniViewState previousState = OmniViewStateRegistry.GetOrCreate(view);
            Vector3 previousPivot = view.pivot;
            Quaternion previousRotation = view.rotation;
            float previousSize = view.size;
            bool previousHidden = previousState.OverlayHidden;
            bool previousComparison = previousState.ComparisonMode;
            SceneViewWarpMode previousMode = previousState.SceneViewMode;
            Camera previousWarpCamera = previousState.WarpCameraOverride;
            bool previousExplore = previousState.ExploreFromSceneView;
            OmniMeshDisplayMode previousStandard = previousState.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = previousState.RadialDisplayMode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string directory = Path.GetFullPath(Path.Combine(
                "TestResults", "DecalComparisonSceneView",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-after-switch-" + Path.GetFileNameWithoutExtension(scenePath)));
            Directory.CreateDirectory(directory);
            RadialLoadedScenesScope radialScope = null;
            try
            {
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                Camera camera = Find<Camera>(scene, CameraName);
                DecalProjector projector = Find<DecalProjector>(scene, ProjectorName);
                Transform receiver = Find<Transform>(scene, ReceiverName);
                Assert.That(projector.enabled, Is.EqualTo(projectorDecal), "The saved scene's projector state changed.");
                Assert.That(Omni.Converter.RadialMaterialPreparationService.IsGeneratedRadialDecal(
                    projector.material.shader, out _), Is.False,
                    "The saved scene must start in the standard state, otherwise this test proves nothing.");

                view = SceneViewTestHost.AcquireLastActive();
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                view.Focus();
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = camera;
                state.ExploreFromSceneView = false;
                state.ComparisonMode = true;
                state.StandardDisplayMode = OmniMeshDisplayMode.Shading;
                state.RadialDisplayMode = OmniMeshDisplayMode.None;
                view.orthographic = false;
                view.LookAtDirect(receiver.position, Quaternion.Euler(60f, 0f, 0f), 6f);
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                // 標準状態では重ね描きするDecalは無い（実物のProjectorだけ）。ここで標準のDecalが評価・記憶される。
                Assert.That(Omni.Logical.LinearReferenceMeshRenderer.StandardDecalOverlayCount, Is.EqualTo(0),
                    "A standard decal projector must not get an overlay before the switch.");

                radialScope = RadialLoadedScenesScope.Enter(scene);
                // 標準表示中に無効な設定元は解除されます。対数へ切り替えてから設定元を選び直します。
                TestContext.WriteLine("Scene View camera after switching, before selecting it again: " +
                    (state.WarpCameraOverride != null ? state.WarpCameraOverride.name : "none"));
                state.WarpCameraOverride = camera;
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount, Is.GreaterThan(0),
                    "The Standard floor proxy must exist, otherwise the capture proves nothing.");
                if (projectorDecal)
                {
                    Assert.That(Omni.Logical.LinearReferenceMeshRenderer.StandardDecalOverlayCount, Is.GreaterThan(0),
                        "The Standard floor proxy must receive a decal overlay after the switch.");
                }

                string path = Path.Combine(directory, "standard-shading-after-switch.png");
                yield return CaptureSceneView(path);
                if (cyanMagenta)
                    AssertStandardProxyShowsTheDecalChecker(path, IsCyan, IsMagenta);
                else
                    AssertStandardProxyShowsTheDecalChecker(path, IsBlue, IsOrange);
            }
            finally
            {
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                SceneView restoreView = SceneViewTestHost.AcquireLastActive();
                if (restoreView != null)
                {
                    OmniViewState restore = OmniViewStateRegistry.GetOrCreate(restoreView);
                    restore.OverlayHidden = previousHidden;
                    restore.ComparisonMode = previousComparison;
                    restore.SceneViewMode = previousMode;
                    restore.WarpCameraOverride = previousWarpCamera;
                    restore.ExploreFromSceneView = previousExplore;
                    restore.StandardDisplayMode = previousStandard;
                    restore.RadialDisplayMode = previousRadial;
                    restoreView.LookAtDirect(previousPivot, previousRotation, previousSize);
                }

                radialScope?.Dispose();
                if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        /// <summary>
        /// Radial は描画するカメラごとに Renderer.bounds を保守 Bounds へ書き換えます（<see cref="RadialRendererBoundsRegistry"/>）。
        /// 変形前の Decal 重ね描きが受け手を選ぶ判定に Renderer.bounds を使うと、直前に描いたカメラ次第で物理の範囲と食い違い、
        /// Decal が出たり出なかったりしました。受け手の Renderer.bounds を物理と離れた値にしても、重ね描きが出ることを実描画で検証します。
        /// </summary>
        [UnityTest]
        public IEnumerator StandardShading_ShowsDecalWhenRendererBoundsAreNotPhysical()
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "Decal GPU test requires saved scenes before restoring the scene setup.");
            }

            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null, "A Scene View is required.");
            OmniViewState previousState = OmniViewStateRegistry.GetOrCreate(view);
            Vector3 previousPivot = view.pivot;
            Quaternion previousRotation = view.rotation;
            float previousSize = view.size;
            bool previousHidden = previousState.OverlayHidden;
            bool previousComparison = previousState.ComparisonMode;
            SceneViewWarpMode previousMode = previousState.SceneViewMode;
            Camera previousWarpCamera = previousState.WarpCameraOverride;
            bool previousExplore = previousState.ExploreFromSceneView;
            OmniMeshDisplayMode previousStandard = previousState.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = previousState.RadialDisplayMode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string directory = Path.GetFullPath(Path.Combine(
                "TestResults", "DecalComparisonSceneView", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-non-physical-bounds"));
            Directory.CreateDirectory(directory);
            RadialLoadedScenesScope radialScope = null;
            Renderer receiverRenderer = null;
            try
            {
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                radialScope = RadialLoadedScenesScope.Enter(scene);
                Camera camera = Find<Camera>(scene, CameraName);
                Transform receiver = Find<Transform>(scene, ReceiverName);
                receiverRenderer = receiver.GetComponent<Renderer>();

                view = SceneViewTestHost.AcquireLastActive();
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                view.Focus();
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = camera;
                state.ExploreFromSceneView = false;
                state.ComparisonMode = true;
                state.StandardDisplayMode = OmniMeshDisplayMode.Shading;
                state.RadialDisplayMode = OmniMeshDisplayMode.None;
                view.orthographic = false;
                view.LookAtDirect(receiver.position, Quaternion.Euler(60f, 0f, 0f), 6f);
                // 実測で出た保守 Bounds（受け手の上空、Decal の範囲と交わらない）に近い値です。
                var nonPhysical = new Bounds(receiver.position + new Vector3(0f, 15f, -8f), new Vector3(18f, 1f, 18f));
                for (int frame = 0; frame < 6; frame++)
                {
                    receiverRenderer.bounds = nonPhysical;
                    view.Repaint();
                    yield return null;
                }

                Assert.That(receiverRenderer.bounds.center, Is.EqualTo(nonPhysical.center),
                    "The receiver bounds must stay non-physical during the capture, otherwise this test proves nothing.");
                Assert.That(Omni.Logical.LinearReferenceMeshRenderer.StandardDecalOverlayCount, Is.GreaterThan(0),
                    "The Standard floor proxy must receive a decal overlay. " +
                    Omni.Logical.LinearReferenceMeshRenderer.DescribeStandardDecalOverlayState());
                string path = Path.Combine(directory, "standard-shading.png");
                yield return CaptureSceneView(path);
                AssertStandardProxyShowsTheDecalChecker(path, IsCyan, IsMagenta);
            }
            finally
            {
                if (receiverRenderer != null) receiverRenderer.ResetBounds();
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                SceneView restoreView = SceneViewTestHost.AcquireLastActive();
                if (restoreView != null)
                {
                    OmniViewState restore = OmniViewStateRegistry.GetOrCreate(restoreView);
                    restore.OverlayHidden = previousHidden;
                    restore.ComparisonMode = previousComparison;
                    restore.SceneViewMode = previousMode;
                    restore.WarpCameraOverride = previousWarpCamera;
                    restore.ExploreFromSceneView = previousExplore;
                    restore.StandardDisplayMode = previousStandard;
                    restore.RadialDisplayMode = previousRadial;
                    restoreView.LookAtDirect(previousPivot, previousRotation, previousSize);
                }

                radialScope?.Dispose();
                if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        private static readonly string[] DecalSceneAssets =
        {
            ScenePath,
            "Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/DecalOctaveDemo.unity",
            "Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/FloorUvDemo.unity",
        };

        /// <summary>撮影した画像に、Decalの市松（シアンとマゼンタ）が画面の縦横の両方向に変化して写っていることを確かめます。</summary>
        private static void AssertStandardProxyShowsTheDecalChecker(
            string path, Func<Color32, bool> isFirst, Func<Color32, bool> isSecond)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(texture.LoadImage(File.ReadAllBytes(path)), Is.True);
                Color32[] pixels = texture.GetPixels32();
                int decalPixels = pixels.Count(pixel => isFirst(pixel) || isSecond(pixel));
                Assert.That(decalPixels, Is.GreaterThan(2000),
                    "The Standard proxy shows no decal pixels. Evidence: " + path);
                int mixedRows = 0;
                int mixedColumns = 0;
                for (int y = 0; y < texture.height; y++)
                {
                    bool hasFirst = false;
                    bool hasSecond = false;
                    for (int x = 0; x < texture.width; x++)
                    {
                        Color32 pixel = pixels[y * texture.width + x];
                        hasFirst |= isFirst(pixel);
                        hasSecond |= isSecond(pixel);
                    }

                    if (hasFirst && hasSecond)
                    {
                        mixedRows++;
                    }
                }

                for (int x = 0; x < texture.width; x++)
                {
                    bool hasFirst = false;
                    bool hasSecond = false;
                    for (int y = 0; y < texture.height; y++)
                    {
                        Color32 pixel = pixels[y * texture.width + x];
                        hasFirst |= isFirst(pixel);
                        hasSecond |= isSecond(pixel);
                    }

                    if (hasFirst && hasSecond)
                    {
                        mixedColumns++;
                    }
                }

                Assert.That(mixedRows, Is.GreaterThan(5),
                    "The checker must vary in both screen directions. Evidence: " + path);
                Assert.That(mixedColumns, Is.GreaterThan(5),
                    "The checker must vary in both screen directions. Evidence: " + path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>撮影の直前の描画で使われた camera packet から足跡を予測し、Decal の画素と比べます。</summary>
        private static FootprintResult Measure(
            SceneView view, DecalProjector projector, Transform receiver, int log2M, float offset, string path)
        {
            Camera sceneCamera = view.camera;
            Assert.That(RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                sceneCamera.GetEntityId(), out RadialGlobalRenderSystem.SharedCameraPacket packet), Is.True,
                "The Scene View camera must have a Radial packet.");
            Assert.That(packet.Enabled, Is.True);
            Assert.That(packet.HasLogicalCenter, Is.True);
            Assert.That(OmniEditorSpatialBoundary.TryDecodePacketVector(
                packet.EyeRelative, out Omni.Logical.Vector3 eyeRelative), Is.True);
            Assert.That(eyeRelative.TryToFloat3(out float3 eyeRelativeFloat), Is.True);
            float decodedOffset = math.length(eyeRelativeFloat);
            Assert.That(decodedOffset, Is.EqualTo(offset).Within(0.05f),
                "The packet eye must be the requested distance from the warp center.");
            Assert.That(OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket(
                in packet, false, sceneCamera.transform.position, packet.LogicalCenter,
                out OmniEditorSpatialBoundary.BoundaryFrame frame), Is.True);
            Assert.That(frame.Radial, Is.True);

            // 描画の回転（packet の ViewRow）と、予測に使う Camera の回転が同じことを確かめます。
            Matrix4x4 worldToCamera = sceneCamera.worldToCameraMatrix;
            AssertRow(worldToCamera.GetRow(0), packet.ViewRow0, "ViewRow0");
            AssertRow(worldToCamera.GetRow(1), packet.ViewRow1, "ViewRow1");
            AssertRow(worldToCamera.GetRow(2), packet.ViewRow2, "ViewRow2");

            // CPU のカリング（物理の錐台）で Projector が落ちる配置は、この検証の対象外です。
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(sceneCamera);
            Vector3 size = projector.size;
            bool physicallyVisible = GeometryUtility.TestPlanesAABB(planes,
                new Bounds(projector.transform.position, new Vector3(size.x, size.z, size.y)));
            Assert.That(physicallyVisible, Is.True,
                "The physical projector is outside the Scene camera frustum; URP would cull it on the CPU.");

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(texture.LoadImage(File.ReadAllBytes(path)), Is.True);
                int width = texture.width;
                int height = texture.height;
                List<Vector2> polygon = PredictFootprint(frame, sceneCamera, projector, receiver, width, height);
                bool[] inside = Rasterize(polygon, width, height);
                bool[] dilated = Grow(inside, width, height, MarginPixels, true);
                bool[] eroded = Grow(inside, width, height, MarginPixels, false);
                Color32[] pixels = texture.GetPixels32();
                int insideDecal = 0, outerDecal = 0, innerPixels = 0, innerDecal = 0;
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color32 pixel = pixels[index];
                    bool decal = IsCyan(pixel) || IsMagenta(pixel);
                    if (decal && inside[index]) insideDecal++;
                    if (decal && !dilated[index]) outerDecal++;
                    if (eroded[index] && !IsYellow(pixel))
                    {
                        innerPixels++;
                        if (decal) innerDecal++;
                    }
                }

                var result = new FootprintResult
                {
                    log2ViewScale = log2M, offset = offset, decodedOffset = decodedOffset,
                    eyeMode = packet.State.z, packetLog2ViewScale = packet.Curve.w,
                    image = Path.GetFileName(path), polygonPixels = inside.Count(value => value),
                    innerPixels = innerPixels, innerDecalPixels = innerDecal, insideDecalPixels = insideDecal,
                    outerDecalPixels = outerDecal,
                    innerCoverage = innerPixels > 0 ? (float)innerDecal / innerPixels : 0f,
                    outerFraction = insideDecal > 0 ? (float)outerDecal / insideDecal : 1f
                };
                // 内側は Decal で埋まり、外側（余白の外）へははみ出さないこと。
                result.passed = innerPixels >= 2000 && result.innerCoverage >= .95f &&
                    outerDecal <= Math.Max(50, (int)(insideDecal * .005f));
                return result;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// 足跡（Projector の体積と床の交わり）の境界を、GPU と同じ写像 C + F(P − C) で写し、
        /// 観察位置 E から投影した画素の多角形です（原点は画像の左下）。
        /// </summary>
        private static List<Vector2> PredictFootprint(
            in OmniEditorSpatialBoundary.BoundaryFrame frame, Camera camera, DecalProjector projector,
            Transform receiver, int width, int height)
        {
            Transform t = projector.transform;
            Vector3 half = projector.size * .5f;
            Vector3 pivot = projector.pivot;
            Vector3 forward = t.forward;
            Assert.That(Mathf.Abs(forward.y), Is.GreaterThan(.5f), "The fixture projects downward onto the floor.");
            Vector3 FloorCorner(float sx, float sy)
            {
                Vector3 origin = t.TransformPoint(new Vector3(sx * half.x + pivot.x, sy * half.y + pivot.y, pivot.z));
                float along = (receiver.position.y - origin.y) / forward.y;
                return origin + forward * along;
            }

            Vector3[] corners = { FloorCorner(-1, -1), FloorCorner(1, -1), FloorCorner(1, 1), FloorCorner(-1, 1) };
            Matrix4x4 worldToCamera = camera.worldToCameraMatrix;
            Matrix4x4 projection = camera.projectionMatrix;
            var polygon = new List<Vector2>(corners.Length * EdgeSamples);
            for (int edge = 0; edge < corners.Length; edge++)
            {
                Vector3 a = corners[edge];
                Vector3 b = corners[(edge + 1) % corners.Length];
                for (int i = 0; i < EdgeSamples; i++)
                {
                    Vector3 point = Vector3.Lerp(a, b, i / (float)EdgeSamples);
                    Vector3 relative = point - frame.WarpCenter;
                    Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                        new float3(relative.x, relative.y, relative.z), out Omni.Logical.Vector3 logical), Is.True);
                    Assert.That(frame.Curve.TryMap(logical, out float3 mapped), Is.True);
                    Vector3 cameraRelative = frame.WarpCenter + new Vector3(mapped.x, mapped.y, mapped.z) - frame.ObserverPosition;
                    Vector3 viewPoint = worldToCamera.MultiplyVector(cameraRelative);
                    Vector4 clip = projection * new Vector4(viewPoint.x, viewPoint.y, viewPoint.z, 1f);
                    Assert.That(clip.w, Is.GreaterThan(0f), "The footprint must be in front of the observer.");
                    polygon.Add(new Vector2(
                        (clip.x / clip.w * .5f + .5f) * width,
                        (clip.y / clip.w * .5f + .5f) * height));
                }
            }
            return polygon;
        }

        private static void AssertRow(Vector4 cameraRow, Vector4 packetRow, string name)
        {
            Assert.That(Vector3.Distance(new Vector3(cameraRow.x, cameraRow.y, cameraRow.z),
                new Vector3(packetRow.x, packetRow.y, packetRow.z)), Is.LessThan(1e-3f),
                $"{name}: the Scene camera rotation must match the rendered packet.");
        }

        /// <summary>画素の中心が多角形の内側にあるかを、走査線ごとの交点で塗ります。</summary>
        private static bool[] Rasterize(List<Vector2> polygon, int width, int height)
        {
            var inside = new bool[width * height];
            var crossings = new List<float>();
            for (int y = 0; y < height; y++)
            {
                float sampleY = y + .5f;
                crossings.Clear();
                for (int i = 0; i < polygon.Count; i++)
                {
                    Vector2 a = polygon[i];
                    Vector2 b = polygon[(i + 1) % polygon.Count];
                    if ((a.y <= sampleY) == (b.y <= sampleY)) continue;
                    crossings.Add(a.x + (sampleY - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                crossings.Sort();
                for (int k = 0; k + 1 < crossings.Count; k += 2)
                {
                    int start = Mathf.Max(0, Mathf.CeilToInt(crossings[k] - .5f));
                    int end = Mathf.Min(width - 1, Mathf.FloorToInt(crossings[k + 1] - .5f));
                    for (int x = start; x <= end; x++) inside[y * width + x] = true;
                }
            }
            return inside;
        }

        /// <summary>3×3 の最大（grow）または最小（shrink）を繰り返し、余白を作ります。</summary>
        private static bool[] Grow(bool[] source, int width, int height, int iterations, bool grow)
        {
            bool[] current = (bool[])source.Clone();
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                var next = new bool[current.Length];
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    bool any = false, all = true;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        bool value = nx >= 0 && ny >= 0 && nx < width && ny < height && current[ny * width + nx];
                        any |= value;
                        all &= value;
                    }
                    next[y * width + x] = grow ? any : all;
                }
                current = next;
            }
            return current;
        }

        // 床の赤（約 190, 15, 20）と緑を誤って数えないよう、2成分がともに明るく、残りの成分が小さいことを要求します。
        private static bool IsCyan(Color32 p) => p.g > 100 && p.b > 100 && p.r < .6f * Math.Min(p.g, p.b);
        private static bool IsMagenta(Color32 p) => p.r > 100 && p.b > 100 && p.g < .6f * Math.Min(p.r, p.b);
        // Terminalの市松（青 0,50,200 とオレンジ 200,90,15）。床の赤・緑（190,15,20 / 70,190,40）と黄色の縁（210,170,30）は含めない。
        private static bool IsBlue(Color32 p) => p.b > 140 && p.r < 60 && p.g < 110;
        private static bool IsOrange(Color32 p) => p.r > 150 && p.g > 50 && p.g < 130 && p.b < 60;
        private static bool IsYellow(Color32 p) => p.r > 120 && p.g > 90 && p.b < p.g * .5f;

        [Serializable]
        private sealed class FootprintResult
        {
            public int log2ViewScale;
            public float offset, decodedOffset, eyeMode, packetLog2ViewScale;
            public string image;
            public int polygonPixels, innerPixels, innerDecalPixels, insideDecalPixels, outerDecalPixels;
            public float innerCoverage, outerFraction;
            public bool passed;
        }

        [Serializable]
        private sealed class Report
        {
            public string runId;
            public FootprintResult[] results;
        }
    }
}
