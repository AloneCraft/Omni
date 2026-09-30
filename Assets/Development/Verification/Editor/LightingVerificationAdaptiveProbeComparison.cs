using System;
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

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        private const int SharedProbeCaptureWidth = 640;
        private const int SharedProbeCaptureHeight = 360;

        private sealed class SharedProbeCapture
        {
            internal LightingVerificationCaptureService.Capture Standard;
            internal LightingVerificationCaptureService.Capture Radial;
        }

        /// <summary>
        /// AdaptiveProbeVolumes.unityの同一球をLegacy ProbeとAPVで順次描画し、
        /// Pipeline復帰とAPV表示Rootの平行移動を検証します。
        /// </summary>
        [OmniVerificationSceneAction(LightingVerificationPaths.AdaptiveProbeVolumeScene, "Capture Shared APV and Light Probe Comparison", Order = 11)]
        public static string CaptureSharedAdaptiveAndLegacyProbes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || Lightmapping.isRunning ||
                AdaptiveProbeVolumes.isRunning)
            {
                throw new InvalidOperationException(
                    "Stop Play Mode, compilation and lighting bakes before probe comparison.");
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loaded = SceneManager.GetSceneAt(index);
                if (loaded.IsValid() && loaded.isLoaded && loaded.isDirty)
                {
                    throw new InvalidOperationException(
                        "Refusing to replace a dirty Scene: " + loaded.path);
                }
            }

            UniversalRenderPipelineAsset legacyPipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                    ProductPipelinePath);
            UniversalRenderPipelineAsset apvPipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                    ApvPipelinePath);
            ValidateProbeSystem(legacyPipeline, LightProbeSystem.LegacyLightProbes,
                ProductPipelinePath);
            ValidateProbeSystem(apvPipeline, LightProbeSystem.ProbeVolumes,
                ApvPipelinePath);

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            string previousPipelinePath = AssetDatabase.GetAssetPath(previousPipeline);
            RadialSceneBatchBackendMode previousBackend =
                RadialBatchRendererRegistry.Mode;
            Scene scene = default;
            Transform displayRoot = null;
            Vector3 originalLocalPosition = default;
            Renderer witness = null;
            Material originalWitnessMaterial = null;
            bool originalWitnessActive = false;
            Vector3 originalWitnessLocalPosition = default;
            bool savedWitnessState = false;
            OmniAdaptiveProbeVolumeSpace space = null;
            string runId = "shared-probes-" +
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ??
                Application.dataPath;
            string output = Path.Combine(projectRoot, "TestResults",
                "AdaptiveProbeComparison", runId);
            var summary = new StringBuilder();
            summary.AppendLine("runId=" + runId);
            summary.AppendLine("scene=" +
                LightingVerificationPaths.AdaptiveProbeVolumeScene);
            summary.AppendLine("backend=Legacy MeshRenderer");
            summary.AppendLine("pipelineSequence=Legacy A0 -> APV B -> Legacy A1");
            string successResult = null;

            try
            {
                // このfixtureにはBRG sidecarを要求しない。APVとLegacy GIの切替だけを測る。
                RadialSceneBatchRendererService.SetMode(
                    RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                PrepareProbePipeline(ApvPipelinePath);
                scene = EditorSceneManager.OpenScene(
                    LightingVerificationPaths.AdaptiveProbeVolumeScene,
                    OpenSceneMode.Single);
                if (!scene.IsValid() || !scene.isLoaded ||
                    !string.Equals(scene.path,
                        LightingVerificationPaths.AdaptiveProbeVolumeScene,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The shared probe comparison Scene was not loaded.");
                }

                LightingVerificationController[] controllers = scene
                    .GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<
                        LightingVerificationController>(true))
                    .Where(item => item.Feature ==
                        LightingVerificationFeature.AdaptiveProbeVolumes)
                    .ToArray();
                if (controllers.Length != 1)
                {
                    throw new InvalidOperationException(
                        "Expected exactly one APV verification controller; found=" +
                        controllers.Length);
                }

                LightingVerificationController controller = controllers[0];
                witness = controller.StandardWitness;
                if (witness == null || controller.OmniWitness != witness ||
                    witness.name != "Standard and Omni APV Witness" ||
                    controller.StandardCaptureCamera == null ||
                    controller.CaptureCamera == null)
                {
                    throw new InvalidOperationException(
                        "The APV witness or paired cameras are not the shared fixture.");
                }

                if (controller.BakedDataAsset is not ProbeVolumeBakingSet bakingSet ||
                    !bakingSet.HasBakedData() ||
                    !scene.GetRootGameObjects().SelectMany(root =>
                        root.GetComponentsInChildren<ProbeVolume>(true)).Any())
                {
                    throw new InvalidOperationException(
                        "Saved APV cells and a Probe Volume are required.");
                }
                ValidateSceneApvCells(scene, bakingSet);

                LightProbeGroup[] probeGroups = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<
                        LightProbeGroup>(true)).ToArray();
                if (probeGroups.Length != 1)
                {
                    throw new InvalidOperationException(
                        "The same Scene needs exactly one Light Probe Group.");
                }

                space = witness.GetComponentInParent<
                    OmniAdaptiveProbeVolumeSpace>();
                OmniAdaptiveProbeVolumeSpaceRequirement requirement =
                    witness.GetComponentInParent<
                        OmniAdaptiveProbeVolumeSpaceRequirement>();
                OmniLightProbeSpace legacySpace =
                    witness.GetComponentInParent<OmniLightProbeSpace>();
                if (space == null || requirement == null ||
                    legacySpace == null ||
                    space.gameObject != requirement.gameObject ||
                    space.gameObject != legacySpace.gameObject ||
                    requirement.ExpectedBakedSpaceRoot !=
                        legacySpace.BakedSpaceRoot)
                {
                    throw new InvalidOperationException(
                        "The shared fixture has no matching APV and Legacy baked-space contract.");
                }

                displayRoot = space.transform;
                originalLocalPosition = displayRoot.localPosition;
                originalWitnessMaterial = witness.sharedMaterial;
                originalWitnessActive = witness.gameObject.activeSelf;
                originalWitnessLocalPosition = witness.transform.localPosition;
                savedWitnessState = true;
                LightingVerificationApvWitnessMotion motion =
                    controller.GetComponent<LightingVerificationApvWitnessMotion>();
                if (motion == null || motion.Witness != witness.transform ||
                    motion.StandardCamera != controller.StandardCaptureCamera ||
                    motion.RadialCamera != controller.CaptureCamera)
                    throw new InvalidOperationException(
                        "The saved APV Scene lacks its paired moving witness.");
                RequireBakedGiSources(ResolveSharedProbeFixtureRoot(scene));
                if (!Mathf.Approximately(controller.OctaveStep,
                        LightingVerificationController.ProductOctaveStep))
                {
                    throw new InvalidOperationException(
                        "The shared probe fixture must use the product octave step.");
                }
                Vector3 originOffset = RefreshAndValidateApvSpace(space);
                summary.AppendLine("apvBakingSet=" +
                    AssetDatabase.GetAssetPath(bakingSet));
                summary.AppendLine("originalWorldOffset=" + originOffset.ToString("R"));

                Directory.CreateDirectory(output);
                int legacyProbeCount = 0;
                try
                {
                    PrepareProbePipeline(ProductPipelinePath);
                    legacyProbeCount =
                        LightmapSettings.lightProbes?.positions?.Length ?? 0;
                    if (legacyProbeCount <= 0)
                    {
                        throw new InvalidOperationException(
                            "The Legacy pipeline has no saved Light Probe positions.");
                    }
                    ValidateLegacyProbePositions(probeGroups[0],
                        LightmapSettings.lightProbes.positions);
                    summary.AppendLine("legacyProbeCount=" + legacyProbeCount);
                    WarmUpProbeCamera(controller, witness, output,
                        "legacy-a0-warmup", false, null);
                    SharedProbeCapture legacyA0 = CaptureSharedProbeStage(
                        controller, witness, output, runId, "legacy-a0", summary);

                    PrepareProbePipeline(ApvPipelinePath);
                    RefreshAndValidateApvSpace(space);
                    WarmUpProbeCamera(controller, witness, output,
                        "apv-origin-warmup", true, bakingSet);
                    SharedProbeCapture apvOrigin = CaptureSharedProbeStage(
                        controller, witness, output, runId, "apv-origin", summary);

                    witness.transform.localPosition = motion.WarmLocalPosition;
                    WarmUpProbeCamera(controller, witness, output,
                        "apv-warm-warmup", true, bakingSet);
                    SharedProbeCapture apvWarm = CaptureSharedProbeStage(
                        controller, witness, output, runId, "apv-warm", summary);
                    witness.transform.localPosition = motion.CoolLocalPosition;
                    WarmUpProbeCamera(controller, witness, output,
                        "apv-cool-warmup", true, bakingSet);
                    SharedProbeCapture apvCool = CaptureSharedProbeStage(
                        controller, witness, output, runId, "apv-cool", summary);
                    RecordMovingApvColor(apvWarm, apvCool, summary);
                    witness.transform.localPosition = originalWitnessLocalPosition;

                    PrepareProbePipeline(ProductPipelinePath);
                    WarmUpProbeCamera(controller, witness, output,
                        "legacy-a1-warmup", false, null);
                    SharedProbeCapture legacyA1 = CaptureSharedProbeStage(
                        controller, witness, output, runId, "legacy-a1", summary);

                    RequireStableCapture(legacyA0.Standard, legacyA1.Standard,
                        output, runId, "legacy-return-standard", summary);
                    RequireStableCapture(legacyA0.Radial, legacyA1.Radial,
                        output, runId, "legacy-return-radial", summary);
                    RecordInformationalComparison(legacyA0.Standard,
                        apvOrigin.Standard, output, runId,
                        "legacy-vs-apv-standard", summary);
                    RecordInformationalComparison(legacyA0.Radial,
                        apvOrigin.Radial, output, runId,
                        "legacy-vs-apv-radial", summary);

                    PrepareProbePipeline(ApvPipelinePath);
                    Vector3 previousWorldPosition = displayRoot.position;
                    displayRoot.localPosition = originalLocalPosition +
                        new Vector3(74f, 364f, -2419f);
                    Vector3 shiftedOffset = RefreshAndValidateApvSpace(space);
                    Vector3 actualWorldMovement =
                        displayRoot.position - previousWorldPosition;
                    if ((shiftedOffset - originOffset - actualWorldMovement)
                        .sqrMagnitude > 1.0e-4f)
                    {
                        throw new InvalidOperationException(
                            "APV worldOffset did not follow the display Root translation.");
                    }

                    summary.AppendLine("shiftedWorldOffset=" +
                        shiftedOffset.ToString("R"));
                    WarmUpProbeCamera(controller, witness, output,
                        "apv-shifted-warmup", true, bakingSet);
                    SharedProbeCapture apvShifted = CaptureSharedProbeStage(
                        controller, witness, output, runId, "apv-shifted", summary);
                    RequireStableCapture(apvOrigin.Standard,
                        apvShifted.Standard, output, runId,
                        "apv-translation-standard", summary);
                    RequireStableCapture(apvOrigin.Radial,
                        apvShifted.Radial, output, runId,
                        "apv-translation-radial", summary);

                    successResult = $"Shared probe comparison passed; runId={runId}; " +
                        $"output={output}; legacyProbes={legacyProbeCount}; " +
                        $"APV offset={shiftedOffset:R}";
                }
                catch (Exception exception)
                {
                    summary.AppendLine("result=failed");
                    summary.AppendLine("failure=" + exception);
                    File.WriteAllText(Path.Combine(output, "summary.txt"),
                        summary.ToString(), Encoding.UTF8);
                    throw;
                }
            }
            finally
            {
                try
                {
                    if (displayRoot != null)
                    {
                        displayRoot.localPosition = originalLocalPosition;
                        if (space != null)
                            space.TryRefreshNow(out _);
                    }
                    if (witness != null && savedWitnessState)
                    {
                        witness.transform.localPosition = originalWitnessLocalPosition;
                        witness.sharedMaterial = originalWitnessMaterial;
                        witness.gameObject.SetActive(originalWitnessActive);
                    }
                    if (scene.IsValid() && scene.isLoaded && scene.isDirty)
                        ClearSharedProbeSceneDirtiness(scene);
                }
                finally
                {
                    try
                    {
                        RadialSceneBatchRendererService.SetMode(previousBackend);
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        if (previousSetup.Length > 0)
                            EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                    }
                    finally
                    {
                        QualitySettings.renderPipeline =
                            !string.IsNullOrEmpty(previousPipelinePath)
                                ? AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                                    previousPipelinePath)
                                : previousPipeline != null ? previousPipeline : null;
                    }
                }
            }

            if (successResult == null)
                throw new InvalidOperationException(
                    "Shared probe comparison ended without a result.");
            summary.AppendLine("result=passed");
            File.WriteAllText(Path.Combine(output, "summary.txt"),
                summary.ToString(), Encoding.UTF8);
            return successResult;
        }

        private static void ValidateProbeSystem(
            UniversalRenderPipelineAsset pipeline,
            LightProbeSystem expected,
            string path)
        {
            if (pipeline == null)
                throw new FileNotFoundException("URP pipeline is missing.", path);
            SerializedProperty setting = new SerializedObject(pipeline)
                .FindProperty("m_LightProbeSystem");
            if (setting == null || setting.intValue != (int)expected)
            {
                throw new InvalidOperationException(
                    $"Unexpected URP Light Probe system in {path}; " +
                    $"expected={expected}, actual={setting?.intValue.ToString() ?? "missing"}.");
            }
        }

        private static void PrepareProbePipeline(string assetPath)
        {
            UniversalRenderPipelineAsset pipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (pipeline == null)
                throw new FileNotFoundException(
                    "The requested URP probe pipeline asset is unavailable.", assetPath);
            QualitySettings.renderPipeline = pipeline;
            MethodInfo prepare = typeof(RenderPipelineManager).GetMethod(
                "TryPrepareRenderPipeline",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(RenderPipelineAsset) },
                null);
            if (prepare == null || prepare.ReturnType != typeof(bool) ||
                prepare.GetParameters().Length != 1)
            {
                throw new MissingMethodException(
                    "Expected Unity 6000.6 RenderPipelineManager.TryPrepareRenderPipeline(RenderPipelineAsset).");
            }
            if (!(bool)prepare.Invoke(null, new object[] { pipeline }) ||
                GraphicsSettings.currentRenderPipeline != pipeline ||
                RenderPipelineManager.currentPipeline is not UniversalRenderPipeline)
            {
                throw new InvalidOperationException(
                    "The requested URP probe pipeline did not initialize: " + assetPath);
            }
        }

        private static void ValidateSceneApvCells(
            Scene scene,
            ProbeVolumeBakingSet bakingSet)
        {
            string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
            ProbeVolumePerSceneData[] perScene = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<
                    ProbeVolumePerSceneData>(true)).ToArray();
            if (string.IsNullOrEmpty(sceneGuid) ||
                perScene.Length != 1 ||
                perScene[0].bakingSet != bakingSet ||
                !bakingSet.sceneGUIDs.Contains(sceneGuid))
            {
                throw new InvalidOperationException(
                    "The APV Baking Set is not bound to this saved Scene.");
            }

            SerializedProperty dataGuid = new SerializedObject(perScene[0])
                .FindProperty("sceneGUID");
            SerializedProperty sceneCells = new SerializedObject(bakingSet)
                .FindProperty("m_SerializedPerSceneCellList");
            bool foundCells = false;
            if (sceneCells != null)
            {
                for (int index = 0; index < sceneCells.arraySize; index++)
                {
                    SerializedProperty entry = sceneCells.GetArrayElementAtIndex(index);
                    if (entry.FindPropertyRelative("sceneGUID")?.stringValue ==
                            sceneGuid &&
                        entry.FindPropertyRelative("cellList")?.arraySize > 0)
                    {
                        foundCells = true;
                        break;
                    }
                }
            }
            if (dataGuid == null || dataGuid.stringValue != sceneGuid ||
                !foundCells)
            {
                throw new InvalidOperationException(
                    "The current Scene has no saved APV cell index list; rebake APV.");
            }
        }

        private static void ValidateLegacyProbePositions(
            LightProbeGroup group,
            Vector3[] bakedPositions)
        {
            Vector3[] authored = group.probePositions;
            if (authored == null || authored.Length == 0 ||
                bakedPositions == null || bakedPositions.Length == 0)
            {
                throw new InvalidOperationException(
                    "The shared Light Probe Group or its baked positions are empty.");
            }
            foreach (Vector3 localPosition in authored)
            {
                Vector3 expected = group.transform.TransformPoint(localPosition);
                if (!bakedPositions.Any(position =>
                        (position - expected).sqrMagnitude < 1.0e-4f))
                {
                    throw new InvalidOperationException(
                        "Saved Legacy Light Probe positions do not match the shared Scene.");
                }
            }
        }

        private static Vector3 RefreshAndValidateApvSpace(
            OmniAdaptiveProbeVolumeSpace space)
        {
            if (!space.TryEvaluate(out Vector3 offset, out string reason) ||
                !space.TryRefreshNow(out reason) || !space.IsApplied ||
                (space.CurrentWorldOffset - offset).sqrMagnitude > 1.0e-6f)
            {
                throw new InvalidOperationException(
                    "APV worldOffset contract failed: " + reason);
            }
            return offset;
        }

        private static void WarmUpProbeCamera(
            LightingVerificationController controller,
            Renderer witness,
            string output,
            string stem,
            bool requireApvCells,
            ProbeVolumeBakingSet expectedBakingSet)
        {
            controller.SelectOmni(false);
            bool observedCameraStack = false;
            bool observedOverride = false;
            Vector3 observedOffset = default;
            void ObserveEndCamera(
                ScriptableRenderContext context,
                Camera renderedCamera)
            {
                if (renderedCamera != controller.StandardCaptureCamera)
                    return;
                ProbeVolumesOptions options = VolumeManager.instance.stack?
                    .GetComponent<ProbeVolumesOptions>();
                observedCameraStack = options != null;
                if (options != null)
                {
                    observedOverride = options.worldOffset.overrideState;
                    observedOffset = options.worldOffset.value;
                }
            }

            RenderPipelineManager.endCameraRendering += ObserveEndCamera;
            try
            {
                using (LightingVerificationCaptureService.CaptureHdr(
                           controller.StandardCaptureCamera, witness, output,
                           stem, 64, 64,
                           requireInputBuffers: false,
                           captureRendererMask: false))
                {
                }
            }
            finally
            {
                RenderPipelineManager.endCameraRendering -= ObserveEndCamera;
            }
            ProbeReferenceVolume.instance.PerformPendingOperations();
            if (requireApvCells &&
                !ProbeReferenceVolume.instance.DataHasBeenLoaded())
            {
                throw new InvalidOperationException(
                    "APV did not load any probe cells for " + stem + ".");
            }
            if (requireApvCells)
            {
                if (ProbeReferenceVolume.instance.currentBakingSet !=
                    expectedBakingSet)
                    throw new InvalidOperationException(
                        "The rendered APV camera did not select the expected Baking Set.");
                OmniAdaptiveProbeVolumeSpace space = witness.GetComponentInParent<
                    OmniAdaptiveProbeVolumeSpace>();
                if (!observedCameraStack || space == null ||
                    !observedOverride ||
                    (observedOffset - space.CurrentWorldOffset)
                        .sqrMagnitude > 1.0e-6f)
                    throw new InvalidOperationException(
                        "The rendered APV camera did not receive the expected worldOffset: " +
                        $"stack={observedCameraStack}, " +
                        $"override={observedOverride}, " +
                        $"actual={observedOffset}, " +
                        $"expected={space?.CurrentWorldOffset}.");
            }
        }

        private static SharedProbeCapture CaptureSharedProbeStage(
            LightingVerificationController controller,
            Renderer witness,
            string output,
            string runId,
            string stem,
            StringBuilder summary)
        {
            controller.SelectOmni(false);
            LightingVerificationCaptureService.Capture standard =
                LightingVerificationCaptureService.CaptureHdr(
                    controller.StandardCaptureCamera, witness, output,
                    stem + "-standard", SharedProbeCaptureWidth,
                    SharedProbeCaptureHeight);
            RequireDrawnWitness(standard, stem + "-standard");

            controller.SelectOmni(true);
            LightingVerificationCaptureService.Capture radial =
                LightingVerificationCaptureService.CaptureHdr(
                    controller.CaptureCamera, witness, output,
                    stem + "-radial", SharedProbeCaptureWidth,
                    SharedProbeCaptureHeight);
            RequireDrawnWitness(radial, stem + "-radial");

            controller.SelectOmni(false);
            LightingVerificationCaptureService.Capture standardAgain =
                LightingVerificationCaptureService.CaptureHdr(
                    controller.StandardCaptureCamera, witness, output,
                    stem + "-standard-after-radial", SharedProbeCaptureWidth,
                    SharedProbeCaptureHeight);
            RequireDrawnWitness(standardAgain, stem + "-standard-after-radial");
            RequireStableCapture(standard, standardAgain, output,
                runId, stem + "-camera-return", summary);

            LightingVerificationMetrics parity =
                LightingVerificationCaptureService.ComparePhysicalSurface(
                    standard, controller.StandardCaptureCamera,
                    radial, controller.CaptureCamera, witness,
                    runId, LightingVerificationFeature.AdaptiveProbeVolumes,
                    stem + "-standard-vs-radial", controller.OctaveStep);
            LightingVerificationCaptureService.WriteMetrics(
                parity, output, stem + "-standard-vs-radial");
            LightingVerificationInputMetrics inputs =
                LightingVerificationCaptureService.ComparePhysicalInputs(
                    standard, controller.StandardCaptureCamera,
                    radial, controller.CaptureCamera, witness,
                    runId, LightingVerificationFeature.AdaptiveProbeVolumes,
                    stem + "-standard-vs-radial");
            LightingVerificationCaptureService.WriteInputMetrics(
                inputs, output, stem + "-standard-vs-radial");
            summary.AppendLine($"{stem}.parityPixels={parity.measuredPixelCount}; " +
                $"ratio={parity.meanLuminanceRatio:R}; " +
                $"p95={parity.normalizedRgbErrorP95:R}; " +
                $"depthSamples={inputs.measuredDepthSampleCount}; " +
                $"normalSamples={inputs.measuredNormalSampleCount}; " +
                $"passed={parity.passed}; parityIsInformational=true");
            if (inputs.measuredDepthSampleCount <= 0 ||
                inputs.measuredNormalSampleCount <= 0)
            {
                throw new InvalidOperationException(
                    "The shared probe witness lacked physical Depth/Normal samples: " +
                    stem);
            }

            return new SharedProbeCapture
            {
                Standard = standard,
                Radial = radial
            };
        }

        private static void RequireDrawnWitness(
            LightingVerificationCaptureService.Capture capture,
            string stem)
        {
            int pixelCount = checked(capture.Width * capture.Height);
            if (capture.Pixels.Length != pixelCount ||
                capture.Mask.Length != pixelCount ||
                capture.DepthPixels.Length != pixelCount ||
                capture.NormalPixels.Length != pixelCount)
            {
                throw new InvalidOperationException(
                    "HDR, ID, Depth or Normal input is missing: " + stem);
            }

            int drawnCount = 0;
            for (int index = 0; index < pixelCount; index++)
            {
                if (!capture.Mask[index])
                    continue;
                Color color = capture.Pixels[index];
                Color depth = capture.DepthPixels[index];
                Color normal = capture.NormalPixels[index];
                if (!float.IsFinite(color.r) || !float.IsFinite(color.g) ||
                    !float.IsFinite(color.b) || !float.IsFinite(depth.r) ||
                    !float.IsFinite(depth.g) || depth.r <= 0f ||
                    !float.IsFinite(normal.r) || !float.IsFinite(normal.g) ||
                    !float.IsFinite(normal.b))
                {
                    throw new InvalidOperationException(
                        "The rendered witness has non-finite or missing inputs: " + stem);
                }
                drawnCount++;
            }
            if (drawnCount < 12)
            {
                throw new InvalidOperationException(
                    "The witness GPU ID mask does not prove a rendered sphere: " +
                    stem + "; pixels=" + drawnCount);
            }
        }

        private static void RecordMovingApvColor(
            SharedProbeCapture warm, SharedProbeCapture cool,
            StringBuilder summary)
        {
            Vector3 warmStandard = MeanGpuWitnessColor(warm.Standard);
            Vector3 coolStandard = MeanGpuWitnessColor(cool.Standard);
            Vector3 warmRadial = MeanGpuWitnessColor(warm.Radial);
            Vector3 coolRadial = MeanGpuWitnessColor(cool.Radial);
            float standardChange = (warmStandard.x - warmStandard.z) -
                (coolStandard.x - coolStandard.z);
            float radialChange = (warmRadial.x - warmRadial.z) -
                (coolRadial.x - coolRadial.z);
            summary.AppendLine($"apvMotion.standardWarmRgb={warmStandard:R}; " +
                $"standardCoolRgb={coolStandard:R}; warmToCoolChroma={standardChange:R}");
            summary.AppendLine($"apvMotion.radialWarmRgb={warmRadial:R}; " +
                $"radialCoolRgb={coolRadial:R}; warmToCoolChroma={radialChange:R}");
            if (!float.IsFinite(standardChange) || !float.IsFinite(radialChange) ||
                standardChange <= 0.01f || radialChange <= 0.01f)
            {
                throw new InvalidOperationException(
                    "The moving APV witness did not visibly change from warm to cool " +
                    "indirect light in both Standard and Radial renders.");
            }
            summary.AppendLine("apvMotion.indirectLightVariation=PASS");
        }

        private static Vector3 MeanGpuWitnessColor(
            LightingVerificationCaptureService.Capture capture)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int index = 0; index < capture.Pixels.Length; index++)
            {
                if (!capture.Mask[index]) continue;
                Color pixel = capture.Pixels[index];
                if (!float.IsFinite(pixel.r) || !float.IsFinite(pixel.g) ||
                    !float.IsFinite(pixel.b))
                    throw new InvalidOperationException("APV witness color is non-finite.");
                sum += new Vector3(pixel.r, pixel.g, pixel.b);
                count++;
            }
            if (count < 12)
                throw new InvalidOperationException("APV witness GPU mask is empty.");
            return sum / count;
        }

        private static void RequireStableCapture(
            LightingVerificationCaptureService.Capture reference,
            LightingVerificationCaptureService.Capture candidate,
            string output,
            string runId,
            string stem,
            StringBuilder summary)
        {
            LightingVerificationMetrics metrics =
                LightingVerificationCaptureService.Compare(
                    reference, candidate, runId,
                    LightingVerificationFeature.AdaptiveProbeVolumes,
                    stem, LightingVerificationController.ProductOctaveStep);
            LightingVerificationCaptureService.WriteMetrics(
                metrics, output, stem);
            summary.AppendLine($"{stem}.pixels={metrics.measuredPixelCount}; " +
                $"ratio={metrics.meanLuminanceRatio:R}; " +
                $"p95={metrics.normalizedRgbErrorP95:R}; " +
                $"passed={metrics.passed}");
            if (!metrics.passed)
            {
                throw new InvalidOperationException(
                    "Probe or camera state leaked across captures: " +
                    stem + "; " + metrics.failureReason);
            }
        }

        private static void RecordInformationalComparison(
            LightingVerificationCaptureService.Capture legacy,
            LightingVerificationCaptureService.Capture apv,
            string output,
            string runId,
            string stem,
            StringBuilder summary)
        {
            LightingVerificationMetrics metrics =
                LightingVerificationCaptureService.Compare(
                    legacy, apv, runId,
                    LightingVerificationFeature.AdaptiveProbeVolumes,
                    stem, LightingVerificationController.ProductOctaveStep);
            LightingVerificationCaptureService.WriteMetrics(
                metrics, output, stem);
            summary.AppendLine($"{stem}.pixels={metrics.measuredPixelCount}; " +
                $"ratio={metrics.meanLuminanceRatio:R}; " +
                $"p95={metrics.normalizedRgbErrorP95:R}; " +
                "parityIsInformational=true");
        }

        private static void ClearSharedProbeSceneDirtiness(Scene scene)
        {
            MethodInfo clear = typeof(EditorSceneManager).GetMethod(
                "ClearSceneDirtiness",
                BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic);
            if (clear == null)
            {
                throw new MissingMethodException(
                    typeof(EditorSceneManager).FullName,
                    "ClearSceneDirtiness");
            }
            clear.Invoke(null, new object[] { scene });
        }
    }
}
