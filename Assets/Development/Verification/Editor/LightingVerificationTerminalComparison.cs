using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        private sealed class TerminalLightingComparisonSession
        {
            internal string RunId;
            internal string OutputDirectory;
            internal RadialSceneBatchBackendMode OriginalBackend;
            internal LightingVerificationCaptureService.Capture StandardMetal;
            internal LightingVerificationCaptureService.Capture StandardWall;
            internal LightingVerificationCaptureService.Capture OmniNativeMetal;
            internal LightingVerificationCaptureService.Capture OmniNativeWall;
        }

        private static TerminalLightingComparisonSession s_TerminalLightingComparisonSession;

        /// <summary>
        /// 比較基準をLegacy backendで撮影します。Scene BRGへの切替は別のEditor要求で行い、
        /// 同一要求内のbackend遷移をGPU画像の証拠へ混ぜません。
        /// </summary>
        public static string PrepareTerminalLightingComparisonNative()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            Dictionary<Renderer, Material> originalMaterials = null;
            Light directional = null;
            LightShadows originalShadows = LightShadows.None;
            try
            {
                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ApvPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.TerminalLightingScene,
                    OpenSceneMode.Single);
                ResolveTerminalLightingFixture(
                    scene,
                    out LightingVerificationController controller,
                    out Camera standardCamera,
                    out Camera radialCamera,
                    out Renderer wall,
                    out _,
                    out Renderer metal,
                    out _,
                    out _,
                    out _,
                    out Renderer[] fixtureRenderers,
                    out Material[] standardMaterials,
                    out Material[] omniMaterials,
                    out directional);
                originalShadows = directional.shadows;
                originalMaterials = fixtureRenderers.ToDictionary(
                    renderer => renderer,
                    renderer => renderer.sharedMaterial);

                controller.ApplyOctaveStep(LightingVerificationController.ProductOctaveStep);
                ConfigureTerminalLightingAcceptanceCamera(radialCamera);
                ValidateTerminalLightingCameras(scene, standardCamera, radialCamera);
                ApplyTerminalLightingMaterials(fixtureRenderers, standardMaterials);
                SetTerminalLightingBackend(RadialSceneBatchBackendMode.Legacy);

                string runId = "terminal-lighting-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ??
                    Application.dataPath;
                string output = Path.Combine(
                    projectRoot,
                    "TestResults",
                    "TerminalLighting",
                    runId);
                Directory.CreateDirectory(output);

                directional.shadows = originalShadows;
                WarmUpTerminalLightingCamera(
                    standardCamera,
                    metal,
                    output,
                    "Standard-Native-warmup");
                LightingVerificationCaptureService.Capture standardMetal =
                    LightingVerificationCaptureService.CaptureHdr(
                        standardCamera,
                        metal,
                        output,
                        "Standard-Native-all-shadow",
                        physicalBounds: ResolvePhysicalBounds(metal),
                        requireInputBuffers: false);
                LightingVerificationCaptureService.Capture standardWall =
                    LightingVerificationCaptureService.CaptureHdr(
                        standardCamera,
                        wall,
                        output,
                        "Standard-Native-all-shadow-wall",
                        physicalBounds: ResolvePhysicalBounds(wall),
                        requireInputBuffers: false);

                ApplyTerminalLightingMaterials(fixtureRenderers, omniMaterials);
                SetTerminalLightingBackend(RadialSceneBatchBackendMode.Legacy);
                WarmUpTerminalLightingCamera(
                    radialCamera,
                    metal,
                    output,
                    "Omni-Native-warmup");
                LightingVerificationCaptureService.Capture omniNativeMetal =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        metal,
                        output,
                        "Omni-Native-all-shadow",
                        physicalBounds: ResolvePhysicalBounds(metal),
                        requireInputBuffers: false);
                LightingVerificationCaptureService.Capture omniNativeWall =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        wall,
                        output,
                        "Omni-Native-all-shadow-wall",
                        physicalBounds: ResolvePhysicalBounds(wall),
                        requireInputBuffers: false);

                directional.shadows = LightShadows.None;
                ApplyTerminalLightingMaterials(fixtureRenderers, standardMaterials);
                SetTerminalLightingBackend(RadialSceneBatchBackendMode.Legacy);
                using (LightingVerificationCaptureService.CaptureHdr(
                           standardCamera,
                           metal,
                           output,
                           "Standard-Native-all-no-shadow",
                           physicalBounds: ResolvePhysicalBounds(metal),
                           requireInputBuffers: false))
                {
                }
                ApplyTerminalLightingMaterials(fixtureRenderers, omniMaterials);
                SetTerminalLightingBackend(RadialSceneBatchBackendMode.Legacy);
                using (LightingVerificationCaptureService.CaptureHdr(
                           radialCamera,
                           metal,
                           output,
                           "Omni-Native-all-no-shadow",
                           physicalBounds: ResolvePhysicalBounds(metal),
                           requireInputBuffers: false))
                {
                }

                s_TerminalLightingComparisonSession = new TerminalLightingComparisonSession
                {
                    RunId = runId,
                    OutputDirectory = output,
                    OriginalBackend = originalBackend,
                    StandardMetal = standardMetal,
                    StandardWall = standardWall,
                    OmniNativeMetal = omniNativeMetal,
                    OmniNativeWall = omniNativeWall
                };
                File.WriteAllText(
                    Path.Combine(output, "phase.txt"),
                    "native-captured" + Environment.NewLine,
                    Encoding.UTF8);
                return $"Prepared Terminal lighting Native baseline; runId={runId}; output={output}";
            }
            finally
            {
                if (directional != null)
                    directional.shadows = originalShadows;
                RestoreTerminalLightingMaterials(originalMaterials);
                QualitySettings.renderPipeline = previousPipeline;
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                SetTerminalLightingBackend(originalBackend);
            }
        }

        /// <summary>
        /// 別のEditor要求で安定化済みのScene BRGを撮影し、保持済みNative基準と比較します。
        /// </summary>
        public static string FinishTerminalLightingComparisonBrg()
        {
            TerminalLightingComparisonSession session =
                s_TerminalLightingComparisonSession ??
                throw new InvalidOperationException(
                    "Terminal lighting Native baseline is missing. Run prepare first.");
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            Dictionary<Renderer, Material> originalMaterials = null;
            Light directional = null;
            LightShadows originalShadows = LightShadows.None;
            try
            {
                if (RadialBatchRendererRegistry.Mode !=
                    RadialSceneBatchBackendMode.BatchRendererGroup)
                {
                    throw new InvalidOperationException(
                        "Scene BRG is not the current backend; refusing fallback evidence.");
                }

                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ApvPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.TerminalLightingScene,
                    OpenSceneMode.Single);
                ResolveTerminalLightingFixture(
                    scene,
                    out LightingVerificationController controller,
                    out Camera standardCamera,
                    out Camera radialCamera,
                    out Renderer wall,
                    out _,
                    out Renderer metal,
                    out _,
                    out _,
                    out _,
                    out Renderer[] fixtureRenderers,
                    out _,
                    out Material[] omniMaterials,
                    out directional);
                originalShadows = directional.shadows;
                originalMaterials = fixtureRenderers.ToDictionary(
                    renderer => renderer,
                    renderer => renderer.sharedMaterial);
                controller.ApplyOctaveStep(LightingVerificationController.ProductOctaveStep);
                ConfigureTerminalLightingAcceptanceCamera(radialCamera);
                ValidateTerminalLightingCameras(scene, standardCamera, radialCamera);
                ApplyTerminalLightingMaterials(fixtureRenderers, omniMaterials);

                string preparation = Omni.Editor.BatchRendering
                    .RadialSceneBrgEditorIntegration
                    .PrepareLoadedSceneSidecarsForAutomation();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Omni.RadialGlobalRenderSystem.MarkDirty();
                for (int warmup = 0; warmup < 2; warmup++)
                {
                    using (LightingVerificationCaptureService.CaptureHdr(
                               radialCamera,
                               metal,
                               session.OutputDirectory,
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

                using LightingVerificationCaptureService.Capture brgMetal =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        metal,
                        session.OutputDirectory,
                        "Omni-SceneBRG-all-shadow",
                        physicalBounds: ResolvePhysicalBounds(metal),
                        requireInputBuffers: false);
                using LightingVerificationCaptureService.Capture brgWall =
                    LightingVerificationCaptureService.CaptureHdr(
                        radialCamera,
                        wall,
                        session.OutputDirectory,
                        "Omni-SceneBRG-all-shadow-wall",
                        physicalBounds: ResolvePhysicalBounds(wall),
                        requireInputBuffers: false);

                bool brgActive = RadialSceneBatchRendererService.IsActive;
                int brgResidents = RadialSceneBatchRendererService.ResidentInstanceCount;
                int brgVisible = ReadSceneBrgDiagnostic(
                    "LastCameraVisibleCountForDiagnostics");
                int brgCommands = ReadSceneBrgDiagnostic(
                    "LastCameraCommandCountForDiagnostics");

                directional.shadows = LightShadows.None;
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Omni.RadialGlobalRenderSystem.MarkDirty();
                using (LightingVerificationCaptureService.CaptureHdr(
                           radialCamera,
                           metal,
                           session.OutputDirectory,
                           "Omni-SceneBRG-all-no-shadow",
                           physicalBounds: ResolvePhysicalBounds(metal),
                           requireInputBuffers: false))
                {
                }

                LightingVerificationMetrics nativeMetal =
                    LightingVerificationCaptureService.Compare(
                        session.StandardMetal,
                        session.OmniNativeMetal,
                        session.RunId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-Native:Metal",
                        LightingVerificationController.ProductOctaveStep);
                LightingVerificationMetrics nativeWall =
                    LightingVerificationCaptureService.Compare(
                        session.StandardWall,
                        session.OmniNativeWall,
                        session.RunId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-Native:Wall",
                        LightingVerificationController.ProductOctaveStep);
                LightingVerificationMetrics brgMetalMetrics =
                    LightingVerificationCaptureService.Compare(
                        session.StandardMetal,
                        brgMetal,
                        session.RunId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-SceneBRG:Metal",
                        LightingVerificationController.ProductOctaveStep);
                LightingVerificationMetrics brgWallMetrics =
                    LightingVerificationCaptureService.Compare(
                        session.StandardWall,
                        brgWall,
                        session.RunId,
                        LightingVerificationFeature.TerminalLighting,
                        "Omni-SceneBRG:Wall",
                        LightingVerificationController.ProductOctaveStep);

                LightingVerificationMetrics[] metrics =
                {
                    nativeMetal,
                    nativeWall,
                    brgMetalMetrics,
                    brgWallMetrics
                };
                foreach (LightingVerificationMetrics item in metrics)
                {
                    item.Evaluate(0.95f, 1.05f, 0.10f);
                    string stem = item.rendererMode
                        .Replace(':', '-')
                        .Replace(' ', '-');
                    LightingVerificationCaptureService.WriteMetrics(
                        item,
                        session.OutputDirectory,
                        stem);
                }

                string summary =
                    $"runId={session.RunId}{Environment.NewLine}" +
                    $"scene={scene.path}{Environment.NewLine}" +
                    $"octaveStep={controller.OctaveStep:R}{Environment.NewLine}" +
                    $"preparation={preparation}{Environment.NewLine}" +
                    $"brgActiveDuringCapture={brgActive}{Environment.NewLine}" +
                    $"brgResidentsDuringCapture={brgResidents}{Environment.NewLine}" +
                    $"brgVisibleDuringCapture={brgVisible}{Environment.NewLine}" +
                    $"brgCommandsDuringCapture={brgCommands}{Environment.NewLine}" +
                    $"nativeMetalRatio={nativeMetal.meanLuminanceRatio:R}; p95={nativeMetal.normalizedRgbErrorP95:R}; passed={nativeMetal.passed}{Environment.NewLine}" +
                    $"nativeWallRatio={nativeWall.meanLuminanceRatio:R}; p95={nativeWall.normalizedRgbErrorP95:R}; passed={nativeWall.passed}{Environment.NewLine}" +
                    $"brgMetalRatio={brgMetalMetrics.meanLuminanceRatio:R}; p95={brgMetalMetrics.normalizedRgbErrorP95:R}; passed={brgMetalMetrics.passed}{Environment.NewLine}" +
                    $"brgWallRatio={brgWallMetrics.meanLuminanceRatio:R}; p95={brgWallMetrics.normalizedRgbErrorP95:R}; passed={brgWallMetrics.passed}{Environment.NewLine}";
                File.WriteAllText(
                    Path.Combine(session.OutputDirectory, "summary.txt"),
                    summary,
                    Encoding.UTF8);
                File.WriteAllText(
                    Path.Combine(session.OutputDirectory, "phase.txt"),
                    "complete" + Environment.NewLine,
                    Encoding.UTF8);

                if (!brgActive || brgResidents <= 0 || brgVisible <= 0 ||
                    brgCommands <= 0 || metrics.Any(item => !item.passed))
                {
                    throw new InvalidOperationException(
                        "Terminal lighting comparison failed. " + summary.Replace(
                            Environment.NewLine,
                            "; "));
                }

                return $"Captured Terminal lighting comparison; output={session.OutputDirectory}; " +
                    $"nativeMetal={nativeMetal.meanLuminanceRatio:F4}; " +
                    $"nativeWall={nativeWall.meanLuminanceRatio:F4}; " +
                    $"brgMetal={brgMetalMetrics.meanLuminanceRatio:F4}; " +
                    $"brgWall={brgWallMetrics.meanLuminanceRatio:F4}";
            }
            finally
            {
                if (directional != null)
                    directional.shadows = originalShadows;
                RestoreTerminalLightingMaterials(originalMaterials);
                QualitySettings.renderPipeline = previousPipeline;
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                SetTerminalLightingBackend(session.OriginalBackend);
                s_TerminalLightingComparisonSession = null;
            }
        }

        private static string CaptureTerminalSsaoComparisonLegacy()
        {
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            List<(ScriptableRendererFeature Feature, bool Active)> featureStates = null;
            Omni.RadialCamera radial = null;
            float originalOctaveStep = 1f;
            bool originalAutoRadialScale = false;
            try
            {
                QualitySettings.renderPipeline =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(ProductPipelinePath);
                Scene scene = EditorSceneManager.OpenScene(TerminalScenePath, OpenSceneMode.Single);
                Camera camera = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(candidate => candidate.name == "MainCamera" &&
                        candidate.GetComponent<Omni.RadialCamera>() != null);
                radial = camera.GetComponent<Omni.RadialCamera>();
                originalOctaveStep = radial.octaveStep;
                originalAutoRadialScale = radial.autoRadialScale;
                Renderer receiver = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Where(renderer => renderer.GetComponent<MeshFilter>() != null)
                    .OrderByDescending(renderer => renderer.bounds.size.sqrMagnitude)
                    .First();

                SetTerminalLightingBackend(RadialSceneBatchBackendMode.Legacy);
                Shader.SetGlobalInt("_OmniLightingVerificationMode", 0);
                string runId = "terminal-ssao-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ??
                    Application.dataPath;
                string output = Path.Combine(
                    projectRoot,
                    "TestResults",
                    "TerminalSsao",
                    runId);
                Directory.CreateDirectory(output);
                var summary = new StringBuilder();
                summary.AppendLine("runId=" + runId);
                summary.AppendLine("scene=" + scene.path);
                summary.AppendLine("camera=" + camera.name);
                summary.AppendLine("receiver=" + receiver.name);

                foreach ((float octaveStep, string label) in new[]
                         {
                             (1f, "octave-1"),
                             (0.01f, "octave-0.01")
                         })
                {
                    radial.autoRadialScale = false;
                    radial.octaveStep = octaveStep;
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    using LightingVerificationCaptureService.Capture product =
                        LightingVerificationCaptureService.CaptureHdr(
                            camera,
                            receiver,
                            output,
                            label + "-product",
                            physicalBounds: receiver.bounds,
                            requireInputBuffers: false);

                    featureStates = SetDefaultRendererFeatureActive(
                        "ScreenSpaceAmbientOcclusion",
                        active: true);
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    using LightingVerificationCaptureService.Capture ssaoOn =
                        LightingVerificationCaptureService.CaptureHdr(
                            camera,
                            receiver,
                            output,
                            label + "-ssao-forced-on",
                            physicalBounds: receiver.bounds,
                            requireInputBuffers: false);
                    RestoreRendererFeatures(featureStates);
                    featureStates = null;

                    featureStates = SetDefaultRendererFeatureActive(
                        "ScreenSpaceAmbientOcclusion",
                        active: false);
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                    using LightingVerificationCaptureService.Capture ssaoOff =
                        LightingVerificationCaptureService.CaptureHdr(
                            camera,
                            receiver,
                            output,
                            label + "-ssao-forced-off",
                            physicalBounds: receiver.bounds,
                            requireInputBuffers: false);
                    RestoreRendererFeatures(featureStates);
                    featureStates = null;
                    Omni.RadialGlobalRenderSystem.MarkDirty();

                    float productMean = MeanCaptureLuminance(product);
                    float onMean = MeanCaptureLuminance(ssaoOn);
                    float offMean = MeanCaptureLuminance(ssaoOff);
                    float productOnRatio = onMean > 1.0e-6f
                        ? productMean / onMean
                        : 0f;
                    float offOnRatio = onMean > 1.0e-6f ? offMean / onMean : 0f;
                    float productOnP95 = CaptureNormalizedDifferenceP95(ssaoOn, product);
                    float offOnP95 = CaptureNormalizedDifferenceP95(ssaoOn, ssaoOff);
                    summary.AppendLine(
                        $"{label}: productMean={productMean:R}; ssaoOnMean={onMean:R}; " +
                        $"ssaoOffMean={offMean:R}; productOnRatio={productOnRatio:R}; " +
                        $"offOnRatio={offOnRatio:R}; productOnP95={productOnP95:R}; " +
                        $"offOnP95={offOnP95:R}");
                }

                string summaryPath = Path.Combine(output, "summary.txt");
                File.WriteAllText(summaryPath, summary.ToString(), Encoding.UTF8);
                return $"Captured Terminal SSAO comparison; output={output}; " +
                    summary.ToString().Replace(Environment.NewLine, "; ");
            }
            finally
            {
                RestoreRendererFeatures(featureStates);
                if (radial != null)
                {
                    radial.octaveStep = originalOctaveStep;
                    radial.autoRadialScale = originalAutoRadialScale;
                    Omni.RadialGlobalRenderSystem.MarkDirty();
                }
                SetTerminalLightingBackend(previousBackend);
                QualitySettings.renderPipeline = previousPipeline;
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        private static float MeanCaptureLuminance(
            LightingVerificationCaptureService.Capture capture)
        {
            double sum = 0d;
            int count = 0;
            foreach (Color pixel in capture.Pixels)
            {
                if (!float.IsFinite(pixel.r) || !float.IsFinite(pixel.g) ||
                    !float.IsFinite(pixel.b))
                {
                    continue;
                }
                sum += Luminance(pixel);
                count++;
            }
            return count > 0 ? (float)(sum / count) : 0f;
        }

        private static float CaptureNormalizedDifferenceP95(
            LightingVerificationCaptureService.Capture reference,
            LightingVerificationCaptureService.Capture candidate)
        {
            if (reference.Pixels.Length != candidate.Pixels.Length)
                throw new ArgumentException("Capture dimensions must match.");
            var errors = new float[reference.Pixels.Length];
            int count = 0;
            for (int index = 0; index < reference.Pixels.Length; index++)
            {
                Color expected = reference.Pixels[index];
                Color actual = candidate.Pixels[index];
                if (!float.IsFinite(expected.r) || !float.IsFinite(expected.g) ||
                    !float.IsFinite(expected.b) || !float.IsFinite(actual.r) ||
                    !float.IsFinite(actual.g) || !float.IsFinite(actual.b))
                {
                    continue;
                }
                float denominator = Mathf.Max(
                    Mathf.Max(expected.r, Mathf.Max(expected.g, expected.b)),
                    0.05f);
                errors[count++] = Mathf.Max(
                    Mathf.Abs(actual.r - expected.r),
                    Mathf.Max(
                        Mathf.Abs(actual.g - expected.g),
                        Mathf.Abs(actual.b - expected.b))) / denominator;
            }
            if (count == 0) return float.PositiveInfinity;
            Array.Sort(errors, 0, count);
            return errors[Mathf.Clamp(
                Mathf.CeilToInt(count * 0.95f) - 1,
                0,
                count - 1)];
        }
        private static void ResolveTerminalLightingFixture(
            Scene scene,
            out LightingVerificationController controller,
            out Camera standardCamera,
            out Camera radialCamera,
            out Renderer wall,
            out Renderer floor,
            out Renderer metal,
            out Renderer caster,
            out Renderer red,
            out Renderer blue,
            out Renderer[] fixtureRenderers,
            out Material[] standardMaterials,
            out Material[] omniMaterials,
            out Light directional)
        {
            LightingVerificationController[] controllers = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<LightingVerificationController>(true))
                .Where(candidate =>
                    candidate.Feature == LightingVerificationFeature.TerminalLighting)
                .ToArray();
            if (controllers.Length != 1)
            {
                throw new InvalidOperationException(
                    "Terminal lighting verification scene must contain exactly one " +
                    $"TerminalLighting controller; found={controllers.Length}; scene={scene.path}");
            }
            controller = controllers[0];

            standardCamera = controller.StandardCaptureCamera;
            radialCamera = controller.CaptureCamera;
            wall = FindRequiredRenderer(scene, "Terminal Lighting Wall");
            floor = FindRequiredRenderer(scene, "Terminal Lighting Floor");
            metal = FindRequiredRenderer(scene, "Terminal Lighting Metal Witness");
            caster = FindRequiredRenderer(scene, "Terminal Lighting Shadow Caster");
            red = FindRequiredRenderer(scene, "Terminal Lighting Reflection Marker Red");
            blue = FindRequiredRenderer(scene, "Terminal Lighting Reflection Marker Blue");
            fixtureRenderers = new[] { wall, floor, metal, caster, red, blue };
            standardMaterials = LoadTerminalLightingMaterials(standard: true);
            omniMaterials = LoadTerminalLightingMaterials(standard: false);
            directional = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .Single(light => light.type == LightType.Directional);
        }

        private static Material[] LoadTerminalLightingMaterials(bool standard)
        {
            string diffuse = standard ? "StandardDiffuse.mat" : "OmniDiffuse.mat";
            string metal = standard ? "StandardMetal.mat" : "OmniMetal.mat";
            string red = standard ? "Red.mat" : "OmniRed.mat";
            string blue = standard ? "Blue.mat" : "OmniBlue.mat";
            Material[] result =
            {
                AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/" + diffuse),
                AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/" + diffuse),
                AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/" + metal),
                AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/" + diffuse),
                AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/" + red),
                AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/" + blue)
            };
            if (result.Any(material => material == null))
                throw new InvalidOperationException(
                    "Terminal lighting comparison materials are incomplete.");
            return result;
        }

        private static void ApplyTerminalLightingMaterials(
            IReadOnlyList<Renderer> renderers,
            IReadOnlyList<Material> materials)
        {
            if (renderers.Count != materials.Count)
                throw new ArgumentException("Renderer/material count mismatch.");
            for (int index = 0; index < renderers.Count; index++)
                renderers[index].sharedMaterial = materials[index];
        }

        private static void RestoreTerminalLightingMaterials(
            IReadOnlyDictionary<Renderer, Material> originals)
        {
            if (originals == null) return;
            foreach (KeyValuePair<Renderer, Material> pair in originals)
            {
                if (pair.Key != null)
                    pair.Key.sharedMaterial = pair.Value;
            }
        }

        private static void ConfigureTerminalLightingAcceptanceCamera(Camera radialCamera)
        {
            Omni.RadialCamera radial = radialCamera.GetComponent<Omni.RadialCamera>();
            if (radial == null)
                throw new InvalidOperationException(
                    "Terminal lighting radial camera component is missing.");
            radial.autoRadialScale = false;
            radial.mode = Omni.RadialMode.ThresholdLinearLog;
            radial.linearRadius = 100f;
            radial.SetIdentityViewScale();
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }
        private static void ValidateTerminalLightingCameras(
            Scene scene,
            Camera standardCamera,
            Camera radialCamera)
        {
            if (standardCamera == null || radialCamera == null)
                throw new InvalidOperationException(
                    "Terminal lighting comparison camera references are incomplete.");
            if (standardCamera.gameObject.scene != scene ||
                radialCamera.gameObject.scene != scene)
            {
                throw new InvalidOperationException(
                    "Terminal lighting comparison cameras must belong to the opened fixture scene.");
            }

            const float Tolerance = 1.0e-5f;
            bool samePose = Vector3.Distance(
                    standardCamera.transform.position,
                    radialCamera.transform.position) <= Tolerance &&
                Quaternion.Angle(
                    standardCamera.transform.rotation,
                    radialCamera.transform.rotation) <= Tolerance;
            bool sameLens = Mathf.Abs(
                    standardCamera.fieldOfView - radialCamera.fieldOfView) <= Tolerance &&
                Mathf.Abs(
                    standardCamera.nearClipPlane - radialCamera.nearClipPlane) <= Tolerance &&
                Mathf.Abs(
                    standardCamera.farClipPlane - radialCamera.farClipPlane) <= Tolerance &&
                standardCamera.orthographic == radialCamera.orthographic &&
                Mathf.Abs(
                    standardCamera.orthographicSize - radialCamera.orthographicSize) <= Tolerance;
            if (!samePose || !sameLens)
            {
                throw new InvalidOperationException(
                    "Terminal lighting Standard/Radial camera contract mismatch. " +
                    DescribeCameraState("Standard", standardCamera) + "; " +
                    DescribeCameraState("Radial", radialCamera));
            }
        }

        private static void WarmUpTerminalLightingCamera(
            Camera camera,
            Renderer target,
            string outputDirectory,
            string stem)
        {
            using (LightingVerificationCaptureService.CaptureHdr(
                       camera,
                       target,
                       outputDirectory,
                       stem,
                       64,
                       64,
                       physicalBounds: ResolvePhysicalBounds(target),
                       requireInputBuffers: false))
            {
            }
            ProbeReferenceVolume.instance.PerformPendingOperations();
        }

        private static void SetTerminalLightingBackend(
            RadialSceneBatchBackendMode mode)
        {
            RadialSceneBatchRendererService.SetMode(mode);
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }

        private static int ReadSceneBrgDiagnostic(string propertyName)
        {
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            return (int)(typeof(RadialSceneBatchRendererService)
                .GetProperty(propertyName, Flags)
                ?.GetValue(null) ?? 0);
        }
    }
}