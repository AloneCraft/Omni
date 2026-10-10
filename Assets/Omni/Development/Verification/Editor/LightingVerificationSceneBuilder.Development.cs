using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    // 開発環境だけの照明検証（Terminal の美術と APV）。配布パッケージには含めない。
    public static partial class LightingVerificationSceneBuilder
    {
        // 開発環境だけのScene（APV、Terminal）が使う製品のURP資産です。配布するLightmap／Reflection Probeの
        // Sceneは、導入先の有効なURP資産で描きます。
        private const string ProductPipelinePath = "Assets/Settings/PC/PC_High.asset";
        public const string DevelopmentGeneratedRoot =
            DevelopmentVerificationPaths.Generated + "/Lighting";
        public const string ApvPipelinePath = DevelopmentGeneratedRoot + "/PC_High_APV.asset";
        public const string ApvBakingSetPath =
            DevelopmentGeneratedRoot + "/AdaptiveProbeVolumes Baking Set.asset";
        public const string ApvLightingSettingsPath =
            DevelopmentGeneratedRoot + "/AdaptiveProbeVolumes Lighting Settings.asset";
        private const string TerminalMaterialBallPrefabPath =
            "Assets/Scenes/Terminal/Art/Props/Prefabs/UnityMaterialBall_Prefab.prefab";
        private const string TerminalScenePath =
            "Assets/Scenes/Terminal/TerminalScene.unity";
        private const string TerminalMainRoomMeshPath =
            "Assets/Scenes/Terminal/Art/Architechture/Meshes/MainRoom_Mesh.fbx";
        private const string TerminalConcreteFloorMaterialPath =
            "Assets/Scenes/Terminal/Art/Architechture/Materials/ConcreteFloor_01_Mat.mat";
        private static readonly string[] TerminalShadowIsolationSubjects =
        {
            "Diffuse",
            "Ball Mesh",
            "Ball Materials",
            "Ball And Floor",
            "MainRoom Residents",
            "Saved Scene",
        };
        private static readonly TerminalShadowIsolationColumn[] TerminalShadowIsolationColumns =
        {
            TerminalShadowIsolationColumn.UrpNative,
            TerminalShadowIsolationColumn.RadialIdentityNative,
            TerminalShadowIsolationColumn.RadialLogNative,
            TerminalShadowIsolationColumn.RadialLogSceneBrg,
        };

        private enum ApvBakeAutomationState
        {
            Idle,
            Scheduled,
            Running,
            Succeeded,
            Failed
        }

        private static ApvBakeAutomationState s_ApvBakeState;
        private static string s_ApvBakeMessage = "Not started.";

        static partial void BuildDevelopmentScenes(MaterialSet materials, ref string description)
        {
            EnsureFolder(LightingVerificationPaths.DevelopmentRoot);
            EnsureFolder(DevelopmentGeneratedRoot);
            UniversalRenderPipelineAsset apvPipeline = CreateApvPipelineAsset();
            ProbeVolumeBakingSet bakingSet = CreateApvBakingSet();
            LightingSettings apvSettings = CreateLightingSettings(
                ApvLightingSettingsPath, mixed: false);
            BuildTerminalShadowIsolationScene(materials);
            BuildTerminalLightingScene(materials, apvPipeline, bakingSet, apvSettings);
            BuildApvScene(materials, apvPipeline, bakingSet, apvSettings);
            RegisterApvScene();
            description += ", TerminalShadowIsolation, TerminalLightingRegression and " +
                "AdaptiveProbeVolumes scenes (registered APV Baking Set)";
        }

        static partial void BakeDevelopmentScenes(ref string description)
        {
            BakeScene(
                LightingVerificationPaths.AdaptiveProbeVolumeScene,
                AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(ApvPipelinePath));
            description += ", APV";
        }
        [MenuItem("Window/Omni Development/Verification/Build Terminal Shadow Isolation")]
        public static string BuildTerminalShadowIsolation()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(
                    "Exit Play Mode before building TerminalShadowIsolation.");
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
                throw new InvalidOperationException(
                    "Refusing to replace a dirty active Scene: " + activeScene.path);

            EnsureFolder(LightingVerificationPaths.DevelopmentRoot);
            Material standard = AssetDatabase.LoadAssetAtPath<Material>(
                MaterialRoot + "/StandardDiffuse.mat");
            Material omni = AssetDatabase.LoadAssetAtPath<Material>(
                MaterialRoot + "/OmniDiffuse.mat");
            if (standard == null || omni == null)
                throw new InvalidOperationException(
                    "Lighting verification materials are missing. Run Build Lighting Verification first.");

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BuildTerminalShadowIsolationScene(new MaterialSet
                {
                    StandardDiffuse = standard,
                    OmniDiffuse = omni
                });
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }

            return "Built " + LightingVerificationPaths.TerminalShadowIsolationScene;
        }
        [MenuItem("Window/Omni Development/Verification/Build Terminal Lighting Regression")]
        public static string BuildTerminalLightingRegression()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(
                    "Exit Play Mode before building TerminalLightingRegression.");
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
                throw new InvalidOperationException(
                    "Refusing to replace a dirty active Scene: " + activeScene.path);

            EnsureFolder(LightingVerificationPaths.DevelopmentRoot);
            EnsureFolder(MaterialRoot);
            MaterialSet materials = CreateMaterials();
            UniversalRenderPipelineAsset apvPipeline = CreateApvPipelineAsset();
            ProbeVolumeBakingSet bakingSet = CreateApvBakingSet();
            LightingSettings settings = CreateLightingSettings(
                ApvLightingSettingsPath, mixed: false);

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BuildTerminalLightingScene(materials, apvPipeline, bakingSet, settings);
                RegisterApvScene();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }

            return "Built " + LightingVerificationPaths.TerminalLightingScene;
        }
        public static string OpenTerminalShadowIsolation()
        {
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.TerminalShadowIsolationScene,
                OpenSceneMode.Single);
            if (!scene.IsValid() ||
                !string.Equals(
                    scene.path,
                    LightingVerificationPaths.TerminalShadowIsolationScene,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The Terminal shadow isolation scene was not opened.");
            }
            return "Opened " + scene.path;
        }

        public static string OpenTerminalLightingRegression()
        {
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.TerminalLightingScene,
                OpenSceneMode.Single);
            if (!scene.IsValid() ||
                !string.Equals(
                    scene.path,
                    LightingVerificationPaths.TerminalLightingScene,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The Terminal lighting regression scene was not opened.");
            }
            return "Opened " + scene.path;
        }
        /// <summary>
        /// 既存のAPV検証Sceneを再生成・保存せず、単独で開きます。
        /// </summary>
        public static string OpenAdaptiveProbeVolumes()
        {
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.AdaptiveProbeVolumeScene,
                OpenSceneMode.Single);
            if (!scene.IsValid() ||
                !string.Equals(
                    scene.path,
                    LightingVerificationPaths.AdaptiveProbeVolumeScene,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The Omni Adaptive Probe Volume verification scene was not opened.");
            }
            return "Opened " + scene.path;
        }

        /// <summary>
        /// APVと共有する最小SceneをLegacy Light Probe pipelineでベイクします。
        /// APV cell dataは別資産なので、この処理では変更しません。
        /// </summary>
        [OmniVerificationSceneAction(LightingVerificationPaths.AdaptiveProbeVolumeScene, "Bake Legacy Light Probes", Order = 0)]
        public static string BakeAdaptiveProbeVolumeLegacyLightProbes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(
                    "Exit Play Mode before baking Legacy Light Probe data.");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException(
                    "The shared APV/Legacy fixture requires a graphics device for the Legacy bake; do not use -nographics.");
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
            {
                throw new InvalidOperationException(
                    "Refusing to replace or bake from a dirty active Scene: " +
                    activeScene.path);
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            try
            {
                UniversalRenderPipelineAsset productPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                        ProductPipelinePath);
                if (productPipeline == null)
                    throw new FileNotFoundException(
                        "Product URP pipeline asset was not found.",
                        ProductPipelinePath);

                BakeScene(
                    LightingVerificationPaths.AdaptiveProbeVolumeScene,
                    productPipeline,
                    requireSuccessfulBake: true);
                AssetDatabase.SaveAssets();
                int probeCount = LightmapSettings.lightProbes?.positions?.Length ?? 0;
                if (probeCount <= 0)
                {
                    throw new InvalidOperationException(
                        "Shared probe fixture did not produce Legacy Light Probe data.");
                }
                return $"Baked shared probe fixture Legacy Light Probes; " +
                    $"scene={LightingVerificationPaths.AdaptiveProbeVolumeScene}; " +
                    $"probes={probeCount}.";
            }
            finally
            {
                QualitySettings.renderPipeline = previousPipeline;
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        /// <summary>
        /// APV検証Sceneだけを対象に、UnityのAPV専用非同期ベイクを開始します。
        /// </summary>
        [OmniVerificationSceneAction(LightingVerificationPaths.AdaptiveProbeVolumeScene, "Bake Adaptive Probe Volumes", Order = 1)]
        public static string BeginBakeAdaptiveProbeVolumes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before baking APV data.");
            if (s_ApvBakeState is ApvBakeAutomationState.Scheduled or
                ApvBakeAutomationState.Running || AdaptiveProbeVolumes.isRunning)
            {
                throw new InvalidOperationException("An APV bake is already running.");
            }

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
            {
                throw new InvalidOperationException(
                    "Refusing to replace or bake from a dirty active Scene: " +
                    activeScene.path);
            }
            if (!string.Equals(
                    activeScene.path,
                    LightingVerificationPaths.AdaptiveProbeVolumeScene,
                    StringComparison.Ordinal))
            {
                OpenAdaptiveProbeVolumes();
            }

            UniversalRenderPipelineAsset pipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ApvPipelinePath);
            if (pipeline == null)
                throw new FileNotFoundException("APV pipeline asset was not found.", ApvPipelinePath);
            QualitySettings.renderPipeline = pipeline;

            s_ApvBakeState = ApvBakeAutomationState.Scheduled;
            s_ApvBakeMessage = "Waiting for the next Editor update.";
            EditorApplication.update -= MonitorAdaptiveProbeVolumeBake;
            EditorApplication.update += MonitorAdaptiveProbeVolumeBake;
            return DescribeAdaptiveProbeVolumeBakeState();
        }

        /// <summary>APV専用ベイクと生成データの現在状態を返します。</summary>
        public static string DescribeAdaptiveProbeVolumeBakeState()
        {
            ProbeVolumeBakingSet bakingSet =
                AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(ApvBakingSetPath);
            int cellCount = GetSerializedDictionaryCount(bakingSet, "cellDescs");
            int scenarioCount = GetSerializedDictionaryCount(bakingSet, "scenarios");
            int probeVolumeCount = Object.FindObjectsByType<ProbeVolume>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None).Count(volume =>
                    volume != null &&
                    string.Equals(
                        volume.gameObject.scene.path,
                        LightingVerificationPaths.AdaptiveProbeVolumeScene,
                        StringComparison.Ordinal));
            Scene activeScene = SceneManager.GetActiveScene();
            return $"state={s_ApvBakeState}, running={AdaptiveProbeVolumes.isRunning}, " +
                $"bakedData={bakingSet != null && bakingSet.HasBakedData()}, " +
                $"cells={cellCount}, scenarios={scenarioCount}, " +
                $"probeVolumes={probeVolumeCount}, sceneDirty={activeScene.isDirty}, " +
                $"message={s_ApvBakeMessage}";
        }

        private static void MonitorAdaptiveProbeVolumeBake()
        {
            try
            {
                if (s_ApvBakeState == ApvBakeAutomationState.Scheduled)
                {
                    if (!AdaptiveProbeVolumes.BakeAsync())
                    {
                        CompleteAdaptiveProbeVolumeBake(
                            ApvBakeAutomationState.Failed,
                            "Unity rejected the APV bake request.");
                        return;
                    }

                    s_ApvBakeState = ApvBakeAutomationState.Running;
                    s_ApvBakeMessage = "Unity APV bake is running.";
                    return;
                }

                if (s_ApvBakeState != ApvBakeAutomationState.Running ||
                    AdaptiveProbeVolumes.isRunning)
                {
                    return;
                }

                Scene scene = SceneManager.GetActiveScene();
                if (!string.Equals(
                        scene.path,
                        LightingVerificationPaths.AdaptiveProbeVolumeScene,
                        StringComparison.Ordinal))
                {
                    CompleteAdaptiveProbeVolumeBake(
                        ApvBakeAutomationState.Failed,
                        "The active Scene changed during APV baking.");
                    return;
                }
                if (scene.isDirty && !EditorSceneManager.SaveScene(scene))
                {
                    CompleteAdaptiveProbeVolumeBake(
                        ApvBakeAutomationState.Failed,
                        "Could not save the APV verification Scene after baking.");
                    return;
                }

                AssetDatabase.SaveAssets();
                ProbeVolumeBakingSet bakingSet =
                    AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(ApvBakingSetPath);
                bool baked = bakingSet != null && bakingSet.HasBakedData();
                CompleteAdaptiveProbeVolumeBake(
                    baked ? ApvBakeAutomationState.Succeeded : ApvBakeAutomationState.Failed,
                    baked
                        ? "APV baked data was generated and saved."
                        : "Unity completed without generating APV baked data.");
            }
            catch (Exception exception)
            {
                CompleteAdaptiveProbeVolumeBake(
                    ApvBakeAutomationState.Failed,
                    exception.GetType().Name + ": " + exception.Message);
                Debug.LogException(exception);
            }
        }

        private static void CompleteAdaptiveProbeVolumeBake(
            ApvBakeAutomationState state,
            string message)
        {
            s_ApvBakeState = state;
            s_ApvBakeMessage = message;
            EditorApplication.update -= MonitorAdaptiveProbeVolumeBake;
        }

        private static int GetSerializedDictionaryCount(
            UnityEngine.Object owner,
            string propertyName)
        {
            if (owner == null) return 0;
            SerializedProperty keys = new SerializedObject(owner)
                .FindProperty(propertyName)?
                .FindPropertyRelative("m_Keys");
            return keys?.arraySize ?? 0;
        }

        /// <summary>ベイク済みAPVを標準URPとOmniの同一物理表面で比較します。</summary>
        [OmniVerificationSceneAction(LightingVerificationPaths.AdaptiveProbeVolumeScene, "Capture Adaptive Probe Volumes", Order = 10)]
        public static string CaptureAdaptiveProbeVolumes()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            try
            {
                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ApvPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.AdaptiveProbeVolumeScene,
                    OpenSceneMode.Single);
                // 対数側の見本（Omni*）は元のURP Litで保存しているので、撮影の間だけRadial版へ差し替えます。
                using RadialComparisonScope comparison = RadialComparisonScope.Apply(scene);
                LightingVerificationController controller =
                    Object.FindAnyObjectByType<LightingVerificationController>();
                if (controller == null ||
                    controller.Feature != LightingVerificationFeature.AdaptiveProbeVolumes)
                {
                    throw new InvalidOperationException(
                        "APV verification controller was not found.");
                }
                if (controller.BakedDataAsset is not ProbeVolumeBakingSet bakingSet ||
                    !bakingSet.HasBakedData())
                {
                    throw new InvalidOperationException(
                        "APV verification requires saved baked data.");
                }

                controller.ApplyViewScale(LightingVerificationController.ProductViewScale);
                string runId = "apv-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                string output = Path.Combine(
                    Application.persistentDataPath, "OmniLighting", runId);

                // The first Camera.Render after loading an APV Scene schedules the
                // per-Scene cells. Measure only after that initialization frame; an
                // otherwise valid standard Lit material would appear unbaked once.
                controller.SelectOmni(false);
                using (LightingVerificationCaptureService.Capture _ =
                    LightingVerificationCaptureService.CaptureHdr(
                        controller.StandardCaptureCamera,
                        controller.StandardWitness,
                        output,
                        "AdaptiveProbeVolumes-warmup",
                        64,
                        64))
                {
                }
                ProbeReferenceVolume.instance.PerformPendingOperations();

                LightingVerificationMetrics metrics =
                    controller.CaptureComparison(runId, "APV-Forward");
                return $"Captured {scene.path}; output={output}; " +
                    $"pixels={metrics.measuredPixelCount}; " +
                    $"ratio={metrics.meanLuminanceRatio:F4}; " +
                    $"p95={metrics.normalizedRgbErrorP95:F4}; passed={metrics.passed}";
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                QualitySettings.renderPipeline = previousPipeline;
            }
        }

        [OmniVerificationSceneAction(LightingVerificationPaths.TerminalLightingScene, "Capture Terminal Lighting Comparison", Order = 10)]
        public static string CaptureTerminalLightingComparison()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            var originalMaterials = new Dictionary<Renderer, Material>();
            Light directional = null;
            LightShadows originalShadows = LightShadows.None;
            bool brgActiveDuringCapture = false;
            int brgResidentsDuringCapture = 0;
            int brgVisibleDuringCapture = 0;
            int brgCommandsDuringCapture = 0;
            try
            {
                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                        ApvPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.TerminalLightingScene,
                    OpenSceneMode.Single);
                LightingVerificationController controller =
                    Object.FindAnyObjectByType<LightingVerificationController>();
                if (controller == null ||
                    controller.Feature != LightingVerificationFeature.TerminalLighting)
                {
                    throw new InvalidOperationException(
                        "Terminal lighting verification controller was not found.");
                }

                controller.ApplyViewScale(LightingVerificationController.ProductViewScale);
                Camera standardCamera = controller.StandardCaptureCamera;
                Camera radialCamera = controller.CaptureCamera;
                Renderer wall = FindRequiredRenderer(scene, "Terminal Lighting Wall");
                Renderer floor = FindRequiredRenderer(scene, "Terminal Lighting Floor");
                Renderer metal = FindRequiredRenderer(
                    scene,
                    "Terminal Lighting Metal Witness");
                Renderer caster = FindRequiredRenderer(
                    scene,
                    "Terminal Lighting Shadow Caster");
                Renderer red = FindRequiredRenderer(
                    scene,
                    "Terminal Lighting Reflection Marker Red");
                Renderer blue = FindRequiredRenderer(
                    scene,
                    "Terminal Lighting Reflection Marker Blue");
                Renderer[] fixtureRenderers = { wall, floor, metal, caster, red, blue };
                foreach (Renderer renderer in fixtureRenderers)
                    originalMaterials.Add(renderer, renderer.sharedMaterial);

                Material standardDiffuse = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/StandardDiffuse.mat");
                Material omniDiffuse = RadialComparisonAssets.LoadRadialCandidate(
                    MaterialRoot + "/OmniDiffuse.mat");
                Material standardMetal = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/StandardMetal.mat");
                Material omniMetal = RadialComparisonAssets.LoadRadialCandidate(
                    MaterialRoot + "/OmniMetal.mat");
                Material standardRed = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/Red.mat");
                Material omniRed = RadialComparisonAssets.LoadRadialCandidate(
                    MaterialRoot + "/OmniRed.mat");
                Material standardBlue = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/Blue.mat");
                Material omniBlue = RadialComparisonAssets.LoadRadialCandidate(
                    MaterialRoot + "/OmniBlue.mat");
                if (new[]
                    {
                        standardDiffuse, omniDiffuse, standardMetal, omniMetal,
                        standardRed, omniRed, standardBlue, omniBlue
                    }.Any(material => material == null))
                {
                    throw new InvalidOperationException(
                        "Terminal lighting comparison materials are incomplete.");
                }

                directional = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Single(light => light.type == LightType.Directional);
                originalShadows = directional.shadows;

                void ApplyMaterials(bool standard)
                {
                    wall.sharedMaterial = standard ? standardDiffuse : omniDiffuse;
                    floor.sharedMaterial = standard ? standardDiffuse : omniDiffuse;
                    caster.sharedMaterial = standard ? standardDiffuse : omniDiffuse;
                    metal.sharedMaterial = standard ? standardMetal : omniMetal;
                    red.sharedMaterial = standard ? standardRed : omniRed;
                    blue.sharedMaterial = standard ? standardBlue : omniBlue;
                }

                void ApplyBackend(RadialSceneBatchBackendMode mode)
                {
                    RadialSceneBatchRendererService.SetMode(mode);
                    if (mode == RadialSceneBatchBackendMode.BatchRendererGroup)
                    {
                        Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                            .PrepareLoadedSceneSidecarsForAutomation();
                    }
                    else
                    {
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                }

                string runId = "terminal-lighting-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                string projectRoot =
                    Directory.GetParent(Application.dataPath)?.FullName ??
                    Application.dataPath;
                string output = Path.Combine(
                    projectRoot,
                    "TestResults",
                    "TerminalLighting",
                    runId);
                Directory.CreateDirectory(output);

                directional.shadows = originalShadows;
                ApplyMaterials(standard: true);
                ApplyBackend(RadialSceneBatchBackendMode.Legacy);
                using LightingVerificationCaptureService.Capture standardMetalCapture =
                    LightingVerificationCaptureService.CaptureHdr(
                        standardCamera,
                        metal,
                        output,
                        "Standard-Native-all-shadow",
                        physicalBounds: ResolvePhysicalBounds(metal),
                        requireInputBuffers: false);
                using LightingVerificationCaptureService.Capture standardWallCapture =
                    LightingVerificationCaptureService.CaptureHdr(
                        standardCamera,
                        wall,
                        output,
                        "Standard-Native-all-shadow-wall",
                        physicalBounds: ResolvePhysicalBounds(wall),
                        requireInputBuffers: false);

                ApplyMaterials(standard: false);
                ApplyBackend(RadialSceneBatchBackendMode.Legacy);
                using LightingVerificationCaptureService.Capture omniNativeMetalCapture =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        metal,
                        output,
                        "Omni-Native-all-shadow",
                        physicalBounds: ResolvePhysicalBounds(metal),
                        requireInputBuffers: false);
                using LightingVerificationCaptureService.Capture omniNativeWallCapture =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        wall,
                        output,
                        "Omni-Native-all-shadow-wall",
                        physicalBounds: ResolvePhysicalBounds(wall),
                        requireInputBuffers: false);

                ApplyBackend(RadialSceneBatchBackendMode.BatchRendererGroup);
                for (int warmup = 0; warmup < 2; warmup++)
                {
                    using (LightingVerificationCaptureService.CaptureHdr(
                               radialCamera,
                               metal,
                               output,
                               "Omni-SceneBRG-warmup-" + warmup,
                               64,
                               64,
                               physicalBounds: ResolvePhysicalBounds(metal),
                               requireInputBuffers: false))
                    {
                    }
                }
                if (!RadialSceneBatchRendererService.IsActive ||
                    RadialSceneBatchRendererService.ResidentInstanceCount <= 0)
                {
                    throw new InvalidOperationException(
                        "Scene BRG did not activate; refusing Native fallback evidence. " +
                        RadialSceneBatchRendererService.LastFailureReason);
                }
                using LightingVerificationCaptureService.Capture omniBrgMetalCapture =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        metal,
                        output,
                        "Omni-SceneBRG-all-shadow",
                        physicalBounds: ResolvePhysicalBounds(metal),
                        requireInputBuffers: false);
                using LightingVerificationCaptureService.Capture omniBrgWallCapture =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        wall,
                        output,
                        "Omni-SceneBRG-all-shadow-wall",
                        physicalBounds: ResolvePhysicalBounds(wall),
                        requireInputBuffers: false);
                brgActiveDuringCapture = RadialSceneBatchRendererService.IsActive;
                brgResidentsDuringCapture =
                    RadialSceneBatchRendererService.ResidentInstanceCount;
                BindingFlags diagnosticFlags =
                    BindingFlags.Static | BindingFlags.NonPublic;
                brgVisibleDuringCapture =
                    (int)(typeof(RadialSceneBatchRendererService)
                        .GetProperty(
                            "LastCameraVisibleCountForDiagnostics",
                            diagnosticFlags)
                        ?.GetValue(null) ?? 0);
                brgCommandsDuringCapture =
                    (int)(typeof(RadialSceneBatchRendererService)
                        .GetProperty(
                            "LastCameraCommandCountForDiagnostics",
                            diagnosticFlags)
                        ?.GetValue(null) ?? 0);
                directional.shadows = LightShadows.None;
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Omni.RadialGlobalRenderSystem.MarkDirty();
                for (int warmup = 0; warmup < 2; warmup++)
                {
                    using (LightingVerificationCaptureService.CaptureHdr(
                               radialCamera,
                               metal,
                               output,
                               "Omni-SceneBRG-no-shadow-warmup-" + warmup,
                               64,
                               64,
                               physicalBounds: ResolvePhysicalBounds(metal),
                               requireInputBuffers: false))
                    {
                    }
                }
                using (LightingVerificationCaptureService.CaptureHdr(
                           radialCamera,
                           metal,
                           output,
                           "Omni-SceneBRG-all-no-shadow",
                           physicalBounds: ResolvePhysicalBounds(metal),
                           requireInputBuffers: false))
                {
                }
                directional.shadows = originalShadows;

                LightingVerificationMetrics nativeMetal =
                    LightingVerificationCaptureService.Compare(
                        standardMetalCapture,
                        omniNativeMetalCapture,
                        runId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-Native:Metal",
                        LightingVerificationController.ProductViewScale);
                LightingVerificationMetrics nativeWall =
                    LightingVerificationCaptureService.ComparePhysicalSurface(
                        standardWallCapture,
                        standardCamera,
                        omniNativeWallCapture,
                        radialCamera,
                        wall,
                        runId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-Native:Wall",
                        LightingVerificationController.ProductViewScale);
                LightingVerificationMetrics brgMetal =
                    LightingVerificationCaptureService.Compare(
                        standardMetalCapture,
                        omniBrgMetalCapture,
                        runId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-SceneBRG:Metal",
                        LightingVerificationController.ProductViewScale);
                LightingVerificationMetrics brgWall =
                    LightingVerificationCaptureService.ComparePhysicalSurface(
                        standardWallCapture,
                        standardCamera,
                        omniBrgWallCapture,
                        radialCamera,
                        wall,
                        runId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-SceneBRG:Wall",
                        LightingVerificationController.ProductViewScale);
                foreach (LightingVerificationMetrics metrics in
                         new[] { nativeMetal, nativeWall, brgMetal, brgWall })
                {
                    metrics.Evaluate(0.95f, 1.05f, 0.10f);
                    string stem = metrics.rendererMode
                        .Replace(':', '-')
                        .Replace(' ', '-');
                    LightingVerificationCaptureService.WriteMetrics(
                        metrics,
                        output,
                        stem);
                }

                directional.shadows = LightShadows.None;
                ApplyMaterials(standard: true);
                ApplyBackend(RadialSceneBatchBackendMode.Legacy);
                using (LightingVerificationCaptureService.CaptureHdr(
                           standardCamera,
                           metal,
                           output,
                           "Standard-Native-all-no-shadow",
                           physicalBounds: ResolvePhysicalBounds(metal),
                           requireInputBuffers: false))
                {
                }
                ApplyMaterials(standard: false);
                ApplyBackend(RadialSceneBatchBackendMode.Legacy);
                using (LightingVerificationCaptureService.CaptureHdr(
                           radialCamera,
                           metal,
                           output,
                           "Omni-Native-all-no-shadow",
                           physicalBounds: ResolvePhysicalBounds(metal),
                           requireInputBuffers: false))
                {
                }


                string summary =
                    $"runId={runId}{Environment.NewLine}" +
                    $"scene={scene.path}{Environment.NewLine}" +
                    $"viewScale={controller.ViewScale:R}{Environment.NewLine}" +
                    $"brgActiveDuringCapture={brgActiveDuringCapture}{Environment.NewLine}" +
                    $"brgResidentsDuringCapture={brgResidentsDuringCapture}{Environment.NewLine}" +
                    $"brgVisibleDuringCapture={brgVisibleDuringCapture}{Environment.NewLine}" +
                    $"brgCommandsDuringCapture={brgCommandsDuringCapture}{Environment.NewLine}" +
                    $"nativeMetalRatio={nativeMetal.meanLuminanceRatio:R}; p95={nativeMetal.normalizedRgbErrorP95:R}; passed={nativeMetal.passed}{Environment.NewLine}" +
                    $"nativeWallRatio={nativeWall.meanLuminanceRatio:R}; p95={nativeWall.normalizedRgbErrorP95:R}; passed={nativeWall.passed}{Environment.NewLine}" +
                    $"brgMetalRatio={brgMetal.meanLuminanceRatio:R}; p95={brgMetal.normalizedRgbErrorP95:R}; passed={brgMetal.passed}{Environment.NewLine}" +
                    $"brgWallRatio={brgWall.meanLuminanceRatio:R}; p95={brgWall.normalizedRgbErrorP95:R}; passed={brgWall.passed}{Environment.NewLine}";
                File.WriteAllText(
                    Path.Combine(output, "summary.txt"),
                    summary,
                    Encoding.UTF8);
                return $"Captured Terminal lighting comparison; output={output}; " +
                    $"nativeMetal={nativeMetal.meanLuminanceRatio:F4}; " +
                    $"nativeWall={nativeWall.meanLuminanceRatio:F4}; " +
                    $"brgMetal={brgMetal.meanLuminanceRatio:F4}; " +
                    $"brgWall={brgWall.meanLuminanceRatio:F4}";
            }
            finally
            {
                if (directional != null)
                    directional.shadows = originalShadows;
                foreach (KeyValuePair<Renderer, Material> pair in originalMaterials)
                {
                    if (pair.Key != null)
                        pair.Key.sharedMaterial = pair.Value;
                }
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                QualitySettings.renderPipeline = previousPipeline;
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }
        [OmniVerificationSceneAction(LightingVerificationPaths.TerminalLightingScene, "Capture Terminal Lighting Inputs", Order = 11)]
        public static string CaptureTerminalLightingInputs()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            int diagnosticProperty = Shader.PropertyToID("_OmniLightingVerificationMode");
            int previousDiagnostic = Shader.GetGlobalInt(diagnosticProperty);
            Omni.RadialCamera radial = null;
            Omni.Logical.ScalarField originalNearClip = default;
            try
            {
                Scene scene = EditorSceneManager.OpenScene(
                    TerminalScenePath,
                    OpenSceneMode.Single);
                if (scene.isDirty)
                    throw new InvalidOperationException(
                        "Refusing to diagnose a dirty TerminalScene.");
                Camera camera = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(candidate =>
                        candidate.name == "MainCamera" &&
                        candidate.GetComponent<Omni.RadialCamera>() != null);
                radial = camera.GetComponent<Omni.RadialCamera>();
                originalNearClip = radial.nearClip;
                radial.SetViewScale(LightingVerificationController.ProductViewScale);

                Renderer floor = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Single(renderer =>
                        renderer.name == "Floor" &&
                        renderer.transform.parent != null &&
                        renderer.transform.parent.name == "Terminal_MainRoom");
                string runId = "terminal-lighting-inputs-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                string projectRoot =
                    Directory.GetParent(Application.dataPath)?.FullName ??
                    Application.dataPath;
                string output = Path.Combine(
                    projectRoot,
                    "TestResults",
                    "TerminalLightingInputs",
                    runId);
                Directory.CreateDirectory(output);
                var report = new StringBuilder();
                (int Mode, string Name)[] modes =
                {
                    (0, "full"),
                    (1, "baked-gi"),
                    (2, "normal-ws"),
                    (3, "main-shadow"),
                    (4, "main-unshadowed")
                };

                void CaptureRoute(
                    string route,
                    RadialSceneBatchBackendMode backend)
                {
                    RadialSceneBatchRendererService.SetMode(backend);
                    if (backend == RadialSceneBatchBackendMode.BatchRendererGroup)
                    {
                        Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                            .PrepareLoadedSceneSidecarsForAutomation();
                    }
                    else
                    {
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    for (int warmup = 0; warmup < 2; warmup++)
                    {
                        Shader.SetGlobalInt(diagnosticProperty, 0);
                        using (LightingVerificationCaptureService.CaptureHdr(
                                   camera,
                                   floor,
                                   output,
                                   route + "-warmup-" + warmup,
                                   64,
                                   64,
                                   physicalBounds: ResolvePhysicalBounds(floor),
                                   requireInputBuffers: false))
                        {
                        }
                    }
                    if (backend == RadialSceneBatchBackendMode.BatchRendererGroup &&
                        (!RadialSceneBatchRendererService.IsActive ||
                         RadialSceneBatchRendererService.ResidentInstanceCount <= 0))
                    {
                        throw new InvalidOperationException(
                            "Terminal Scene BRG did not activate; refusing fallback evidence. " +
                            RadialSceneBatchRendererService.LastFailureReason);
                    }

                    foreach ((int mode, string name) in modes)
                    {
                        Shader.SetGlobalInt(diagnosticProperty, mode);
                        Omni.RadialGlobalRenderSystem.MarkDirty();
                        using (LightingVerificationCaptureService.CaptureHdr(
                                   camera,
                                   floor,
                                   output,
                                   route + "-" + name,
                                   physicalBounds: ResolvePhysicalBounds(floor),
                                   requireInputBuffers: false))
                        {
                        }
                    }
                    report.AppendLine(
                        $"route={route}; backend={backend}; " +
                        $"active={RadialSceneBatchRendererService.IsActive}; " +
                        $"residents={RadialSceneBatchRendererService.ResidentInstanceCount}");
                }

                CaptureRoute("Omni-Native", RadialSceneBatchBackendMode.Legacy);
                CaptureRoute(
                    "Omni-SceneBRG",
                    RadialSceneBatchBackendMode.BatchRendererGroup);
                File.WriteAllText(
                    Path.Combine(output, "summary.txt"),
                    report.ToString(),
                    Encoding.UTF8);
                return $"Captured Terminal lighting inputs; output={output}; " +
                    report.ToString().Replace(Environment.NewLine, " | ");
            }
            finally
            {
                Shader.SetGlobalInt(diagnosticProperty, previousDiagnostic);
                if (radial != null)
                {
                    radial.nearClip = originalNearClip;
                    radial.SetIdentityViewScale();
                }
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }
        private static void BuildTerminalShadowIsolationScene(MaterialSet materials)
        {
            var target = new Vector3(74f, 366.116455f, -2418.301f);
            var cameraPosition = new Vector3(77f, 367.216461f, -2412.301f);
            Scene scene = CreateScene(
                LightingVerificationPaths.TerminalShadowIsolationScene,
                "Terminal Shadow Isolation",
                out GameObject finiteRoot,
                out _,
                out Camera camera,
                out Camera standardCamera);

            standardCamera.gameObject.SetActive(false);
            camera.transform.localPosition = cameraPosition;
            camera.transform.localRotation = Quaternion.LookRotation(
                target - cameraPosition,
                Vector3.up);
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            standardCamera.transform.localPosition = camera.transform.localPosition;
            standardCamera.transform.localRotation = camera.transform.localRotation;
            standardCamera.fieldOfView = camera.fieldOfView;
            standardCamera.nearClipPlane = camera.nearClipPlane;
            standardCamera.farClipPlane = camera.farClipPlane;

            Light light = CreateDirectionalLight(
                finiteRoot.transform,
                5f,
                LightmapBakeType.Mixed);
            light.name = "Terminal Isolation Directional Light";
            light.lightmapBakeType = LightmapBakeType.Mixed;
            light.color = Color.white;
            light.shadowStrength = 1f;
            light.shadowBias = 0.05f;
            light.shadowNormalBias = 0.4f;
            light.shadowNearPlane = 0.1f;
            light.transform.localRotation = new Quaternion(
                -0.5956593f,
                -0.3627213f,
                0.6228372f,
                -0.35453805f);

            CreateTerminalShadowIsolationRoutes(finiteRoot.transform, target, materials);

            CreateTerminalShadowStressSet(
                finiteRoot.transform,
                "Terminal BRG Stress Near",
                target + new Vector3(90f, 8f, 90f),
                count: 16,
                radius: 16f,
                materials.OmniDiffuse);
            CreateTerminalShadowStressSet(
                finiteRoot.transform,
                "Terminal BRG Stress Mid",
                target + new Vector3(300f, 20f, 300f),
                count: 48,
                radius: 48f,
                materials.OmniDiffuse);
            CreateTerminalShadowStressSet(
                finiteRoot.transform,
                "Terminal BRG Stress Remote",
                target + new Vector3(1400f, 40f, 1400f),
                count: 64,
                radius: 96f,
                materials.OmniDiffuse);

            SaveScene(scene, LightingVerificationPaths.TerminalShadowIsolationScene);
        }

        /// <summary>
        /// 被写体6つ×列4つ（URP、Radial恒等、Radial対数のLegacy、Radial対数のScene BRG）の経路を作ります。
        /// 保存するSceneは全経路とも元のMaterial（URPの列の拡散面はStandardDiffuse、Radialの列はOmniDiffuse、
        /// Terminalの部品は元のTerminal Material）を参照し、Radialの列は使うときだけ
        /// <see cref="TerminalShadowIsolationRadialMaterials"/> がRadial版へ差し替えます。
        /// </summary>
        private static void CreateTerminalShadowIsolationRoutes(
            Transform parent,
            Vector3 target,
            MaterialSet materials)
        {
            int count = TerminalShadowIsolationSubjects.Length * TerminalShadowIsolationColumns.Length;
            var savedSceneRoutes = new List<(string RouteName, Vector3 Position, bool Exclude,
                TerminalShadowIsolationColumn Column)>();
            for (int subject = 0; subject < TerminalShadowIsolationSubjects.Length; subject++)
            {
                for (int column = 0; column < TerminalShadowIsolationColumns.Length; column++)
                {
                    int index = subject * TerminalShadowIsolationColumns.Length + column;
                    Vector3 position = target + Vector3.right * ((index - (count - 1) * 0.5f) * 14f);
                    TerminalShadowIsolationColumn kind = TerminalShadowIsolationColumns[column];
                    string routeName = "Terminal " + TerminalShadowIsolationSubjects[subject] + " " +
                        TerminalShadowIsolationRoute.ColumnLabel(kind);
                    Material diffuse = materials.OmniDiffuse;
                    if (kind == TerminalShadowIsolationColumn.UrpNative)
                    {
                        diffuse = materials.StandardDiffuse;
                    }
                    bool exclude = kind != TerminalShadowIsolationColumn.RadialLogSceneBrg;
                    GameObject route;
                    if (subject == 0)
                    {
                        route = CreateTerminalShadowIsolationRoute(
                            parent, routeName, position, diffuse, exclude);
                    }
                    else if (subject == 1)
                    {
                        route = CreateTerminalMaterialBallShadowIsolationRoute(
                            parent, routeName, position, diffuse, exclude);
                    }
                    else if (subject == 2)
                    {
                        route = CreateTerminalMaterialBallShadowIsolationRoute(
                            parent, routeName, position, diffuse, exclude,
                            useTerminalMaterials: true);
                    }
                    else if (subject == 3)
                    {
                        route = CreateTerminalMaterialBallShadowIsolationRoute(
                            parent, routeName, position, diffuse, exclude,
                            useTerminalMaterials: true,
                            useTerminalFloor: true);
                    }
                    else if (subject == 4)
                    {
                        route = CreateTerminalMaterialBallShadowIsolationRoute(
                            parent, routeName, position, diffuse, exclude,
                            useTerminalMaterials: true,
                            useTerminalFloor: true,
                            useTerminalMainRoomResidents: true);
                    }
                    else
                    {
                        savedSceneRoutes.Add((routeName, position, exclude, kind));
                        continue;
                    }
                    FinishTerminalShadowIsolationRoute(
                        route, TerminalShadowIsolationSubjects[subject], kind);
                }
            }

            GameObject[] saved = CreateTerminalSavedSceneShadowIsolationRoutes(
                parent,
                savedSceneRoutes.Select(item => (item.RouteName, item.Position, item.Exclude)).ToArray());
            for (int index = 0; index < saved.Length; index++)
            {
                FinishTerminalShadowIsolationRoute(
                    saved[index],
                    TerminalShadowIsolationSubjects[TerminalShadowIsolationSubjects.Length - 1],
                    savedSceneRoutes[index].Column);
            }
        }

        /// <summary>
        /// 経路へ印を付けます。Radial恒等の列は全Rendererへ <see cref="RadialIdentityWarp"/> を付けます。
        /// </summary>
        private static void FinishTerminalShadowIsolationRoute(
            GameObject route,
            string subject,
            TerminalShadowIsolationColumn column)
        {
            string routeName = route.name;
            MeshRenderer receiver = route.GetComponentsInChildren<MeshRenderer>(true)
                .Single(renderer => renderer.name == routeName + " Receiver Floor");
            Transform caster = route.GetComponentsInChildren<Transform>(true)
                .Single(candidate => candidate.name == routeName + " Caster");
            if (column == TerminalShadowIsolationColumn.RadialIdentityNative)
            {
                foreach (Renderer renderer in route.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.GetComponent<RadialIdentityWarp>() == null)
                    {
                        renderer.gameObject.AddComponent<RadialIdentityWarp>();
                    }
                }
            }
            route.AddComponent<TerminalShadowIsolationRoute>().Configure(
                subject, column, receiver, caster);
        }

        private static GameObject[] CreateTerminalSavedSceneShadowIsolationRoutes(
            Transform parent,
            IReadOnlyList<(string RouteName, Vector3 Position, bool Exclude)> routes)
        {
            Scene sourceScene = EditorSceneManager.OpenScene(
                TerminalScenePath,
                OpenSceneMode.Additive);
            try
            {
                Transform[] sourceTransforms = sourceScene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .ToArray();
                GameObject sourceBall = sourceTransforms
                    .Select(candidate => candidate.gameObject)
                    .Single(candidate =>
                        PrefabUtility.IsAnyPrefabInstanceRoot(candidate) &&
                        string.Equals(
                            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(candidate),
                            TerminalMaterialBallPrefabPath,
                            StringComparison.Ordinal));
                GameObject sourceMainRoom = sourceTransforms
                    .Select(candidate => candidate.gameObject)
                    .Single(candidate =>
                        PrefabUtility.IsAnyPrefabInstanceRoot(candidate) &&
                        string.Equals(
                            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(candidate),
                            TerminalMainRoomMeshPath,
                            StringComparison.Ordinal));

                var created = new GameObject[routes.Count];
                for (int index = 0; index < routes.Count; index++)
                {
                    created[index] = CreateTerminalSavedSceneShadowIsolationRoute(
                        parent,
                        routes[index].RouteName,
                        routes[index].Position,
                        sourceBall,
                        sourceMainRoom,
                        excludeFromSceneBrg: routes[index].Exclude);
                }
                return created;
            }
            finally
            {
                EditorSceneManager.CloseScene(sourceScene, removeScene: true);
            }
        }

        private static GameObject CreateTerminalSavedSceneShadowIsolationRoute(
            Transform parent,
            string routeName,
            Vector3 routePosition,
            GameObject sourceBall,
            GameObject sourceMainRoom,
            bool excludeFromSceneBrg)
        {
            var route = new GameObject(routeName);
            route.transform.SetParent(parent, false);
            route.transform.localPosition = routePosition;

            GameObject ball = Object.Instantiate(sourceBall);
            GameObject mainRoom = Object.Instantiate(sourceMainRoom);
            Scene targetScene = parent.gameObject.scene;
            SceneManager.MoveGameObjectToScene(ball, targetScene);
            SceneManager.MoveGameObjectToScene(mainRoom, targetScene);

            Vector3 sourceBallPosition = sourceBall.transform.position;
            Vector3 routeOffset = routePosition - sourceBallPosition;
            ball.transform.position = sourceBall.transform.position + routeOffset;
            mainRoom.transform.position = sourceMainRoom.transform.position + routeOffset;
            ball.transform.SetParent(route.transform, true);
            mainRoom.transform.SetParent(route.transform, true);
            ball.name = routeName + " Caster";
            mainRoom.name = routeName + " MainRoom Snapshot";

            MeshRenderer[] ballRenderers = ball.GetComponentsInChildren<MeshRenderer>(true);
            MeshRenderer[] roomRenderers = mainRoom.GetComponentsInChildren<MeshRenderer>(true);
            if (ballRenderers.Length == 0 || roomRenderers.Length == 0)
            {
                Object.DestroyImmediate(route);
                throw new InvalidOperationException(
                    "Terminal saved-scene fixture did not contain renderers.");
            }

            MeshRenderer floorRenderer = roomRenderers.SingleOrDefault(
                renderer => renderer.name == "Floor");
            if (floorRenderer == null)
            {
                Object.DestroyImmediate(route);
                throw new InvalidOperationException(
                    "Terminal saved-scene MainRoom did not contain the Floor renderer.");
            }
            floorRenderer.name = routeName + " Receiver Floor";

            foreach (MeshRenderer renderer in ballRenderers.Concat(roomRenderers))
            {
                if (excludeFromSceneBrg &&
                    renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null)
                {
                    renderer.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
                }
            }
            foreach (Collider collider in route.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            return route;
        }

        private static GameObject CreateTerminalMaterialBallShadowIsolationRoute(
            Transform parent,
            string routeName,
            Vector3 routePosition,
            Material material,
            bool excludeFromSceneBrg,
            bool useTerminalMaterials = false,
            bool useTerminalFloor = false,
            bool useTerminalMainRoomResidents = false)
        {
            var route = new GameObject(routeName);
            route.transform.SetParent(parent, false);
            route.transform.localPosition = routePosition;

            if (useTerminalFloor)
            {
                CreateTerminalMainRoomFloorReceiver(
                    route.transform,
                    routeName,
                    excludeFromSceneBrg);
                if (useTerminalMainRoomResidents)
                {
                    CreateTerminalMainRoomResidents(
                        route.transform,
                        routeName,
                        material,
                        excludeFromSceneBrg);
                }
            }
            else
            {
                CreateTerminalShadowIsolationReceivers(
                    route.transform,
                    routeName,
                    material,
                    excludeFromSceneBrg);
            }

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(
                TerminalMaterialBallPrefabPath);
            if (source == null)
            {
                throw new FileNotFoundException(
                    "Terminal material ball prefab was not found.",
                    TerminalMaterialBallPrefabPath);
            }

            var caster = PrefabUtility.InstantiatePrefab(source, route.scene) as GameObject;
            if (caster == null)
            {
                throw new InvalidOperationException(
                    "Terminal material ball prefab could not be instantiated.");
            }

            caster.name = routeName + " Caster";
            caster.transform.SetParent(route.transform, false);
            caster.transform.localPosition = Vector3.zero;
            caster.transform.localRotation = Quaternion.identity;
            caster.transform.localScale = Vector3.one;

            MeshRenderer[] casterRenderers =
                caster.GetComponentsInChildren<MeshRenderer>(true);
            if (casterRenderers.Length == 0)
            {
                throw new InvalidOperationException(
                    "Terminal material ball prefab does not contain MeshRenderers.");
            }

            foreach (MeshRenderer renderer in casterRenderers)
            {
                // Terminalの部品はPrefabの元Materialのまま保存します（Radialの列は使うときに差し替え）。
                if (!useTerminalMaterials)
                {
                    int materialCount = Math.Max(1, renderer.sharedMaterials.Length);
                    renderer.sharedMaterials =
                        Enumerable.Repeat(material, materialCount).ToArray();
                }
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
                if (excludeFromSceneBrg &&
                    renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null)
                {
                    renderer.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
                }
            }
            return route;
        }

        private static void CreateTerminalMainRoomResidents(
            Transform parent,
            string routeName,
            Material material,
            bool excludeFromSceneBrg)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(
                TerminalMainRoomMeshPath);
            if (source == null)
            {
                throw new FileNotFoundException(
                    "Terminal MainRoom mesh was not found.",
                    TerminalMainRoomMeshPath);
            }

            GameObject instance = Object.Instantiate(source);
            SceneManager.MoveGameObjectToScene(instance, parent.gameObject.scene);
            instance.name = routeName + " MainRoom Residents";
            instance.transform.SetParent(parent, false);
            MeshRenderer floorRenderer = instance
                .GetComponentsInChildren<MeshRenderer>(true)
                .SingleOrDefault(renderer => renderer.name == "Floor");
            if (floorRenderer == null)
            {
                Object.DestroyImmediate(instance);
                throw new InvalidOperationException(
                    "Terminal MainRoom_Mesh.fbx does not contain the Floor renderer.");
            }

            Vector3 desiredFloorCenter = parent.TransformPoint(
                new Vector3(0f, -1.076455f, -1.469f));
            instance.transform.position +=
                desiredFloorCenter - floorRenderer.bounds.center;
            Object.DestroyImmediate(floorRenderer.gameObject);

            MeshRenderer[] residents =
                instance.GetComponentsInChildren<MeshRenderer>(true);
            if (residents.Length == 0)
            {
                Object.DestroyImmediate(instance);
                throw new InvalidOperationException(
                    "Terminal MainRoom mesh does not contain non-floor residents.");
            }
            foreach (MeshRenderer resident in residents)
            {
                int materialCount = Math.Max(1, resident.sharedMaterials.Length);
                resident.sharedMaterials =
                    Enumerable.Repeat(material, materialCount).ToArray();
                resident.shadowCastingMode = ShadowCastingMode.On;
                resident.receiveShadows = false;
                if (excludeFromSceneBrg)
                    resident.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            }
            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
        }

        private static void CreateTerminalMainRoomFloorReceiver(
            Transform parent,
            string routeName,
            bool excludeFromSceneBrg)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(
                TerminalMainRoomMeshPath);
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                TerminalConcreteFloorMaterialPath);
            if (source == null || material == null)
            {
                throw new FileNotFoundException(
                    "Terminal MainRoom floor source assets were not found.");
            }

            GameObject instance = Object.Instantiate(source);
            SceneManager.MoveGameObjectToScene(instance, parent.gameObject.scene);
            MeshRenderer floorRenderer = instance
                .GetComponentsInChildren<MeshRenderer>(true)
                .SingleOrDefault(renderer => renderer.name == "Floor");
            if (floorRenderer == null)
            {
                Object.DestroyImmediate(instance);
                throw new InvalidOperationException(
                    "Terminal MainRoom_Mesh.fbx does not contain the Floor renderer.");
            }

            Transform floor = floorRenderer.transform;
            floor.SetParent(parent, worldPositionStays: true);
            Object.DestroyImmediate(instance);
            floor.name = routeName + " Receiver Floor";
            floorRenderer.sharedMaterial = material;
            floorRenderer.shadowCastingMode = ShadowCastingMode.On;
            floorRenderer.receiveShadows = true;

            // TerminalScene observed bounds relative to the ball center:
            // floor center=(74,365.04,-2419.77), ball center=(74,366.116455,-2418.301).
            Vector3 desiredCenter = parent.TransformPoint(
                new Vector3(0f, -1.076455f, -1.469f));
            floor.position += desiredCenter - floorRenderer.bounds.center;
            foreach (Collider collider in floor.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            if (excludeFromSceneBrg)
                floor.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
        }

        private static GameObject CreateTerminalShadowIsolationRoute(
            Transform parent,
            string routeName,
            Vector3 routePosition,
            Material material,
            bool excludeFromSceneBrg)
        {
            var route = new GameObject(routeName);
            route.transform.SetParent(parent, false);
            route.transform.localPosition = routePosition;

            (GameObject floor, GameObject wall) = CreateTerminalShadowIsolationReceivers(
                route.transform,
                routeName,
                material,
                excludeFromSceneBrg);
            GameObject caster = CreatePrimitive(
                route.transform,
                PrimitiveType.Sphere,
                routeName + " Caster",
                Vector3.zero,
                Vector3.one * 1.45f,
                material);

            MeshRenderer casterRenderer = caster.GetComponent<MeshRenderer>();
            casterRenderer.shadowCastingMode = ShadowCastingMode.On;
            casterRenderer.receiveShadows = true;

            Object.DestroyImmediate(caster.GetComponent<Collider>());

            if (excludeFromSceneBrg)
            {
                caster.AddComponent<RadialSceneBatchRendererExclusion>();
            }
            return route;
        }

        private static (GameObject Floor, GameObject Wall)
            CreateTerminalShadowIsolationReceivers(
                Transform parent,
                string routeName,
                Material material,
                bool excludeFromSceneBrg)
        {
            GameObject floor = CreatePrimitive(
                parent,
                PrimitiveType.Cube,
                routeName + " Receiver Floor",
                new Vector3(0f, -1.05f, 0f),
                new Vector3(10f, 0.2f, 10f),
                material);
            GameObject wall = CreatePrimitive(
                parent,
                PrimitiveType.Cube,
                routeName + " Receiver Wall",
                // Terminal camera is on the route's +Z side and looks toward -Z.
                // Keep the receiver wall behind the caster instead of between the
                // camera and the shadow fixture.
                new Vector3(0f, 1.9f, -4.9f),
                new Vector3(10f, 6f, 0.2f),
                material);

            floor.GetComponent<MeshRenderer>().receiveShadows = true;
            wall.GetComponent<MeshRenderer>().receiveShadows = true;
            Object.DestroyImmediate(floor.GetComponent<Collider>());
            Object.DestroyImmediate(wall.GetComponent<Collider>());

            if (excludeFromSceneBrg)
            {
                floor.AddComponent<RadialSceneBatchRendererExclusion>();
                wall.AddComponent<RadialSceneBatchRendererExclusion>();
            }

            return (floor, wall);
        }

        private static void CreateTerminalShadowStressSet(
            Transform parent,
            string setName,
            Vector3 center,
            int count,
            float radius,
            Material material)
        {
            var set = new GameObject(setName);
            set.transform.SetParent(parent, false);
            set.transform.localPosition = center;
            const float goldenAngle = 2.39996323f;
            for (int index = 0; index < count; index++)
            {
                float normalized = (index + 0.5f) / count;
                float distance = radius * Mathf.Sqrt(normalized);
                float angle = index * goldenAngle;
                var localPosition = new Vector3(
                    Mathf.Cos(angle) * distance,
                    (index % 7) * 1.3f,
                    Mathf.Sin(angle) * distance);
                GameObject resident = CreatePrimitive(
                    set.transform,
                    PrimitiveType.Cube,
                    $"{setName} Resident {index:D3}",
                    localPosition,
                    new Vector3(0.75f, 0.75f + (index % 3) * 0.35f, 0.75f),
                    material);
                MeshRenderer renderer = resident.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = false;
                Object.DestroyImmediate(resident.GetComponent<Collider>());
            }
        }

        private static void BuildTerminalLightingScene(
            MaterialSet materials,
            UniversalRenderPipelineAsset pipeline,
            ProbeVolumeBakingSet bakingSet,
            LightingSettings settings)
        {
            Scene scene = CreateScene(
                LightingVerificationPaths.TerminalLightingScene,
                "Terminal Lighting Regression",
                out GameObject finiteRoot,
                out OmniLightingSpace lightingSpace,
                out Camera camera,
                out Camera standardCamera);
            Lightmapping.lightingSettings = settings;

            var target = new Vector3(0f, 1.45f, 2.1f);
            camera.transform.localPosition = new Vector3(0f, 2.55f, -9.5f);
            camera.transform.localRotation = Quaternion.LookRotation(
                target - camera.transform.localPosition,
                Vector3.up);
            camera.fieldOfView = 50f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 80f;
            standardCamera.transform.localPosition = camera.transform.localPosition;
            standardCamera.transform.localRotation = camera.transform.localRotation;
            standardCamera.fieldOfView = camera.fieldOfView;
            standardCamera.nearClipPlane = camera.nearClipPlane;
            standardCamera.farClipPlane = camera.farClipPlane;

            Light directional = CreateDirectionalLight(
                finiteRoot.transform,
                1.35f,
                LightmapBakeType.Realtime);
            directional.name = "Terminal Lighting Directional Light";
            directional.color = new Color(1f, 0.94f, 0.84f);
            directional.transform.localRotation = Quaternion.Euler(48f, -32f, 0f);
            directional.shadowStrength = 1f;
            directional.shadowBias = 0.05f;
            directional.shadowNormalBias = 0.4f;

            GameObject floor = CreatePrimitive(
                finiteRoot.transform,
                PrimitiveType.Cube,
                "Terminal Lighting Floor",
                new Vector3(0f, -0.15f, 2.1f),
                new Vector3(12f, 0.3f, 10f),
                materials.OmniDiffuse);
            GameObject wall = CreatePrimitive(
                finiteRoot.transform,
                PrimitiveType.Cube,
                "Terminal Lighting Wall",
                new Vector3(0f, 2.75f, 6.95f),
                new Vector3(12f, 5.8f, 0.3f),
                materials.OmniDiffuse);
            GameObject leftWall = CreatePrimitive(
                finiteRoot.transform,
                PrimitiveType.Cube,
                "Terminal Lighting Reflection Marker Red",
                new Vector3(-5.85f, 2.2f, 2.2f),
                new Vector3(0.3f, 4.4f, 9f),
                materials.OmniRed);
            GameObject rightWall = CreatePrimitive(
                finiteRoot.transform,
                PrimitiveType.Cube,
                "Terminal Lighting Reflection Marker Blue",
                new Vector3(5.85f, 2.2f, 2.2f),
                new Vector3(0.3f, 4.4f, 9f),
                materials.OmniBlue);
            Renderer metalWitness = CreatePrimitive(
                finiteRoot.transform,
                PrimitiveType.Sphere,
                "Terminal Lighting Metal Witness",
                new Vector3(-1.8f, 1.05f, 1.65f),
                Vector3.one * 2.1f,
                materials.OmniMetal).GetComponent<Renderer>();
            GameObject caster = CreatePrimitive(
                finiteRoot.transform,
                PrimitiveType.Cube,
                "Terminal Lighting Shadow Caster",
                new Vector3(1.35f, 1.45f, 1.25f),
                new Vector3(1.05f, 2.9f, 1.05f),
                materials.OmniDiffuse);

            Renderer[] dynamicRenderers =
            {
                floor.GetComponent<Renderer>(),
                wall.GetComponent<Renderer>(),
                leftWall.GetComponent<Renderer>(),
                rightWall.GetComponent<Renderer>(),
                metalWitness,
                caster.GetComponent<Renderer>()
            };
            foreach (Renderer renderer in dynamicRenderers)
            {
                renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                renderer.receiveShadows = true;
                renderer.gameObject.isStatic = false;
            }
            caster.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.On;

            var probeVolumeOwner = new GameObject("Terminal Lighting Adaptive Probe Volume");
            probeVolumeOwner.transform.SetParent(finiteRoot.transform, false);
            probeVolumeOwner.transform.localPosition = new Vector3(0f, 2.25f, 2.2f);
            ProbeVolume volume = probeVolumeOwner.AddComponent<ProbeVolume>();
            volume.mode = ProbeVolume.Mode.Local;
            volume.size = new Vector3(12f, 5.5f, 10f);
            volume.fillEmptySpaces = true;

            ReflectionProbe reflection = CreateProbe(
                finiteRoot.transform,
                "Terminal Lighting Reflection Probe",
                new Vector3(0f, 2.1f, 2.4f),
                new Vector3(11.5f, 5.2f, 9.5f),
                ReflectionProbeMode.Realtime,
                10);
            reflection.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            reflection.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;

            var controllerObject = new GameObject("Terminal Lighting Verification Controller");
            SceneManager.MoveGameObjectToScene(controllerObject, scene);
            LightingVerificationController controller =
                controllerObject.AddComponent<LightingVerificationController>();
            controller.Configure(
                LightingVerificationFeature.TerminalLighting,
                camera,
                metalWitness,
                metalWitness,
                lightingSpace,
                realtime: reflection,
                pipelineAsset: pipeline,
                lightingData: bakingSet,
                referenceCamera: standardCamera,
                referenceMaterial: materials.StandardMetal,
                candidateMaterial: materials.OmniMetal);

            SaveScene(scene, LightingVerificationPaths.TerminalLightingScene);
        }
        private static void BuildApvScene(
            MaterialSet materials,
            UniversalRenderPipelineAsset pipeline,
            ProbeVolumeBakingSet bakingSet,
            LightingSettings settings)
        {
            Scene scene = CreateScene(
                LightingVerificationPaths.AdaptiveProbeVolumeScene,
                "Adaptive Probe Volume Verification",
                out GameObject finiteRoot,
                out OmniLightingSpace lightingSpace,
                out Camera camera,
                out Camera standardCamera);
            Lightmapping.lightingSettings = settings;
            CreateRoom(finiteRoot.transform, materials);
            CreateDivider(finiteRoot.transform, materials.OmniNeutral);
            CreatePointLight(finiteRoot.transform, WarmGiSourceName,
                new Vector3(-3f, 2.2f, 1f), new Color(1f, 0.22f, 0.08f), 850f);
            CreatePointLight(finiteRoot.transform, CoolGiSourceName,
                new Vector3(3f, 2.2f, 1f), new Color(0.08f, 0.3f, 1f), 850f);

            GameObject probeOwner = new GameObject("Adaptive Probe Volume");
            probeOwner.transform.SetParent(finiteRoot.transform, false);
            probeOwner.transform.localPosition = new Vector3(0f, 2f, 1f);
            ProbeVolume volume = probeOwner.AddComponent<ProbeVolume>();
            volume.mode = ProbeVolume.Mode.Local;
            volume.size = new Vector3(14f, 5.5f, 10f);
            volume.fillEmptySpaces = true;

            Renderer witness = CreateWitness(
                finiteRoot.transform, "Standard and Omni APV Witness",
                materials.StandardDiffuse,
                new Vector3(0f, 1.1f, 1.5f));
            witness.lightProbeUsage = LightProbeUsage.BlendProbes;
            witness.gameObject.isStatic = false;
            // 見本はURPのMaterialを保存し、比較の間だけ対数側へ差し替える。Scene BRGの自動所有に載せると、
            // Play開始の検証がURPのMaterialのsidecar不足で止まる（Playに入れない）ので、Radialのネイティブ経路で描く。
            witness.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            // Legacy Light Probes and APV authoring data intentionally coexist in this
            // one fixture. URP selects one probe system per pipeline asset, so capture
            // switches pipelines and never treats both as simultaneous GI inputs.
            CreateLightProbeGrid(finiteRoot.transform);
            if (!Omni.Editor.BatchRendering.OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    finiteRoot,
                    null,
                    recordUndo: false,
                    out _,
                    out string apvSpaceReason))
            {
                throw new InvalidOperationException(
                    "Could not author the shared probe fixture space: " + apvSpaceReason);
            }

            var controllerObject = new GameObject("APV Verification Controller");
            SceneManager.MoveGameObjectToScene(controllerObject, scene);
            LightingVerificationController controller =
                controllerObject.AddComponent<LightingVerificationController>();
            controller.Configure(
                LightingVerificationFeature.AdaptiveProbeVolumes,
                camera, witness, witness, lightingSpace,
                pipelineAsset: pipeline, lightingData: bakingSet,
                referenceCamera: standardCamera,
                referenceMaterial: materials.StandardDiffuse,
                candidateMaterial: materials.OmniDiffuse);
            controllerObject.AddComponent<LightingVerificationApvWitnessMotion>()
                .Configure(controller, witness, standardCamera, camera);
            SaveScene(scene, LightingVerificationPaths.AdaptiveProbeVolumeScene);
        }

        private static UniversalRenderPipelineAsset CreateApvPipelineAsset()
        {
            UniversalRenderPipelineAsset existing =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ApvPipelinePath);
            if (existing == null)
            {
                UniversalRenderPipelineAsset source =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ProductPipelinePath);
                if (source == null)
                    throw new FileNotFoundException("URP pipeline asset was not found.", ProductPipelinePath);
                existing = Object.Instantiate(source);
                existing.name = "PC High APV Verification";
                AssetDatabase.CreateAsset(existing, ApvPipelinePath);
            }

            var serialized = new SerializedObject(existing);
            SerializedProperty probeSystem = serialized.FindProperty("m_LightProbeSystem");
            if (probeSystem == null)
                throw new InvalidOperationException("URP m_LightProbeSystem was not found.");
            probeSystem.intValue = (int)LightProbeSystem.ProbeVolumes;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static ProbeVolumeBakingSet CreateApvBakingSet()
        {
            ProbeVolumeBakingSet set =
                AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(ApvBakingSetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<ProbeVolumeBakingSet>();
                set.name = "AdaptiveProbeVolumes Baking Set";
                MethodInfo defaults = typeof(ProbeVolumeBakingSet).GetMethod(
                    "SetDefaults", BindingFlags.Instance | BindingFlags.NonPublic);
                defaults?.Invoke(set, null);
                set.minDistanceBetweenProbes = 0.75f;
                set.simplificationLevels = 3;
                AssetDatabase.CreateAsset(set, ApvBakingSetPath);
            }
            return set;
        }

        private static void RegisterApvScene()
        {
            ProbeVolumeBakingSet set =
                AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(ApvBakingSetPath);
            if (set == null)
                throw new FileNotFoundException("APV Baking Set was not found.", ApvBakingSetPath);
            RegisterSceneWithBakingSet(
                set,
                LightingVerificationPaths.AdaptiveProbeVolumeScene);
            RegisterSceneWithBakingSet(
                set,
                LightingVerificationPaths.TerminalLightingScene);
        }

        private static void RegisterSceneWithBakingSet(
            ProbeVolumeBakingSet set,
            string scenePath)
        {
            string guid = AssetDatabase.AssetPathToGUID(scenePath);
            if (string.IsNullOrEmpty(guid))
                throw new InvalidOperationException(
                    "APV scene GUID was not created: " + scenePath);
            bool registered = false;
            foreach (string sceneGuid in set.sceneGUIDs)
                registered |= string.Equals(sceneGuid, guid, StringComparison.Ordinal);
            if (!registered && !set.TryAddScene(guid))
                throw new InvalidOperationException(
                    "APV scene is owned by another Baking Set: " + scenePath);
            EditorUtility.SetDirty(set);
        }
    }
}
