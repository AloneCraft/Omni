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
        public static readonly string GeneratedRoot =
            OmniProductPaths.Combine("Verification/Generated/Lighting");
        public static readonly string MaterialRoot = GeneratedRoot + "/Materials";
        public static readonly string ReflectionLightingSettingsPath =
            GeneratedRoot + "/ReflectionProbes Lighting Settings.asset";
        public static readonly string LightmapLightingSettingsPath =
            GeneratedRoot + "/Lightmaps Lighting Settings.asset";

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。Docs/Verification.md）。
#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Verification/Build Lighting Verification")]
#endif
        public static string BuildAll()
        {
            EnsureFolder(LightingVerificationPaths.Root);
            EnsureFolder(MaterialRoot);
            MaterialSet materials = CreateMaterials();
            LightingSettings reflectionSettings = CreateLightingSettings(
                ReflectionLightingSettingsPath, mixed: false);
            LightingSettings lightmapSettings = CreateLightingSettings(
                LightmapLightingSettingsPath, mixed: true);

            string developmentScenes = string.Empty;
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                BuildReflectionScene(materials, reflectionSettings);
                BuildRealtimeShadowScene(materials);
                BuildLightmapScene(materials, lightmapSettings);
                BuildDevelopmentScenes(materials, ref developmentScenes);
                AugmentHub();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }

            return "Built ReflectionProbes, RealtimeShadows and Lightmaps scenes" +
                developmentScenes + "; connected Hub additive loader.";
        }

        // 開発環境だけの Scene（Terminal、APV）は Assets/Omni/Development 側の partial が実装する。
        // 配布パッケージでは実装が無く、呼び出しごと消える。
        static partial void BuildDevelopmentScenes(MaterialSet materials, ref string description);

        static partial void BakeDevelopmentScenes(ref string description);

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Verification/Build Realtime Shadow Verification")]
#endif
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


#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Verification/Bake Lighting Verification")]
#endif
        public static string BakeAll()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            try
            {
                BakeScene(LightingVerificationPaths.ReflectionScene, null);
                string developmentScenes = string.Empty;
                BakeDevelopmentScenes(ref developmentScenes);
                BakeScene(LightingVerificationPaths.LightmapScene, null);
                AssetDatabase.SaveAssets();
                return "Baked Reflection Probe" + developmentScenes +
                    " and Lightmap verification data.";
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

        [OmniVerificationSceneAction(LightingVerificationPaths.LightmapSceneRelative, "Bake Lightmaps", Order = 0)]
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

        [OmniVerificationSceneAction(LightingVerificationPaths.LightmapSceneRelative, "Capture Lightmaps", Order = 10)]
        public static string CaptureLightmaps()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            try
            {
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
                // 対数側の見本（Omni*）は元のURP Litで保存しているので、撮影の間だけRadial版へ差し替えます。
                using RadialComparisonScope comparison = RadialComparisonScope.Apply(scene);
                // 導入先の有効なURP資産で撮ります。必要な設定が無ければ撮影しません。
                if (!controller.TryValidateActivePipeline(out string pipelineReason))
                {
                    throw new InvalidOperationException(pipelineReason);
                }
                if (!HasLoadedLightmapData(scene))
                    throw new InvalidOperationException(
                        "Lightmap verification requires saved baked data.");

                controller.ApplyViewScale(LightingVerificationController.ProductViewScale);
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

        [OmniVerificationSceneAction(LightingVerificationPaths.ReflectionSceneRelative, "Bake Reflection Probes", Order = 0)]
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

        [OmniVerificationSceneAction(LightingVerificationPaths.ReflectionSceneRelative, "Capture Reflection Probes", Order = 10)]
        public static string CaptureReflectionProbes()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            List<(ScriptableRendererFeature Feature, bool Active)> featureStates = null;
            List<(ScriptableRendererFeature Feature, int Source)> ssaoSourceStates = null;
            try
            {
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
                // 対数側の見本（Omni*）は元のURP Litで保存しているので、撮影の間だけRadial版へ差し替えます。
                using RadialComparisonScope comparison = RadialComparisonScope.Apply(scene);
                // 導入先の有効なURP資産で撮ります。必要な設定が無ければ撮影しません。
                if (!controller.TryValidateActivePipeline(out string pipelineReason))
                {
                    throw new InvalidOperationException(pipelineReason);
                }

                controller.ApplyViewScale(LightingVerificationController.ProductViewScale);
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
            // Omni*は対数側の見本のMaterialです。保存するのは元のURP Litで、比較スコープ（撮影・Play・Player Build）が
            // Radial版へ差し替えます（RadialComparisonAssetsにRadial版の候補として登録）。
            Shader standard = Shader.Find("Universal Render Pipeline/Lit");
            Shader omni = standard;
            if (standard == null)
                throw new InvalidOperationException("URP Lit shader is missing.");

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

        internal static void AugmentHub()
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
