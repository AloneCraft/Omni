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
    /// <summary>Reflection Probe・APV・Lightmapの独立検証シーンを決定的に生成します。</summary>
    public static partial class LightingVerificationSceneBuilder
    {
        public const string GeneratedRoot =
            "Assets/Omni/Verification/Generated/Lighting";
        public const string MaterialRoot = GeneratedRoot + "/Materials";
        public const string ApvPipelinePath = GeneratedRoot + "/PC_High_APV.asset";
        public const string ApvBakingSetPath =
            GeneratedRoot + "/AdaptiveProbeVolumes Baking Set.asset";
        public const string ReflectionLightingSettingsPath =
            GeneratedRoot + "/ReflectionProbes Lighting Settings.asset";
        public const string ApvLightingSettingsPath =
            GeneratedRoot + "/AdaptiveProbeVolumes Lighting Settings.asset";
        public const string LightmapLightingSettingsPath =
            GeneratedRoot + "/Lightmaps Lighting Settings.asset";

        private const string ProductPipelinePath = "Assets/Settings/PC/PC_High.asset";
        private const string OmniLitPath =
            "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader";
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

        [MenuItem("Window/Omni Development/Verification/Build Lighting Verification")]
        public static string BuildAll()
        {
            EnsureFolder(LightingVerificationPaths.Root);
            EnsureFolder(MaterialRoot);
            MaterialSet materials = CreateMaterials();
            UniversalRenderPipelineAsset apvPipeline = CreateApvPipelineAsset();
            ProbeVolumeBakingSet bakingSet = CreateApvBakingSet();
            LightingSettings reflectionSettings = CreateLightingSettings(
                ReflectionLightingSettingsPath, mixed: false);
            LightingSettings apvSettings = CreateLightingSettings(
                ApvLightingSettingsPath, mixed: false);
            LightingSettings lightmapSettings = CreateLightingSettings(
                LightmapLightingSettingsPath, mixed: true);

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BuildReflectionScene(materials, reflectionSettings);
                BuildRealtimeShadowScene(materials);
                BuildTerminalShadowIsolationScene(materials);
                BuildTerminalLightingScene(materials, apvPipeline, bakingSet, apvSettings);
                BuildApvScene(materials, apvPipeline, bakingSet, apvSettings);
                BuildLightmapScene(materials, lightmapSettings);
                RegisterApvScene();
                AugmentHub();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }

            return "Built ReflectionProbes, RealtimeShadows, TerminalShadowIsolation, " +
                "TerminalLightingRegression, AdaptiveProbeVolumes and Lightmaps scenes; " +
                "registered APV Baking Set; connected Hub additive loader.";
        }

        [MenuItem("Window/Omni Development/Verification/Build Realtime Shadow Verification")]
        public static string BuildRealtimeShadows()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(
                    "Exit Play Mode before building RealtimeShadows.");
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
                throw new InvalidOperationException(
                    "Refusing to replace a dirty active Scene: " + activeScene.path);

            EnsureFolder(LightingVerificationPaths.Root);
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
                BuildRealtimeShadowScene(new MaterialSet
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

            return "Built " + LightingVerificationPaths.RealtimeShadowScene;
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

            EnsureFolder(LightingVerificationPaths.Root);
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

            EnsureFolder(LightingVerificationPaths.Root);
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

        [MenuItem("Window/Omni Development/Verification/Bake Lighting Verification")]
        public static string BakeAll()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            try
            {
                BakeScene(LightingVerificationPaths.ReflectionScene, null);
                BakeScene(
                    LightingVerificationPaths.AdaptiveProbeVolumeScene,
                    AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(ApvPipelinePath));
                BakeScene(LightingVerificationPaths.LightmapScene, null);
                AssetDatabase.SaveAssets();
                return "Baked Reflection Probe, APV and Lightmap verification data.";
            }
            finally
            {
                QualitySettings.renderPipeline = previousPipeline;
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        public static string OpenReflectionProbes()
        {
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.ReflectionScene, OpenSceneMode.Single);
            if (!scene.IsValid() ||
                !string.Equals(
                    scene.path,
                    LightingVerificationPaths.ReflectionScene,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The Omni Reflection Probe verification scene was not opened.");
            }
            return "Opened " + scene.path;
        }

        public static string OpenRealtimeShadows()
        {
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.RealtimeShadowScene, OpenSceneMode.Single);
            if (!scene.IsValid() ||
                !string.Equals(
                    scene.path,
                    LightingVerificationPaths.RealtimeShadowScene,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The Omni realtime shadow verification scene was not opened.");
            }
            return "Opened " + scene.path;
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

        /// <summary>既存のLightmap検証Sceneを再生成せず、単独で開きます。</summary>
        public static string OpenLightmaps()
        {
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.LightmapScene,
                OpenSceneMode.Single);
            if (!scene.IsValid() ||
                !string.Equals(
                    scene.path,
                    LightingVerificationPaths.LightmapScene,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The Omni Lightmap verification scene was not opened.");
            }
            return "Opened " + scene.path;
        }

        [OmniVerificationSceneAction(LightingVerificationPaths.LightmapScene, "Bake Lightmaps", Order = 0)]
        public static string BakeLightmaps()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before baking Lightmaps.");
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isDirty)
            {
                throw new InvalidOperationException(
                    "Refusing to replace or bake from a dirty active Scene: " +
                    activeScene.path);
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BakeScene(LightingVerificationPaths.LightmapScene, null);
                AssetDatabase.SaveAssets();
                return DescribeLoadedLightmapBakeState(SceneManager.GetActiveScene());
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        public static string DescribeLightmapBakeState()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.LightmapScene,
                    OpenSceneMode.Single);
                return DescribeLoadedLightmapBakeState(scene);
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        [OmniVerificationSceneAction(LightingVerificationPaths.LightmapScene, "Capture Lightmaps", Order = 10)]
        public static string CaptureLightmaps()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            try
            {
                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                        ProductPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.LightmapScene,
                    OpenSceneMode.Single);
                LightingVerificationController controller =
                    Object.FindAnyObjectByType<LightingVerificationController>();
                if (controller == null ||
                    controller.Feature != LightingVerificationFeature.Lightmaps)
                {
                    throw new InvalidOperationException(
                        "Lightmap verification controller was not found.");
                }
                if (!HasLoadedLightmapData(scene))
                    throw new InvalidOperationException(
                        "Lightmap verification requires saved baked data.");

                controller.ApplyOctaveStep(LightingVerificationController.ProductOctaveStep);
                string runId = "lightmap-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                LightingVerificationMetrics metrics =
                    controller.CaptureComparison(runId, "Lightmap-Forward");
                string output = Path.Combine(
                    Application.persistentDataPath,
                    "OmniLighting",
                    runId);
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

        private static string DescribeLoadedLightmapBakeState(Scene scene)
        {
            LightmapData[] lightmaps = LightmapSettings.lightmaps ?? Array.Empty<LightmapData>();
            int colorTextures = lightmaps.Count(data => data != null && data.lightmapColor != null);
            int bakedRenderers = scene.IsValid()
                ? scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Count(renderer => renderer.lightmapIndex >= 0 &&
                        renderer.lightmapIndex < 0xFFFE)
                : 0;
            return $"lightmap-state: scene={scene.path}, sceneDirty={scene.isDirty}, " +
                $"lightmaps={lightmaps.Length}, colorTextures={colorTextures}, " +
                $"bakedRenderers={bakedRenderers}";
        }

        private static bool HasLoadedLightmapData(Scene scene)
        {
            LightmapData[] lightmaps = LightmapSettings.lightmaps;
            return scene.IsValid() && lightmaps != null && lightmaps.Length > 0 &&
                lightmaps.Any(data => data != null && data.lightmapColor != null) &&
                scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Any(renderer => renderer.lightmapIndex >= 0 &&
                        renderer.lightmapIndex < 0xFFFE);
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

                controller.ApplyOctaveStep(LightingVerificationController.ProductOctaveStep);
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

        [OmniVerificationSceneAction(LightingVerificationPaths.ReflectionScene, "Bake Reflection Probes", Order = 0)]
        public static string BakeReflectionProbes()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BakeScene(LightingVerificationPaths.ReflectionScene, null);
                AssetDatabase.SaveAssets();
                return "Baked " + LightingVerificationPaths.ReflectionScene;
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        [OmniVerificationSceneAction(LightingVerificationPaths.ReflectionScene, "Capture Reflection Probes", Order = 10)]
        public static string CaptureReflectionProbes()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            List<(ScriptableRendererFeature Feature, bool Active)> featureStates = null;
            List<(ScriptableRendererFeature Feature, int Source)> ssaoSourceStates = null;
            try
            {
                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                        ProductPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.ReflectionScene, OpenSceneMode.Single);
                if (!string.Equals(
                        scene.path,
                        LightingVerificationPaths.ReflectionScene,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Refusing to capture a non-Omni Reflection Probe scene.");
                }

                LightingVerificationController controller =
                    Object.FindAnyObjectByType<LightingVerificationController>();
                if (controller == null ||
                    controller.Feature != LightingVerificationFeature.ReflectionProbes)
                {
                    throw new InvalidOperationException(
                        "Reflection Probe verification controller was not found.");
                }

                controller.ApplyOctaveStep(LightingVerificationController.ProductOctaveStep);
                string runId = "reflection-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                string output = Path.Combine(
                    Application.persistentDataPath, "OmniLighting", runId);
                var captureState = new StringBuilder();
                captureState.AppendLine(DescribeCaptureState("Before", controller));
                LightingVerificationMetrics metrics =
                    controller.CaptureComparison(runId, "Legacy-Forward");
                captureState.AppendLine(DescribeCaptureState("AfterFirst", controller));
                LightingVerificationMetrics repeatMetrics =
                    controller.CaptureComparison(
                        runId, "Legacy-Forward-Repeat", "-repeat");
                captureState.AppendLine(DescribeCaptureState("AfterRepeat", controller));
                ssaoSourceStates = SetDefaultRendererSsaoSource(0);
                LightingVerificationMetrics depthSourceMetrics =
                    controller.CaptureComparison(
                        runId, "Legacy-Forward-SSAODepth", "-ssao-depth");
                captureState.AppendLine(DescribeCaptureState("AfterSsaoDepth", controller));
                RestoreRendererSsaoSources(ssaoSourceStates);
                ssaoSourceStates = null;
                featureStates = SetDefaultRendererFeatureActive(
                    "ScreenSpaceAmbientOcclusion", false);
                LightingVerificationMetrics noSsaoMetrics =
                    controller.CaptureComparison(
                        runId, "Legacy-Forward-SSAOOff", "-ssao-off");
                captureState.AppendLine(DescribeCaptureState("AfterSsaoOff", controller));
                Renderer standardShadowReceiver = FindRequiredRenderer(
                    scene, "Standard Shadow Receiver");
                Renderer standardShadowCaster = FindRequiredRenderer(
                    scene, "Standard Shadow Caster");
                Renderer omniShadowReceiver = FindRequiredRenderer(
                    scene, "Omni Shadow Receiver");
                Renderer omniShadowCaster = FindRequiredRenderer(
                    scene, "Omni Shadow Caster");
                ShadowPresenceMetrics standardShadow = CaptureShadowPresence(
                    controller.StandardCaptureCamera,
                    standardShadowReceiver,
                    standardShadowCaster,
                    output,
                    "ReflectionProbes-shadow-standard");
                ShadowPresenceMetrics omniShadow = CaptureShadowPresence(
                    controller.CaptureCamera,
                    omniShadowReceiver,
                    omniShadowCaster,
                    output,
                    "ReflectionProbes-shadow-omni");
                Directory.CreateDirectory(output);
                File.WriteAllText(
                    Path.Combine(output, "ReflectionProbes-shadow-metrics.txt"),
                    "Standard shadow " + standardShadow + Environment.NewLine +
                    "Omni shadow " + omniShadow + Environment.NewLine);
                if (!standardShadow.Passed || !omniShadow.Passed)
                {
                    throw new InvalidOperationException(
                        "ReflectionProbes visible ground shadow verification failed. " +
                        $"Standard=({standardShadow}); Omni=({omniShadow}); " +
                        $"output={output}");
                }
                File.WriteAllText(
                    Path.Combine(output, "ReflectionProbes-capture-state.txt"),
                    captureState.ToString());
                return $"Captured {scene.path}; output={output}; " +
                    $"pixels={metrics.measuredPixelCount}; " +
                    $"ratio={metrics.meanLuminanceRatio:F4}; " +
                    $"p95={metrics.normalizedRgbErrorP95:F4}; passed={metrics.passed}; " +
                    $"repeatRatio={repeatMetrics.meanLuminanceRatio:F4}; " +
                    $"repeatP95={repeatMetrics.normalizedRgbErrorP95:F4}; " +
                    $"repeatPassed={repeatMetrics.passed}; " +
                    $"ssaoDepthRatio={depthSourceMetrics.meanLuminanceRatio:F4}; " +
                    $"ssaoDepthP95={depthSourceMetrics.normalizedRgbErrorP95:F4}; " +
                    $"ssaoDepthPassed={depthSourceMetrics.passed}; " +
                    $"ssaoOffRatio={noSsaoMetrics.meanLuminanceRatio:F4}; " +
                    $"ssaoOffP95={noSsaoMetrics.normalizedRgbErrorP95:F4}; " +
                    $"ssaoOffPassed={noSsaoMetrics.passed}; " +
                    $"standardShadow=({standardShadow}); " +
                    $"omniShadow=({omniShadow})";
            }
            finally
            {
                RestoreRendererSsaoSources(ssaoSourceStates);
                RestoreRendererFeatures(featureStates);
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

                controller.ApplyOctaveStep(LightingVerificationController.ProductOctaveStep);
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
                Material omniDiffuse = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/OmniDiffuse.mat");
                Material standardMetal = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/StandardMetal.mat");
                Material omniMetal = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/OmniMetal.mat");
                Material standardRed = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/Red.mat");
                Material omniRed = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/OmniRed.mat");
                Material standardBlue = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + "/Blue.mat");
                Material omniBlue = AssetDatabase.LoadAssetAtPath<Material>(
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
                        LightingVerificationController.ProductOctaveStep);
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
                        LightingVerificationController.ProductOctaveStep);
                LightingVerificationMetrics brgMetal =
                    LightingVerificationCaptureService.Compare(
                        standardMetalCapture,
                        omniBrgMetalCapture,
                        runId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-SceneBRG:Metal",
                        LightingVerificationController.ProductOctaveStep);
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
                        LightingVerificationController.ProductOctaveStep);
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
                    $"octaveStep={controller.OctaveStep:R}{Environment.NewLine}" +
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
            float originalOctaveStep = 1f;
            bool originalAutoRadialScale = false;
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
                originalOctaveStep = radial.octaveStep;
                originalAutoRadialScale = radial.autoRadialScale;
                radial.autoRadialScale = false;
                radial.octaveStep = LightingVerificationController.ProductOctaveStep;
                radial.SetIdentityViewScale();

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
                    radial.octaveStep = originalOctaveStep;
                    radial.autoRadialScale = originalAutoRadialScale;
                    radial.SetIdentityViewScale();
                }
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }
        private readonly struct ShadowPresenceMetrics
        {
            public readonly int SampleCount;
            public readonly int AffectedPixelCount;
            public readonly float AffectedMeanDarkening;
            public readonly float MaximumDarkening;

            public ShadowPresenceMetrics(
                int sampleCount,
                int affectedPixelCount,
                float affectedMeanDarkening,
                float maximumDarkening)
            {
                SampleCount = sampleCount;
                AffectedPixelCount = affectedPixelCount;
                AffectedMeanDarkening = affectedMeanDarkening;
                MaximumDarkening = maximumDarkening;
            }

            public bool Passed =>
                SampleCount > 0 &&
                AffectedPixelCount >= 128 &&
                AffectedMeanDarkening >= 0.01f &&
                MaximumDarkening >= 0.01f;

            public override string ToString()
            {
                float affectedRatio = SampleCount > 0
                    ? (float)AffectedPixelCount / SampleCount
                    : 0f;
                return $"samples={SampleCount}, affected={AffectedPixelCount}, " +
                    $"affectedRatio={affectedRatio:F6}, " +
                    $"affectedMean={AffectedMeanDarkening:F6}, " +
                    $"max={MaximumDarkening:F6}, passed={Passed}";
            }
        }

        private static ShadowPresenceMetrics CaptureShadowPresence(
            Camera camera,
            Renderer receiver,
            Renderer caster,
            string outputDirectory,
            string artifactStem)
        {
            ShadowCastingMode originalMode = caster.shadowCastingMode;
            Bounds physicalReceiverBounds = ResolvePhysicalBounds(receiver);
            try
            {
                caster.shadowCastingMode = ShadowCastingMode.On;
                using LightingVerificationCaptureService.Capture shadowOn =
                    LightingVerificationCaptureService.CaptureHdr(
                        camera,
                        receiver,
                        outputDirectory,
                        artifactStem + "-on",
                        physicalBounds: physicalReceiverBounds);
                caster.shadowCastingMode = ShadowCastingMode.Off;
                using LightingVerificationCaptureService.Capture shadowOff =
                    LightingVerificationCaptureService.CaptureHdr(
                        camera,
                        receiver,
                        outputDirectory,
                        artifactStem + "-off",
                        physicalBounds: physicalReceiverBounds);
                return MeasureShadowPresence(shadowOn, shadowOff);
            }
            finally
            {
                caster.shadowCastingMode = originalMode;
            }
        }

        private static ShadowPresenceMetrics MeasureShadowPresence(
            LightingVerificationCaptureService.Capture shadowOn,
            LightingVerificationCaptureService.Capture shadowOff)
        {
            if (shadowOn.Width != shadowOff.Width ||
                shadowOn.Height != shadowOff.Height)
            {
                throw new ArgumentException("Shadow capture dimensions must match.");
            }

            const float affectedThreshold = 0.0001f;
            int sampleCount = 0;
            int affectedCount = 0;
            double affectedDarkeningSum = 0d;
            float maximumDarkening = 0f;
            for (int i = 0; i < shadowOn.Pixels.Length; i++)
            {
                if (!shadowOn.Mask[i] || !shadowOff.Mask[i]) continue;

                float onLuminance = Luminance(shadowOn.Pixels[i]);
                float offLuminance = Luminance(shadowOff.Pixels[i]);
                float darkening = Mathf.Max(0f, offLuminance - onLuminance);
                sampleCount++;
                maximumDarkening = Mathf.Max(maximumDarkening, darkening);
                if (darkening <= affectedThreshold) continue;

                affectedCount++;
                affectedDarkeningSum += darkening;
            }

            return new ShadowPresenceMetrics(
                sampleCount,
                affectedCount,
                affectedCount > 0
                    ? (float)(affectedDarkeningSum / affectedCount)
                    : 0f,
                maximumDarkening);
        }

        private static Renderer FindRequiredRenderer(Scene scene, string objectName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (string.Equals(renderer.name, objectName, StringComparison.Ordinal))
                    return renderer;
            }

            throw new InvalidOperationException(
                "Lighting verification renderer was not found: " + objectName);
        }

        private static Bounds ResolvePhysicalBounds(Renderer renderer)
        {
            MeshFilter filter = renderer != null
                ? renderer.GetComponent<MeshFilter>()
                : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                throw new InvalidOperationException(
                    "Lighting shadow measurement requires a MeshFilter receiver.");

            Bounds localBounds = mesh.bounds;
            Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
            Vector3 localExtents = localBounds.extents;
            Vector3 worldExtents = new(
                Mathf.Abs(localToWorld.m00) * localExtents.x +
                    Mathf.Abs(localToWorld.m01) * localExtents.y +
                    Mathf.Abs(localToWorld.m02) * localExtents.z,
                Mathf.Abs(localToWorld.m10) * localExtents.x +
                    Mathf.Abs(localToWorld.m11) * localExtents.y +
                    Mathf.Abs(localToWorld.m12) * localExtents.z,
                Mathf.Abs(localToWorld.m20) * localExtents.x +
                    Mathf.Abs(localToWorld.m21) * localExtents.y +
                    Mathf.Abs(localToWorld.m22) * localExtents.z);
            return new Bounds(
                localToWorld.MultiplyPoint3x4(localBounds.center),
                worldExtents * 2f);
        }

        private static float Luminance(Color value)
        {
            return 0.2126f * value.r + 0.7152f * value.g + 0.0722f * value.b;
        }


        private static string DescribeCaptureState(
            string label,
            LightingVerificationController controller)
        {
            Renderer renderer = controller.StandardWitness;
            Camera standardCamera = controller.StandardCaptureCamera;
            Camera radialCamera = controller.CaptureCamera;
            return $"[{label}]\n" +
                $"Renderer active={renderer.gameObject.activeInHierarchy}, " +
                $"enabled={renderer.enabled}, forceOff={renderer.forceRenderingOff}, " +
                $"material={renderer.sharedMaterial?.name}\n" +
                $"Transform position={renderer.transform.position:R}, " +
                $"rotation={renderer.transform.rotation:R}, " +
                $"scale={renderer.transform.lossyScale:R}\n" +
                $"Bounds center={renderer.bounds.center:R}, " +
                $"extents={renderer.bounds.extents:R}\n" +
                DescribeCameraState("StandardCamera", standardCamera) + "\n" +
                DescribeCameraState("RadialCamera", radialCamera);
        }

        private static string DescribeCameraState(string label, Camera camera)
        {
            return $"{label} position={camera.transform.position:R}, " +
                $"rotation={camera.transform.rotation:R}, near={camera.nearClipPlane:R}, " +
                $"far={camera.farClipPlane:R}, aspect={camera.aspect:R}, " +
                $"projection={camera.projectionMatrix}";
        }

        private static List<(ScriptableRendererFeature Feature, bool Active)>
            SetDefaultRendererFeatureActive(string featureTypeName, bool active)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as
                UniversalRenderPipelineAsset;
            if (pipeline == null)
                throw new InvalidOperationException(
                    "Universal render pipeline asset is unavailable.");

            var serialized = new SerializedObject(pipeline);
            SerializedProperty rendererDataList =
                serialized.FindProperty("m_RendererDataList");
            int defaultRendererIndex =
                serialized.FindProperty("m_DefaultRendererIndex").intValue;
            if (rendererDataList == null || defaultRendererIndex < 0 ||
                defaultRendererIndex >= rendererDataList.arraySize)
            {
                throw new InvalidOperationException(
                    "The default URP Renderer Data could not be resolved.");
            }

            var rendererData = rendererDataList
                .GetArrayElementAtIndex(defaultRendererIndex)
                .objectReferenceValue as ScriptableRendererData;
            if (rendererData == null)
                throw new InvalidOperationException(
                    "The default URP Renderer Data is missing.");

            var states = new List<(ScriptableRendererFeature, bool)>();
            foreach (ScriptableRendererFeature feature in rendererData.rendererFeatures)
            {
                if (feature == null ||
                    !string.Equals(feature.GetType().Name, featureTypeName,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                states.Add((feature, feature.isActive));
                feature.SetActive(active);
            }

            if (states.Count == 0)
                throw new InvalidOperationException(
                    "Renderer feature was not found: " + featureTypeName);
            return states;
        }

        private static void RestoreRendererFeatures(
            List<(ScriptableRendererFeature Feature, bool Active)> states)
        {
            if (states == null) return;
            foreach ((ScriptableRendererFeature feature, bool active) in states)
            {
                if (feature != null) feature.SetActive(active);
            }
        }

        private static List<(ScriptableRendererFeature Feature, int Source)>
            SetDefaultRendererSsaoSource(int source)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as
                UniversalRenderPipelineAsset;
            if (pipeline == null)
                throw new InvalidOperationException(
                    "Universal render pipeline asset is unavailable.");

            var pipelineSerialized = new SerializedObject(pipeline);
            SerializedProperty rendererDataList =
                pipelineSerialized.FindProperty("m_RendererDataList");
            int defaultRendererIndex =
                pipelineSerialized.FindProperty("m_DefaultRendererIndex").intValue;
            if (rendererDataList == null || defaultRendererIndex < 0 ||
                defaultRendererIndex >= rendererDataList.arraySize)
            {
                throw new InvalidOperationException(
                    "The default URP Renderer Data could not be resolved.");
            }

            var rendererData = rendererDataList
                .GetArrayElementAtIndex(defaultRendererIndex)
                .objectReferenceValue as ScriptableRendererData;
            if (rendererData == null)
                throw new InvalidOperationException(
                    "The default URP Renderer Data is missing.");

            var states = new List<(ScriptableRendererFeature, int)>();
            foreach (ScriptableRendererFeature feature in rendererData.rendererFeatures)
            {
                if (feature == null ||
                    !string.Equals(feature.GetType().Name,
                        "ScreenSpaceAmbientOcclusion", StringComparison.Ordinal))
                {
                    continue;
                }

                var serialized = new SerializedObject(feature);
                SerializedProperty sourceProperty =
                    serialized.FindProperty("m_Settings.Source");
                if (sourceProperty == null)
                    throw new InvalidOperationException(
                        "SSAO depth source setting was not found.");
                states.Add((feature, sourceProperty.intValue));
                sourceProperty.intValue = source;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            if (states.Count == 0)
                throw new InvalidOperationException(
                    "ScreenSpaceAmbientOcclusion renderer feature was not found.");
            return states;
        }

        private static void RestoreRendererSsaoSources(
            List<(ScriptableRendererFeature Feature, int Source)> states)
        {
            if (states == null) return;
            foreach ((ScriptableRendererFeature feature, int source) in states)
            {
                if (feature == null) continue;
                var serialized = new SerializedObject(feature);
                SerializedProperty sourceProperty =
                    serialized.FindProperty("m_Settings.Source");
                if (sourceProperty == null) continue;
                sourceProperty.intValue = source;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void BuildReflectionScene(
            MaterialSet materials,
            LightingSettings settings)
        {
            Scene scene = CreateScene(
                LightingVerificationPaths.ReflectionScene,
                "Reflection Probe Verification",
                out GameObject finiteRoot,
                out OmniLightingSpace lightingSpace,
                out Camera camera,
                out Camera standardCamera);
            Lightmapping.lightingSettings = settings;
            CreateRoom(finiteRoot.transform, materials, ceilingCastsShadows: false);
            Light directionalLight = CreateDirectionalLight(
                finiteRoot.transform, 1.15f, LightmapBakeType.Realtime);
            directionalLight.transform.localRotation = Quaternion.Euler(50f, 150f, 0f);

            Renderer witness = CreateWitness(
                finiteRoot.transform, "Standard and Omni Metal Witness",
                materials.StandardMetal,
                new Vector3(0f, 1.35f, 1.5f));
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Sphere,
                "Omni Roughness 0.35", new Vector3(-2.4f, 1.1f, 1.5f),
                new Vector3(1.5f, 1.5f, 1.5f), materials.OmniRough);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Sphere,
                "Omni Roughness 0.75", new Vector3(2.4f, 1.1f, 1.5f),
                new Vector3(1.5f, 1.5f, 1.5f), materials.OmniVeryRough);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube,
                "Standard Shadow Receiver", new Vector3(-3.5f, 0.04f, -1.25f),
                new Vector3(5f, 0.08f, 4.5f), materials.Neutral);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube,
                "Standard Shadow Caster", new Vector3(-4.2f, 1.15f, -0.6f),
                new Vector3(0.7f, 2.2f, 0.7f), materials.Neutral);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube,
                "Omni Shadow Receiver", new Vector3(3.5f, 0.04f, -1.25f),
                new Vector3(5f, 0.08f, 4.5f), materials.OmniNeutral);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube,
                "Omni Shadow Caster", new Vector3(2.8f, 1.15f, -0.6f),
                new Vector3(0.7f, 2.2f, 0.7f), materials.OmniNeutral);

            ReflectionProbe baked = CreateProbe(
                finiteRoot.transform, "Baked Box Probe", new Vector3(-2.5f, 2.2f, 1f),
                new Vector3(8f, 5f, 8f), ReflectionProbeMode.Baked, 1);
            ReflectionProbe overlap = CreateProbe(
                finiteRoot.transform, "Overlapping Baked Probe", new Vector3(2.5f, 2.2f, 1f),
                new Vector3(8f, 5f, 8f), ReflectionProbeMode.Baked, 2);
            ReflectionProbe realtime = CreateProbe(
                finiteRoot.transform, "Realtime ViaScripting Probe", new Vector3(0f, 2.2f, 1f),
                new Vector3(13f, 6f, 11f), ReflectionProbeMode.Realtime, 3);
            realtime.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            realtime.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;

            GameObject moving = CreatePrimitive(
                finiteRoot.transform, PrimitiveType.Cube, "Moving Reflection Target",
                new Vector3(-2.5f, 1.25f, 1.5f), Vector3.one * 1.15f,
                materials.OmniEmissiveGreen);
            moving.isStatic = false;

            var controllerObject = new GameObject("Reflection Probe Verification Controller");
            SceneManager.MoveGameObjectToScene(controllerObject, scene);
            LightingVerificationController controller =
                controllerObject.AddComponent<LightingVerificationController>();
            controller.Configure(
                LightingVerificationFeature.ReflectionProbes,
                camera, witness, witness, lightingSpace, moving.transform,
                baked, realtime, overlap,
                pipelineAsset: AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                    ProductPipelinePath),
                referenceCamera: standardCamera,
                referenceMaterial: materials.StandardMetal,
                candidateMaterial: materials.OmniMetal);
            SaveScene(scene, LightingVerificationPaths.ReflectionScene);
        }

        private static void BuildRealtimeShadowScene(MaterialSet materials)
        {
            Scene scene = CreateScene(
                LightingVerificationPaths.RealtimeShadowScene,
                "Realtime Shadow Verification",
                out GameObject finiteRoot,
                out _,
                out Camera camera,
                out Camera standardCamera);
            standardCamera.gameObject.SetActive(false);
            camera.transform.localPosition = new Vector3(0f, 4.8f, -12.5f);
            camera.transform.localRotation = Quaternion.Euler(17f, 0f, 0f);
            camera.fieldOfView = 52f;
            standardCamera.transform.localPosition = camera.transform.localPosition;
            standardCamera.transform.localRotation = camera.transform.localRotation;
            standardCamera.fieldOfView = camera.fieldOfView;

            Light light = CreateDirectionalLight(
                finiteRoot.transform, 2.0f, LightmapBakeType.Realtime);
            light.name = "Realtime Directional Shadow Light";
            light.transform.localRotation = Quaternion.Euler(40f, -65f, 0f);
            light.shadowStrength = 1f;

            CreateRealtimeShadowLane(
                finiteRoot.transform,
                "Standard Native",
                -4.2f,
                materials.StandardDiffuse,
                excludeFromSceneBrg: true);
            CreateRealtimeShadowLane(
                finiteRoot.transform,
                "Omni Native",
                0f,
                materials.OmniDiffuse,
                excludeFromSceneBrg: true);
            CreateRealtimeShadowLane(
                finiteRoot.transform,
                "Omni Scene BRG",
                4.2f,
                materials.OmniDiffuse,
                excludeFromSceneBrg: false);

            SaveScene(scene, LightingVerificationPaths.RealtimeShadowScene);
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

        private static void CreateRealtimeShadowLane(
            Transform parent,
            string laneName,
            float x,
            Material material,
            bool excludeFromSceneBrg)
        {
            var lane = new GameObject(laneName);
            lane.transform.SetParent(parent, false);
            lane.transform.localPosition = new Vector3(x, 0f, 1.5f);

            GameObject floor = CreatePrimitive(
                lane.transform,
                PrimitiveType.Cube,
                laneName + " Receiver Floor",
                new Vector3(0f, -0.1f, 1.4f),
                new Vector3(3.6f, 0.2f, 7f),
                material);
            GameObject wall = CreatePrimitive(
                lane.transform,
                PrimitiveType.Cube,
                laneName + " Receiver Wall",
                new Vector3(0f, 2.2f, 4.8f),
                new Vector3(3.6f, 4.6f, 0.2f),
                material);
            GameObject caster = CreatePrimitive(
                lane.transform,
                PrimitiveType.Cube,
                laneName + " Caster",
                new Vector3(0.6f, 1.5f, 0.45f),
                new Vector3(0.9f, 3f, 0.9f),
                material);
            caster.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.On;
            floor.GetComponent<Renderer>().receiveShadows = true;
            wall.GetComponent<Renderer>().receiveShadows = true;

            if (!excludeFromSceneBrg) return;
            floor.AddComponent<RadialSceneBatchRendererExclusion>();
            wall.AddComponent<RadialSceneBatchRendererExclusion>();
            caster.AddComponent<RadialSceneBatchRendererExclusion>();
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

        private static void BuildLightmapScene(
            MaterialSet materials,
            LightingSettings settings)
        {
            Scene scene = CreateScene(
                LightingVerificationPaths.LightmapScene,
                "Lightmap Verification",
                out GameObject finiteRoot,
                out OmniLightingSpace lightingSpace,
                out Camera camera,
                out Camera standardCamera);
            Lightmapping.lightingSettings = settings;
            CreateRoom(finiteRoot.transform, materials);
            CreateDirectionalLight(finiteRoot.transform, 1.0f, LightmapBakeType.Mixed);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Cube,
                "Static Occluder", new Vector3(0f, 1.5f, 2.5f),
                new Vector3(1.5f, 3f, 1.5f), materials.OmniNeutral);
            CreatePrimitive(finiteRoot.transform, PrimitiveType.Quad,
                "Baked Emissive Surface", new Vector3(-3.5f, 2.4f, 2.8f),
                new Vector3(2f, 2f, 1f), materials.OmniEmissiveRed)
                .transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            Renderer witness = CreateWitness(
                finiteRoot.transform, "Standard and Omni Lightmap Witness",
                materials.StandardDiffuse,
                new Vector3(2.4f, 1.1f, 1.3f));
            witness.lightProbeUsage = LightProbeUsage.BlendProbes;
            witness.gameObject.isStatic = false;
            CreateLightProbeGrid(finiteRoot.transform);

            var controllerObject = new GameObject("Lightmap Verification Controller");
            SceneManager.MoveGameObjectToScene(controllerObject, scene);
            LightingVerificationController controller =
                controllerObject.AddComponent<LightingVerificationController>();
            controller.Configure(
                LightingVerificationFeature.Lightmaps,
                camera, witness, witness, lightingSpace,
                pipelineAsset: AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                    ProductPipelinePath),
                lightingData: settings,
                referenceCamera: standardCamera,
                referenceMaterial: materials.StandardDiffuse,
                candidateMaterial: materials.OmniDiffuse);
            SaveScene(scene, LightingVerificationPaths.LightmapScene);
        }

        private static Scene CreateScene(
            string path,
            string sceneName,
            out GameObject finiteRoot,
            out OmniLightingSpace lightingSpace,
            out Camera camera,
            out Camera standardCamera)
        {
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.34f, 0.42f, 0.56f);
            RenderSettings.ambientEquatorColor = new Color(0.18f, 0.2f, 0.23f);
            RenderSettings.ambientGroundColor = new Color(0.06f, 0.055f, 0.05f);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = 1f;

            var lightingOrigin = new GameObject("Omni Lighting Space");
            SceneManager.MoveGameObjectToScene(lightingOrigin, scene);
            Omni.Logical.Transform logical =
                lightingOrigin.AddComponent<Omni.Logical.Transform>();
            lightingSpace = lightingOrigin.AddComponent<OmniLightingSpace>();
            lightingSpace.Configure(logical, lightingOrigin.transform);

            finiteRoot = new GameObject("Finite Bake Space");
            finiteRoot.transform.SetParent(lightingOrigin.transform, false);
            camera = CreateCamera(finiteRoot.transform);
            standardCamera = CreateStandardCamera(finiteRoot.transform, camera);
            return scene;
        }

        private static Camera CreateCamera(Transform parent)
        {
            var owner = new GameObject("Lighting Verification Camera");
            owner.tag = "MainCamera";
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = new Vector3(0f, 2.3f, -11.5f);
            owner.transform.localRotation = Quaternion.Euler(3f, 0f, 0f);
            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            camera.allowHDR = true;
            camera.fieldOfView = 48f;
            UniversalAdditionalCameraData data =
                owner.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            Omni.RadialCamera radial = owner.AddComponent<Omni.RadialCamera>();
            radial.mode = Omni.RadialMode.SmoothLinearLog;
            radial.autoRadialScale = false;
            radial.octaveStep = LightingVerificationController.ProductOctaveStep;
            radial.linearRadius = 2f;
            radial.SetIdentityViewScale();
            OmniVerificationSceneControlsEditorUtility.Install(camera);
            return camera;
        }

        private static Camera CreateStandardCamera(Transform parent, Camera radialCamera)
        {
            var owner = new GameObject("Standard Lighting Verification Camera");
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = radialCamera.transform.localPosition;
            owner.transform.localRotation = radialCamera.transform.localRotation;
            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = radialCamera.clearFlags;
            camera.nearClipPlane = radialCamera.nearClipPlane;
            camera.farClipPlane = radialCamera.farClipPlane;
            camera.allowHDR = radialCamera.allowHDR;
            camera.fieldOfView = radialCamera.fieldOfView;
            UniversalAdditionalCameraData data =
                owner.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            camera.enabled = false;
            return camera;
        }

        private static void CreateRoom(
            Transform parent,
            MaterialSet materials,
            bool ceilingCastsShadows = true)
        {
            CreateStaticBox(parent, "Floor", new Vector3(0f, -0.15f, 2f),
                new Vector3(14f, 0.3f, 11f), materials.OmniNeutral);
            CreateStaticBox(parent, "Back Wall", new Vector3(0f, 2.6f, 7.35f),
                new Vector3(14f, 5.5f, 0.3f), materials.OmniNeutral);
            CreateStaticBox(parent, "Red Wall", new Vector3(-6.85f, 2.6f, 2f),
                new Vector3(0.3f, 5.5f, 11f), materials.OmniRed);
            CreateStaticBox(parent, "Blue Wall", new Vector3(6.85f, 2.6f, 2f),
                new Vector3(0.3f, 5.5f, 11f), materials.OmniBlue);
            // Keep the reflective enclosure visible while allowing the realtime
            // directional light to reach the dedicated ground-shadow fixtures.
            GameObject ceiling = CreateStaticBox(
                parent, "Ceiling", new Vector3(0f, 5.2f, 2f),
                new Vector3(14f, 0.3f, 11f), materials.OmniNeutral);
            if (!ceilingCastsShadows)
                ceiling.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            CreatePrimitive(parent, PrimitiveType.Cube, "Green Reflection Marker",
                new Vector3(0f, 2.5f, 6.7f), new Vector3(1.6f, 1.6f, 0.2f),
                materials.OmniEmissiveGreen);
        }

        private static void CreateDivider(Transform parent, Material material)
        {
            CreateStaticBox(parent, "GI Divider", new Vector3(0f, 2.2f, 2f),
                new Vector3(0.4f, 4.4f, 6f), material);
        }

        private static Renderer CreateWitness(
            Transform parent, string name, Material material, Vector3 position)
        {
            GameObject sphere = CreatePrimitive(
                parent, PrimitiveType.Sphere, name, position,
                Vector3.one * 2.05f, material);
            sphere.isStatic = false;
            return sphere.GetComponent<Renderer>();
        }

        private static ReflectionProbe CreateProbe(
            Transform parent,
            string name,
            Vector3 position,
            Vector3 size,
            ReflectionProbeMode mode,
            int importance)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = position;
            ReflectionProbe probe = owner.AddComponent<ReflectionProbe>();
            probe.mode = mode;
            probe.size = size;
            probe.center = Vector3.zero;
            probe.boxProjection = true;
            probe.hdr = true;
            probe.intensity = 1f;
            probe.blendDistance = 1.5f;
            probe.importance = importance;
            probe.resolution = 256;
            probe.nearClipPlane = 0.1f;
            probe.farClipPlane = 50f;
            return probe;
        }

        private static Light CreateDirectionalLight(
            Transform parent, float intensity,
            LightmapBakeType bakeType = LightmapBakeType.Baked)
        {
            var owner = new GameObject("Directional Light");
            owner.transform.SetParent(parent, false);
            owner.transform.localRotation = Quaternion.Euler(42f, -28f, 0f);
            Light light = owner.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.92f, 0.78f);
            light.intensity = intensity;
            light.shadows = LightShadows.Soft;
            // ベイク方式はEditorのLight.lightmapBakeTypeで決まります。bakingOutputはベイク結果の出力で、
            // 書いても方式は変わりません(保存済みSceneはRealtimeのまま残りました)。
            light.lightmapBakeType = bakeType;
            return light;
        }

        private static Light CreatePointLight(
            Transform parent, string name, Vector3 position, Color color, float lumens)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = position;
            Light light = owner.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = lumens;
            light.range = 7f;
            light.shadows = LightShadows.Soft;
            // APVとLegacy Light Probeへ色付きの間接光を焼くGI SourceなのでBakedです。
            light.lightmapBakeType = LightmapBakeType.Baked;
            return light;
        }

        private static GameObject CreateStaticBox(
            Transform parent, string name, Vector3 position, Vector3 scale, Material material)
        {
            GameObject result = CreatePrimitive(
                parent, PrimitiveType.Cube, name, position, scale, material);
            GameObjectUtility.SetStaticEditorFlags(
                result,
                StaticEditorFlags.ContributeGI |
                StaticEditorFlags.BatchingStatic |
                StaticEditorFlags.ReflectionProbeStatic);
            MeshRenderer renderer = result.GetComponent<MeshRenderer>();
            renderer.receiveGI = ReceiveGI.Lightmaps;
            return result;
        }

        private static GameObject CreatePrimitive(
            Transform parent,
            PrimitiveType type,
            string name,
            Vector3 position,
            Vector3 scale,
            Material material)
        {
            GameObject result = GameObject.CreatePrimitive(type);
            result.name = name;
            result.transform.SetParent(parent, false);
            result.transform.localPosition = position;
            result.transform.localScale = scale;
            result.GetComponent<Renderer>().sharedMaterial = material;
            return result;
        }

        private static void CreateLightProbeGrid(Transform parent)
        {
            var owner = new GameObject("Dynamic Receiver Light Probes");
            owner.transform.SetParent(parent, false);
            LightProbeGroup group = owner.AddComponent<LightProbeGroup>();
            var positions = new Vector3[18];
            int index = 0;
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 3; z++)
            for (int x = 0; x < 3; x++)
                positions[index++] = new Vector3((x - 1) * 4f, 0.75f + y * 2.5f, z * 3f);
            group.probePositions = positions;
        }

        private static MaterialSet CreateMaterials()
        {
            Shader standard = Shader.Find("Universal Render Pipeline/Lit");
            Shader omni = AssetDatabase.LoadAssetAtPath<Shader>(OmniLitPath);
            if (standard == null || omni == null)
                throw new InvalidOperationException("Standard or Omni Lit shader is missing.");

            return new MaterialSet
            {
                StandardMetal = CreateMaterial("StandardMetal", standard,
                    new Color(0.82f, 0.58f, 0.18f), 1f, 0.92f),
                OmniMetal = CreateMaterial("OmniMetal", omni,
                    new Color(0.82f, 0.58f, 0.18f), 1f, 0.92f),
                OmniRough = CreateMaterial("OmniRough", omni,
                    new Color(0.82f, 0.58f, 0.18f), 1f, 0.65f),
                OmniVeryRough = CreateMaterial("OmniVeryRough", omni,
                    new Color(0.82f, 0.58f, 0.18f), 1f, 0.25f),
                StandardDiffuse = CreateMaterial("StandardDiffuse", standard,
                    new Color(0.72f, 0.72f, 0.72f), 0f, 0.45f),
                OmniDiffuse = CreateMaterial("OmniDiffuse", omni,
                    new Color(0.72f, 0.72f, 0.72f), 0f, 0.45f),
                Neutral = CreateMaterial("Neutral", standard,
                    new Color(0.52f, 0.52f, 0.52f), 0f, 0.35f),
                OmniNeutral = CreateMaterial("OmniNeutral", omni,
                    new Color(0.52f, 0.52f, 0.52f), 0f, 0.35f),
                Red = CreateMaterial("Red", standard,
                    new Color(0.65f, 0.035f, 0.02f), 0f, 0.28f),
                OmniRed = CreateMaterial("OmniRed", omni,
                    new Color(0.65f, 0.035f, 0.02f), 0f, 0.28f),
                Blue = CreateMaterial("Blue", standard,
                    new Color(0.02f, 0.08f, 0.72f), 0f, 0.28f),
                OmniBlue = CreateMaterial("OmniBlue", omni,
                    new Color(0.02f, 0.08f, 0.72f), 0f, 0.28f),
                EmissiveRed = CreateMaterial("EmissiveRed", standard,
                    new Color(0.5f, 0.02f, 0.01f), 0f, 0.25f,
                    new Color(7f, 0.08f, 0.02f)),
                OmniEmissiveRed = CreateMaterial("OmniEmissiveRed", omni,
                    new Color(0.5f, 0.02f, 0.01f), 0f, 0.25f,
                    new Color(7f, 0.08f, 0.02f)),
                EmissiveGreen = CreateMaterial("EmissiveGreen", standard,
                    new Color(0.02f, 0.4f, 0.04f), 0f, 0.35f,
                    new Color(0.04f, 6f, 0.08f)),
                OmniEmissiveGreen = CreateMaterial("OmniEmissiveGreen", omni,
                    new Color(0.02f, 0.4f, 0.04f), 0f, 0.35f,
                    new Color(0.04f, 6f, 0.08f))
            };
        }

        private static Material CreateMaterial(
            string name,
            Shader shader,
            Color baseColor,
            float metallic,
            float smoothness,
            Color? emission = null)
        {
            string path = MaterialRoot + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", baseColor);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_EnvironmentReflections", 1f);
            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", emission.Value);
                material.globalIlluminationFlags =
                    MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                material.DisableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.black);
            }
            EditorUtility.SetDirty(material);
            return material;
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
        private static LightingSettings CreateLightingSettings(string path, bool mixed)
        {
            LightingSettings settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
            if (settings == null)
            {
                settings = new LightingSettings { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(settings, path);
            }
            settings.bakedGI = true;
            settings.realtimeGI = false;
            settings.mixedBakeMode = mixed
                ? MixedLightingMode.Shadowmask
                : MixedLightingMode.IndirectOnly;
            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
            settings.lightmapResolution = 20f;
            settings.lightmapPadding = 4;
            settings.ao = true;
            settings.aoMaxDistance = 1.5f;
            EditorUtility.SetDirty(settings);
            LightmapEditorSettings.lightmapsMode = LightmapsMode.CombinedDirectional;
            return settings;
        }

        private static void AugmentHub()
        {
            Scene hub = EditorSceneManager.OpenScene(
                RenderingRegressionSceneBuilder.RuntimeScene, OpenSceneMode.Single);
            LightingVerificationHubController controller =
                Object.FindFirstObjectByType<LightingVerificationHubController>();
            if (controller == null)
            {
                var owner = new GameObject("Lighting Verification Loader");
                SceneManager.MoveGameObjectToScene(owner, hub);
                owner.AddComponent<LightingVerificationHubController>();
                EditorSceneManager.MarkSceneDirty(hub);
            }
            EditorSceneManager.SaveScene(hub);
        }

        private static void BakeScene(
            string path,
            RenderPipelineAsset pipeline,
            bool requireSuccessfulBake = false)
        {
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            if (pipeline != null) QualitySettings.renderPipeline = pipeline;
            bool baked = Lightmapping.Bake();
            if (requireSuccessfulBake && !baked)
                throw new InvalidOperationException(
                    "Legacy Light Probe bake failed; Scene was not saved: " + path);
            if (Lightmapping.isRunning)
                throw new InvalidOperationException("Lighting bake did not complete synchronously: " + path);
            EditorSceneManager.SaveScene(scene);
        }

        private static void SaveScene(Scene scene, string path)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new IOException("Could not save lighting verification scene: " + path);
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private sealed class MaterialSet
        {
            public Material StandardMetal;
            public Material OmniMetal;
            public Material OmniRough;
            public Material OmniVeryRough;
            public Material StandardDiffuse;
            public Material OmniDiffuse;
            public Material Neutral;
            public Material OmniNeutral;
            public Material Red;
            public Material OmniRed;
            public Material Blue;
            public Material OmniBlue;
            public Material EmissiveRed;
            public Material OmniEmissiveRed;
            public Material EmissiveGreen;
            public Material OmniEmissiveGreen;
        }
    }
}
