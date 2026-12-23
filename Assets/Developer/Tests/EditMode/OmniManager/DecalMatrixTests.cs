using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Bake;
using Omni.Editor.Diagnostics;
using Omni.Editor.State;
using Omni.Editor.Viewport;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Omni.TestSupport;
using Omni.Verification;
using static Omni.TestSupport.SceneViewTestSupport;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// デカールが「3 状態 × 3 ビュー」の全てで表示されることを、実描画で確かめる行列の試験です。
    /// 状態: S1 変換前（Managerの標準。元のShader、RadialCamera無効）／S2 変換後・標準表示（変換済み、RadialCamera無効）／
    /// S3 変換後・対数表示（変換済み、RadialCamera有効）。
    /// ビュー: V1 Scene View 変形前（比較表示のStandard側）／V2 Scene View 変形後（比較表示のRadial側）／
    /// V3 標準カメラ（シーンのCameraを通常の描画経路 Camera.Render で描く。Game Viewと同じ経路）。
    /// 各セルの画像と結果JSONを TestResults/DecalMatrix に残し、全セルの表を失敗の説明に含めます。
    /// </summary>
    public sealed class DecalMatrixTests
    {
        private const string CameraName = "Decal Verification Camera";
        private const string ProjectorName = "Decal Checker Projector";
        private const string ReceiverName = "Decal Checker Receiver";
        private const int MinimumDecalPixels = 2000;

        private const string DecalScene = "Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/Decal.unity";
        private const string OctaveScene = "Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/DecalOctaveDemo.unity";
        // PC_High の Renderer の番号。0 = PC_High_Renderer（Forward+）、3 = RenderingRegression_ForwardRenderer（Forward）。
        private const int ForwardPlusRenderer = 0;
        private const int ForwardRenderer = 3;

        [UnityTest, Timeout(900000)]
        public IEnumerator Decal_IsVisibleInEveryStateAndView_DecalScene_ForwardPlus_Manager() =>
            RunMatrix(DecalScene, true, ForwardPlusRenderer, managerSwitch: true);

        [UnityTest, Timeout(900000)]
        public IEnumerator Decal_IsVisibleInEveryStateAndView_DecalScene_Forward_Manager() =>
            RunMatrix(DecalScene, true, ForwardRenderer, managerSwitch: true);

        [UnityTest, Timeout(900000)]
        public IEnumerator Decal_IsVisibleInEveryStateAndView_DecalOctaveDemo_ForwardPlus_Manager() =>
            RunMatrix(OctaveScene, false, ForwardPlusRenderer, managerSwitch: true);

        [UnityTest, Timeout(900000)]
        public IEnumerator Decal_IsVisibleInEveryStateAndView_DecalOctaveDemo_Forward_Manager() =>
            RunMatrix(OctaveScene, false, ForwardRenderer, managerSwitch: true);

        [UnityTest, Timeout(900000)]
        public IEnumerator Decal_IsVisibleInEveryStateAndView_DecalScene_ForwardPlus_SceneScope() =>
            RunMatrix(DecalScene, true, ForwardPlusRenderer, managerSwitch: false);

        [UnityTest]
        public IEnumerator SameProjectorAndCamera_ReturnToTheSameFloorAndDecal()
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            Assert.That(Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty), Is.False);
            string directory = Path.Combine("TestResults", "DecalMatrix",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-order");
            Directory.CreateDirectory(directory);
            bool wasEnabled = RadialGlobalRenderSystem.WarpEnabled;
            RadialLoadedScenesScope scope = null;
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DecalScene, OpenSceneMode.Single);
                Camera camera = Find<Camera>(scene, CameraName);
                DecalProjector projector = Find<DecalProjector>(scene, ProjectorName);
                Shader standardShader = projector.material.shader;
                Assert.That(projector.enabled, Is.True);
                Assert.That(Omni.Converter.RadialMaterialPreparationService.IsGeneratedRadialDecal(standardShader, out _), Is.False);
                camera.GetUniversalAdditionalCameraData().SetRenderer(ForwardPlusRenderer);
                RadialGlobalRenderSystem.WarpEnabled = true;

                byte[] Capture(string name)
                {
                    TestContext.WriteLine($"{name}: projector={projector.GetEntityId()}, material={projector.material.GetEntityId()}, shader={projector.material.shader.name}");
                    var pixels = RenderCamera(camera, Path.Combine(directory, name + ".png"), readColors: true);
                    return Array.ConvertAll(pixels, p => IsCyan(p) ? (byte)1 : IsMagenta(p) ? (byte)2 :
                        p.r > 100 && p.g < p.r / 2 && p.b < p.r / 2 ? (byte)3 :
                        p.g > 100 && p.r < p.g / 2 && p.b < p.g / 2 ? (byte)4 : (byte)0);
                }

                RadialBakeBinding FindBinding() => scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<RadialBakeBinding>(true))
                    .FirstOrDefault(binding => binding.Data != null);

                scope = RadialLoadedScenesScope.Enter(scene);
                yield return Settle(8);
                Assert.That(Omni.Converter.RadialMaterialPreparationService.IsGeneratedRadialDecal(projector.material.shader, out _), Is.True);
                byte[] log = Capture("log-first");
                RadialBakeBinding initialBinding = FindBinding();
                Assert.That(initialBinding, Is.Not.Null);
                var bakedData = initialBinding.Data;
                string bakePath = AssetDatabase.GetAssetPath(bakedData);
                byte[] bakeBytes = File.ReadAllBytes(bakePath);
                DateTime bakeWriteTime = File.GetLastWriteTimeUtc(bakePath);
                scope.Dispose();
                scope = null;
                yield return Settle(8);
                Assert.That(projector.material.shader.name, Is.EqualTo(standardShader.name));
                Assert.That(FindBinding(), Is.Null, "標準への復帰でシーン内ベイク参照が外れます。");
                byte[] standard = Capture("standard");
                RadialBakeReuseImportObserver.Watch(bakePath, RadialBakeRegistry.AssetPath);
                scope = RadialLoadedScenesScope.Enter(scene);
                yield return Settle(8);
                RadialBakeBinding reconnected = FindBinding();
                int bakeImports = RadialBakeReuseImportObserver.ImportCount;
                RadialBakeReuseImportObserver.Stop();
                bool bakeReused = reconnected != null && reconnected.Data == bakedData &&
                    RadialBakeSpatialQuery.HasValidSpatialIndex(reconnected) &&
                    File.ReadAllBytes(bakePath).SequenceEqual(bakeBytes) &&
                    File.GetLastWriteTimeUtc(bakePath) == bakeWriteTime && bakeImports == 0;
                byte[] logAgain = Capture("log-after-standard");
                scope.Dispose();
                scope = null;
                yield return Settle(8);
                byte[] standardAgain = Capture("standard-return");
                projector.enabled = false;
                byte[] floorOnly = Capture("floor-only");
                int projected = log.Count(x => x == 1 || x == 2);
                int floor = floorOnly.Count(x => x >= 3);
                int controlProjection = floorOnly.Count(x => x == 1 || x == 2);
                int logDifference = log.Where((v, i) => v != logAgain[i]).Count();
                int standardDifference = standard.Where((v, i) => v != standardAgain[i]).Count();
                string counts = $"floorOnly={floor}, projectionOnFloorOnly={controlProjection}, logProjected={projected}, " +
                    $"standardProjected={standard.Count(x => x == 1 || x == 2)}, logDiff={logDifference}, standardDiff={standardDifference}, " +
                    $"bakeReused={bakeReused}, bakeImports={bakeImports}";
                File.WriteAllText(Path.Combine(directory, "counts.txt"), counts);
                TestContext.WriteLine(directory + " " + counts);
                Assert.That(floor, Is.GreaterThan(MinimumDecalPixels), counts);
                Assert.That(controlProjection, Is.Zero, counts);
                Assert.That(projected, Is.GreaterThan(MinimumDecalPixels), counts);
                Assert.That(standard.Count(x => x == 1 || x == 2), Is.GreaterThan(MinimumDecalPixels), counts);
                Assert.That(logDifference, Is.Zero, counts);
                Assert.That(standardDifference, Is.Zero, counts);
                Assert.That(bakeReused, Is.True, counts);
            }
            finally
            {
                RadialBakeReuseImportObserver.Stop();
                scope?.Dispose();
                RadialGlobalRenderSystem.WarpEnabled = wasEnabled;
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (previous.Any(s => s.isLoaded && s.isActive && !string.IsNullOrEmpty(s.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        /// <summary>H2 の深度で描いた床へも、従来の深度と同じ場所にデカールが出ることを、保存形式ごとに確かめます。</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator H2Depth_DrawsTheSameDecalAsTheExistingEncoding()
        {
            if (!OmniCameraDepthSampling.SupportsH2Device || !OmniCameraDepthSampling.UseH2)
                Assert.Ignore("H2 is not available on this device.");
            string directory = Path.Combine("TestResults", "DecalMatrix", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-h2");
            Directory.CreateDirectory(directory);
            var previousPipeline = QualitySettings.renderPipeline;
            var source = (UniversalRenderPipelineAsset)UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            bool wasEnabled = RadialGlobalRenderSystem.WarpEnabled;
            UniversalRenderPipelineAsset pipeline = null;
            UniversalRendererData renderer = null;
            var renderers = new List<UniversalRendererData>();
            var features = new List<ScriptableRendererFeature>();
            RadialLoadedScenesScope scope = null;
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DecalScene, OpenSceneMode.Single);
                Camera camera = Find<Camera>(scene, CameraName);
                DecalProjector projector = Find<DecalProjector>(scene, ProjectorName);
                RadialGlobalRenderSystem.WarpEnabled = true;
                scope = RadialLoadedScenesScope.Enter(scene);
                yield return Settle(8);
                foreach (var format in new[] { GraphicsFormat.D32_SFloat_S8_UInt, GraphicsFormat.D24_UNorm_S8_UInt, GraphicsFormat.D16_UNorm })
                {
                    pipeline = UnityEngine.Object.Instantiate(source);
                    pipeline.hideFlags = HideFlags.HideAndDontSave;
                    renderer = H2SampleCapture.CloneRenderer(RendererDataAt(ForwardPlusRenderer), true, renderers, features);
                    renderer.depthAttachmentFormat = (DepthFormat)format;
                    renderer.depthTextureFormat = DepthFormat.Depth_32;
                    pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
                    using (var settings = new SerializedObject(pipeline))
                    {
                        var list = settings.FindProperty("m_RendererDataList");
                        list.arraySize = 1;
                        list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                        settings.FindProperty("m_DefaultRendererIndex").intValue = 0;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    QualitySettings.renderPipeline = pipeline;
                    camera.GetUniversalAdditionalCameraData().SetRenderer(0);
                    yield return Settle(4);

                    Color32[] Draw(string name, float encoding)
                    {
                        RenderCamera(camera, Path.Combine(directory, format + "-warm.png"));
                        var pixels = RenderCamera(camera, Path.Combine(directory, format + "-" + name + ".png"), readColors: true);
                        Assert.That(RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet), Is.True);
                        if (encoding < 0)
                            Assert.That(packet.LinearDepthRange.z, Is.EqualTo(encoding), format + " " + name);
                        else
                            Assert.That(packet.LinearDepthRange.z, Is.GreaterThanOrEqualTo(0), format + " " + name);
                        return pixels;
                    }

                    var h2 = Draw("h2", OmniCameraDepthSampling.H2Encoding(format));
                    OmniCameraDepthSampling.ForcePerspectiveDepthForTests = true;
                    Color32[] existing;
                    try { existing = Draw("existing", 0); }
                    finally { OmniCameraDepthSampling.ForcePerspectiveDepthForTests = false; }
                    projector.enabled = false;
                    var floor = Draw("floor", OmniCameraDepthSampling.H2Encoding(format));
                    projector.enabled = true;
                    QualitySettings.renderPipeline = previousPipeline;
                    UnityEngine.Object.DestroyImmediate(pipeline);
                    UnityEngine.Object.DestroyImmediate(renderer);

                    bool Decal(Color32 p) => IsCyan(p) || IsMagenta(p);
                    int drawn = h2.Count(Decal), expected = existing.Count(Decal), control = floor.Count(Decal);
                    int different = h2.Where((p, i) => Decal(p) != Decal(existing[i])).Count();
                    string counts = $"{format} h2={drawn} existing={expected} different={different} withoutProjector={control}";
                    TestContext.WriteLine(directory + " " + counts);
                    Assert.That(control, Is.Zero, counts);
                    Assert.That(expected, Is.GreaterThan(MinimumDecalPixels), counts);
                    Assert.That(different, Is.LessThanOrEqualTo(expected / 100), counts);
                }
            }
            finally
            {
                OmniCameraDepthSampling.ForcePerspectiveDepthForTests = false;
                QualitySettings.renderPipeline = previousPipeline;
                scope?.Dispose();
                RadialGlobalRenderSystem.WarpEnabled = wasEnabled;
                if (pipeline) UnityEngine.Object.DestroyImmediate(pipeline);
                foreach (var item in renderers) if (item) UnityEngine.Object.DestroyImmediate(item);
                foreach (var item in features) if (item) UnityEngine.Object.DestroyImmediate(item);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        /// <param name="managerSwitch">
        /// true: Manager のボタンと同じ API（<see cref="RadialRenderingSwitch.TrySwitch"/> と
        /// <see cref="RadialRenderingSwitch.TrySwitchLoadedSceneCameras"/>）で状態を作ります。
        /// false: この Scene だけを切り替える <see cref="RadialLoadedScenesScope"/> を使います。
        /// </param>
        private static IEnumerator RunMatrix(string scenePath, bool cyanMagenta, int rendererIndex, bool managerSwitch)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "The matrix requires saved scenes before restoring the scene setup.");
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

            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Path.GetFileNameWithoutExtension(scenePath) +
                (rendererIndex == ForwardRenderer ? "-Forward" : "-ForwardPlus") + (managerSwitch ? "-Manager" : "-SceneScope");
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalMatrix", runId));
            Directory.CreateDirectory(directory);
            Func<Color32, bool> isFirst = cyanMagenta ? (Func<Color32, bool>)IsCyan : IsBlue;
            Func<Color32, bool> isSecond = cyanMagenta ? (Func<Color32, bool>)IsMagenta : IsOrange;
            var cells = new List<Cell>();
            RadialLoadedScenesScope radialScope = null;
            bool switchedProject = false;
            try
            {
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                yield return Settle(8);
                Camera camera = Find<Camera>(scene, CameraName);
                DecalProjector projector = Find<DecalProjector>(scene, ProjectorName);
                Transform receiver = Find<Transform>(scene, ReceiverName);
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                Assert.That(radial, Is.Not.Null);
                Assert.That(projector.enabled, Is.True, "The fixture projector must be enabled.");
                var cameraData = camera.GetUniversalAdditionalCameraData();
                cameraData.SetRenderer(rendererIndex);
                UniversalRendererData rendererData = RendererDataAt(rendererIndex);
                Assert.That(rendererData, Is.Not.Null);
                Assert.That(rendererData.renderingMode,
                    Is.EqualTo(rendererIndex == ForwardRenderer ? RenderingMode.Forward : RenderingMode.ForwardPlus),
                    "The renderer index no longer points at the intended rendering path.");
                Assert.That(rendererData.rendererFeatures.Any(feature => feature is DecalRendererFeature && feature.isActive),
                    Is.True, "The renderer must have an active Decal feature, otherwise no decal can be drawn.");

                view = SceneViewTestHost.AcquireLastActive();
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                view.Focus();
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = camera;
                state.ExploreFromSceneView = false;
                view.orthographic = false;

                // S1: 変換前（保存済みの標準状態。Managerの標準へ揃える）。
                var toStandard = RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
                yield return Settle(8);
                yield return CaptureState("S1", toStandard.Succeeded, view, state, camera, radial, projector, receiver,
                    directory, isFirst, isSecond, cells);

                // S2: 変換後・標準表示（変換したまま RadialCamera だけ無効にする）。
                bool s2Ready;
                if (managerSwitch)
                {
                    switchedProject = true;
                    // 標準化の取り込みが続く間に切り替えると、GetDependencies で Unity 内部の 'res' assert が出ます。
                    yield return Settle(2);
                    var toLog = RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                    yield return Settle(8);
                    var camerasOff = RadialRenderingSwitch.TrySwitchLoadedSceneCameras(RadialRenderingSwitch.RenderingMode.Standard);
                    s2Ready = toLog.Succeeded && camerasOff.Succeeded;
                }
                else
                {
                    radialScope = RadialLoadedScenesScope.Enter(scene);
                    yield return Settle(8);
                    radial.enabled = false;
                    s2Ready = true;
                }
                yield return Settle(8);
                yield return CaptureState("S2", s2Ready, view, state, camera, radial, projector, receiver,
                    directory, isFirst, isSecond, cells);

                // S3: 変換後・対数表示。
                bool s3Ready = true;
                if (managerSwitch)
                    s3Ready = RadialRenderingSwitch.TrySwitchLoadedSceneCameras(RadialRenderingSwitch.RenderingMode.Logarithmic).Succeeded;
                else
                    radial.enabled = true;
                yield return Settle(8);
                yield return CaptureState("S3", s3Ready, view, state, camera, radial, projector, receiver,
                    directory, isFirst, isSecond, cells);

                string table = string.Join("\n", cells.Select(cell => cell.ToString()));
                File.WriteAllText(Path.Combine(directory, "result.json"),
                    JsonUtility.ToJson(new Report { scene = scenePath, cells = cells.ToArray() }, true));
                TestContext.WriteLine(directory + "\n" + table);
                Assert.That(cells.All(cell => cell.passed), Is.True,
                    "Some cells do not show the decal. Evidence: " + directory + "\n" + table);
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
                }

                radialScope?.Dispose();
                if (switchedProject)
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
                // 途中で止まると試験用 Scene が dirty のまま残り、同じ Scene を含む構成へ戻しても変更が残ります。先に捨てます。
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        private static IEnumerator CaptureState(
            string stateName, bool stateReady, SceneView view, OmniViewState state, Camera camera, RadialCamera radial,
            DecalProjector projector, Transform receiver, string directory,
            Func<Color32, bool> isFirst, Func<Color32, bool> isSecond, List<Cell> cells)
        {
            string shaderPath = AssetDatabase.GetAssetPath(projector.material.shader);
            bool radialDecal = Omni.Converter.RadialMaterialPreparationService.IsGeneratedRadialDecal(projector.material.shader, out _);
            // 混ざる状態は作らない: S1 は元の Decal Shader、S2/S3 は変換版でなければ、その状態は作れていません。
            stateReady &= radialDecal == (stateName != "S1");
            // 状態の切替が Scene View の設定を書き換えていないかを、設定し直す前に記録します。
            string inherited = DescribeSceneView(view, state);
            state.OverlayHidden = false;
            state.SceneViewMode = SceneViewWarpMode.Radial;
            state.WarpCameraOverride = camera;
            state.ExploreFromSceneView = false;

            // V1: 変形前（比較表示の Standard 側）。
            state.ComparisonMode = true;
            state.StandardDisplayMode = OmniMeshDisplayMode.Shading;
            state.RadialDisplayMode = OmniMeshDisplayMode.None;
            view.LookAtDirect(receiver.position, Quaternion.Euler(60f, 0f, 0f), 6f);
            yield return Repaint(view, 8);
            string v1 = Path.Combine(directory, stateName + "-V1-before-warp.png");
            string v1State = DescribeSceneView(view, state);
            yield return CaptureSceneView(v1);
            Cell v1Cell = Count(stateName, "V1", v1, isFirst, isSecond, stateReady, shaderPath, radialDecal, radial.enabled);
            v1Cell.sceneView = "inherited[" + inherited + "] captured[" + v1State + "] overlay[" +
                Omni.Logical.LinearReferenceMeshRenderer.DescribeStandardDecalOverlayState() + "]";
            // Radial が有効なら、変形前は Standard の代理と重ね描きの Decal で描かれていなければなりません（実物の Projector では証拠にならない）。
            if (radial.enabled) v1Cell.passed &= v1Cell.standardProxies > 0 && v1Cell.standardDecalOverlays > 0;
            cells.Add(v1Cell);

            // V2: 変形後（比較表示の Radial 側）。Radialが有効なら、目を圧縮の中心に置いて写像後の床を見ます。
            state.StandardDisplayMode = OmniMeshDisplayMode.None;
            state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
            bool placed = false;
            if (radial.enabled)
            {
                radial.SetViewScale(1f);
                yield return Repaint(view, 2);
                if (Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state, view, Omni.Logical.SceneViewRenderContext.None, out Omni.Logical.Position3 center) &&
                    center.TryToFloat3(out float3 centerFloat))
                {
                    Vector3 c = new Vector3(centerFloat.x, centerFloat.y, centerFloat.z);
                    Vector3 toFloor = receiver.position - c;
                    Vector3 mappedFloor = c + toFloor.normalized * Mathf.Log(1f + toFloor.magnitude, 2f);
                    Quaternion rotation = Quaternion.LookRotation(mappedFloor - c, Vector3.up);
                    placed = Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, center, rotation, preferObserverWarped: true);
                }
            }
            if (!placed) view.LookAtDirect(receiver.position, Quaternion.Euler(60f, 0f, 0f), 6f);
            yield return Repaint(view, 8);
            string v2 = Path.Combine(directory, stateName + "-V2-after-warp.png");
            string v2State = DescribeSceneView(view, state);
            yield return CaptureSceneView(v2);
            Cell v2Cell = Count(stateName, "V2", v2, isFirst, isSecond, stateReady, shaderPath, radialDecal, radial.enabled);
            v2Cell.sceneView = "placedAtCenter=" + placed + " captured[" + v2State + "]";
            if (radial.enabled) v2Cell.passed &= placed;
            cells.Add(v2Cell);

            // V3: 標準カメラ。通常の描画経路（Camera.Render）で描きます。比較のため SingleCameraRequest の版も残します。
            state.ComparisonMode = false;
            yield return Repaint(view, 4);
            string v3 = Path.Combine(directory, stateName + "-V3-camera.png");
            RenderCamera(camera, v3);
            cells.Add(Count(stateName, "V3", v3, isFirst, isSecond, stateReady, shaderPath, radialDecal, radial.enabled));
            var single = LightingVerificationCaptureService.CaptureHdr(camera, receiver.GetComponent<Renderer>(), directory,
                stateName + "-V3-single-camera-request", 960, 540, requireInputBuffers: false, captureRendererMask: false,
                previewDisplayColor: true);
            string singlePath = Path.Combine(directory, stateName + "-V3-single-camera-request.png");
            Cell singleCell = Count(stateName, "V3-SingleCameraRequest", singlePath, isFirst, isSecond, stateReady,
                shaderPath, radialDecal, radial.enabled);
            singleCell.diagnosticOnly = true;
            singleCell.passed = true;
            cells.Add(singleCell);
        }

        // rendererDataList は ReadOnlySpan で、反復子の中では使えないので分けます。
        private static UniversalRendererData RendererDataAt(int index)
        {
            var pipeline = (UniversalRenderPipelineAsset)UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            return pipeline.rendererDataList[index] as UniversalRendererData;
        }

        /// <summary>撮影時の Scene View の設定と、Scene View のカメラに直前の描画で使われた Radial の packet を文字にします。</summary>
        private static string DescribeSceneView(SceneView view, OmniViewState state)
        {
            string packetText = "none";
            if (view.camera != null && RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                    view.camera.GetEntityId(), out RadialGlobalRenderSystem.SharedCameraPacket packet))
            {
                float eyeOffset = float.NaN;
                if (OmniEditorSpatialBoundary.TryDecodePacketVector(packet.EyeRelative, out Omni.Logical.Vector3 eye) &&
                    eye.TryToFloat3(out float3 eyeFloat))
                {
                    eyeOffset = math.length(eyeFloat);
                }
                packetText = $"enabled={packet.Enabled} center={packet.HasLogicalCenter} eyeOffset={eyeOffset:0.###}";
            }
            return $"comparison={state.ComparisonMode} mode={state.SceneViewMode} hidden={state.OverlayHidden} " +
                $"source={(state.WarpCameraOverride != null ? state.WarpCameraOverride.name : "null")} " +
                $"standard={state.StandardDisplayMode} radial={state.RadialDisplayMode} packet({packetText})";
        }

        /// <summary>Game View と同じ通常の描画経路で、Camera を一度だけ RenderTexture へ描きます。</summary>
        private static Color32[] RenderCamera(Camera camera, string path, bool readColors = false)
        {
            var target = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            var texture = new Texture2D(960, 540, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                target.Create();
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, 960, 540), 0, 0, false);
                texture.Apply(false, false);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return readColors ? texture.GetPixels32() : null;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static Cell Count(string stateName, string viewName, string path,
            Func<Color32, bool> isFirst, Func<Color32, bool> isSecond, bool stateReady, string shaderPath, bool radialDecal,
            bool radialEnabled)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(texture.LoadImage(File.ReadAllBytes(path)), Is.True, path);
                Color32[] pixels = texture.GetPixels32();
                int first = pixels.Count(isFirst);
                int second = pixels.Count(isSecond);
                return new Cell
                {
                    state = stateName, view = viewName, image = Path.GetFileName(path),
                    firstColorPixels = first, secondColorPixels = second, stateReady = stateReady,
                    decalShader = shaderPath, radialDecalShader = radialDecal, radialCameraEnabled = radialEnabled,
                    standardProxies = Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount,
                    standardDecalOverlays = Omni.Logical.LinearReferenceMeshRenderer.StandardDecalOverlayCount,
                    passed = stateReady && first + second > MinimumDecalPixels && first > MinimumDecalPixels / 4 &&
                        second > MinimumDecalPixels / 4,
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>取り込みとコンパイルの更新が終わってから、Editor の更新を指定回数進めます（BRG と Scene View の描画を待つ）。</summary>
        private static IEnumerator Settle(int frames)
        {
            for (int wait = 0; wait < 600 && (EditorApplication.isUpdating || EditorApplication.isCompiling); wait++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
            for (int frame = 0; frame < frames; frame++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                yield return null;
            }
        }

        private static IEnumerator Repaint(SceneView view, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                view.Repaint();
                yield return null;
            }
        }

        private static bool IsCyan(Color32 p) => p.g > 100 && p.b > 100 && p.r < .6f * Math.Min(p.g, p.b);
        private static bool IsMagenta(Color32 p) => p.r > 100 && p.b > 100 && p.g < .6f * Math.Min(p.r, p.b);
        private static bool IsBlue(Color32 p) => p.b > 140 && p.r < 60 && p.g < 110;
        private static bool IsOrange(Color32 p) => p.r > 150 && p.g > 50 && p.g < 130 && p.b < 60;

        [Serializable]
        private sealed class Cell
        {
            public string state, view, image, decalShader, sceneView;
            public int firstColorPixels, secondColorPixels, standardProxies, standardDecalOverlays;
            public bool stateReady, radialDecalShader, radialCameraEnabled, diagnosticOnly, passed;

            public override string ToString() =>
                $"{state} {view,-24} passed={passed}{(diagnosticOnly ? " (diagnostic)" : "")} decal={firstColorPixels}+{secondColorPixels} " +
                $"radialCamera={radialCameraEnabled} radialDecal={radialDecalShader} proxies={standardProxies} overlays={standardDecalOverlays} " +
                $"shader={decalShader}{(string.IsNullOrEmpty(sceneView) ? "" : " sceneView: " + sceneView)}";
        }

        [Serializable]
        private sealed class Report
        {
            public string scene;
            public Cell[] cells;
        }
    }
}
