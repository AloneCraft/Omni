using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Omni.Verification.Editor.AxisTests;
using Omni.Verification.Reference;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>Examples の遠方の前後関係を、標準・対数・CPU で比較するシーンを作ります。</summary>
    public static class DistanceComparisonSceneBuilder
    {
        internal static readonly string ScenePath = OmniProductPaths.Combine("Verification/Examples/Distance_FarSurfaceSeparation.unity");
        internal static readonly string Materials = RenderingRegressionSceneBuilder.Generated + "/DistanceComparison";
        private const int StandardLayer = BasicsComparisonSceneBuilder.StandardLayer;
        private const int RadialLayer = BasicsComparisonSceneBuilder.OmniLayer;
        private const float Near = 0.3f;
        private const float Far = 200000f;
        private const int Width = DistanceComparisonPresentation.ColumnWidth;
        private const int Height = DistanceComparisonPresentation.ColumnHeight;
        private const double Distance = 50000;
        private const double Gap = 472;
        private const string BatchSession = "Omni.DistanceComparison.BuildAndCapture";
        private const string StandardCamera = "Standard camera";
        private const string RadialCameraName = "Logarithmic camera";

        /// <summary>距離比較シーンを再生成します。既存の GUID と開いていたシーンを保持します。</summary>
#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Build Distance Comparison")]
#endif
        private static void BuildFromMenu() => Debug.Log(Build());

        /// <summary>開発用のメニューと Editor 自動化から、距離と共通シーンを再生成します。</summary>
        public static string Build()
        {
            SceneSetup[] previous = RequireCleanEditMode();
            if (!ScenePath.StartsWith("Assets/", StringComparison.Ordinal))
                throw new InvalidOperationException("書き込みできる Omni の開発プロジェクトで再生成してください。");

            try
            {
                BuildSharedCameras();
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var comparison = new Comparison();
                comparison.SetFar(Distance, Gap);
                var owner = new GameObject("Comparison Sample", typeof(LogicalTransform));
                var viewpoint = D05.CreateLogical(owner.transform, "Initial Viewpoint");
                SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
                owner.AddComponent<OmniComparisonSample>().Configure(comparison.StandardRoot, comparison.RadialRoot, viewpoint,
                    new[] { new OmniComparisonSample.SharedScene(cameras) },
                    "Which surface stays in front at a distance?", "遠くでも、手前の面は手前に見える？",
                    "Look for green inside the upper blue surface. The lower pair is the near-distance control.",
                    "上段の青い面に奥の緑が出るか見てください。下段は近距離の対照です。",
                    "Upper: 50 km, 472 m apart. Lower: 12 m, 19 cm apart.",
                    "上：50 km先・面間隔472 m　下：12 m先・面間隔19 cm");

                SaveScene(scene, ScenePath);
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (previous.Length != 0) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return ScenePath;
        }

        private static void BuildSharedCameras()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var owner = new GameObject("Three-column comparison");
            Camera standard = CreateCamera(owner.transform, StandardCamera, StandardLayer);
            standard.gameObject.AddComponent<RadialSwitchExcludedCamera>();
            standard.gameObject.SetActive(false);
            Camera logarithmic = CreateCamera(null, RadialCameraName, RadialLayer);
            logarithmic.nearClipPlane = DistanceComparisonPresentation.LogarithmicCameraNear;
            logarithmic.farClipPlane = DistanceComparisonPresentation.LogarithmicCameraFar;
            logarithmic.gameObject.AddComponent<RadialSwitchExcludedCamera>();
            logarithmic.gameObject.AddComponent<LogicalTransform>();
            // 非アクティブなカメラも Omni の基準カメラ候補に列挙されるため、ひな型のドライバも止めます。
            logarithmic.gameObject.AddComponent<RadialCamera>().enabled = false;
            logarithmic.gameObject.SetActive(false);

            Camera reference = OmniReferenceColumn.Create(null, null, "CPU", new Rect(0, 0, 1, 1));
            reference.transform.SetParent(owner.transform, false);
            reference.enabled = false;
            var view = reference.GetComponent<OmniReferenceView>();
            view.enabled = false;

            var display = owner.AddComponent<Camera>();
            display.enabled = false;
            display.cullingMask = 0;
            display.clearFlags = CameraClearFlags.SolidColor;
            display.backgroundColor = standard.backgroundColor;
            display.allowHDR = false;
            display.allowMSAA = false;
            display.depth = 10;
            owner.AddComponent<RadialSwitchExcludedCamera>();
            ConfigurePanel(owner);
            owner.AddComponent<DistanceComparisonPresentation>().Configure(standard, logarithmic, display, view, CreatePipeline());
            SaveScene(scene, OmniComparisonSceneLoader.SharedCameraPath);
        }

        private static void ConfigurePanel(GameObject owner)
        {
            var legacy = owner.GetComponent<UIDocument>();
            var panel = owner.GetComponent<PanelRenderer>();
            PanelSettings settings = legacy != null ? legacy.panelSettings : panel?.panelSettings;
            settings ??= AssetDatabase.LoadAssetAtPath<PanelSettings>(RenderingRegressionSceneBuilder.PanelSettingsPath);
            if (settings == null) throw new InvalidOperationException("比較画面の PanelSettings が見つかりません。");
            if (panel == null) panel = owner.AddComponent<PanelRenderer>();
            panel.panelSettings = settings;
            panel.enabled = true;
            if (legacy != null) Object.DestroyImmediate(legacy);
        }

        private static void SaveScene(Scene scene, string path)
        {
            D05.EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("シーンを保存できません: " + path);
            if (!string.IsNullOrEmpty(guid) && guid != AssetDatabase.AssetPathToGUID(path))
                throw new IOException("シーンを再生成したときに GUID が変わりました: " + path);
        }

        /// <summary>GPU を有効にした Unity バッチでシーンを再生成し、保存済みシーンを撮り直します。</summary>
        public static void BuildAndCaptureBatch()
        {
            SessionState.SetBool(BatchSession, true);
            ScheduleBatchCapture();
        }

        [InitializeOnLoadMethod]
        private static void ScheduleBatchCapture()
        {
            if (!SessionState.GetBool(BatchSession, false)) return;
            EditorApplication.delayCall -= StartBatchCapture;
            EditorApplication.delayCall += StartBatchCapture;
        }

        private static void StartBatchCapture()
        {
            OmniVerificationEditorRoutine.Start(BuildAndCapture(text =>
            {
                SessionState.SetBool(BatchSession, false);
                Debug.Log(text);
                EditorApplication.Exit(0);
            }), exception =>
            {
                SessionState.SetBool(BatchSession, false);
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            });
        }

        private static IEnumerator BuildAndCapture(Action<string> done)
        {
            Build();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            yield return CaptureLoaded(done);
        }

        /// <summary>開いている Examples の Scene View 表示と、3列の描画を撮影します。</summary>
        public static IEnumerator CaptureLoaded(Action<string> done, bool lightingControls = false)
        {
            Scene scene = SceneManager.GetActiveScene();
            bool distanceExample = scene.path == ScenePath;
            bool apvExample = scene.path == ComparisonAxisApvFixture.DemoScenePath;
            bool decalExample = scene.name == VerificationMigrationExampleBuilder.DecalOctave;
            bool forwardLighting = scene.name is "Lighting_Forward" or "Lighting_ForwardPlus";
            for (int frame = 0; frame < 12 && OmniComparisonSceneLoader.GetPresentation(scene) == null; frame++)
                yield return null;
            var presentation = OmniComparisonSceneLoader.GetPresentation(scene) ??
                throw new InvalidOperationException("Examples の比較シーンを開いてから撮影してください。");
            ComparisonCapture.RequireDepthFormat(presentation);
            string directory = Path.GetFullPath(Path.Combine("Logs",
                distanceExample ? "DistanceComparison" : "ExampleComparison", distanceExample ? "" : scene.name,
                "Capture-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            if (decalExample && Directory.Exists(directory)) directory += "-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(directory);
            if (presentation.Sample.VirtualShadows != null)
            {
                for (int frame = 0; frame < DistanceComparisonPresentation.VirtualShadowSettleFrames &&
                     !presentation.TryGetReadyVirtualShadowPages(out _, out _); frame++)
                    yield return null;
                bool ready = presentation.TryGetReadyVirtualShadowPages(out int standardPages, out int logarithmicPages);
                File.WriteAllText(Path.Combine(directory, "virtual-shadows.txt"),
                    $"ready={ready}\nstandard-pages={standardPages}\nlogarithmic-pages={logarithmicPages}\n");
                if (!ready) throw new InvalidOperationException("標準と対数の両列で VSM の影ページが揃いませんでした。");
            }

            bool? decalGameViewPassed = null;
            if (decalExample)
            {
                yield return CaptureDecalGameView(directory, presentation, passed => decalGameViewPassed = passed);
            }
            else if (!Application.isPlaying)
            {
                bool unlitVfxGeometry = VfxComparisonExampleBuilder.UsesUntexturedGeometry(scene.name);
                bool requireWarmSurfaceInEveryColumn = scene.name is VerificationMigrationExampleBuilder.LunarApproach or
                    BasicsComparisonSceneBuilder.BakedLightsExampleName or "Lighting_VirtualShadowDistance";
                yield return OmniVerificationEditorRoutine.Frames(2);
                yield return CaptureGameView(directory, distanceExample,
                    requireWarmSurfaceInEveryColumn,
                    requireUnlitParticlesInEveryColumn: unlitVfxGeometry,
                    requireNeutralSurfaceInEveryColumn: forwardLighting,
                    requireApvChromaInEveryColumn: apvExample);
                bool gameViewCaptured = File.Exists(Path.Combine(directory, "game-view.png"));
                if (apvExample && !gameViewCaptured)
                    RecordComparisonTargetsBeforeRedraw(directory, presentation);
                if (unlitVfxGeometry && gameViewCaptured)
                    CheckDisplayedUnlitParticles(scene.name, directory, presentation);
                if ((requireWarmSurfaceInEveryColumn || forwardLighting || apvExample) && !gameViewCaptured)
                    throw new InvalidOperationException($"通常の Game View に {scene.name} の3列が表示されていません。 {directory}");
            }
            else if (scene.name == "Terrain_Vegetation")
            {
                yield return CaptureGameView(directory, distanceExample: false, requireWarmSurfaceInEveryColumn: false,
                    requireUnlitParticlesInEveryColumn: false);
            }

            using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
            using (RadialComparisonScope.Apply(scene))
            {
                yield return OmniVerificationEditorRoutine.Frames(8);
                Camera standard = presentation.StandardCamera;
                Camera radial = presentation.LogarithmicCamera;
                OmniReferenceView view = presentation.ReferenceView;
                var visibility = SceneVisibilityManager.instance;
                GameObject[] Surfaces(Transform root) => root.GetComponentsInChildren<Renderer>()
                    .Where(renderer => !presentation.Sample.ReferenceOnly.Contains(renderer))
                    .Select(renderer => renderer.gameObject)
                    .Concat(root.GetComponentsInChildren<Terrain>().Select(terrain => terrain.gameObject)).ToArray();
                GameObject[] standardSurfaces = Surfaces(presentation.Sample.StandardRoot);
                GameObject[] radialSurfaces = Surfaces(presentation.Sample.LogarithmicRoot);
                bool standardHidden = standardSurfaces.Length > 0 && standardSurfaces.All(surface => visibility.IsHidden(surface));
                bool radialVisible = radialSurfaces.Length > 0 && radialSurfaces.All(surface => !visibility.IsHidden(surface));
                bool referenceHidden = visibility.IsHidden(view.Display.gameObject);
                string sceneView = $"standard-hidden={standardHidden}\nlogarithmic-visible={radialVisible}\ncpu-display-hidden={referenceHidden}\nplay-mode={Application.isPlaying}" +
                    $"\nstandard-surfaces={standardSurfaces.Length}\nlogarithmic-surfaces={radialSurfaces.Length}\n" +
                    string.Join("\n", standardSurfaces.Where(surface => !visibility.IsHidden(surface))
                        .Select(surface => "visible-standard=" + surface.name)) + "\n" +
                    string.Join("\n", radialSurfaces.Where(surface => visibility.IsHidden(surface))
                        .Select(surface => "hidden-logarithmic=" + surface.name));
                File.WriteAllText(Path.Combine(directory, "scene-view.txt"), sceneView);
                Terrain[] terrains = presentation.Sample.StandardRoot.GetComponentsInChildren<Terrain>()
                    .Concat(presentation.Sample.LogarithmicRoot.GetComponentsInChildren<Terrain>()).ToArray();
                if (terrains.Length > 0) File.WriteAllLines(Path.Combine(directory, "terrain-state.txt"),
                    terrains.Select(terrain => $"{terrain.transform.parent.name}/{terrain.name}; layer={terrain.gameObject.layer}; shader={terrain.materialTemplate?.shader?.name}; material={terrain.materialTemplate?.name}; height={terrain.drawHeightmap}; foliage={terrain.drawTreesAndFoliage}; children={terrain.transform.childCount}"));
                var decalMasks = new System.Collections.Generic.List<string>();
                void RecordDecal(ScriptableRenderContext context, Camera camera)
                {
                    if (camera == standard || camera == radial) RecordDecalMasks(decalMasks, camera, scene);
                }
                if (decalExample) RenderPipelineManager.beginCameraRendering += RecordDecal;
                ComparisonCapture capture;
                using var apvObservation = apvExample
                    ? ComparisonAxisApvFixture.Observe(presentation) : null;
                try
                {
                    capture = ComparisonCapture.Take(presentation, directory);
                }
                finally
                {
                    if (decalExample)
                    {
                        RenderPipelineManager.beginCameraRendering -= RecordDecal;
                        File.WriteAllLines(Path.Combine(directory, "decal-masks.txt"), decalMasks);
                    }
                }
                ComparisonAxisApvEvaluation apv = null;
                if (apvObservation != null)
                {
                    apv = ComparisonAxisApvFixture.Evaluate(capture, apvObservation);
                    File.WriteAllText(Path.Combine(directory, "apv-comparison.json"), JsonUtility.ToJson(apv, true));
                }
                if (lightingControls)
                {
                    if (Application.isPlaying && terrains.Length > 0)
                    {
                        Material[] grassMaterials = GetGrassMaterials(terrains);
                        if (grassMaterials.Length > 0)
                            yield return CaptureGrassVertexInputs(directory, presentation, terrains, grassMaterials, windPhase: true);
                    }
                    Light[] lights = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>()).ToArray();
                    ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(directory, "without-realtime-shadows"));
                    if (terrains.Length > 0)
                    {
                        var foliage = terrains.Select(terrain => (Terrain: terrain, Visible: terrain.drawTreesAndFoliage)).ToArray();
                        try
                        {
                            foreach (var item in foliage) item.Terrain.drawTreesAndFoliage = false;
                            ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(directory, "terrain-without-foliage-or-shadows"));
                        }
                        finally
                        {
                            foreach (var item in foliage) item.Terrain.drawTreesAndFoliage = item.Visible;
                        }
                    }
                    Light[] enabledLights = lights.Where(light => light.enabled).ToArray();
                    try
                    {
                        foreach (Light light in enabledLights) light.enabled = false;
                        string withoutLights = Path.Combine(directory, "without-scene-lights");
                        ComparisonCapture.Take(presentation, withoutLights);
                        if (Application.isPlaying && terrains.Length > 0)
                            yield return CaptureWithoutGrassWind(withoutLights, presentation, terrains, captureVertexInputs: true);
                    }
                    finally
                    {
                        foreach (Light light in enabledLights) light.enabled = true;
                    }
                    if (Application.isPlaying && terrains.Length > 0)
                        yield return CaptureWithoutGrassWind(directory, presentation, terrains);
                    foreach (var group in lights.Where(light => light.shadows != LightShadows.None &&
                                 light.lightmapBakeType != LightmapBakeType.Baked).GroupBy(light => light.type))
                    {
                        var states = group.Select(light => (Light: light, Shadows: light.shadows)).ToArray();
                        try
                        {
                            foreach (var state in states) state.Light.shadows = LightShadows.None;
                            ComparisonCapture.Take(presentation, Path.Combine(directory, "without-" + group.Key + "-shadows"));
                        }
                        finally
                        {
                            foreach (var state in states) state.Light.shadows = state.Shadows;
                        }
                    }
                    File.WriteAllLines(Path.Combine(directory, "lighting-inputs.txt"), lights
                        .Select(light => $"{light.transform.parent?.name}/{light.name} {light.bakingOutput.lightmapBakeType} " +
                            $"baked={light.bakingOutput.isBaked} shadowmask={light.bakingOutput.occlusionMaskChannel}")
                        .Concat(new[] { presentation.Sample.StandardRoot, presentation.Sample.LogarithmicRoot }
                            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>()
                                .Select(renderer => FormattableString.Invariant(
                                    $"{root.name}/{renderer.name} lightmap={renderer.lightmapIndex} uv={renderer.lightmapScaleOffset}")))));
                }
                var effects = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>())
                    .ToArray();
                bool observedParticles = !scene.name.StartsWith("Vfx_", StringComparison.Ordinal) || effects.Length > 0;
                if (effects.Length > 0)
                {
                    File.WriteAllLines(Path.Combine(directory, "vfx.txt"), effects.SelectMany(VfxModuleVerification.DescribeSimulation));
                    File.WriteAllLines(Path.Combine(directory, "vfx-editor-state.txt"),
                        VfxModuleVerification.DescribePreviewContext(effects, standard, radial));
                    int minimumVfxPixels = IsThinVfx(scene.name) ? 5 : VfxModuleVerification.MinimumForeground;
                    observedParticles = CheckVfxAgainstHiddenControl(directory, presentation, effects, capture, minimumVfxPixels);
                }
                if (scene.name is "Shader_07_ParticlesLit" or "Shader_08_ParticlesSimpleLit" or "Shader_09_ParticlesUnlit")
                {
                    ParticleSystemRenderer[] renderers = ShaderComparisonExampleBuilder.Find<ParticleSystemRenderer>(scene).ToArray();
                    observedParticles &= CheckParticlesAgainstHiddenControl(directory, presentation, renderers, capture);
                }
                yield return RecordDepthProjections(directory, standard, radial);
                if (distanceExample) CheckPixels(directory, capture.Standard, capture.Logarithmic, capture.Reference, capture.CpuHits);
                else CheckExamplePixels(scene.name, directory, capture.DepthFormat, capture.Standard, capture.Logarithmic,
                    capture.Reference, capture.CpuHits, capture.Background, observedParticles,
                    presentation.Sample.RequireGpuImageParity, presentation.Sample.RequireCpuImageParity,
                    presentation.Sample.ExpectStandardClipped,
                    interiorColorMatches: !forwardLighting || ForwardLightingColorMatches(capture),
                    decalGameViewPassed: decalGameViewPassed);
                if (!standardHidden || !radialVisible || !referenceHidden)
                    throw new InvalidOperationException("Scene View の表示状態が期待と一致しません。" + sceneView);
                if (apv != null && !apv.Passed)
                    throw new InvalidOperationException(apv.Detail + " " + directory);
            }

            if (decalGameViewPassed == false)
                throw new InvalidOperationException("通常の Game View で、投影を確認できない列があります。 " + directory);
            done("Comparison captured: " + directory);
        }

        private static bool CheckVfxAgainstHiddenControl(string directory, DistanceComparisonPresentation presentation,
            UnityEngine.VFX.VisualEffect[] effects, ComparisonCapture visible, int minimum)
        {
            // VFX を無効にすると再有効化時に粒子が初期化されるため、描画だけを止めます。
            Renderer[] renderers = effects.Select(effect => effect.GetComponent<Renderer>()).ToArray();
            bool[] original = renderers.Select(renderer => renderer.forceRenderingOff).ToArray();
            var sand = presentation.Sample.LogarithmicRoot.GetComponentInChildren<OmniReferenceTerrainSand>();
            bool sandEnabled = sand != null && sand.enabled;
            try
            {
                foreach (Renderer renderer in renderers) renderer.forceRenderingOff = true;
                if (sandEnabled) sand.enabled = false;
                var hidden = ComparisonCapture.Take(presentation, Path.Combine(directory, "vfx-hidden"));
                int standard = CountChangedPixels(visible.Standard, hidden.Standard);
                int logarithmic = CountChangedPixels(visible.Logarithmic, hidden.Logarithmic);
                int reference = sandEnabled ? CountChangedPixels(visible.Reference, hidden.Reference) : 0;
                File.WriteAllText(Path.Combine(directory, "vfx-visible-pixels.txt"),
                    $"standard={standard}\nlogarithmic={logarithmic}\ncpu={reference}\ncpu-geometry-hits={visible.CpuHits}\nminimum={minimum}\n");
                if (sandEnabled)
                {
                    int overlap = 0;
                    for (int i = 0; i < visible.Reference.Length; i++)
                        if (IsVfxPixelChanged(visible.Reference[i], hidden.Reference[i]) &&
                            IsVfxPixelChanged(visible.Logarithmic[i], hidden.Logarithmic[i]))
                            overlap++;
                    File.AppendAllText(Path.Combine(directory, "vfx-visible-pixels.txt"),
                        $"cpu-logarithmic-overlap={overlap}\ncpu-logarithmic-union={reference + logarithmic - overlap}\n");
                }
                return standard >= minimum && logarithmic >= minimum && (!sandEnabled || reference >= minimum);
            }
            finally
            {
                for (int i = 0; i < renderers.Length; i++) renderers[i].forceRenderingOff = original[i];
                if (sandEnabled)
                {
                    sand.enabled = true;
                    presentation.ReferenceView.RenderNow(visible.Width, visible.Height);
                }
            }
        }

        private static bool CheckParticlesAgainstHiddenControl(string directory, DistanceComparisonPresentation presentation,
            ParticleSystemRenderer[] renderers, ComparisonCapture visible)
        {
            bool[] original = renderers.Select(renderer => renderer.enabled).ToArray();
            File.WriteAllLines(Path.Combine(directory, "particle-systems.txt"), renderers.Select(renderer =>
            {
                ParticleSystem system = renderer.GetComponent<ParticleSystem>();
                return $"layer={renderer.gameObject.layer} name={renderer.name} alive={system.particleCount} " +
                    $"space={system.main.simulationSpace} paused={system.isPaused} enabled={renderer.enabled} " +
                    $"force-off={renderer.forceRenderingOff} shader={renderer.sharedMaterial?.shader?.name} bounds={renderer.bounds}";
            }));
            try
            {
                foreach (var renderer in renderers) renderer.enabled = false;
                var hidden = ComparisonCapture.Take(presentation, Path.Combine(directory, "particles-hidden"));
                int standard = CountChangedPixels(visible.Standard, hidden.Standard);
                int logarithmic = CountChangedPixels(visible.Logarithmic, hidden.Logarithmic);
                File.WriteAllText(Path.Combine(directory, "particle-visible-pixels.txt"),
                    $"standard={standard}\nlogarithmic={logarithmic}\n");
                return standard >= 40 && logarithmic >= 40;
            }
            finally
            {
                for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = original[i];
            }
        }

        private static int CountChangedPixels(Color32[] visible, Color32[] hidden) => visible.Where((color, i) =>
            IsVfxPixelChanged(color, hidden[i])).Count();

        private static bool IsVfxPixelChanged(Color32 visible, Color32 hidden) =>
            Math.Abs(visible.r - hidden.r) + Math.Abs(visible.g - hidden.g) + Math.Abs(visible.b - hidden.b) > 9;

        private static bool IsThinVfx(string sceneName) => sceneName is "Vfx_07_UnlitLine" or "Vfx_08_UnlitLineStrip" or "Vfx_09_UnlitPoint";

        private static IEnumerator CaptureWithoutGrassWind(string directory, DistanceComparisonPresentation presentation, Terrain[] terrains,
            bool captureVertexInputs = false)
        {
            int grassWave = Shader.PropertyToID("_GrassWave");
            var data = terrains.Select(terrain => terrain.terrainData).Where(terrain => terrain != null).Distinct()
                .Select(terrain => (Terrain: terrain, Speed: terrain.wavingGrassSpeed,
                    Amount: terrain.wavingGrassAmount, Strength: terrain.wavingGrassStrength)).ToArray();
            var materials = GetGrassMaterials(terrains)
                .Select(material => (Material: material, Wave: material.GetVector(grassWave))).ToArray();
            if (materials.Length == 0) yield break;
            try
            {
                foreach (var item in data)
                {
                    item.Terrain.wavingGrassSpeed = 0;
                    item.Terrain.wavingGrassAmount = 0;
                    item.Terrain.wavingGrassStrength = 0;
                }
                foreach (var item in materials) item.Material.SetVector(grassWave, new Vector4(0, 0, 0, item.Wave.w));
                string withoutWind = Path.Combine(directory, "without-grass-wind");
                ComparisonCapture.Take(presentation, withoutWind);
                if (captureVertexInputs)
                    yield return CaptureGrassVertexInputs(directory, presentation, terrains, materials.Select(item => item.Material).ToArray());
                else
                {
                    ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(withoutWind, "without-realtime-shadows"));
                    yield return CaptureGrassVertexInputs(withoutWind, presentation, terrains,
                        materials.Select(item => item.Material).ToArray(), lighting: true);
                }
            }
            finally
            {
                foreach (var item in data)
                {
                    item.Terrain.wavingGrassSpeed = item.Speed;
                    item.Terrain.wavingGrassAmount = item.Amount;
                    item.Terrain.wavingGrassStrength = item.Strength;
                }
                foreach (var item in materials) item.Material.SetVector(grassWave, item.Wave);
            }
        }

        private static Material[] GetGrassMaterials(Terrain[] terrains) => terrains.SelectMany(terrain =>
            {
                if (!terrain.TryGetComponent(out RadialTerrainVegetationBinding binding) || terrain.terrainData == null)
                    return Enumerable.Empty<Material>();
                return Enumerable.Range(0, terrain.terrainData.detailPrototypes.Length).Select(binding.GetDetailMaterial);
            }).Where(material => material != null && material.HasProperty("_GrassWave")).Distinct().ToArray();

        private static IEnumerator CaptureGrassVertexInputs(string directory, DistanceComparisonPresentation presentation, Terrain[] terrains,
            Material[] materials, bool windPhase = false, bool lighting = false)
        {
            if (!GraphicsSettings.TryGetRenderPipelineSettings<UniversalRenderPipelineRuntimeTerrainShaders>(out var resources))
                throw new InvalidOperationException("URP の草のシェーダー設定が見つかりません。");

            Shader nativeGrass = resources.terrainDetailGrassShader;
            Shader nativeBillboard = resources.terrainDetailGrassBillboardShader;
            int probeHeight = Shader.PropertyToID("_OmniGrassProbeHeight");
            float previousProbeHeight = Shader.GetGlobalFloat(probeHeight);
            int probeLighting = Shader.PropertyToID("_OmniGrassProbeLighting");
            float previousProbeLighting = Shader.GetGlobalFloat(probeLighting);
            var original = materials.Select(material => (Material: material, Shader: material.shader)).ToArray();
            var probes = new System.Collections.Generic.List<Shader>();
            const string encodePhase = @"
float _OmniGrassProbeComponent;

float4 OmniEncodeGrassPhase(float phase)
{
    float code = clamp(floor(phase * 512 + 32768.5), 0, 65535);
    float high = floor(code / 256);
    float3 rgb = float3(code - high * 256, high, 231) / 255;
#ifndef UNITY_COLORSPACE_GAMMA
    rgb = SRGBToLinear(rgb);
#endif
    return float4(rgb, 1);
}
";
            const string encodeLighting = @"
float _OmniGrassProbeLighting;

half4 OmniEncodeGrassLighting(InputData inputData, SurfaceData surface)
{
    Light light = GetMainLight(inputData, CalculateShadowMask(inputData), CreateAmbientOcclusionFactor(inputData, surface));
    if (_OmniGrassProbeLighting < 0.5)
        return half4(saturate(dot(inputData.normalWS, light.direction)), light.color.g * 0.5, light.distanceAttenuation, 1);
    if (_OmniGrassProbeLighting < 1.5)
        return half4(inputData.bakedGI.g, light.shadowAttenuation, surface.albedo.g, 1);
    if (_OmniGrassProbeLighting < 2.5)
        return half4(0.5 + 4 * inputData.normalWS.x, inputData.normalWS.y, 0.5 + 4 * inputData.normalWS.z, 1);
    return half4(0.5 + 0.5 * light.direction, 1);
}
";
            try
            {
                resources.terrainDetailGrassShader = NativeProbe(nativeGrass, "Grass");
                resources.terrainDetailGrassBillboardShader = NativeProbe(nativeBillboard, "Billboard");
                foreach (var group in original.GroupBy(item => item.Shader))
                {
                    string source = WithProbeName(group.Key, "Radial");
                    string marker = "outputColor = finalColor;";
                    if (!source.Contains(marker, StringComparison.Ordinal))
                        throw new InvalidOperationException("対数の草の描画出力を見つけられません。");
                    if (windPhase || lighting)
                        source = source.Replace("            void LitPassFragment(",
                            (windPhase ? encodePhase : encodeLighting) + "\n            void LitPassFragment(");
                    string output = windPhase ? "outputColor = OmniEncodeGrassPhase(OmniGrassWaveParameters()[(uint)_OmniGrassProbeComponent]);" :
                        lighting ? "outputColor = OmniEncodeGrassLighting(inputData, surfaceData);" :
                        "outputColor = half4(input.grassTint.rg * half2(0.25, 1), normalWS.y * 0.4 + 0.5, 1);";
                    Shader probe = CreateProbe(source.Replace(marker, output));
                    foreach (var item in group) item.Material.shader = probe;
                }
                foreach (Terrain terrain in terrains) terrain.Flush();
                if (lighting)
                {
                    string lightingDirectory = Path.Combine(directory, "grass-lighting-inputs");
                    Shader.SetGlobalFloat(probeLighting, 0);
                    ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(lightingDirectory, "direct"));
                    Shader.SetGlobalFloat(probeLighting, 1);
                    ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(lightingDirectory, "gi-shadow-albedo"));
                    Shader.SetGlobalFloat(probeLighting, 2);
                    ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(lightingDirectory, "normal"));
                    Shader.SetGlobalFloat(probeLighting, 3);
                    ComparisonCapture.TakeWithoutRealtimeShadows(presentation, Path.Combine(lightingDirectory, "light-direction"));
                    yield break;
                }
                if (windPhase)
                {
                    string phaseDirectory = Path.Combine(directory, "grass-wind-phase");
                    var samples = new System.Collections.Generic.List<string> { "speed,amount,strength,component,frame,time,standard,logarithmic" };
                    int grassWave = Shader.PropertyToID("_GrassWave");
                    int component = Shader.PropertyToID("_OmniGrassProbeComponent");
                    float originalComponent = Shader.GetGlobalFloat(component);
                    var terrainSpeeds = terrains.Select(terrain => terrain.terrainData).Where(data => data != null).Distinct()
                        .Select(data => (Data: data, Speed: data.wavingGrassSpeed, Amount: data.wavingGrassAmount,
                            Strength: data.wavingGrassStrength)).ToArray();
                    var materialWaves = materials.Select(material => (Material: material, Wave: material.GetVector(grassWave))).ToArray();
                    try
                    {
                        Shader.SetGlobalFloat(component, 0);
                        for (int frame = 0; frame < 4; frame++)
                        {
                            // The native detail renderer picks up the probe shader on Flush. Check if Flush also resets its clock.
                            if (frame == 2)
                                foreach (Terrain terrain in terrains) terrain.Flush();
                            yield return OmniVerificationEditorRoutine.Frames(20);
                            string label = frame < 2 ? "initial-flush" : "second-flush";
                            var capture = ComparisonCapture.Take(presentation, Path.Combine(phaseDirectory, label, frame.ToString(CultureInfo.InvariantCulture)));
                            var settings = terrainSpeeds[0];
                            samples.Add(FormattableString.Invariant($"{settings.Speed:R},{settings.Amount:R},{settings.Strength:R},{label},{Time.frameCount},{Time.timeAsDouble:R},{DecodePhase(capture.Standard):R},{DecodePhase(capture.Logarithmic):R}"));
                        }
                        foreach (var settings in new[] { (Speed: 0.5f, Amount: 0.3f, Strength: 0.7f),
                                     (Speed: 0.25f, Amount: 0.3f, Strength: 0.7f), (Speed: 1f, Amount: 0.3f, Strength: 0.7f),
                                     (Speed: 0.5f, Amount: 0.6f, Strength: 0.7f), (Speed: 0.5f, Amount: 0.3f, Strength: 0.35f) })
                        {
                            foreach (var item in terrainSpeeds)
                            {
                                item.Data.wavingGrassSpeed = settings.Speed;
                                item.Data.wavingGrassAmount = settings.Amount;
                                item.Data.wavingGrassStrength = settings.Strength;
                            }
                            foreach (var item in materialWaves)
                                item.Material.SetVector(grassWave, new Vector4(settings.Speed, settings.Amount, settings.Strength, item.Wave.w));
                            foreach (Terrain terrain in terrains) terrain.Flush();
                            string speedDirectory = Path.Combine(phaseDirectory,
                                FormattableString.Invariant($"{settings.Speed:R}-{settings.Amount:R}-{settings.Strength:R}"));
                            Shader.SetGlobalFloat(component, 0);
                            for (int frame = 0; frame < 4; frame++)
                            {
                                yield return OmniVerificationEditorRoutine.Frames(20);
                                TakeSample("time", frame.ToString(CultureInfo.InvariantCulture));
                            }
                            Shader.SetGlobalFloat(component, 1);
                            TakeSample("size", "size");
                            Shader.SetGlobalFloat(component, 2);
                            TakeSample("bending", "bending");

                            void TakeSample(string name, string folder)
                            {
                                var capture = ComparisonCapture.Take(presentation, Path.Combine(speedDirectory, folder));
                                samples.Add(FormattableString.Invariant($"{settings.Speed:R},{settings.Amount:R},{settings.Strength:R},{name},{Time.frameCount},{Time.timeAsDouble:R},{DecodePhase(capture.Standard):R},{DecodePhase(capture.Logarithmic):R}"));
                            }
                        }
                    }
                    finally
                    {
                        Shader.SetGlobalFloat(component, originalComponent);
                        foreach (var item in terrainSpeeds)
                        {
                            item.Data.wavingGrassSpeed = item.Speed;
                            item.Data.wavingGrassAmount = item.Amount;
                            item.Data.wavingGrassStrength = item.Strength;
                        }
                        foreach (var item in materialWaves) item.Material.SetVector(grassWave, item.Wave);
                    }
                    File.WriteAllLines(Path.Combine(phaseDirectory, "phase.csv"), samples);
                    yield break;
                }
                string probeDirectory = Path.Combine(directory, "grass-source-vertex-inputs");
                Shader.SetGlobalFloat(probeHeight, 0);
                ComparisonCapture vertexInputs = ComparisonCapture.Take(presentation, probeDirectory);
                File.WriteAllLines(Path.Combine(probeDirectory, "terrain-prototypes.txt"), terrains
                    .Select(terrain => terrain.terrainData).Where(data => data != null).Distinct()
                    .SelectMany(data => data.detailPrototypes.Select((prototype, index) => FormattableString.Invariant(
                        $"{data.name}[{index}] mode={prototype.renderMode} healthy={prototype.healthyColor} dry={prototype.dryColor} noise={prototype.noiseSpread:R} seed={prototype.noiseSeed}"))));
                var detailColors = terrains.Select(terrain => terrain.terrainData).Where(data => data != null).Distinct()
                    .Select(data => (Data: data, Prototypes: data.detailPrototypes)).ToArray();
                try
                {
                    foreach (var item in detailColors)
                        item.Data.detailPrototypes = item.Prototypes.Select(prototype => prototype.usePrototypeMesh ? prototype :
                            new DetailPrototype(prototype) { dryColor = prototype.healthyColor }).ToArray();
                    foreach (Terrain terrain in terrains) terrain.Flush();
                    ComparisonCapture sameColors = ComparisonCapture.Take(presentation, Path.Combine(probeDirectory, "same-healthy-dry-color"));
                    WriteGrassInstanceSamples(probeDirectory, presentation, vertexInputs, sameColors);
                    Shader.SetGlobalFloat(probeHeight, 1);
                    ComparisonCapture.Take(presentation, Path.Combine(probeDirectory, "same-color-with-blade-height"));
                }
                finally
                {
                    foreach (var item in detailColors) item.Data.detailPrototypes = item.Prototypes;
                }
            }
            finally
            {
                Shader.SetGlobalFloat(probeHeight, previousProbeHeight);
                Shader.SetGlobalFloat(probeLighting, previousProbeLighting);
                resources.terrainDetailGrassShader = nativeGrass;
                resources.terrainDetailGrassBillboardShader = nativeBillboard;
                foreach (var item in original) item.Material.shader = item.Shader;
                foreach (Terrain terrain in terrains) terrain.Flush();
                foreach (Shader probe in probes) UnityEngine.Object.DestroyImmediate(probe);
            }

            Shader NativeProbe(Shader shader, string suffix)
            {
                const string fragment = "#pragma fragment LitPassFragmentGrass";
                string vertexFunction = suffix == "Billboard" ? "WavingGrassBillboardVert" : "WavingGrassVert";
                string vertex = "#pragma vertex " + vertexFunction;
                string source = WithProbeName(shader, suffix);
                int forward = source.IndexOf(fragment, StringComparison.Ordinal);
                int end = forward < 0 ? -1 : source.IndexOf("ENDHLSL", forward, StringComparison.Ordinal);
                int vertexIndex = source.IndexOf(vertex, StringComparison.Ordinal);
                if (end < 0 || vertexIndex < 0 || vertexIndex > forward)
                    throw new InvalidOperationException("標準の草の Forward パスを見つけられません。");
                string output = windPhase ? "return OmniEncodeGrassPhase(_OmniGrassProbeComponent < 0.5 ? _WaveAndDistance.x : (_OmniGrassProbeComponent < 1.5 ? _WaveAndDistance.y : _WaveAndDistance.z));" :
                    lighting ? "InputData lightingInput; InitializeInputData(input, lightingInput); return OmniEncodeGrassLighting(lightingInput, surface);" :
                    "return half4(input.color.rg * half2(0.25, 1), lerp(normalize(input.normal).y * 0.4 + 0.5, input.uv.y, _OmniGrassProbeHeight), 1);";
                source = source.Insert(end, (windPhase ? encodePhase : lighting ? encodeLighting : "float _OmniGrassProbeHeight;\n") + @"
GrassVertexOutput OmniGrassSourceProbeVertex(GrassVertexInput input)
{
    GrassVertexOutput output = NATIVE_GRASS_VERTEX(input);
    GRASS_PROBE_VERTEX
    return output;
}

half4 OmniGrassInputProbe(GrassVertexOutput input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    SurfaceData surface;
    InitializeSimpleLitSurfaceData(input, surface);
    GRASS_PROBE_OUTPUT
}
".Replace("GRASS_PROBE_OUTPUT", output)
                    .Replace("GRASS_PROBE_VERTEX", lighting ? string.Empty : "output.color.rgb = input.color.rgb;"));
                source = source.Remove(forward, fragment.Length).Insert(forward, "#pragma fragment OmniGrassInputProbe");
                source = source.Remove(vertexIndex, vertex.Length).Insert(vertexIndex, "#pragma vertex OmniGrassSourceProbeVertex")
                    .Replace("NATIVE_GRASS_VERTEX", vertexFunction);
                return CreateProbe(source);
            }

            static string WithProbeName(Shader shader, string suffix)
            {
                string path = AssetDatabase.GetAssetPath(shader);
                string directory = Path.GetDirectoryName(path).Replace('\\', '/');
                string source = File.ReadAllText(path)
                    .Replace($"Shader \"{shader.name}\"", $"Shader \"Hidden/Omni/GrassInputProbe/{suffix}\"");
                return System.Text.RegularExpressions.Regex.Replace(source,
                    "(#include(?:_with_pragmas)? +\")(?!(?:Assets|Packages)/)([^\"]+)(\")",
                    match => match.Groups[1].Value + directory + "/" + match.Groups[2].Value + match.Groups[3].Value);
            }

            Shader CreateProbe(string source)
            {
                Shader shader = ShaderUtil.CreateShaderAsset(source);
                if (shader == null) throw new InvalidOperationException("草の頂点入力を測定するシェーダーを作成できません。");
                probes.Add(shader);
                if (ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("草の頂点入力を測定するシェーダーをコンパイルできません。 " + shader.name);
                return shader;
            }

            static double DecodePhase(Color32[] pixels)
            {
                var codes = pixels.Where(pixel => pixel.b == 231).Select(pixel => (int)pixel.r + 256 * pixel.g)
                    .GroupBy(code => code).OrderByDescending(group => group.Count()).FirstOrDefault();
                if (codes == null || codes.Count() < 50)
                    throw new InvalidOperationException("草の入力画像で風の時間値を確認できません。");
                return (codes.Key - 32768) / 512.0;
            }
        }

        private static void WriteGrassInstanceSamples(string directory, DistanceComparisonPresentation presentation,
            ComparisonCapture inputs, ComparisonCapture sameColors)
        {
            Camera camera = presentation.StandardCamera;
            var rows = new System.Collections.Generic.List<string>
            {
                "terrain,prototype,localX,localZ,pixelX,pixelY,widthRatio,heightRatio,rotation,localNoise,worldNoise,nativeGain,nativeDryRatio",
            };
            Terrain[] terrains = presentation.Sample.StandardRoot.GetComponentsInChildren<Terrain>();
            for (int terrainIndex = 0; terrainIndex < terrains.Length; terrainIndex++)
            {
                Terrain terrain = terrains[terrainIndex];
                TerrainData data = terrain.terrainData;
                DetailPrototype[] prototypes = data.detailPrototypes;
                for (int index = 0; index < prototypes.Length; index++)
                {
                    DetailPrototype prototype = prototypes[index];
                    if (prototype.usePrototypeMesh) continue;
                    for (int patchZ = 0; patchZ < data.detailPatchCount; patchZ++)
                    for (int patchX = 0; patchX < data.detailPatchCount; patchX++)
                    foreach (DetailInstanceTransform instance in data.ComputeDetailInstanceTransforms(patchX, patchZ, index,
                                 terrain.detailObjectDensity, out _))
                    {
                        Vector3 world = terrain.transform.TransformPoint(new Vector3(instance.posX,
                            instance.posY + instance.scaleY * 0.4f, instance.posZ));
                        Vector3 viewport = camera.WorldToViewportPoint(world);
                        int x = Mathf.FloorToInt(viewport.x * inputs.Width);
                        int y = Mathf.FloorToInt(viewport.y * inputs.Height);
                        if (viewport.z <= 0 || (uint)x >= (uint)inputs.Width || (uint)y >= (uint)inputs.Height) continue;
                        int pixel = y * inputs.Width + x;
                        Color32 varied = inputs.Standard[pixel];
                        Color32 constant = sameColors.Standard[pixel];
                        if (constant.r != 0 || constant.g <= 200 || constant.b != 243 || varied.b != 243 || varied.r == 0) continue;
                        float gain = Mathf.GammaToLinearSpace(constant.g / 255f);
                        float dryRatio = 4f * Mathf.GammaToLinearSpace(varied.r / 255f) / gain;
                        float widthRatio = Mathf.InverseLerp(prototype.minWidth, prototype.maxWidth, instance.scaleXZ);
                        float heightRatio = Mathf.InverseLerp(prototype.minHeight, prototype.maxHeight, instance.scaleY);
                        float spread = prototype.noiseSpread;
                        float localNoise = Mathf.PerlinNoise(instance.posX * spread, instance.posZ * spread);
                        float worldNoise = Mathf.PerlinNoise(world.x * spread, world.z * spread);
                        rows.Add(FormattableString.Invariant($"{terrainIndex},{index},{instance.posX:R},{instance.posZ:R},{x},{y},{widthRatio:R},{heightRatio:R},{instance.rotationY:R},{localNoise:R},{worldNoise:R},{gain:R},{dryRatio:R}"));
                    }
                }
            }
            File.WriteAllLines(Path.Combine(directory, "grass-instance-samples.csv"), rows);
        }

        private static void RecordDecalMasks(System.Collections.Generic.List<string> output, Camera camera, Scene scene)
        {
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            object shared = typeof(DecalRendererFeature).GetField("sharedDecalEntityManager", Flags)?.GetValue(null);
            object manager = shared?.GetType().GetField("m_DecalEntityManager", Flags)?.GetValue(shared);
            IList entities = manager?.GetType().GetField("entityChunks", Flags)?.GetValue(manager) as IList;
            IList cached = manager?.GetType().GetField("cachedChunks", Flags)?.GetValue(manager) as IList;
            var liveMask = typeof(GameObject).GetProperty("sceneCullingMask", Flags);
            var handleProperty = typeof(DecalProjector).GetProperty("decalEntity", Flags);
            output.Add($"{camera.name} camera=0x{camera.overrideSceneCullingMask:X16}, " +
                $"layers=0x{camera.cullingMask:X8}, scene=0x{EditorSceneManager.GetSceneCullingMask(scene):X16}, " +
                $"gameview=0x{SceneCullingMasks.GameViewObjects:X16}");
            foreach (DecalProjector projector in ShaderComparisonExampleBuilder.Find<DecalProjector>(scene))
            {
                bool hidden = SceneVisibilityManager.instance.IsHidden(projector.gameObject);
                object handle = handleProperty?.GetValue(projector);
                object index = handle?.GetType().GetField("index", Flags)?.GetValue(handle);
                object version = handle?.GetType().GetField("version", Flags)?.GetValue(handle);
                output.Add($"{projector.name} layer={projector.gameObject.layer}, material={projector.material.name}, " +
                    $"native=0x{liveMask?.GetValue(projector.gameObject):X16}, visibleInScene={projector.visibleInScene}, hidden={hidden}, " +
                    $"handle={index}/{version}, nativePass={projector.material.FindPass("DBufferProjector")}");
            }
            for (int index = 0; index < (entities?.Count ?? 0); index++)
            {
                object entityChunk = entities[index];
                object cachedChunk = cached[index];
                var projectors = (DecalProjector[])entityChunk.GetType().GetField("decalProjectors", Flags).GetValue(entityChunk);
                var masks = (Unity.Collections.NativeArray<ulong>)cachedChunk.GetType().GetField("sceneLayerMasks", Flags).GetValue(cachedChunk);
                for (int item = 0; item < projectors.Length && item < masks.Length; item++)
                {
                    DecalProjector projector = projectors[item];
                    if (projector != null && projector.gameObject.scene == scene)
                        output.Add($"URP layer={projector.gameObject.layer} cached=0x{masks[item]:X16}");
                }
            }
        }

        private static IEnumerator RecordDepthProjections(string directory, Camera standard, Camera radial)
        {
            Camera sceneView = SceneView.lastActiveSceneView?.camera;
            string sceneProjection = "Scene View: unavailable";
            string radialProjection = "Game View (logarithmic): unavailable";
            string standardProjection = "Game View (standard): unavailable";
            void Record(ScriptableRenderContext context, Camera camera)
            {
                if (camera != radial && camera != standard && camera != sceneView) return;
                Matrix4x4 gpu = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
                FrustumPlanes clip = camera.projectionMatrix.decomposeProjection;
                string details = FormattableString.Invariant(
                    $"projectionNear={clip.zNear:R} projectionFar={clip.zFar:R} fov={camera.fieldOfView:R} gpuM22={gpu.m22:R} gpuM23={gpu.m23:R}");
                if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
                {
                    int rendererIndex = -1;
                    if (camera != sceneView && camera.TryGetComponent(out UniversalAdditionalCameraData additional))
                    {
                        using var cameraData = new SerializedObject(additional);
                        rendererIndex = cameraData.FindProperty("m_RendererIndex").intValue;
                    }
                    if (rendererIndex < 0)
                    {
                        using var assetData = new SerializedObject(pipeline);
                        rendererIndex = assetData.FindProperty("m_DefaultRendererIndex").intValue;
                    }
                    var renderer = pipeline.rendererDataList[rendererIndex] as UniversalRendererData;
                    details += $" pipeline={pipeline.name} renderer={renderer?.name} depthAttachment={renderer?.depthAttachmentFormat}";
                }
                if (camera == standard) standardProjection = "Game View (standard): " + details;
                else if (camera == radial) radialProjection = "Game View (logarithmic): " + details;
                else sceneProjection = "Scene View: " + details;
            }

            // Render コールバック内で採取し、Omni が描画後に復元する前の投影を残します。
            RenderPipelineManager.beginCameraRendering += Record;
            try
            {
                standard.Render();
                radial.Render();
                yield return OmniVerificationEditorRoutine.Frames(4);
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Record;
            }
            File.WriteAllLines(Path.Combine(directory, "depth-projections.txt"), new[] { standardProjection, radialProjection, sceneProjection });
        }

        private static void CheckDisplayedUnlitParticles(string sceneName, string directory, DistanceComparisonPresentation presentation)
        {
            // Game View が実際に使った列の画像を、撮影用に描き直す前に調べます。
            OmniReferenceView view = presentation.ReferenceView;
            var cpu = view.LastImage;
            if (cpu == null || cpu.Width != DistanceComparisonPresentation.ColumnWidth ||
                cpu.Height != DistanceComparisonPresentation.ColumnHeight)
                throw new InvalidOperationException("Game View の CPU 見本の解像度が比較カメラと異なります。 " + directory);

            string result = Path.Combine(directory, "game-view-columns");
            Directory.CreateDirectory(result);
            Camera standard = presentation.StandardCamera;
            CheckExamplePixels(sceneName, result, presentation.ComparisonDepthFormat,
                ComparisonCapture.Read(standard.targetTexture, out _),
                ComparisonCapture.Read(presentation.LogarithmicCamera.targetTexture, out _),
                ComparisonCapture.Read(view.GetComponent<Camera>().targetTexture, out _), cpu.HitPixels,
                standard.backgroundColor, observedParticles: true, requireGpuImageParity: true, requireCpuImageParity: true);
        }

        private static readonly Type GameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
        private static readonly FieldInfo GameViewTexture = GameViewType?.GetField("m_RenderTexture", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>比較世代の最初の採点可能な Game View を観測し、欠落があればその場で保存します。</summary>
        internal static IEnumerator CaptureDecalGameView(string directory, DistanceComparisonPresentation presentation, Action<bool> done)
        {
            Directory.CreateDirectory(directory);
            string reportPath = Path.Combine(directory, "game-view-decal-pixels.txt");
            var observations = new System.Collections.Generic.List<string>();
            var observation = new DecalGameViewObservation();
            bool connected = presentation.TryGetDisplaySnapshot(out var snapshot);
            long generation = snapshot.Generation;
            string samplePath = snapshot.Sample != null ? snapshot.Sample.gameObject.scene.path : string.Empty;
            EditorWindow lastView = null;
            RenderTexture lastTexture = null;
            string reason = connected ? "GameViewUnavailable" : "ComparisonGenerationUnavailable";
            EditorWindow[] views = connected && GameViewTexture != null
                ? Resources.FindObjectsOfTypeAll(GameViewType).OfType<EditorWindow>().ToArray() : Array.Empty<EditorWindow>();

            foreach (EditorWindow view in views)
            {
                for (int frame = 0; frame < 8; frame++)
                {
                    // Play の CPU が見本を生成した後の通常フレームを待ちます。
                    bool cpuReady = !Application.isPlaying || presentation.ReferenceView.LastImage != null;
                    view.Repaint();
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return OmniVerificationEditorRoutine.Frames(1);
                    if (!presentation.TryGetDisplaySnapshot(out snapshot) || snapshot.Generation != generation)
                    {
                        reason = $"ComparisonGenerationChanged expected={generation} observed={snapshot.Generation} scene={samplePath}";
                        snapshot = default;
                        break;
                    }
                    lastView = view;
                    lastTexture = view != null ? GameViewTexture.GetValue(view) as RenderTexture : null;
                    if (!cpuReady)
                    {
                        reason = "CpuReferenceNotReady";
                        observations.Add($"frame={frame} outcome=Unavailable reason={reason}");
                        continue;
                    }
                    if (lastTexture == null || !lastTexture.IsCreated() || lastTexture.width < 3 || lastTexture.height < 1)
                    {
                        reason = "GameViewTextureUnavailable";
                        observations.Add($"frame={frame} outcome=Unavailable reason={reason}");
                        continue;
                    }

                    bool bindingsMatch = snapshot.Standard.MatchesBinding && snapshot.Logarithmic.MatchesBinding && snapshot.Reference.MatchesBinding;
                    Color32[] pixels;
                    byte[] png;
                    try { pixels = ComparisonCapture.Read(lastTexture, out png, flipVertically: SystemInfo.graphicsUVStartsAtTop); }
                    catch (Exception exception)
                    {
                        reason = "GameViewReadbackUnavailable";
                        observations.Add($"frame={frame} outcome=Unavailable reason={reason} detail={exception.GetType().Name}: {exception.Message}");
                        continue;
                    }
                    if (!observation.TryObserve(pixels, lastTexture.width, bindingsMatch))
                    {
                        reason = "GameViewPixelsUnavailable";
                        observations.Add($"frame={frame} outcome=Unavailable reason={reason}");
                        continue;
                    }
                    bool passed = observation.Passed == true;
                    observations.Add($"frame={frame} width={lastTexture.width} height={lastTexture.height} outcome={(passed ? "Passed" : "Failed")} " +
                        $"floor-green-standard-logarithmic-cpu={string.Join(",", observation.FloorGreen)} " +
                        $"blue-standard-logarithmic-cpu={string.Join(",", observation.ProjectionBlue)}");
                    File.WriteAllLines(reportPath, observations);
                    if (passed) File.WriteAllBytes(Path.Combine(directory, "game-view.png"), png);
                    else DecalGameViewDiagnostic.Save(directory, snapshot, observation, view, lastTexture, png,
                        bindingsMatch ? "FloorOrProjectionMissingInGameView" : "ComparisonColumnBindingMismatch");
                    done(passed);
                    yield break;
                }
                if (snapshot.Generation != generation) break;
            }

            if (observations.Count == 0) observations.Add($"game-view=unavailable outcome=Unavailable reason={reason}");
            File.WriteAllLines(reportPath, observations);
            DecalGameViewDiagnostic.Save(directory, snapshot, observation, lastView, lastTexture, null, reason);
            done(false);
        }

        private static IEnumerator CaptureGameView(string directory, bool distanceExample, bool requireWarmSurfaceInEveryColumn,
            bool requireUnlitParticlesInEveryColumn,
            bool requireNeutralSurfaceInEveryColumn = false, bool requireApvChromaInEveryColumn = false)
        {
            if (GameViewTexture == null) yield break;
            string columnReport = requireApvChromaInEveryColumn ? "game-view-apv-pixels.txt" :
                requireNeutralSurfaceInEveryColumn ? "game-view-neutral-pixels.txt" :
                requireWarmSurfaceInEveryColumn ? "game-view-warm-pixels.txt" : null;
            var columnObservations = columnReport == null ? null : new System.Collections.Generic.List<string>();
            foreach (EditorWindow view in Resources.FindObjectsOfTypeAll(GameViewType).OfType<EditorWindow>())
            {
                for (int frame = 0; frame < 8; frame++)
                {
                    view.Repaint();
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return OmniVerificationEditorRoutine.Frames(1);
                    if (GameViewTexture.GetValue(view) is not RenderTexture target || !target.IsCreated())
                    {
                        columnObservations?.Add($"frame={frame} render-texture=unavailable");
                        continue;
                    }
                    Color32[] pixels = ComparisonCapture.Read(target, out byte[] png, flipVertically: SystemInfo.graphicsUVStartsAtTop);
                    if (requireApvChromaInEveryColumn)
                    {
                        if (!ObserveGameViewApv(pixels, target.width, target.height, frame, columnObservations))
                        {
                            File.WriteAllBytes(Path.Combine(directory, "game-view-unmatched.png"), png);
                            continue;
                        }
                    }
                    else if (columnReport != null || requireUnlitParticlesInEveryColumn)
                    {
                        var columns = new int[3];
                        for (int index = 0; index < pixels.Length; index++)
                        {
                            Color32 color = pixels[index];
                            // ラベルを避け、描画領域から粒子か床の中間色を観測します。
                            int y = index / target.width;
                            bool inside = y > target.height / 4 && y < 3 * target.height / 4;
                            bool subject = requireUnlitParticlesInEveryColumn ? inside && color.r >= 170 && color.r == color.g && color.r == color.b
                                : requireNeutralSurfaceInEveryColumn ? inside && color.r > 48 && color.r < 230 &&
                                    Math.Abs(color.r - color.g) <= 4 && Math.Abs(color.r - color.b) <= 4
                                : IsWarmSurface(color);
                            if (subject) columns[(index % target.width) * 3 / target.width]++;
                        }
                        string subjectName = requireNeutralSurfaceInEveryColumn ? "neutral" : "warm";
                        columnObservations?.Add($"frame={frame} width={target.width} height={target.height} {subjectName}-standard-logarithmic-cpu={string.Join(",", columns)}");
                        if (!AllGameViewColumnsVisible(columns))
                        {
                            if (columnObservations != null)
                                File.WriteAllBytes(Path.Combine(directory, "game-view-unmatched.png"), png);
                            continue;
                        }
                    }
                    else if (distanceExample ? pixels.Count(IsBlue) <= 1000 || pixels.Count(IsGreen) <= 1000 :
                        pixels.Count(IsWarmSurface) <= 1000) continue;
                    File.WriteAllBytes(Path.Combine(directory, "game-view.png"), png);
                    if (columnObservations != null)
                        File.WriteAllLines(Path.Combine(directory, columnReport), columnObservations);
                    yield break;
                }
            }
            if (columnObservations != null)
                File.WriteAllLines(Path.Combine(directory, columnReport),
                    columnObservations.Count > 0 ? columnObservations.ToArray() : new[] { "game-view=unavailable" });
        }

        /// <summary>通常の Game View の比較画像から標準・対数・CPU の青い投影画素を数えます。</summary>
        internal static int[] MeasureGameViewDecal(Color32[] pixels, int width) =>
            DecalGameViewObservation.MeasureColumns(pixels, width).Projection;

        internal static bool AllGameViewColumnsVisible(int[] columns) => columns.All(count => count > 1000);

        private static bool ObserveGameViewApv(Color32[] pixels, int width, int height, int frame,
            System.Collections.Generic.List<string> observations)
        {
            var warm = new int[3];
            var cool = new int[3];
            for (int y = height / 4; y < 3 * height / 4; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Color32 color = pixels[y * width + x];
                    int column = x * 3 / width;
                    if (color.r >= 128 && color.r - color.b >= 32) warm[column]++;
                    if (color.b >= 128 && color.b - color.r >= 32) cool[column]++;
                }
            }
            int minimum = Math.Max(1, pixels.Length / 3000);
            observations.Add($"frame={frame} width={width} height={height} minimum={minimum} " +
                $"warm-standard-logarithmic-cpu={string.Join(",", warm)} cool-standard-logarithmic-cpu={string.Join(",", cool)}");
            return warm.All(count => count >= minimum) && cool.All(count => count >= minimum);
        }

        private static void RecordComparisonTargetsBeforeRedraw(string directory, DistanceComparisonPresentation presentation)
        {
            var report = new System.Collections.Generic.List<string>();
            Record("standard", presentation.StandardCamera);
            Record("logarithmic", presentation.LogarithmicCamera);
            File.WriteAllLines(Path.Combine(directory, "game-view-targets-before-redraw.txt"), report);

            void Record(string column, Camera camera)
            {
                RenderTexture target = camera.targetTexture;
                if (target == null || !target.IsCreated())
                {
                    report.Add($"{column}: target=unavailable");
                    return;
                }
                // Camera.Render は行わず、Game View が参照したターゲットをそのまま読む。
                Color32[] pixels = ComparisonCapture.Read(target, out byte[] png);
                File.WriteAllBytes(Path.Combine(directory, $"game-view-{column}-target-before-redraw.png"), png);
                Color32 background = pixels[0];
                report.Add($"{column}: enabled={camera.isActiveAndEnabled} layers=0x{camera.cullingMask:X8} " +
                    $"sceneMask=0x{camera.overrideSceneCullingMask:X16} " +
                    $"differentFromCorner={pixels.Count(pixel => !pixel.Equals(background))} " +
                    $"floorGreen={pixels.Count(IsGreen)} projectionBlue={pixels.Count(IsBlue)}");
            }
        }

        private static bool ForwardLightingColorMatches(ComparisonCapture capture)
        {
            var pairs = capture.InteriorColors;
            // 影のマップ解像度による縁の差は残る。床の影全体の明るさが変わる退行は合格させない。
            bool Passes(ComparisonImageMetrics.InteriorColor color) =>
                color.Pixels > 0 && color.MeanDeltaE <= 0.25 && color.LargeDeltaEPercent <= 1;
            return Passes(pairs.StandardLogarithmic) && Passes(pairs.StandardCpu) && Passes(pairs.LogarithmicCpu);
        }

        private static UniversalRenderPipelineAsset CreatePipeline() =>
            CreateComparisonPipeline(Materials, "Distance", RenderingMode.Forward);

        /// <summary>比較専用の既存 Renderer を共通深度へ揃え、旧シーンの深度指定を保存から除きます。</summary>
        public static string MigrateSharedDepth()
        {
            SceneSetup[] previous = RequireCleanEditMode();
            string generated = RenderingRegressionSceneBuilder.Generated + "/";
            string[] scenes = AssetDatabase.GetAllAssetPaths().Where(path =>
                path.EndsWith(".unity", StringComparison.Ordinal) &&
                (OmniComparisonSceneLoader.IsExamplePath(path) ||
                 path == OmniComparisonSceneLoader.SharedCameraPath)).ToArray();
            // 開いている .unity の再シリアライズを避け、外部変更のダイアログを出さないようにします。
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                var depth = (DepthFormat)DistanceComparisonPresentation.DepthFormat;
                string[] legacy = AssetDatabase.GetDependencies(scenes).Where(path =>
                    path.StartsWith(generated, StringComparison.Ordinal) &&
                    path.EndsWith("_Depth_32_Stencil_8.asset", StringComparison.Ordinal)).ToArray();
                foreach (string path in legacy)
                {
                    string destination = path.Replace("_Depth_32_Stencil_8.asset", $"_{depth}.asset");
                    if (AssetDatabase.LoadMainAssetAtPath(destination) != null)
                        throw new IOException("共通深度の資産がすでにあります。 " + destination);
                }
                foreach (string path in legacy)
                {
                    string destination = path.Replace("_Depth_32_Stencil_8.asset", $"_{depth}.asset");
                    string error = AssetDatabase.MoveAsset(path, destination);
                    if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                    var asset = AssetDatabase.LoadMainAssetAtPath(destination);
                    asset.name = Path.GetFileNameWithoutExtension(destination);
                    if (asset is UniversalRendererData renderer)
                    {
                        renderer.depthAttachmentFormat = depth;
                        renderer.depthTextureFormat = depth;
                    }
                    EditorUtility.SetDirty(asset);
                }
                AssetDatabase.SaveAssets();
                Scene common = EditorSceneManager.OpenScene(OmniComparisonSceneLoader.SharedCameraPath, OpenSceneMode.Single);
                Camera logarithmic = ShaderComparisonExampleBuilder.Find<Camera>(common)
                    .Single(camera => camera.name == RadialCameraName);
                logarithmic.nearClipPlane = DistanceComparisonPresentation.LogarithmicCameraNear;
                logarithmic.farClipPlane = DistanceComparisonPresentation.LogarithmicCameraFar;
                ConfigurePanel(ShaderComparisonExampleBuilder.Find<DistanceComparisonPresentation>(common).Single().gameObject);
                SaveScene(common, OmniComparisonSceneLoader.SharedCameraPath);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.ForceReserializeAssets(scenes, ForceReserializeAssetsOptions.ReserializeAssets);
                return $"Shared depth {depth}, migrated assets={legacy.Length}, reserialized scenes={scenes.Length}";
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        /// <summary>深度条件だけを指定した、照明の画面効果を含まない比較用 URP 資産を用意します。</summary>
        internal static UniversalRenderPipelineAsset CreateComparisonPipeline(string directory, string name,
            RenderingMode mode, CopyDepthMode? copyDepthMode = null)
        {
            var depth = (DepthFormat)DistanceComparisonPresentation.DepthFormat;
            string prefix = directory + "/" + name;
            string rendererName = mode == RenderingMode.ForwardPlus ? "ForwardPlus" : "Forward";
            var comparison = GetOrCreateRenderer(prefix + rendererName + "_" + depth + ".asset", depth, mode);
            if (copyDepthMode.HasValue && comparison.copyDepthMode != copyDepthMode.Value)
            {
                comparison.copyDepthMode = copyDepthMode.Value;
                EditorUtility.SetDirty(comparison);
                AssetDatabase.SaveAssetIfDirty(comparison);
            }
            string path = prefix + "URP_" + depth + ".asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(comparison);
                pipeline.msaaSampleCount = 1;
                AssetDatabase.CreateAsset(pipeline, path);
            }

            using var serialized = new SerializedObject(pipeline);
            var renderers = serialized.FindProperty("m_RendererDataList");
            renderers.arraySize = 1;
            renderers.GetArrayElementAtIndex(0).objectReferenceValue = comparison;
            serialized.FindProperty("m_DefaultRendererIndex").intValue = 0;
            if (serialized.ApplyModifiedPropertiesWithoutUndo())
                AssetDatabase.SaveAssetIfDirty(pipeline);
            return pipeline;
        }

        /// <summary>Game View の実投影を Scene View に適用し、通常の Repaint を撮影します。</summary>
        public static IEnumerator CaptureAlignedSceneView(Action<string> done)
        {
            Scene scene = SceneManager.GetActiveScene();
            SceneView view = SceneView.lastActiveSceneView;
            if (scene.path != ScenePath || view == null || view.camera == null)
                throw new InvalidOperationException("距離比較シーンと Scene View を開いてください。");
            for (int frame = 0; frame < 12 && OmniComparisonSceneLoader.GetPresentation(scene) == null; frame++)
                yield return null;
            Camera source = OmniComparisonSceneLoader.GetPresentation(scene)?.LogarithmicCamera;
            if (source == null) throw new InvalidOperationException("3Cameras の比較が接続されていません。");
            Camera editorCamera = view.camera;
            var viewState = Omni.Editor.State.OmniViewStateRegistry.GetOrCreate(view);
            Camera selected = viewState.WarpCameraOverride;
            Matrix4x4 gameProjection = default;
            Quaternion gameRotation = source.transform.rotation;
            var gamePosition = source.GetComponent<LogicalTransform>().LocalPosition;
            bool gotProjection = false;
            RenderTexture originalTarget = null;
            RenderTexture depthTarget = null;
            byte[] image = null;
            string evidence = null;
            string directory = Path.GetFullPath(Path.Combine("Logs", "DistanceComparison", "Aligned-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(directory);

            void Begin(ScriptableRenderContext context, Camera camera)
            {
                if (camera == source)
                {
                    gameProjection = camera.projectionMatrix;
                    gotProjection = true;
                }
                else if (camera == editorCamera && gotProjection && image == null)
                {
                    // Unity が Scene View の出力先に D32 を選ぶ場合も、観測中は出力先と URP の内部深度を D24 に揃えます。
                    originalTarget = camera.targetTexture;
                    if (depthTarget == null)
                    {
                        var descriptor = originalTarget != null ? originalTarget.descriptor :
                            new RenderTextureDescriptor(camera.pixelWidth, camera.pixelHeight, RenderTextureFormat.ARGB32, 0);
                        descriptor.depthStencilFormat = DistanceComparisonPresentation.DepthFormat;
                        depthTarget = new RenderTexture(descriptor) { hideFlags = HideFlags.HideAndDontSave };
                        if (!depthTarget.Create() || depthTarget.depthStencilFormat != DistanceComparisonPresentation.DepthFormat)
                            throw new InvalidOperationException("Scene View の24ビット深度を作成できませんでした。");
                    }
                    camera.targetTexture = depthTarget;
                    // Scene View のアスペクトも含め、比較カメラと同じ画素方向を得る投影を使います。
                    camera.projectionMatrix = gameProjection;
                    if (Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(view, out L.Position3 eye))
                    {
                        FrustumPlanes clip = gameProjection.decomposeProjection;
                        float fov = Mathf.Atan(1f / gameProjection.m11) * 2f * Mathf.Rad2Deg;
                        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                        using var pipelineData = new SerializedObject(pipeline);
                        int defaultIndex = pipelineData.FindProperty("m_DefaultRendererIndex").intValue;
                        var renderer = (UniversalRendererData)pipeline.rendererDataList[defaultIndex];
                        evidence = FormattableString.Invariant($"game-eye={gamePosition}\nscene-eye={eye}\ngame-angle={gameRotation}\nangle-error={Quaternion.Angle(camera.transform.rotation, gameRotation):R}\nvertical-fov={fov:R}\nprojection-near={clip.zNear:R}\nprojection-far={clip.zFar:R}\nprevious-source-scene={selected?.gameObject.scene.path}\nsource-scene={viewState.WarpCameraOverride?.gameObject.scene.path}\northographic={camera.orthographic}\nprojection={gameProjection}\nscene-renderer-depth={renderer.depthAttachmentFormat}\nsame-projection={camera.projectionMatrix == gameProjection}\n");
                    }
                }
            }

            void End(ScriptableRenderContext context, Camera camera)
            {
                if (camera != editorCamera || !gotProjection || image != null) return;
                RenderTexture target = camera.targetTexture ?? camera.activeTexture;
                if (target != depthTarget || !target.IsCreated()) return;
                ComparisonCapture.Read(target, out image);
                evidence += $"scene-output-depth={target.depthStencilFormat}\nsize={target.width}x{target.height}\n";
                camera.targetTexture = originalTarget;
            }

            viewState.WarpCameraOverride = source;
            Omni.Editor.Diagnostics.OmniSceneViewVerification.RequestViewSyncToRadialSourceForVerification();
            yield return OmniVerificationEditorRoutine.Frames(6);
            Matrix4x4 original = editorCamera.projectionMatrix;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
            try
            {
                source.Render();
                for (int index = 0; index < 12 && image == null; index++)
                {
                    view.Repaint();
                    yield return null;
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Begin;
                RenderPipelineManager.endCameraRendering -= End;
                editorCamera.projectionMatrix = original;
                if (editorCamera.targetTexture == depthTarget) editorCamera.targetTexture = originalTarget;
                if (depthTarget != null) Object.DestroyImmediate(depthTarget);
                view.Repaint();
            }
            if (image == null || evidence == null) throw new InvalidOperationException("Scene View の描画を取得できませんでした。");
            File.WriteAllBytes(Path.Combine(directory, "scene-view.png"), image);
            File.WriteAllText(Path.Combine(directory, "alignment.txt"), evidence);
            done("Aligned Scene View captured: " + directory);
        }

        public static IEnumerator CaptureNestedPositionSync(Action<string> done)
        {
            RequireCleanEditMode();
            Scene sample = SceneManager.GetActiveScene();
            SceneView view = SceneView.lastActiveSceneView;
            if (sample.name != "Coordinates_NestedTransforms" || view == null || view.camera == null)
                throw new InvalidOperationException("Coordinates_NestedTransforms と Scene View を開いてください。");
            string companionPath = OmniProductPaths.Combine("Verification/Examples/Coordinates_RadialChildTransforms.unity");
            if (SceneManager.GetSceneByPath(companionPath).isLoaded)
                throw new InvalidOperationException("単体の状態から検証してください。");
            for (int i = 0; i < 24 && OmniComparisonSceneLoader.GetPresentation(sample) == null; i++)
                yield return null;
            var presentation = OmniComparisonSceneLoader.GetPresentation(sample);
            Camera source = presentation?.LogarithmicCamera;
            if (source == null)
                throw new InvalidOperationException("3Cameras の比較が接続されていません。");

            string directory = Path.GetFullPath(Path.Combine("TestResults", "NestedPositionSync",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(directory);
            var state = Omni.Editor.State.OmniViewStateRegistry.GetOrCreate(view);
            var visibility = SceneVisibilityManager.instance;
            if (!view.TryGetOverlay(Omni.Editor.Overlay.OmniSceneOverlay.OverlayId, out var overlay))
                throw new InvalidOperationException("Omni オーバーレイが見つかりません。");
            bool previousDisplayed = overlay.displayed, previousCollapsed = overlay.collapsed;
            Camera previousSource = state.WarpCameraOverride;
            bool previousFollow = state.FollowSourceCamera, previousExplore = state.ExploreFromSceneView;
            var camera = view.camera;
            Scene companion = default;
            Shader depthShader = null;
            Material depthMaterial = null;
            var errors = new System.Collections.Generic.List<string>();
            try
            {
                depthShader = ShaderUtil.CreateShaderAsset(
                    "Shader \"Hidden/Omni/NestedPositionSyncDepth\" { SubShader { Pass { ZTest Always ZWrite Off Cull Off\nHLSLPROGRAM\n" +
                    "#pragma vertex V\n#pragma fragment F\nTexture2D<float> _OmniNestedSceneDepth;\n" +
                    "float4 V(uint id : SV_VertexID) : SV_POSITION { return float4((id==1?3:-1),(id==2?3:-1),0,1); }\n" +
                    "float F(float4 p : SV_POSITION) : SV_Target { return _OmniNestedSceneDepth.Load(int3(p.xy,0)); }\nENDHLSL\n} } }", false);
                depthMaterial = new Material(depthShader) { hideFlags = HideFlags.HideAndDontSave };
                companion = EditorSceneManager.OpenScene(companionPath, OpenSceneMode.Additive);
                SceneManager.SetActiveScene(sample);
                var logRoot = sample.GetRootGameObjects().Select(root => root.GetComponent<OmniComparisonSample>())
                    .First(component => component != null).LogarithmicRoot;
                var cubes = logRoot.GetComponentsInChildren<MeshRenderer>()
                    .Where(renderer => renderer.name.EndsWith("Cube", StringComparison.Ordinal)).ToArray();
                if (cubes.Length != 2)
                    throw new InvalidOperationException("比較対象の立方体2つを特定できませんでした。");
                File.WriteAllLines(Path.Combine(directory, "renderers.txt"), cubes.Select(renderer =>
                    FormattableString.Invariant($"{renderer.gameObject.scene.path}/{renderer.name} id={renderer.GetEntityId()} position={renderer.transform.localPosition:G9} rotation={renderer.transform.localRotation:G9} bounds={renderer.bounds}")));
                state.ExploreFromSceneView = true;
                state.WarpCameraOverride = source;
                view.orthographic = false;
                overlay.displayed = true;
                overlay.collapsed = false;
                view.Repaint();
                yield return OmniVerificationEditorRoutine.Frames(6);
                foreach (string setup in new[] { "pair", "single" })
                {
                    if (setup == "single") EditorSceneManager.CloseScene(companion, true);
                    SetPositionSync(true);
                    state.PendingRotationSync = true;
                    yield return Snapshot(setup + "-on", null);
                    SetPositionSync(false);
                    yield return Snapshot(setup + "-off", null);
                    if (setup == "single")
                    {
                        for (int i = 0; i < cubes.Length; i++)
                            yield return Snapshot(setup + "-off-hide-" + i, cubes[i].gameObject);
                    }
                    var moved = new L.Position3(new L.Vector3(D05.ParseScalar("0.8"), L.Scalar.Zero, L.Scalar.Zero));
                    if (!Omni.Editor.Diagnostics.OmniSceneViewVerification.TryMoveLogicalCameraForAutomation(
                            view, in moved, view.rotation, out string failure))
                        throw new InvalidOperationException(failure);
                    yield return Snapshot(setup + "-off-moved", null);
                    SetPositionSync(true);
                    yield return Snapshot(setup + "-reon", null);
                }
                File.WriteAllLines(Path.Combine(directory, "capture-errors.txt"), errors);
                done("Nested position sync captured: " + directory);
            }
            finally
            {
                state.FollowSourceCamera = previousFollow;
                state.ExploreFromSceneView = previousExplore;
                state.WarpCameraOverride = previousSource;
                overlay.collapsed = previousCollapsed;
                overlay.displayed = previousDisplayed;
                if (companion.IsValid() && companion.isLoaded && !companion.isDirty)
                    EditorSceneManager.CloseScene(companion, true);
                if (depthMaterial != null) Object.DestroyImmediate(depthMaterial);
                if (depthShader != null) Object.DestroyImmediate(depthShader);
                view.Repaint();
            }

            void SetPositionSync(bool value)
            {
                var toggle = view.rootVisualElement.panel?.visualTree.Q<Toggle>(Omni.Editor.Overlay.OmniSceneOverlay.SyncToggleName);
                if (toggle == null)
                    throw new InvalidOperationException("Scene View の Omni オーバーレイを展開してください。");
                toggle.value = value;
                if (state.FollowSourceCamera != value)
                    throw new InvalidOperationException("位置を同期のUI通知が Scene View の状態に届きませんでした。");
            }

            IEnumerator Snapshot(string stage, GameObject hide)
            {
                bool hiddenHere = hide != null && !visibility.IsHidden(hide);
                if (hiddenHere) visibility.Hide(hide, false);
                bool captured = false;
                void End(ScriptableRenderContext context, Camera actual)
                {
                    if (actual != camera || captured) return;
                    RenderTexture target = actual.targetTexture ?? actual.activeTexture;
                    if (target == null || !target.IsCreated()) return;
                    captured = true;
                    try
                    {
                        ComparisonCapture.Read(target, out byte[] png);
                        File.WriteAllBytes(Path.Combine(directory, stage + "-scene.png"), png);
                        Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(view, out L.Position3 eye);
                        var driver = Omni.Editor.SceneViewRadial.RadialGlobalEditorDriver.ResolveDriverForTesting(actual);
                        File.WriteAllLines(Path.Combine(directory, stage + ".txt"), new[]
                        {
                            FormattableString.Invariant($"eye={eye}\nposition={actual.transform.position:G9}\nrotation={actual.transform.rotation:G9}"),
                            FormattableString.Invariant($"fov={actual.fieldOfView:R}\nnear={actual.nearClipPlane:R}\nfar={actual.farClipPlane:R}"),
                            $"projection={actual.projectionMatrix.ToString("G9")}\nview={actual.worldToCameraMatrix.ToString("G9")}",
                            $"targetDepth={target.depthStencilFormat}\nmask={actual.overrideSceneCullingMask:X}\nlayerMask={actual.cullingMask:X}",
                            FormattableString.Invariant($"selfCentered={driver.IsSelfCentered}\nlogicalNear={driver.Driver?.EffectiveNearClip}\nlog2Scale={driver.Driver?.EffectiveLog2ViewScale:R}"),
                            $"sceneMasks={EditorSceneManager.GetSceneCullingMask(sample):X} / {(companion.IsValid() && companion.isLoaded ? EditorSceneManager.GetSceneCullingMask(companion) : 0):X}",
                            $"width={target.width}\nheight={target.height}\nmsaa={target.antiAliasing}"
                        });
                        if (target.depthStencilFormat != GraphicsFormat.None && target.antiAliasing == 1)
                            ReadSceneDepth(target, depthMaterial, Path.Combine(directory, stage + "-depth.exr"));
                    }
                    catch (Exception exception) { errors.Add(stage + ": " + exception); }
                }
                try
                {
                    view.Repaint();
                    yield return OmniVerificationEditorRoutine.Frames(3);
                    RenderPipelineManager.endCameraRendering += End;
                    for (int i = 0; i < 15 && !captured; i++)
                    {
                        view.Repaint();
                        yield return null;
                    }
                    if (!captured) errors.Add(stage + ": Scene View target unavailable.");
                    foreach (EditorWindow window in Resources.FindObjectsOfTypeAll(GameViewType).OfType<EditorWindow>())
                    {
                        window.Repaint();
                        yield return OmniVerificationEditorRoutine.Frames(1);
                        if (GameViewTexture?.GetValue(window) is not RenderTexture game || !game.IsCreated()) continue;
                        ComparisonCapture.Read(game, out byte[] gamePng, flipVertically: SystemInfo.graphicsUVStartsAtTop);
                        File.WriteAllBytes(Path.Combine(directory, stage + "-game.png"), gamePng);
                        break;
                    }
                }
                finally
                {
                    RenderPipelineManager.endCameraRendering -= End;
                    if (hiddenHere) visibility.Show(hide, false);
                }
            }
        }

        private static void ReadSceneDepth(RenderTexture target, Material material, string path)
        {
            RenderTexture previous = RenderTexture.active;
            var depth = RenderTexture.GetTemporary(target.width, target.height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            var cpu = new Texture2D(target.width, target.height, TextureFormat.RFloat, false, true);
            using var command = new CommandBuffer { name = "Nested transforms depth evidence" };
            try
            {
                command.SetGlobalTexture("_OmniNestedSceneDepth", target, RenderTextureSubElement.Depth);
                command.SetRenderTarget(depth);
                command.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
                command.SetGlobalTexture("_OmniNestedSceneDepth", Texture2D.blackTexture);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = depth;
                cpu.ReadPixels(new Rect(0, 0, depth.width, depth.height), 0, 0, false);
                cpu.Apply(false, false);
                File.WriteAllBytes(path, cpu.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(depth);
                Object.DestroyImmediate(cpu);
            }
        }

        private static UniversalRendererData GetOrCreateRenderer(string path, DepthFormat format, RenderingMode mode)
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (renderer != null)
            {
                if (renderer.depthAttachmentFormat != format || renderer.depthTextureFormat != format)
                {
                    renderer.depthAttachmentFormat = format;
                    renderer.depthTextureFormat = format;
                    EditorUtility.SetDirty(renderer);
                }
                return renderer;
            }
            renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.depthAttachmentFormat = format;
            renderer.depthTextureFormat = format;
            using var serialized = new SerializedObject(renderer);
            serialized.FindProperty("m_RenderingMode").intValue = (int)mode;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(renderer, path);
            return renderer;
        }

        internal static SceneSetup[] RequireCleanEditMode()
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            if (EditorApplication.isPlayingOrWillChangePlaymode || (!Application.isBatchMode && previous.Length == 0) ||
                previous.Any(setup => string.IsNullOrEmpty(setup.path)) ||
                Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Any(scene => scene.isDirty))
                throw new InvalidOperationException("保存済みの Scene を Edit Mode で開いてから実行してください。");
            return previous;
        }

        private static bool IsBlue(Color32 color) => color.b > 130 && color.b > color.r * 1.4f;
        private static bool IsGreen(Color32 color) => color.g > 110 && color.g > color.r * 1.4f && color.g > color.b * 1.4f;

        private static bool IsWarmSurface(Color32 color) => color.r > 40 && color.r > color.b + 22;

        // 保存済みの比較画像も、撮影と同じ採点で再確認できます。
        internal static void CheckExamplePixels(string sceneName, string directory, GraphicsFormat depth,
            Color32[] standard, Color32[] logarithmic, Color32[] reference, int cpuHits, Color32 background, bool observedParticles,
            bool requireGpuImageParity, bool requireCpuImageParity, bool expectStandardClipped = false,
            bool interiorColorMatches = true, bool? decalGameViewPassed = null)
        {
            int CountForeground(Color32[] pixels)
            {
                return pixels.Count(pixel => Math.Abs(pixel.r - background.r) +
                    Math.Abs(pixel.g - background.g) + Math.Abs(pixel.b - background.b) > 30);
            }

            int standardCount = CountForeground(standard);
            int logarithmicCount = CountForeground(logarithmic);
            int referenceCount = CountForeground(reference);
            bool standardCanLoseTargets = sceneName == BasicsComparisonSceneBuilder.FarPickingExampleName ||
                sceneName == BasicsComparisonSceneBuilder.FarLightingExampleName;
            bool logarithmicCanLoseTargets = sceneName == "LargeObject_TwoTriangleSurface";
            bool thinVfx = IsThinVfx(sceneName);
            int minimumForeground = thinVfx ? 5 : 500;
            int minimumReferenceHits = thinVfx ? 5 : 1000;
            bool referenceMatches = referenceCount > minimumForeground && cpuHits > minimumReferenceHits;
            bool standardDrawnAsExpected = expectStandardClipped ? standardCount == 0 :
                standardCanLoseTargets || standardCount > minimumForeground;
            bool drawn = standardDrawnAsExpected &&
                (logarithmicCanLoseTargets || logarithmicCount > minimumForeground) &&
                referenceMatches && observedParticles;
            bool IsRed(Color32 color) => color.r > 80 && color.r > color.g * 1.7f && color.r > color.b * 1.7f;
            bool IsSmallBlue(Color32 color) => color.b > 65 && color.b > color.r * 1.4f && color.b > color.g * 1.2f;
            int[] red = new[] { standard.Count(IsRed), logarithmic.Count(IsRed), reference.Count(IsRed) };
            int[] blue = new[] { standard.Count(IsSmallBlue), logarithmic.Count(IsSmallBlue), reference.Count(IsSmallBlue) };
            // B02 は小物の見える範囲、B03 は手前の赤が両方の距離で奥の青を隠すことを確認します。
            if (sceneName == BasicsComparisonSceneBuilder.PrecisionExampleName)
                drawn &= red[0] < 15 && blue[0] < 15 && red[1] > 100 && red[2] > 100 && blue[1] > 100 && blue[2] > 100;
            if (sceneName == BasicsComparisonSceneBuilder.DepthExampleName)
                drawn &= red.All(count => count > 1000) && blue.All(count => count < 15);
            if (sceneName == BasicsComparisonSceneBuilder.NearLitExampleName)
                drawn &= red.All(count => count > 100) && blue.All(count => count > 100);

            (int Different, int MaxDelta) RgbDifference(Color32[] actual, Color32[] expected)
            {
                int different = 0;
                int maximum = 0;
                for (int index = 0; index < expected.Length; index++)
                {
                    Color32 a = actual[index];
                    Color32 b = expected[index];
                    int delta = Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));
                    maximum = Math.Max(maximum, delta);
                    if (delta > 3) different++;
                }
                return (different, maximum);
            }

            (int different, int maximum) = RgbDifference(logarithmic, reference);
            (int gpuDifferent, int gpuMaximum) = RgbDifference(standard, logarithmic);
            int CpuShapeDifference()
            {
                int Classify(Color32 pixel)
                {
                    if (IsRed(pixel)) return 1;
                    if (IsSmallBlue(pixel)) return 2;
                    return Math.Abs(pixel.r - background.r) + Math.Abs(pixel.g - background.g) +
                        Math.Abs(pixel.b - background.b) > 30 ? 3 : 0;
                }
                int count = 0;
                for (int index = 0; index < reference.Length; index++)
                    if (Classify(logarithmic[index]) != Classify(reference[index])) count++;
                return count;
            }
            int shapeDifference = CpuShapeDifference();
            // 背景だけの一致に埋もれないよう、CPU が対象を描いた画素数を分母にします。
            double area = Math.Max(1, cpuHits);
            double mismatchRate = different / area;
            double gpuMismatchRate = gpuDifferent / area;
            if (requireGpuImageParity) drawn &= gpuMismatchRate < 0.005;
            if (requireCpuImageParity) drawn &= mismatchRate < 0.005;
            drawn &= interiorColorMatches;
            if (sceneName == BasicsComparisonSceneBuilder.NearLitExampleName)
                drawn &= gpuDifferent / area < 0.005 && shapeDifference / area < 0.005;
            else if (sceneName == "LargeObject_TiltedPillars")
                // 標準の精度限界と、対数列で残っている柱の欠けを別に判定します。
                drawn &= blue[1] > 100 && blue[2] > 100 && shapeDifference / area < 0.005;
            else if (sceneName == BasicsComparisonSceneBuilder.FarRealtimeLightsExampleName)
                drawn &= red.All(count => count > 100) && blue.All(count => count > 100) && gpuDifferent / area < 0.005;
            else if (sceneName == ShaderComparisonExampleBuilder.WireframeExampleName)
                // 黒い面も光線には当たるため、線の画素数を基準に色と太さを比べます。
                drawn &= gpuDifferent <= Math.Max(1, standardCount / 200) &&
                    different <= Math.Max(1, logarithmicCount / 200);
            else if (sceneName == "Shader_" + SpeedTreeBillboardExample.Module)
            {
                bool IsFoliage(Color32 color) => color.g > color.r + 10 && color.g > color.b + 14;
                int[] foliage = { standard.Count(IsFoliage), logarithmic.Count(IsFoliage), reference.Count(IsFoliage) };
                drawn &= foliage.All(count => count > 100);
                File.WriteAllText(Path.Combine(directory, "billboard-foreground.txt"),
                    $"green-standard-logarithmic-cpu={string.Join(",", foliage)}\n");
            }
            else if (sceneName == LightingComparisonExampleBuilder.LightmapExampleName)
                drawn &= gpuMismatchRate < 0.005 && mismatchRate < 0.005;
            else if (sceneName == VerificationMigrationExampleBuilder.LunarApproach)
                drawn &= gpuDifferent / area < 0.005;
            else if (sceneName == "Decal_ProjectedChecker")
            {
                bool ProjectedMagenta(Color32 pixel) => pixel.r > pixel.g * 1.4f && pixel.b > pixel.g * 1.4f && pixel.b > 90;
                drawn &= standard.Count(ProjectedMagenta) > 100 && logarithmic.Count(ProjectedMagenta) > 100 &&
                    reference.Count(ProjectedMagenta) > 100 && gpuMismatchRate < 0.005 && mismatchRate < 0.005;
            }
            else if (sceneName == VerificationMigrationExampleBuilder.DecalOctave ||
                sceneName == VerificationMigrationExampleBuilder.FloorUv)
            {
                bool Amber(Color32 pixel) => pixel.r > 100 && pixel.r > pixel.g * 1.5f && pixel.g > pixel.b * 1.6f;
                drawn &= standard.Count(Amber) > 100 && logarithmic.Count(Amber) > 100 &&
                    blue[0] > 100 && blue[1] > 100 && gpuDifferent / area < 0.005;
                if (sceneName == VerificationMigrationExampleBuilder.DecalOctave)
                {
                    int projectedPixels = 0;
                    int checkerDifference = 0;
                    for (int i = 0; i < reference.Length; i++)
                    {
                        if (IsSmallBlue(logarithmic[i]) || Amber(logarithmic[i])) projectedPixels++;
                        if (IsSmallBlue(logarithmic[i]) != IsSmallBlue(reference[i]) ||
                            Amber(logarithmic[i]) != Amber(reference[i])) checkerDifference++;
                    }
                    drawn &= blue[2] > 100 && reference.Count(Amber) > 100 &&
                        checkerDifference < projectedPixels * 0.01;
                    File.WriteAllText(Path.Combine(directory, "decal-reference.txt"),
                        $"projected-pixels={projectedPixels}\nchecker-class-different={checkerDifference}\n");
                }
            }
            else if (sceneName == BasicsComparisonSceneBuilder.PrecisionExampleName ||
                sceneName == BasicsComparisonSceneBuilder.DepthExampleName ||
                sceneName == VfxComparisonExampleBuilder.UnlitQuadExample)
                drawn &= mismatchRate < 0.005;
            else if (sceneName == "Shader_01_BakedLit" || sceneName == "Shader_11_SpatialMappingOcclusion")
                drawn &= gpuMismatchRate < 0.005 && mismatchRate < 0.005;
            // 材質や照明の例では、見比べるために各列の画素差を保存します。
            // CPU が担当しない陰影の差は、全3列が表示されたかの判定には使いません。
            // 別撮りで欠落が解消しても、通常の Game View で確認した不合格を保存します。
            bool passed = drawn && decalGameViewPassed != false;
            string decalResult = sceneName == VerificationMigrationExampleBuilder.DecalOctave
                ? $"projection-passed={drawn}\ngame-view-decal-passed={decalGameViewPassed?.ToString() ?? "not-required"}\n"
                : string.Empty;
            File.WriteAllText(Path.Combine(directory, "result.txt"),
                $"passed={passed}\n" + decalResult +
                $"unity={Application.unityVersion}\napi={SystemInfo.graphicsDeviceType}\ndepth={depth}\n" +
                $"standard-foreground={standardCount}\nlogarithmic-foreground={logarithmicCount}\ncpu-foreground={referenceCount}\ncpu-hit-pixels={cpuHits}\n" +
                $"red-standard-logarithmic-cpu={string.Join(",", red)}\nblue-standard-logarithmic-cpu={string.Join(",", blue)}\n" +
                FormattableString.Invariant($"logarithmic-cpu-rgb-different={different}\nlogarithmic-cpu-rgb-max-delta={maximum}\nlogarithmic-cpu-mismatch-rate={mismatchRate:R}\n") +
                $"required-interior-color-parity-passed={interiorColorMatches}\n" +
                FormattableString.Invariant($"standard-logarithmic-rgb-different={gpuDifferent}\nstandard-logarithmic-rgb-max-delta={gpuMaximum}\nstandard-logarithmic-rgb-mismatch-rate={gpuMismatchRate:R}\nrequire-gpu-image-parity={requireGpuImageParity}\nrequire-cpu-image-parity={requireCpuImageParity}\nexpect-standard-clipped={expectStandardClipped}\nlogarithmic-cpu-shape-different={shapeDifference}\n"));
            if (!drawn) throw new InvalidOperationException("3列の見え方が期待と異なります: " + directory);
        }

        private static void CheckPixels(string directory, Color32[] standard, Color32[] radial, Color32[] cpu, int hitPixels)
        {
            int farCount = 0, farStandardGreen = 0, farRadialBlue = 0, farStandardBlue = 0;
            int nearCount = 0, nearStandardBlue = 0, nearRadialBlue = 0;
            for (int y = 2; y < Height - 2; y++)
            for (int x = 2; x < Width - 2; x++)
            {
                int index = y * Width + x;
                // CPU の青い面の内側だけで採点し、境界のラスタライズ差を除きます。
                if (!IsBlue(cpu[index]) || !IsBlue(cpu[index - 2]) || !IsBlue(cpu[index + 2]) ||
                    !IsBlue(cpu[index - 2 * Width]) || !IsBlue(cpu[index + 2 * Width])) continue;
                if (y < Height / 2)
                {
                    nearCount++;
                    if (IsBlue(standard[index])) nearStandardBlue++;
                    if (IsBlue(radial[index])) nearRadialBlue++;
                }
                else
                {
                    farCount++;
                    if (IsGreen(standard[index])) farStandardGreen++;
                    if (IsBlue(standard[index])) farStandardBlue++;
                    if (IsBlue(radial[index])) farRadialBlue++;
                }
            }

            bool passed = hitPixels > 1000 && farCount > 1000 && nearCount > 1000 &&
                farStandardBlue > farCount * .75 && farStandardGreen > farCount * .01 && farStandardGreen < farCount * .20 &&
                farRadialBlue > farCount * .995 && nearStandardBlue > nearCount * .995 && nearRadialBlue > nearCount * .995 &&
                IsRearVisible(standard) && IsRearVisible(radial) && IsRearVisible(cpu);
            string report =
                $"passed={passed}\nunity={Application.unityVersion}\napi={SystemInfo.graphicsDeviceType}\ndevice={SystemInfo.graphicsDeviceName}\n" +
                $"depth={DistanceComparisonPresentation.DepthFormat}\ndistance-m={Distance}\ngap-m={Gap}\n" +
                $"cpu-hit-pixels={hitPixels}\nfar-sample={farCount}\nfar-standard-blue={farStandardBlue}\nfar-standard-green={farStandardGreen}\nfar-radial-blue={farRadialBlue}\n" +
                $"near-sample={nearCount}\nnear-standard-blue={nearStandardBlue}\nnear-radial-blue={nearRadialBlue}\n" +
                $"far-rear-visible: standard={IsRearVisible(standard)}, logarithmic={IsRearVisible(radial)}, cpu={IsRearVisible(cpu)}";
            File.WriteAllText(Path.Combine(directory, "result.txt"), report);
            if (!passed) throw new InvalidOperationException("距離比較が期待と一致しません。撮影結果: " + directory);
        }

        private static bool IsRearVisible(Color32[] pixels)
        {
            int count = 0;
            for (int index = pixels.Length / 2; index < pixels.Length; index++)
                if (IsGreen(pixels[index])) count++;
            return count > 1000;
        }

        private static Camera CreateCamera(Transform parent, string name, int layer)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            var camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.024f, .033f, .052f);
            camera.cullingMask = 1 << layer;
            camera.fieldOfView = 45;
            camera.nearClipPlane = Near;
            camera.farClipPlane = Far;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            return camera;
        }

        private sealed class Comparison
        {
            public readonly Transform StandardRoot;
            public readonly Transform RadialRoot;
            private readonly Pair m_Front;
            private readonly Pair m_Back;

            public Comparison()
            {
                D05.EnsureFolder(Materials);
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) throw new InvalidOperationException("URP Unlit が見つかりません。");
                Material blue = D05.SaveMaterial(Materials, "BlueSurface", shader, new Color(.04f, .30f, .85f), null, Vector2.one);
                string oldRear = Materials + "/OrangeSurface.mat";
                string newRear = Materials + "/GreenSurface.mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(oldRear) != null &&
                    AssetDatabase.LoadAssetAtPath<Material>(newRear) == null)
                {
                    string error = AssetDatabase.MoveAsset(oldRear, newRear);
                    if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                }
                Material green = D05.SaveMaterial(Materials, "GreenSurface", shader, new Color(.06f, .65f, .12f), null, Vector2.one);
                // URP がインポート時に Queue を作り直すので、元の Offset にも反映します。
                green.SetFloat("_QueueOffset", 1);
                green.renderQueue = (int)RenderQueue.Geometry + 1;
                EditorUtility.SetDirty(green);

                StandardRoot = new GameObject("Standard Unity").transform;
                StandardRoot.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.Urp);
                RadialRoot = new GameObject("Omni logarithmic", typeof(LogicalTransform)).transform;
                RadialRoot.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.RadialLog);

                Mesh mesh = CreateSurfaceMesh();
                m_Front = new Pair("Far front surface", StandardRoot, RadialRoot, mesh, blue);
                m_Back = new Pair("Far rear surface", StandardRoot, RadialRoot, mesh, green);
                new Pair("Near front surface", StandardRoot, RadialRoot, mesh, blue).Place(12, 0, -.14, .28, .19);
                new Pair("Near rear surface", StandardRoot, RadialRoot, mesh, green).Place(12, .19, -.14, .34, .23);
                AssetDatabase.SaveAssets();
            }

            public void SetFar(double distance, double gap)
            {
                m_Front.Place(distance, 0, .15, .32, .20);
                m_Back.Place(distance, gap, .15, .38, .25);
                RadialGlobalRenderSystem.MarkDirty();
            }

            private static Mesh CreateSurfaceMesh()
            {
                const string name = "ObliqueSurface";
                string path = Materials + "/" + name + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh != null) return mesh;
                mesh = new Mesh
                {
                    name = name,
                    vertices = new[] { new Vector3(-.5f, -.5f, -.5f), new Vector3(-.5f, .5f, -.5f),
                                       new Vector3(.5f, .5f, .5f), new Vector3(.5f, -.5f, .5f) },
                    triangles = new[] { 0, 1, 2, 0, 2, 3 },
                };
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
        }

        private sealed class Pair
        {
            private readonly Transform m_Standard;
            private readonly LogicalTransform m_Radial;

            public Pair(string name, Transform standard, Transform radial, Mesh mesh, Material material)
            {
                m_Standard = new GameObject(name).transform;
                m_Standard.SetParent(standard, false);
                m_Radial = D05.CreateLogical(radial, name);
                AddSurface(m_Standard.gameObject, StandardLayer, mesh, material);
                AddSurface(m_Radial.gameObject, RadialLayer, mesh, material);
                m_Radial.gameObject.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            }

            public void Place(double distance, double gap, double centerY, double width, double height)
            {
                double y = distance * centerY;
                double z = distance + gap;
                double xScale = distance * width;
                double yScale = distance * height;
                double zScale = xScale * .5;
                m_Standard.localPosition = new Vector3(0, (float)y, (float)z);
                m_Standard.localScale = new Vector3((float)xScale, (float)yScale, (float)zScale);
                m_Radial.LocalPosition = new L.Vector3(L.Scalar.Zero, Scalar(y), Scalar(z));
                m_Radial.LocalScale = new L.Vector3(Scalar(xScale), Scalar(yScale), Scalar(zScale));
                m_Radial.SyncUnityTransform();
            }

            private static void AddSurface(GameObject owner, int layer, Mesh mesh, Material material)
            {
                owner.layer = layer;
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            private static L.Scalar Scalar(double value) => D05.ParseScalar(value.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
