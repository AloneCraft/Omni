using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Omni.BatchRendering;
using Omni.Verification;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Capture = Omni.Verification.LightingVerificationCaptureService.Capture;

/// <summary>Terminal実Game Cameraの床入力を本番Lit/BRG経路で分離し、OctaveStepとの依存を測ります。</summary>
internal static class TerminalDecalInputCapture
{
    private const int Width = 900;
    private const int Height = 1000;
    private const int RampSize = 512;
    private const float ControlShift = 1f / 32f;
    private const float RampUvTolerance = 1f / RampSize;

    [Serializable]
    private sealed class UvStage
    {
        public string name;
        public string status;
        public string reason;
        public string[] materials;
        public int signalPixels;
        public int eligiblePixels;
        public float observedURange;
        public float observedVRange;
        public float toleranceInUv = RampUvTolerance;
        public float toleranceInRampTexels = 1f;
        public float positiveShiftInUv = ControlShift;
        public Difference[] normalizedUvComparisons;
    }

    [Serializable]
    private sealed class Difference
    {
        public string name;
        public int samples;
        public int changed;
        public double mean;
        public float p99;
        public float maximum;
        public float minRed;
        public float maxRed;
        public float minGreen;
        public float maxGreen;
    }

    [Serializable]
    private sealed class FloorMaskDiagnostics
    {
        public string note = "Raw ID and DepthOnly were drawn with the captured camera packet. Statistics are diagnostic only; the mask still requires 1e-5 agreement and 2px erosion. sameY/flippedY compare texture readback rows, not screen coordinates.";
        public int idAll;
        public int idBottom;
        public int depthWrittenAll;
        public int depthWrittenBottom;
        public int idAndDepthBottom;
        public int erodedIdBottom;
        public int finalMask;
        public string cameraId;
        public string frameRevision;
        public float radialScale;
        public string viewMatrix;
        public string gpuProjectionMatrix;
        public int pickingDraws;
        public FloorDrawState[] floorDraws;
        public DepthErrors sameY;
        public DepthErrors flippedY;
        public DepthErrors cameraHalfRounded;
    }

    [Serializable]
    private sealed class FloorDrawState
    {
        public string renderer;
        public string shader;
        public int subMesh;
        public int pass;
        public bool forceRenderingOff;
        public bool warpExcluded;
        public float sourceUseRadialTransform;
    }

    [Serializable]
    private sealed class DepthErrors
    {
        public int samples;
        public int match1e5;
        public int match5e4;
        public double mean;
        public float p50;
        public float p95;
        public float p99;
        public float maximum;
    }

    [Serializable]
    private sealed class Report
    {
        public string camera;
        public string position;
        public string rotation;
        public string note = "Pixels are linear HDR, bottom-left origin. Floor mask is depth-tested ScenePicking, eroded 2px. UV ramps use the actual material shader, not a replacement shader.";
        public int brgResidents;
        public int maskPixels;
        public string[] floorRenderers;
        public string[] meshDecalRenderers;
        public string[] skippedPicking;
        public string[] projectorMaterials;
        public Difference[] comparisons;
        public UvStage[] uvStages;
        public string acceptance = "diagnostic-not-passed";
        public string acceptanceNote = "Input isolation is not final Terminal acceptance. One 512px-ramp texel is a diagnostic precision bound, not permission for visible pattern drift. Review actual-material captures and residuals.";
    }

    private sealed class MaterialBackup : IDisposable
    {
        public readonly Material Material;
        private readonly Material copy;
        private readonly bool dirty;
        public MaterialBackup(Material material)
        {
            Material = material;
            dirty = EditorUtility.IsDirty(material);
            copy = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
        }
        public void Restore()
        {
            if (Material == null) return;
            Material.CopyPropertiesFromMaterial(copy);
            if (!dirty) EditorUtility.ClearDirty(Material);
        }
        public void Dispose()
        {
            try { Restore(); }
            finally { UnityEngine.Object.DestroyImmediate(copy); }
        }
    }

    [Serializable]
    private sealed class DecompositionReport
    {
        public bool finalAccepted, restored;
        public string status = "phenomenon-diagnostic-only";
        public string note = "Layer-isolation experiment: Renderer.enabled is preserved for every renderer. Floor/ring keep their original layer when visible; other renderer GameObjects move to an unused layer excluded from camera.cullingMask. The original three stages do not edit materials, lights or post-processing. Non-visible renderers may still cast shadows; their changed Unity layer can change shadow/light filtering, so this is camera-visibility decomposition, not lighting-equivalent to disabling renderers. RGB differences are symptoms, not proof of UV drift. The fixed mask is real floor-only camera depth (bottom 41%, eroded 2px); no independent ID/DepthOnly draw is issued. Invisible inputs are unverified, never a pass.";
        public string reason, camera, position, rotation, floor, meshRing, selectedProjector;
        public bool postProcessing;
        public int floorMaskPixels, originalRendererCount, originalProjectorCount, originallyEnabledProjectors;
        public int projectorCandidates, unprobedProjectors;
        public string[] floorMaterials, meshRingMaterials, restorationErrors;
        public string floorSelectionBasis = "Choose the unique maximum bottom-41-percent, 2px-eroded coverage matching the original full-scene raw camera depth within 1e-5. Isolated coverage alone cannot identify the foreground floor. At least 10000 matching pixels are required.";
        public string floorSelectionBaselineImage;
        public int maximumFloorProbes = 32, selectedFloorDepthMatchedPixels;
        public List<DecompositionFloorCandidate> floorCandidates = new();
        public int hiddenLayer, originalCameraMask, isolatedCameraMask;
        public DecompositionBrgState originalBrg, restoredBrg;
        public string projectorControlImage;
        public int projectorControlDepthMissing;
        public Difference projectorControlAgainstInitialFloor;
        public List<DecompositionFrameState> frames = new();
        public List<DecompositionStageReport> stages = new();
        public List<DecompositionProbeReport> projectorProbes = new();
        public string shadowControlStatus = "not-started";
        public string shadowControlNote = "After the original three stages, all Projectors stay off and only scene Light.shadows changes: None then original modes, each at .01/1/.01 in one backend generation. Materials, light intensities and post-processing are unchanged. Baked shadows are not removed. Captures remain diagnostic, never final acceptance.";
        public string[] shadowLightPaths, originalLightShadowModes;
        public bool[] originalLightDirty;
        public int originallyActiveShadowLights, shadowControlGeneration;
        public Difference[] shadowContributionAgainstNone;
    }

    [Serializable]
    private sealed class DecompositionFrameState
    {
        public string image, meshRingRoute, floor;
        public string lightShadowMode;
        public bool floorEnabled, floorSuppressed, meshRingEnabled, meshRingSuppressed;
        public float octaveStep;
        public int backendGenerationBefore, backendGenerationAfter;
        public int cameraMask, floorLayer, meshRingLayer, rawDepthPixels;
        public bool meshRingCameraVisible;
        public DecompositionBrgState brgBefore, brgAfter;
    }

    [Serializable]
    private sealed class DecompositionBrgState
    {
        public string note = "Camera-specific CPU culling diagnostics are before Unity layer filtering; visibleCount includes reserved sentinel slots and is not proof of rasterized floor pixels. No GPU GetData is used.";
        public int generation, residents, sequence, visibleCount, commandCount;
        public bool cameraCullingAvailable, floorKnown, floorEnabled;
        public string cameraViewKey, floorPath, floorHandle, cameraPackets, drawCommands;
    }

    [Serializable]
    private sealed class DecompositionStageReport
    {
        public string name, status;
        // S 相当の値。写像の S は 1 に固定なので、View Scale M = 1/値 として与えます（曲がり始めの論理距離が同じ）。
        public float[] octaveSteps = { .01f, 1f, .01f };
        public string[] images;
        public int[] depthCoverageMissing;
        public int[] backendGenerationsBefore, backendGenerationsAfter;
        public bool backendGenerationStable;
        public string contributionNote = "Cross-stage floor differences are auxiliary diagnostics and cross a backend rebuild; symptom onset is judged only from each stage's own fixed-generation OctaveStep series.";
        public Difference octaveDifference, returnDifference;
        public Difference[] contributionAgainstFloor;
    }

    [Serializable]
    private sealed class DecompositionProbeReport
    {
        public string projector, material, status, image;
        public float cameraDistance;
        public int depthCoverageMissing;
        public bool sameGenerationAsFloorControl;
        public Difference contribution;
    }

    [Serializable]
    private sealed class DecompositionFloorCandidate
    {
        public string note = "Raw-depth G; bounds are inclusive minX/minY/maxX/maxY in bottom-left pixel coordinates, [-1,-1,-1,-1] if empty. Unverified/not-probed entries have no measured coverage; zero is not a successful observation.";
        public string path, status, image;
        public string[] materials;
        public int originalLayer, rawDepthPixels, bottomRawDepthPixels, isolatedInteriorPixels, fullSceneDepthMatchedPixels;
        public int[] rawDepthBounds;
        public bool selected;
    }

    /// <summary>元材質の床、床+MeshRing、床+寄与するProjector一個を同じ実カメラで分解撮影します。</summary>
    internal static string RunSceneDecomposition()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying || scene.path != "Assets/Scenes/Terminal/TerminalScene.unity" ||
            SceneManager.sceneCount != 1 || scene.isDirty ||
            !StageUtility.GetCurrentStageHandle().Equals(StageUtility.GetMainStageHandle()))
            throw new InvalidOperationException("Scene decomposition requires only a clean TerminalScene loaded in the Main Stage, in Edit Mode.");
        RequireBrg();
        Camera camera = Camera.main;
        if (camera == null || !camera.enabled || camera.gameObject.scene != scene ||
            !camera.TryGetComponent(out Omni.RadialCamera radial))
            throw new InvalidOperationException("The actual enabled Terminal MainCamera with RadialCamera is required.");
        var cameraData = camera.GetUniversalAdditionalCameraData();
        var debug = UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings;
        if (debug.materialDebugMode != DebugMaterialMode.None)
            throw new InvalidOperationException("Original-material decomposition requires Material Debug None; it will not change the current debug setting.");
        Renderer[] renderers = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
        MeshRenderer[] floorCandidates = renderers.OfType<MeshRenderer>().Where(renderer => renderer.enabled &&
            renderer.gameObject.activeInHierarchy && renderer.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 &&
            renderer.sharedMaterials.Any(material => material != null && material.HasProperty("_BaseMap") && !IsTransparent(material)))
            .OrderBy(renderer => DecompositionPath(renderer.transform), StringComparer.Ordinal).ToArray();
        if (floorCandidates.Length == 0)
            throw new InvalidOperationException("No active opaque BaseMap Floor-named candidates exist in Terminal.");
        MeshRenderer floor = floorCandidates[0]; // Provisional capture target only; actual selection is measured below.
        MeshRenderer[] rings = renderers.OfType<MeshRenderer>().Where(renderer =>
            renderer.name == "MeshDecal_Floor Center Ring" && renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
        if (rings.Length != 1)
            throw new InvalidOperationException("Exactly one active enabled MeshDecal_Floor Center Ring is required; found " + rings.Length +
                ": " + string.Join(", ", rings.Select(renderer => DecompositionPath(renderer.transform))));
        MeshRenderer ring = rings[0];
        var clearDirty = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (clearDirty == null) throw new InvalidOperationException("Scene dirty restoration API unavailable.");
        bool[] rendererEnabled = renderers.Select(renderer => renderer.enabled).ToArray();
        GameObject[] rendererObjects = renderers.Select(renderer => renderer.gameObject).Distinct().ToArray();
        var originalLayers = rendererObjects.ToDictionary(gameObject => gameObject, gameObject => gameObject.layer);
        int originalCameraMask = camera.cullingMask;
        int originalResidents = RadialSceneBatchRendererService.ResidentInstanceCount;
        int[] usedLayers = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Select(transform => transform.gameObject.layer).Distinct().ToArray();
        int hiddenLayer = Enumerable.Range(8, 24).Reverse().Where(layer => !usedLayers.Contains(layer)).DefaultIfEmpty(-1).First();
        if (hiddenLayer < 0 || (originalCameraMask & (1 << ring.gameObject.layer)) == 0)
            throw new InvalidOperationException("Layer isolation requires an unused user layer and originally camera-visible floor/ring layers.");
        if (rendererObjects.Any(gameObject => gameObject.GetComponent<Camera>() != null || gameObject.GetComponent<Light>() != null ||
                gameObject.GetComponent<Volume>() != null || gameObject.GetComponent<DecalProjector>() != null) ||
            ring.gameObject.GetComponents<Renderer>().Length != 1)
            throw new InvalidOperationException("Renderer GameObjects share layer-sensitive components or multiple target renderers; layer isolation would change unrelated input paths.");
        int isolatedCameraMask = originalCameraMask & ~(1 << hiddenLayer);
        bool includeRingInCamera = false;
        DecalProjector[] projectors = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)).ToArray();
        bool[] projectorEnabled = projectors.Select(projector => projector.enabled).ToArray();
        Light[] lights = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>(true)).ToArray();
        LightShadows[] lightShadows = lights.Select(light => light.shadows).ToArray();
        bool[] lightDirty = lights.Select(EditorUtility.IsDirty).ToArray();
        bool shadowControlActive = false, shadowControlNone = false;
        string lightShadowMode = "original-three-stages";
        DecalProjector[] candidates = projectors.Where(projector => projector.enabled && projector.gameObject.activeInHierarchy && projector.material != null)
            .OrderBy(projector => (projector.transform.position - camera.transform.position).sqrMagnitude).ToArray();
        Omni.Logical.ScalarField originalStep = radial.nearClip;
        Vector3 originalPosition = camera.transform.position;
        Quaternion originalRotation = camera.transform.rotation;
        bool originalPostProcessing = cameraData.renderPostProcessing;
        string directory = Path.GetFullPath(Path.Combine("TestResults", "TerminalForegroundDecomposition",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)));
        Directory.CreateDirectory(directory);
        var report = new DecompositionReport
        {
            camera = DecompositionPath(camera.transform), position = originalPosition.ToString("R"), rotation = originalRotation.ToString("R"),
            floor = "<unselected>", meshRing = DecompositionPath(ring.transform),
            floorMaterials = Array.Empty<string>(),
            meshRingMaterials = ring.sharedMaterials.Select(material => material == null ? "<null>" : DescribeCalibrationMaterial(material)).ToArray(),
            postProcessing = originalPostProcessing, originalRendererCount = renderers.Length, originalProjectorCount = projectors.Length,
            originallyEnabledProjectors = projectorEnabled.Count(value => value), projectorCandidates = candidates.Length,
            unprobedProjectors = candidates.Length
        };
        report.shadowLightPaths = lights.Select(light => DecompositionPath(light.transform)).ToArray();
        report.originalLightShadowModes = lightShadows.Select(mode => mode.ToString()).ToArray();
        report.originalLightDirty = lightDirty;
        report.originallyActiveShadowLights = lights.Count(light => light.isActiveAndEnabled && light.shadows != LightShadows.None);
        report.hiddenLayer = hiddenLayer;
        report.originalCameraMask = originalCameraMask;
        report.isolatedCameraMask = isolatedCameraMask;
        report.originalBrg = ReadDecompositionBrgState(camera, floor);
        foreach (MeshRenderer candidate in floorCandidates)
        {
            string status = candidate.sharedMaterials.Any(material => material == null || IsTransparent(material))
                ? "unverified-mixed-or-null-materials" : candidate.gameObject.GetComponents<Renderer>().Length != 1
                ? "unverified-shared-renderer-gameobject" : (originalCameraMask & (1 << candidate.gameObject.layer)) == 0
                ? "unverified-originally-camera-masked" : !candidate.forceRenderingOff
                ? "unverified-not-brg-owned" : "not-probed";
            report.floorCandidates.Add(new DecompositionFloorCandidate
            {
                path = DecompositionPath(candidate.transform), originalLayer = candidate.gameObject.layer, status = status,
                materials = candidate.sharedMaterials.Select(material => material == null ? "<null>" : DescribeCalibrationMaterial(material)).ToArray()
            });
        }
        var ownedCaptures = new List<Capture>();
        var frameStates = new Dictionary<Capture, DecompositionFrameState>();
        Capture reference = null;
        try
        {
            if (report.floorCandidates.Count(candidate => candidate.status == "not-probed") > report.maximumFloorProbes)
            {
                report.reason = "Floor inventory exceeds the bounded 32-probe budget; no incomplete search is accepted as foreground selection.";
                return "Terminal foreground selection unavailable: " + directory;
            }
            radial.SetViewScale(1f / (.01f));
            const string baselineStem = "00-original-full-scene";
            int baselineGeneration = RadialSceneBatchRendererService.BackendGeneration;
            Capture fullScene = LightingVerificationCaptureService.CaptureHdr(camera, floor, directory, baselineStem,
                Width, Height, requireInputBuffers: true, captureRendererMask: false, previewDisplayColor: true);
            ownedCaptures.Add(fullScene);
            if (!fullScene.RadialActive || Mathf.Abs(fullScene.RadialGpuFrame.Log2ViewScale - Mathf.Log(1f / .01f, 2f)) > 1e-3f ||
                baselineGeneration != RadialSceneBatchRendererService.BackendGeneration)
                throw new InvalidOperationException("Full-scene selection baseline has inconsistent Radial state or backend generation.");
            reference = fullScene;
            report.floorSelectionBaselineImage = baselineStem + ".png";
            int bestIndex = -1, bestCoverage = 0;
            bool tiedBest = false;
            for (int index = 0; index < floorCandidates.Length; index++)
            {
                DecompositionFloorCandidate item = report.floorCandidates[index];
                if (item.status != "not-probed") continue;
                floor = floorCandidates[index];
                SetStage(false);
                string stem = "00-floor-candidate-" + index.ToString("D2", CultureInfo.InvariantCulture);
                item.status = "capturing";
                item.image = stem + ".png";
                Capture probe = Take(stem, .01f);
                try
                {
                    MeasureForegroundFloorCandidate(item, probe, fullScene);
                    bool stable = frameStates[probe].backendGenerationBefore == frameStates[probe].backendGenerationAfter;
                    item.status = !stable ? "unverified-generation-changed" : item.fullSceneDepthMatchedPixels >= 10000
                        ? "measured-foreground-candidate" : "measured-insufficient-foreground-coverage";
                    if (!stable || item.fullSceneDepthMatchedPixels < 10000) continue;
                    if (item.fullSceneDepthMatchedPixels > bestCoverage)
                    {
                        bestIndex = index; bestCoverage = item.fullSceneDepthMatchedPixels; tiedBest = false;
                    }
                    else if (item.fullSceneDepthMatchedPixels == bestCoverage) tiedBest = true;
                }
                finally { frameStates.Remove(probe); probe.Dispose(); }
            }
            if (bestIndex < 0 || tiedBest)
            {
                report.reason = bestIndex < 0 ? "No candidate covers 10000 depth-matched foreground interior pixels; foreground floor remains unverified."
                    : "Multiple floor candidates tie for maximum depth-matched foreground coverage; selection is ambiguous.";
                return "Terminal foreground selection unavailable: " + directory;
            }
            floor = floorCandidates[bestIndex];
            report.floorCandidates[bestIndex].selected = true;
            report.floor = DecompositionPath(floor.transform);
            report.floorMaterials = floor.sharedMaterials.Select(DescribeCalibrationMaterial).ToArray();
            report.selectedFloorDepthMatchedPixels = bestCoverage;
            SetStage(false);
            Capture[] floorFrames = TakeStage("01-floor-only");
            bool[] mask = CreateDecompositionFloorMask(floorFrames[0], directory);
            report.floorMaskPixels = mask.Count(value => value);
            if (report.floorMaskPixels < 10000)
            {
                report.reason = "Real floor-only depth has fewer than 10000 interior pixels; background agreement is not accepted.";
                return "Terminal decomposition unavailable: " + directory;
            }
            RecordStage("01-floor-only", floorFrames, null, mask);
            SetStage(true);
            Capture[] ringFrames = TakeStage("02-floor-plus-mesh-ring");
            RecordStage("02-floor-plus-mesh-ring", ringFrames, floorFrames, mask);
            SetStage(false);
            // Compare projector contribution within this backend generation, not against a pre-rebuild floor.
            // A generation-dependent floor change must not be mistaken for a projector's visible signal.
            const string controlStem = "03-floor-control-before-projectors";
            Capture projectorControl = Take(controlStem, .01f); ownedCaptures.Add(projectorControl);
            report.projectorControlImage = controlStem + ".png";
            report.projectorControlDepthMissing = DecompositionDepthMissing(projectorControl, mask);
            report.projectorControlAgainstInitialFloor = Measure(controlStem + "-minus-initial-floor", floorFrames[0], projectorControl, mask);
            if (report.projectorControlDepthMissing > 0 ||
                frameStates[projectorControl].backendGenerationBefore != frameStates[projectorControl].backendGenerationAfter)
            {
                report.stages.Add(new DecompositionStageReport { name = "03-floor-plus-projector", status = "unverified-floor-control-depth-or-generation-changed" });
                report.reason = "Floor control lost depth or changed backend generation before any projector was enabled; projector contribution was not evaluated.";
                return "Terminal decomposition unavailable: " + directory;
            }
            DecalProjector selected = null;
            foreach (DecalProjector projector in candidates.Take(43))
            {
                string stem = "03-projector-probe-" + report.projectorProbes.Count.ToString("D2", CultureInfo.InvariantCulture);
                projector.enabled = true;
                Capture probe = Take(stem, .01f);
                int missing = DecompositionDepthMissing(probe, mask);
                int controlGeneration = frameStates[projectorControl].backendGenerationAfter;
                bool sameGeneration = frameStates[probe].backendGenerationBefore == controlGeneration &&
                    frameStates[probe].backendGenerationAfter == controlGeneration;
                Difference contribution = sameGeneration ?
                    Measure(stem + "-minus-same-generation-floor-control", projectorControl, probe, mask) : null;
                var probeReport = new DecompositionProbeReport
                {
                    projector = DecompositionPath(projector.transform), material = DescribeCalibrationMaterial(projector.material),
                    cameraDistance = Vector3.Distance(projector.transform.position, originalPosition), image = stem + ".png",
                    depthCoverageMissing = missing, contribution = contribution,
                    sameGenerationAsFloorControl = sameGeneration,
                    status = !sameGeneration ? "unverified-backend-generation-changed" : missing > 0 ? "unverified-floor-depth-missing" : contribution.changed >= 32
                        ? "visible-contribution-selected" : "unverified-no-visible-contribution"
                };
                report.projectorProbes.Add(probeReport);
                report.unprobedProjectors = candidates.Length - report.projectorProbes.Count;
                if (sameGeneration && missing == 0 && contribution.changed >= 32)
                {
                    selected = projector;
                    report.selectedProjector = probeReport.projector;
                    ownedCaptures.Add(probe);
                    Capture one = Take("03-floor-plus-projector-step-1", 1f); ownedCaptures.Add(one);
                    Capture returned = Take("03-floor-plus-projector-step-2", .01f); ownedCaptures.Add(returned);
                    RecordStage("03-floor-plus-projector", new[] { probe, one, returned }, floorFrames, mask,
                        new[] { stem + ".png", "03-floor-plus-projector-step-1.png", "03-floor-plus-projector-step-2.png" });
                    break;
                }
                probe.Dispose();
                projector.enabled = false;
                if (!sameGeneration || missing > 0) break; // Do not hide a changed generation or missing floor behind further candidates.
            }
            if (selected == null)
                report.stages.Add(new DecompositionStageReport { name = "03-floor-plus-projector", status = "unverified-no-valid-visible-projector-selected" });
            // Keep stage 03's floor-only layer layout and backend: rebuilding would add a second changed factor.
            foreach (DecalProjector projector in projectors) projector.enabled = false;
            if (report.originallyActiveShadowLights == 0)
            {
                report.shadowControlStatus = "unverified-no-active-shadow-enabled-light";
            }
            else
            {
                report.shadowControlGeneration = RadialSceneBatchRendererService.BackendGeneration;
                shadowControlActive = true;
                shadowControlNone = true;
                lightShadowMode = "all-light-shadows-none";
                for (int index = 0; index < lights.Length; index++) lights[index].shadows = LightShadows.None;
                ValidateShadowControl();
                Capture[] noShadowFrames = TakeStage("04-floor-light-shadows-none");
                RecordStage("04-floor-light-shadows-none", noShadowFrames, null, mask);
                report.stages[report.stages.Count - 1].contributionNote = report.shadowControlNote;
                for (int index = 0; index < lights.Length; index++) RestoreLightShadows(index);
                shadowControlNone = false;
                lightShadowMode = "original-light-shadows-restored";
                ValidateShadowControl();
                Capture[] restoredShadowFrames = TakeStage("05-floor-light-shadows-restored");
                RecordStage("05-floor-light-shadows-restored", restoredShadowFrames, null, mask);
                report.stages[report.stages.Count - 1].contributionNote = report.shadowControlNote;
                ValidateShadowControl();
                report.shadowContributionAgainstNone = Enumerable.Range(0, 3).Select(index =>
                    Measure("05-restored-minus-04-none-step-" + index, noShadowFrames[index], restoredShadowFrames[index], mask)).ToArray();
                report.shadowControlStatus = "diagnostic-recorded-same-generation";
            }
            report.reason = "Original-material symptom images recorded. Review RGB changes and return drift; no final acceptance or per-projector generalization is claimed.";
        }
        catch (Exception error) { report.reason = "Decomposition failed: " + error; throw; }
        finally
        {
            var failures = new List<Exception>();
            foreach (KeyValuePair<GameObject, int> layer in originalLayers)
            {
                KeyValuePair<GameObject, int> capturedLayer = layer;
                Restore(() =>
                {
                    if (capturedLayer.Key == null) throw new InvalidOperationException("A renderer GameObject disappeared; cannot restore its layer.");
                    capturedLayer.Key.layer = capturedLayer.Value;
                });
            }
            Restore(() => camera.cullingMask = originalCameraMask);
            for (int index = 0; index < projectors.Length; index++)
            {
                int capturedIndex = index;
                Restore(() => { if (projectors[capturedIndex] != null) projectors[capturedIndex].enabled = projectorEnabled[capturedIndex]; });
            }
            for (int index = 0; index < lights.Length; index++)
            {
                int capturedIndex = index;
                Restore(() =>
                {
                    RestoreLightShadows(capturedIndex);
                    if (!lightDirty[capturedIndex]) EditorUtility.ClearDirty(lights[capturedIndex]);
                    if (lights[capturedIndex].shadows != lightShadows[capturedIndex] ||
                        EditorUtility.IsDirty(lights[capturedIndex]) != lightDirty[capturedIndex])
                        throw new InvalidOperationException("Light shadow/dirty restoration mismatch: " + report.shadowLightPaths[capturedIndex]);
                });
            }
            Restore(() => radial.nearClip = originalStep);
            Restore(Rebuild);
            Restore(() => report.restoredBrg = ReadDecompositionBrgState(camera, floor));
            foreach (Capture capture in ownedCaptures) Restore(capture.Dispose);
            if (failures.Count == 0) Restore(() =>
            {
                if (SceneManager.GetActiveScene() != scene || camera.transform.position != originalPosition ||
                    camera.transform.rotation != originalRotation || cameraData.renderPostProcessing != originalPostProcessing ||
                    camera.cullingMask != originalCameraMask || originalLayers.Any(pair => pair.Key == null || pair.Key.layer != pair.Value) ||
                    renderers.Where((renderer, index) => renderer == null || renderer.enabled != rendererEnabled[index]).Any() ||
                    lights.Where((light, index) => light == null || light.shadows != lightShadows[index] ||
                        EditorUtility.IsDirty(light) != lightDirty[index]).Any() ||
                    !scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>(true)).SequenceEqual(lights))
                    throw new InvalidOperationException("External camera/scene/post-processing state changed during decomposition; scene dirtiness is not cleared.");
                clearDirty.Invoke(null, new object[] { scene });
            });
            report.restored = failures.Count == 0;
            report.restorationErrors = failures.Select(error => error.ToString()).ToArray();
            File.WriteAllText(Path.Combine(directory, "decomposition.json"), JsonUtility.ToJson(report, true));
            if (failures.Count > 0) throw new AggregateException("Terminal decomposition restoration failed.", failures);
            void Restore(Action action) { try { action(); } catch (Exception error) { failures.Add(error); } }
        }
        return "Terminal scene decomposition (phenomenon diagnostic only, finalAccepted=false): " + directory;

        void SetStage(bool includeRing)
        {
            includeRingInCamera = includeRing;
            foreach (GameObject gameObject in rendererObjects)
                gameObject.layer = gameObject == floor.gameObject || includeRing && gameObject == ring.gameObject
                    ? originalLayers[gameObject] : hiddenLayer;
            camera.cullingMask = isolatedCameraMask;
            foreach (DecalProjector projector in projectors) projector.enabled = false;
            Rebuild(); // Layer is part of BatchKey; publish it once per stage, without changing resident Enabled bits.
            if (RadialSceneBatchRendererService.ResidentInstanceCount != originalResidents)
                throw new InvalidOperationException("Layer isolation unexpectedly changed the BRG resident count.");
        }
        void RestoreLightShadows(int index)
        {
            if (lights[index] == null)
                throw new InvalidOperationException("A Light disappeared; cannot restore its shadows: " + report.shadowLightPaths[index]);
            lights[index].shadows = lightShadows[index];
        }
        void ValidateShadowControl()
        {
            if (!shadowControlActive) return;
            if (includeRingInCamera || projectors.Any(projector => projector == null || projector.enabled) ||
                lights.Where((light, index) => light == null ||
                    light.shadows != (shadowControlNone ? LightShadows.None : lightShadows[index])).Any() ||
                RadialSceneBatchRendererService.BackendGeneration != report.shadowControlGeneration)
                throw new InvalidOperationException("Shadow control changed Light modes, projector isolation or backend generation: " + lightShadowMode);
        }
        Capture Take(string stem, float step)
        {
            ValidateShadowControl();
            radial.SetViewScale(1f / (step));
            RequireBrg();
            if (!floor.enabled || !floor.forceRenderingOff ||
                camera.cullingMask != isolatedCameraMask ||
                renderers.Where((renderer, index) => renderer.enabled != rendererEnabled[index]).Any() ||
                rendererObjects.Any(gameObject => gameObject.layer !=
                    (gameObject == floor.gameObject || includeRingInCamera && gameObject == ring.gameObject
                        ? originalLayers[gameObject] : hiddenLayer)))
                throw new InvalidOperationException("Decomposition Renderer/BRG ownership changed: " + stem);
            int generationBefore = RadialSceneBatchRendererService.BackendGeneration;
            DecompositionBrgState brgBefore = ReadDecompositionBrgState(camera, floor);
            Capture capture = LightingVerificationCaptureService.CaptureHdr(camera, floor, directory, stem,
                Width, Height, requireInputBuffers: true, captureRendererMask: false, previewDisplayColor: true);
            try { ValidateShadowControl(); }
            catch { capture.Dispose(); throw; }
            RequireBrg();
            if (!floor.forceRenderingOff || !capture.RadialActive ||
                Mathf.Abs(capture.RadialGpuFrame.Log2ViewScale - Mathf.Log(1f / step, 2f)) > 1e-3f ||
                camera.transform.position != originalPosition || camera.transform.rotation != originalRotation ||
                cameraData.renderPostProcessing != originalPostProcessing || debug.materialDebugMode != DebugMaterialMode.None ||
                camera.cullingMask != isolatedCameraMask ||
                reference != null && (!capture.ViewMatrix.Equals(reference.ViewMatrix) ||
                    !capture.CameraPosition.Equals(reference.CameraPosition) || !SamePixelProjection(capture.ProjectionMatrix, reference.ProjectionMatrix)))
                throw new InvalidOperationException("Decomposition actual camera state changed: " + stem);
            reference ??= capture;
            var state = new DecompositionFrameState
            {
                image = stem + ".png", octaveStep = step, floor = DecompositionPath(floor.transform),
                lightShadowMode = lightShadowMode,
                floorEnabled = floor.enabled, floorSuppressed = floor.forceRenderingOff,
                meshRingEnabled = ring.enabled, meshRingSuppressed = ring.forceRenderingOff,
                meshRingRoute = (!includeRingInCamera ? "camera-layer-masked/" : "") +
                    (!ring.enabled ? "disabled" : ring.forceRenderingOff ? "BRG-suppressed-source" : "native-renderer"),
                backendGenerationBefore = generationBefore, backendGenerationAfter = RadialSceneBatchRendererService.BackendGeneration,
                cameraMask = camera.cullingMask, floorLayer = floor.gameObject.layer, meshRingLayer = ring.gameObject.layer,
                meshRingCameraVisible = includeRingInCamera, rawDepthPixels = capture.DepthPixels.Count(DecompositionHasDepth),
                brgBefore = brgBefore, brgAfter = ReadDecompositionBrgState(camera, floor)
            };
            report.frames.Add(state);
            frameStates[capture] = state;
            return capture;
        }
        Capture[] TakeStage(string name)
        {
            var frames = new Capture[3];
            float[] steps = { .01f, 1f, .01f };
            for (int index = 0; index < frames.Length; index++)
            {
                frames[index] = Take(name + "-step-" + index, steps[index]);
                ownedCaptures.Add(frames[index]);
            }
            return frames;
        }
        void RecordStage(string name, Capture[] frames, Capture[] floorFrames, bool[] mask, string[] images = null)
        {
            var result = new DecompositionStageReport
            {
                name = name, images = images ?? Enumerable.Range(0, 3).Select(index => name + "-step-" + index + ".png").ToArray(),
                depthCoverageMissing = frames.Select(frame => DecompositionDepthMissing(frame, mask)).ToArray(),
                backendGenerationsBefore = frames.Select(frame => frameStates[frame].backendGenerationBefore).ToArray(),
                backendGenerationsAfter = frames.Select(frame => frameStates[frame].backendGenerationAfter).ToArray(),
                octaveDifference = Measure(name + "-0.01-to-1", frames[0], frames[1], mask),
                returnDifference = Measure(name + "-0.01-return", frames[0], frames[2], mask),
                contributionAgainstFloor = floorFrames == null ? Array.Empty<Difference>() :
                    Enumerable.Range(0, 3).Select(index => Measure(name + "-minus-floor-step-" + index, floorFrames[index], frames[index], mask)).ToArray()
            };
            result.backendGenerationStable = result.backendGenerationsBefore.Concat(result.backendGenerationsAfter).Distinct().Count() == 1;
            result.status = !result.backendGenerationStable ? "unverified-backend-generation-changed" :
                result.depthCoverageMissing.Any(missing => missing > 0) ? "unverified-floor-depth-missing" :
                result.contributionAgainstFloor.Any(contribution => contribution.changed < 32) ? "unverified-input-contribution-missing" :
                result.octaveDifference.changed > 0 || result.returnDifference.changed > 0 ? "diagnostic-rgb-change-observed" :
                "diagnostic-no-rgb-change-above-0.002";
            report.stages.Add(result);
            if (!result.backendGenerationStable)
                throw new InvalidOperationException("Backend generation changed inside the OctaveStep series; no symptom judgment: " + name);
        }
    }

    private static void MeasureForegroundFloorCandidate(DecompositionFloorCandidate item, Capture probe, Capture fullScene)
    {
        if (probe.DepthPixels.Length != Width * Height || fullScene.DepthPixels.Length != probe.DepthPixels.Length)
            throw new InvalidOperationException("Foreground selection requires matching actual camera depth images.");
        bool[] interior = CreateDecompositionFloorMask(probe, null, saveImage: false);
        int minX = Width, minY = Height, maxX = -1, maxY = -1;
        for (int index = 0; index < probe.DepthPixels.Length; index++)
        {
            if (DecompositionHasDepth(probe.DepthPixels[index]))
            {
                int x = index % Width, y = index / Width;
                item.rawDepthPixels++;
                if (y < Height * .41f) item.bottomRawDepthPixels++;
                minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
            }
            if (!interior[index]) continue;
            item.isolatedInteriorPixels++;
            if (DecompositionHasDepth(fullScene.DepthPixels[index]) &&
                Mathf.Abs(probe.DepthPixels[index].g - fullScene.DepthPixels[index].g) <= 1e-5f)
                item.fullSceneDepthMatchedPixels++;
        }
        item.rawDepthBounds = maxX < 0 ? new[] { -1, -1, -1, -1 } : new[] { minX, minY, maxX, maxY };
    }

    private static DecompositionBrgState ReadDecompositionBrgState(Camera camera, MeshRenderer floor)
    {
        // Read-only diagnostics: no ProcessPendingChanges, GPU GetData, or independent draw here.
        Type service = typeof(RadialSceneBatchRendererService);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        const System.Reflection.BindingFlags instanceFlags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var view = RadialBatchViewKey.FromCamera(camera);
        var result = new DecompositionBrgState
        {
            generation = RadialSceneBatchRendererService.BackendGeneration,
            residents = RadialSceneBatchRendererService.ResidentInstanceCount,
            cameraViewKey = view.Value.ToString(CultureInfo.InvariantCulture), floorPath = DecompositionPath(floor.transform)
        };
        object[] culling = { view, 0, 0, 0 };
        var readCulling = service.GetMethod("TryGetCameraCullingDiagnosticsForView", flags)
            ?? throw new InvalidOperationException("Camera culling diagnostics API unavailable.");
        result.cameraCullingAvailable = (bool)readCulling.Invoke(null, culling);
        result.sequence = (int)culling[1]; result.visibleCount = (int)culling[2]; result.commandCount = (int)culling[3];
        var readCommands = service.GetMethod("DrawCommandDiagnosticsForBackend", flags)
            ?? throw new InvalidOperationException("Camera draw-command diagnostics API unavailable.");
        result.drawCommands = (string)readCommands.Invoke(null, new object[] { view });
        var readPackets = service.GetProperty("CameraPacketDiagnosticsForBackend", flags)
            ?? throw new InvalidOperationException("Camera packet diagnostics API unavailable.");
        result.cameraPackets = (string)readPackets.GetValue(null);
        object[] handle = { floor, null };
        var readHandle = service.GetMethod("TryGetResidentHandleForDiagnostics", flags)
            ?? throw new InvalidOperationException("Floor resident diagnostics API unavailable.");
        result.floorKnown = (bool)readHandle.Invoke(null, handle);
        if (result.floorKnown)
        {
            object boxedHandle = handle[1];
            Type handleType = boxedHandle.GetType();
            result.floorHandle = "slot=" + handleType.GetProperty("Slot", instanceFlags)?.GetValue(boxedHandle) +
                ",generation=" + handleType.GetProperty("Generation", instanceFlags)?.GetValue(boxedHandle);
            object[] enabled = { boxedHandle, false };
            var readEnabled = service.GetMethod("TryGetResidentEnabledForDiagnostics", flags)
                ?? throw new InvalidOperationException("Floor resident Enabled diagnostics API unavailable.");
            result.floorKnown = (bool)readEnabled.Invoke(null, enabled);
            result.floorEnabled = (bool)enabled[1];
        }
        return result;
    }

    private static string DecompositionPath(Transform transform)
    {
        var names = new List<string>();
        for (Transform current = transform; current != null; current = current.parent) names.Add(current.name);
        names.Reverse();
        return string.Join("/", names);
    }

    private static bool DecompositionHasDepth(Color value) => float.IsFinite(value.g) && value.g >= 0f && value.g <= 1f &&
        (SystemInfo.usesReversedZBuffer ? value.g > 1e-7f : value.g < 1f - 1e-7f);

    private static int DecompositionDepthMissing(Capture capture, bool[] mask)
    {
        if (capture.DepthPixels.Length != mask.Length) throw new InvalidOperationException("Decomposition depth dimensions differ.");
        int missing = 0;
        for (int index = 0; index < mask.Length; index++)
            if (mask[index] && !DecompositionHasDepth(capture.DepthPixels[index])) missing++;
        return missing;
    }

    private static bool[] CreateDecompositionFloorMask(Capture capture, string directory, bool saveImage = true)
    {
        if (capture.DepthPixels.Length != Width * Height) throw new InvalidOperationException("Actual floor depth input is unavailable.");
        var mask = new bool[Width * Height];
        var pixels = new Color32[mask.Length];
        for (int y = 2; y < Height * .41f - 2; y++)
        for (int x = 2; x < Width - 2; x++)
        {
            bool interior = true;
            for (int dy = -2; dy <= 2 && interior; dy++)
            for (int dx = -2; dx <= 2; dx++)
                if (!DecompositionHasDepth(capture.DepthPixels[(y + dy) * Width + x + dx])) { interior = false; break; }
            int index = y * Width + x;
            mask[index] = interior;
            pixels[index] = interior ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
        }
        if (!saveImage) return mask;
        var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
        try
        {
            texture.SetPixels32(pixels); texture.Apply(false, false);
            File.WriteAllBytes(Path.Combine(directory, "fixed-floor-depth-mask.png"), texture.EncodeToPNG());
        }
        finally { UnityEngine.Object.DestroyImmediate(texture); }
        return mask;
    }

    [Serializable]
    private sealed class LitCalibrationReport
    {
        public string acceptance = "diagnostic-not-passed";
        public string status = "diagnostic-not-passed";
        public string meshDecalStatus = "diagnostic-not-passed";
        public string projectorStatus = "diagnostic-not-passed";
        public string note = "Floor-only ordinary Lit UV diagnostic, debug None and post-processing off, at steps 0.01/1/0.1/0.01. Each step has independent black/white/gray/ramp/U-shift/V-shift calibration. All 24 main captures precede independent ID/depth draws. Gray RG and ramp blue are checked on ALL strong-signal floor pixels. Cross-step UVs use each step's own black/white normalization and are checked both on the common eligible mask and the FIXED baseline eligible mask, so changing eligibility cannot hide drift. Transparent MeshDecals, Projectors, and actual-material final Terminal acceptance remain unverified.";
        public string reason, camera, position, rotation;
        // S 相当の値（M = 1/値 として与えます）。
        public float[] octaveSteps = { .01f, 1f, .1f, .01f };
        public float minimumGain = .5f, uvTolerance = RampUvTolerance;
        public int capturedFrames, destroyedMaterialSkips, baselineFloorPixels, commonFloorPixels;
        public int baselineEligiblePixels, commonEligiblePixels, commonEligibleLossPixels;
        public float commonEligibleLossFraction;
        public bool originalPostProcessing, originalAllowAsyncCompilation, restored;
        public string[] floorMaterials, meshDecalMaterials, meshDecalRenderers, restorationErrors;
        public LitCalibrationStepReport[] stepCalibrations;
        public Difference[] commonUvComparisons, baselineUvComparisons;
    }

    [Serializable]
    private sealed class LitCalibrationStepReport
    {
        public string name, reason;
        public string status = "diagnostic-not-passed";
        public float octaveStep;
        public int floorPixels, strongSignalPixels, eligiblePixels, unstableDepthPixels, invalidSignalPixels;
        public int floorLostFromBaseline, floorAddedToBaseline, eligibleLostFromBaseline, eligibleAddedToBaseline;
        public float floorLossFraction, eligibleLossFraction;
        public float observedURange, observedVRange, minimumObservedGain = float.MaxValue, maximumObservedGain;
        public string[] skippedPicking;
        public Difference grayRgAllStrong, rampBlueAllStrong, positiveU, positiveV;
    }

    /// <summary>DX12 Material Debugを使用せず、通常Litを各Stepで校正し床UVの固定性を測定します。</summary>
    internal static string RunLitFloorCalibration()
    {
        Scene scene = SceneManager.GetActiveScene();
        string originalScenePath = scene.path;
        StageHandle stage = StageUtility.GetCurrentStageHandle();
        if (EditorApplication.isPlaying || scene.path != "Assets/Scenes/Terminal/TerminalScene.unity" ||
            !stage.Equals(StageUtility.GetMainStageHandle()) ||
            Enumerable.Range(0, SceneManager.sceneCount).Any(index => SceneManager.GetSceneAt(index).isDirty))
            throw new InvalidOperationException("Lit floor calibration requires clean scenes and Terminal in the Main Stage.");
        RequireBrg();
        Camera camera = Camera.main;
        if (camera == null || !camera.enabled || camera.gameObject.scene != scene ||
            !camera.TryGetComponent(out Omni.RadialCamera radial))
            throw new InvalidOperationException("The live Terminal MainCamera with RadialCamera is required.");
        var cameraData = camera.GetUniversalAdditionalCameraData();
        var debug = UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings;
        DebugMaterialMode originalDebug = debug.materialDebugMode;
        Omni.Logical.ScalarField originalStep = radial.nearClip;
        bool originalPostProcessing = cameraData.renderPostProcessing;
        bool originalAsync = ShaderUtil.allowAsyncCompilation;
        SceneSetup[] sceneSetup = EditorSceneManager.GetSceneManagerSetup();
        var clearDirty = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (clearDirty == null) throw new InvalidOperationException("Scene dirty restoration API unavailable.");
        Renderer[] renderers = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(false))
            .Where(renderer => renderer.enabled && renderer is MeshRenderer).ToArray();
        Renderer[] floors = renderers.Where(renderer => renderer.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 &&
            renderer.sharedMaterials.Any(material => material != null && material.HasProperty("_BaseMap") && !IsTransparent(material))).ToArray();
        Renderer[] meshDecals = renderers.Where(renderer => renderer.sharedMaterials.Any(material => material != null &&
            IsTransparent(material) && (renderer.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                material.name == "MeshDecals_Mat" || material.name.StartsWith("MeshDecals_Mat (", StringComparison.Ordinal)))).ToArray();
        bool[] meshDecalEnabled = meshDecals.Select(renderer => renderer.enabled).ToArray();
        DecalProjector[] projectors = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)).ToArray();
        bool[] projectorEnabled = projectors.Select(projector => projector.enabled).ToArray();
        string directory = Path.GetFullPath(Path.Combine("TestResults", "TerminalLitFloorCalibration",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)));
        Directory.CreateDirectory(directory);
        var report = new LitCalibrationReport { camera = camera.name, position = camera.transform.position.ToString("R"),
            rotation = camera.transform.rotation.ToString("R"), originalPostProcessing = originalPostProcessing,
            originalAllowAsyncCompilation = originalAsync, meshDecalRenderers = meshDecals.Select(renderer => renderer.name).ToArray() };
        var backups = new Dictionary<Material, MaterialBackup>();
        var textures = new List<Texture2D>();
        var captures = new List<Capture>();
        try
        {
            if (floors.Length == 0 || floors.Any(floor => !floor.forceRenderingOff))
            {
                report.reason = "No independently BRG-owned opaque floor set; calibration unavailable.";
                return "Terminal Lit calibration (diagnostic-not-passed): " + directory;
            }
            Material[] sourceMaterials = floors.SelectMany(floor => floor.sharedMaterials)
                .Where(material => material != null && material.HasProperty("_BaseMap")).Distinct().ToArray();
            Material[] floorMaterials = FindLoadedVariants(sourceMaterials.Where(material => !IsTransparent(material)));
            Material[] meshSources = meshDecals.SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null && IsTransparent(material)).Distinct().ToArray();
            Material[] meshMaterials = FindLoadedVariants(meshSources);
            report.floorMaterials = floorMaterials.Select(DescribeCalibrationMaterial).ToArray();
            report.meshDecalMaterials = meshMaterials.Select(DescribeCalibrationMaterial).ToArray();
            if (floorMaterials.Length == 0 || meshDecals.Any(renderer => renderer.sharedMaterials.Any(material =>
                    material != null && !IsTransparent(material))))
            {
                report.reason = "Floor material is unavailable or a mesh-decal renderer mixes opaque submeshes; cannot isolate by Renderer.enabled.";
                return "Terminal Lit calibration (diagnostic-not-passed): " + directory;
            }
            foreach (Material material in floorMaterials.Concat(meshMaterials).Distinct()) backups[material] = new MaterialBackup(material);
            ShaderUtil.allowAsyncCompilation = false;
            debug.materialDebugMode = DebugMaterialMode.None;
            cameraData.renderPostProcessing = false;
            radial.SetViewScale(1f / (.01f));
            foreach (DecalProjector projector in projectors) projector.enabled = false;
            // 通常Litの既存variantを維持する。透明メッシュ除外のためにalpha keywordを変更しない。
            foreach (Renderer renderer in meshDecals) renderer.enabled = false;
            var gray = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true)
                { name = "Terminal Lit gray calibration", hideFlags = HideFlags.HideAndDontSave };
            textures.Add(gray); gray.SetPixel(0, 0, new Color(.5f, .5f, .5f, 1f)); gray.Apply(false, false);
            Texture2D ramp = CreateRamp(); textures.Add(ramp);
            Texture2D rampU = CreateRamp(ControlShift, 0f); textures.Add(rampU);
            Texture2D rampV = CreateRamp(0f, ControlShift); textures.Add(rampV);
            var stepFrames = new Capture[report.octaveSteps.Length][];
            var floorMasks = new bool[report.octaveSteps.Length][];
            var eligibleMasks = new bool[report.octaveSteps.Length][];
            report.stepCalibrations = report.octaveSteps.Select((step, index) => new LitCalibrationStepReport
            {
                name = "step-" + index + "-s" + step.ToString("R", CultureInfo.InvariantCulture), octaveStep = step
            }).ToArray();
            for (int index = 0; index < report.octaveSteps.Length; index++)
            {
                LitCalibrationStepReport step = report.stepCalibrations[index];
                radial.SetViewScale(1f / (step.octaveStep));
                string stepDirectory = Path.Combine(directory, step.name);
                Directory.CreateDirectory(stepDirectory);
                stepFrames[index] = new[]
                {
                    Take("black", Texture2D.blackTexture, step, stepDirectory),
                    Take("white", Texture2D.whiteTexture, step, stepDirectory),
                    Take("gray", gray, step, stepDirectory),
                    Take("ramp", ramp, step, stepDirectory),
                    Take("shift-u", rampU, step, stepDirectory),
                    Take("shift-v", rampV, step, stepDirectory)
                };
            }
            // 独立drawによる次の本描画への影響を分離する。4x6枚が揃うまではID/DepthOnlyを描かない。
            Renderer[] maskRenderers = renderers.Where(renderer => renderer.enabled).ToArray();
            var floorSet = new HashSet<Renderer>(floors);
            for (int index = 0; index < stepFrames.Length; index++)
            {
                LitCalibrationStepReport step = report.stepCalibrations[index];
                Capture[] frames = stepFrames[index];
                string stepDirectory = Path.Combine(directory, step.name);
                floorMasks[index] = VisibleFloorMask(camera, maskRenderers, floorSet, frames[1],
                    stepDirectory, out step.skippedPicking);
                step.floorPixels = floorMasks[index].Count(value => value);
                eligibleMasks[index] = AnalyzeLitFloorCalibration(step, floorMasks[index],
                    frames[0], frames[1], frames[2], frames[3], frames[4], frames[5], frames, stepDirectory);
            }
            AnalyzeLitFloorSeries(report, stepFrames, floorMasks, eligibleMasks);

            Capture Take(string stem, Texture texture, LitCalibrationStepReport step, string stepDirectory)
            {
                // BRG再生成で破棄されたruntime cloneへ書き込まない。保持したsource/sidecar assetへ
                // 毎回同じ入力を伝播し、新規runtime cloneはそこから生成させる。backup cloneは再探索しない。
                foreach (Material material in floorMaterials)
                {
                    if (material == null) { report.destroyedMaterialSkips++; continue; }
                    SetBase(material, texture, Color.white);
                }
                Rebuild();
                Capture frame = LightingVerificationCaptureService.CaptureHdr(camera, floors[0], stepDirectory, stem,
                    Width, Height, requireInputBuffers: true, captureRendererMask: false, previewDisplayColor: true);
                captures.Add(frame);
                report.capturedFrames = captures.Count;
                if (!frame.RadialActive || Mathf.Abs(frame.RadialGpuFrame.Log2ViewScale - Mathf.Log(1f / step.octaveStep, 2f)) > 1e-3f ||
                    debug.materialDebugMode != DebugMaterialMode.None || cameraData.renderPostProcessing)
                    throw new InvalidOperationException("Lit calibration camera/rendering state changed: " + stem);
                if (captures.Count > 1 && (!frame.ViewMatrix.Equals(captures[0].ViewMatrix) ||
                    !frame.CameraPosition.Equals(captures[0].CameraPosition) ||
                    !SamePixelProjection(frame.ProjectionMatrix, captures[0].ProjectionMatrix)))
                    throw new InvalidOperationException("Lit calibration camera pose changed: " + stem);
                return frame;
            }
        }
        catch (Exception error) { report.reason = "Calibration failed: " + error; throw; }
        finally
        {
            var failures = new List<Exception>();
            foreach (MaterialBackup backup in backups.Values) Restore(backup.Restore);
            Restore(() => radial.nearClip = originalStep);
            Restore(() => debug.materialDebugMode = originalDebug);
            Restore(() => cameraData.renderPostProcessing = originalPostProcessing);
            for (int index = 0; index < projectors.Length; index++)
            {
                int capturedIndex = index;
                Restore(() => { if (projectors[capturedIndex] != null) projectors[capturedIndex].enabled = projectorEnabled[capturedIndex]; });
            }
            for (int index = 0; index < meshDecals.Length; index++)
            {
                int capturedIndex = index;
                Restore(() => { if (meshDecals[capturedIndex] != null) meshDecals[capturedIndex].enabled = meshDecalEnabled[capturedIndex]; });
            }
            // Restore asset properties before regenerating materials; only then release temporary textures.
            if (backups.Count > 0) Restore(Rebuild);
            foreach (MaterialBackup backup in backups.Values) Restore(backup.Dispose);
            foreach (Capture capture in captures) Restore(capture.Dispose);
            foreach (Texture2D texture in textures) Restore(() => UnityEngine.Object.DestroyImmediate(texture));
            Restore(() => ShaderUtil.allowAsyncCompilation = originalAsync);
            Restore(() =>
            {
                if (!StageUtility.GetCurrentStageHandle().Equals(stage)) StageUtility.GoToMainStage();
                SceneSetup[] current = EditorSceneManager.GetSceneManagerSetup();
                if (current.Length != sceneSetup.Length || current.Where((item, index) =>
                    item.path != sceneSetup[index].path || item.isLoaded != sceneSetup[index].isLoaded || item.isActive != sceneSetup[index].isActive).Any())
                    EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
            });
            if (failures.Count == 0) Restore(() => clearDirty.Invoke(null, new object[] { SceneManager.GetSceneByPath(originalScenePath) }));
            report.restored = failures.Count == 0;
            report.restorationErrors = failures.Select(error => error.ToString()).ToArray();
            File.WriteAllText(Path.Combine(directory, "calibration.json"), JsonUtility.ToJson(report, true));
            if (failures.Count > 0) throw new AggregateException("Terminal Lit calibration restoration failed.", failures);
            void Restore(Action action) { try { action(); } catch (Exception error) { failures.Add(error); } }
        }
        return "Terminal Lit calibration (" + report.status + ", final acceptance remains diagnostic-not-passed): " + directory;
    }

    private static string DescribeCalibrationMaterial(Material material) =>
        AssetDatabase.GetAssetPath(material) + " | " + material.name + " | " + material.shader.name;

    private static bool[] AnalyzeLitFloorCalibration(LitCalibrationStepReport report, bool[] floorMask,
        Capture black, Capture white, Capture gray, Capture ramp, Capture shiftU, Capture shiftV,
        IReadOnlyList<Capture> captures, string directory)
    {
        foreach (Capture frame in captures)
            if (frame.Pixels.Length != floorMask.Length || frame.DepthPixels.Length != floorMask.Length)
                throw new InvalidOperationException("Calibration image dimensions do not match the independently captured floor mask.");
        var strongMask = new bool[floorMask.Length];
        for (int index = 0; index < floorMask.Length; index++)
        {
            if (!floorMask[index]) continue;
            bool sameDepth = true;
            foreach (Capture frame in captures)
                if (!float.IsFinite(frame.DepthPixels[index].g) ||
                    Mathf.Abs(frame.DepthPixels[index].g - white.DepthPixels[index].g) > 1e-5f)
                    sameDepth = false;
            if (!sameDepth) report.unstableDepthPixels++;
            Color gain = white.Pixels[index] - black.Pixels[index];
            if (!float.IsFinite(gain.r) || !float.IsFinite(gain.g) || !float.IsFinite(gain.b))
            { report.invalidSignalPixels++; continue; }
            float minimum = Mathf.Min(gain.r, Mathf.Min(gain.g, gain.b));
            report.minimumObservedGain = Mathf.Min(report.minimumObservedGain, minimum);
            report.maximumObservedGain = Mathf.Max(report.maximumObservedGain, Mathf.Max(gain.r, Mathf.Max(gain.g, gain.b)));
            if (minimum < .5f) continue;
            strongMask[index] = true;
            report.strongSignalPixels++;
        }
        if (report.floorPixels == 0) report.minimumObservedGain = 0f;
        // Do not select only the gray/blue pixels that already match the expected response.
        report.grayRgAllStrong = MeasureCalibrationResponse("gray-rg-all-strong", gray, black, white, strongMask, false);
        report.rampBlueAllStrong = MeasureCalibrationResponse("ramp-blue-all-strong", ramp, black, white, strongMask, true);
        var stage = new UvStage { name = "lit-floor-calibration" };
        bool[] eligible = BuildUvSignalMask(floorMask, black, white, ramp, stage, directory, "lit-floor");
        report.eligiblePixels = stage.eligiblePixels;
        report.positiveU = MeasureNormalizedUv("known-u-shift-residual", ramp, shiftU, black, white,
            eligible, new Vector2(ControlShift, 0f));
        report.positiveV = MeasureNormalizedUv("known-v-shift-residual", ramp, shiftV, black, white,
            eligible, new Vector2(0f, ControlShift));
        foreach (Difference difference in new[] { report.positiveU, report.positiveV })
            if (difference.samples == 0)
            {
                difference.p99 = float.MaxValue; difference.maximum = float.MaxValue;
                difference.minRed = difference.minGreen = difference.maxRed = difference.maxGreen = 0f;
            }
        report.observedURange = report.positiveU.maxRed - report.positiveU.minRed;
        report.observedVRange = report.positiveU.maxGreen - report.positiveU.minGreen;
        if (report.floorPixels < 10000) report.reason = "Insufficient independently depth-matched floor mask (requires 10000 pixels).";
        else if (report.unstableDepthPixels > 0 || report.invalidSignalPixels > 0)
            report.reason = "Depth changed across fixed-step captures or calibration signal contains nonfinite values.";
        else if (report.strongSignalPixels < 1024)
            report.reason = "Ordinary Lit response is too weak at gain >= 0.5; threshold has not been relaxed.";
        else if (report.grayRgAllStrong.maximum > RampUvTolerance || report.rampBlueAllStrong.maximum > RampUvTolerance)
            report.reason = "Black/white normalization is not sufficiently affine for ALL strong-signal gray R/G or ramp blue pixels.";
        else if (report.eligiblePixels < 1024 || report.observedURange < 4f * ControlShift || report.observedVRange < 4f * ControlShift)
            report.reason = "Insufficient non-seam UV pixels or spatial U/V range for a meaningful positive control.";
        else if (report.positiveU.maximum > RampUvTolerance || report.positiveV.maximum > RampUvTolerance)
            report.reason = "Known U/V shifts do not reproduce within one 512px ramp texel.";
        else
        {
            report.status = "diagnostic-calibrated-single-step";
            report.reason = "Ordinary Lit normalization and known shifts are calibrated at this step; cross-step UVs are checked separately.";
        }
        return eligible;
    }

    private static void AnalyzeLitFloorSeries(LitCalibrationReport report, Capture[][] frames,
        bool[][] floorMasks, bool[][] eligibleMasks)
    {
        bool[] baselineFloor = floorMasks[0], baselineEligible = eligibleMasks[0];
        var commonEligible = (bool[])baselineEligible.Clone();
        report.baselineFloorPixels = baselineFloor.Count(value => value);
        report.baselineEligiblePixels = baselineEligible.Count(value => value);
        for (int pixel = 0; pixel < baselineFloor.Length; pixel++)
        {
            bool commonFloor = baselineFloor[pixel];
            for (int index = 0; index < frames.Length; index++)
            {
                LitCalibrationStepReport step = report.stepCalibrations[index];
                bool floor = floorMasks[index][pixel], eligible = eligibleMasks[index][pixel];
                if (baselineFloor[pixel] && !floor) step.floorLostFromBaseline++;
                if (!baselineFloor[pixel] && floor) step.floorAddedToBaseline++;
                if (baselineEligible[pixel] && !eligible) step.eligibleLostFromBaseline++;
                if (!baselineEligible[pixel] && eligible) step.eligibleAddedToBaseline++;
                commonFloor &= floor;
                commonEligible[pixel] &= eligible;
            }
            if (commonFloor) report.commonFloorPixels++;
            if (commonEligible[pixel]) report.commonEligiblePixels++;
        }
        foreach (LitCalibrationStepReport step in report.stepCalibrations)
        {
            step.floorLossFraction = (float)step.floorLostFromBaseline / Math.Max(1, report.baselineFloorPixels);
            step.eligibleLossFraction = (float)step.eligibleLostFromBaseline / Math.Max(1, report.baselineEligiblePixels);
        }
        report.commonEligibleLossPixels = report.baselineEligiblePixels - report.commonEligiblePixels;
        report.commonEligibleLossFraction = (float)report.commonEligibleLossPixels / Math.Max(1, report.baselineEligiblePixels);
        report.commonUvComparisons = new Difference[frames.Length - 1];
        report.baselineUvComparisons = new Difference[frames.Length - 1];
        for (int index = 1; index < frames.Length; index++)
        {
            string name = report.stepCalibrations[0].name + "-to-" + report.stepCalibrations[index].name;
            report.commonUvComparisons[index - 1] = MeasureCalibratedUv(name + "-common", frames[0], frames[index], commonEligible);
            // 共通集合から消えた点も必ず比較する。信号が弱い/不正な点は除外せず最大誤差として不合格にする。
            report.baselineUvComparisons[index - 1] = MeasureCalibratedUv(name + "-fixed-baseline", frames[0], frames[index], baselineEligible);
        }
        LitCalibrationStepReport failedStep = report.stepCalibrations.FirstOrDefault(step => step.status != "diagnostic-calibrated-single-step");
        if (failedStep != null) report.reason = failedStep.name + ": " + failedStep.reason;
        else if (report.stepCalibrations.Any(step => step.floorLostFromBaseline > 0))
            report.reason = "A later step loses pixels from the FIXED baseline floor ID/depth mask; common-mask agreement cannot pass.";
        else if (report.commonEligiblePixels < 1024)
            report.reason = "Insufficient common calibrated UV coverage.";
        else if (report.commonUvComparisons.Concat(report.baselineUvComparisons).Any(difference =>
            difference.samples < 1024 || difference.maximum > RampUvTolerance))
            report.reason = "Step-specific normalized UVs differ beyond one 512px ramp texel, or the fixed baseline loses valid calibration signal.";
        else
        {
            report.status = "diagnostic-floor-uv-fixed-decal-unverified";
            report.reason = "Floor-only normalized UVs agree at 0.01/1/0.1/0.01 on common and fixed-baseline masks. MeshDecal, Projector, and actual-material final acceptance are NOT passed.";
        }
    }

    private static Difference MeasureCalibratedUv(string name, Capture[] first, Capture[] second, bool[] mask)
    {
        var result = new Difference { name = name, minRed = float.MaxValue, minGreen = float.MaxValue };
        var errors = new List<float>();
        for (int pixel = 0; pixel < mask.Length; pixel++)
        {
            if (!mask[pixel]) continue;
            Color gainA = first[1].Pixels[pixel] - first[0].Pixels[pixel];
            Color gainB = second[1].Pixels[pixel] - second[0].Pixels[pixel];
            Color a = NormalizeSignal(first[3].Pixels[pixel], first[0].Pixels[pixel], gainA);
            Color b = NormalizeSignal(second[3].Pixels[pixel], second[0].Pixels[pixel], gainB);
            bool valid = ValidGain(gainA) && ValidGain(gainB) &&
                float.IsFinite(a.r) && float.IsFinite(a.g) && float.IsFinite(a.b) &&
                float.IsFinite(b.r) && float.IsFinite(b.g) && float.IsFinite(b.b) &&
                Mathf.Abs(a.b - .25f) <= RampUvTolerance && Mathf.Abs(b.b - .25f) <= RampUvTolerance;
            float error = valid ? Mathf.Max(Mathf.Abs(b.r - a.r), Mathf.Max(Mathf.Abs(b.g - a.g), Mathf.Abs(b.b - a.b))) : float.MaxValue;
            errors.Add(error); result.samples++; result.mean += error;
            if (error > RampUvTolerance) result.changed++;
            result.maximum = Mathf.Max(result.maximum, error);
            if (float.IsFinite(a.r)) { result.minRed = Mathf.Min(result.minRed, a.r); result.maxRed = Mathf.Max(result.maxRed, a.r); }
            if (float.IsFinite(a.g)) { result.minGreen = Mathf.Min(result.minGreen, a.g); result.maxGreen = Mathf.Max(result.maxGreen, a.g); }
        }
        errors.Sort();
        result.mean /= Math.Max(1, result.samples);
        result.p99 = errors.Count > 0 ? errors[(int)((errors.Count - 1) * .99f)] : float.MaxValue;
        if (result.samples == 0)
        {
            result.maximum = float.MaxValue;
            result.minRed = result.minGreen = result.maxRed = result.maxGreen = 0f;
        }
        return result;
        static bool ValidGain(Color gain) => float.IsFinite(gain.r) && float.IsFinite(gain.g) && float.IsFinite(gain.b) &&
            gain.r >= .5f && gain.g >= .5f && gain.b >= .5f;
    }

    private static Difference MeasureCalibrationResponse(string name, Capture input, Capture black,
        Capture white, bool[] mask, bool blueOnly)
    {
        var result = new Difference { name = name, minRed = float.MaxValue, minGreen = float.MaxValue };
        var errors = new List<float>();
        for (int index = 0; index < mask.Length; index++)
        {
            if (!mask[index]) continue;
            Color normalized = NormalizeSignal(input.Pixels[index], black.Pixels[index], white.Pixels[index] - black.Pixels[index]);
            float error = blueOnly ? Mathf.Abs(normalized.b - .25f) :
                Mathf.Max(Mathf.Abs(normalized.r - .5f), Mathf.Abs(normalized.g - .5f));
            if (!float.IsFinite(error)) error = float.MaxValue;
            errors.Add(error); result.samples++; result.mean += error;
            if (error > RampUvTolerance) result.changed++;
            result.maximum = Mathf.Max(result.maximum, error);
            if (float.IsFinite(normalized.r)) { result.minRed = Mathf.Min(result.minRed, normalized.r); result.maxRed = Mathf.Max(result.maxRed, normalized.r); }
            if (float.IsFinite(normalized.g)) { result.minGreen = Mathf.Min(result.minGreen, normalized.g); result.maxGreen = Mathf.Max(result.maxGreen, normalized.g); }
        }
        errors.Sort();
        result.mean /= Math.Max(1, result.samples);
        result.p99 = errors.Count > 0 ? errors[(int)((errors.Count - 1) * .99f)] : float.MaxValue;
        if (result.samples == 0)
        {
            result.maximum = float.MaxValue;
            result.minRed = result.minGreen = result.maxRed = result.maxGreen = 0f;
        }
        return result;
    }

    internal static string Run()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying || scene.isDirty ||
            scene.path != "Assets/Scenes/Terminal/TerminalScene.unity")
            throw new InvalidOperationException("Terminal input capture requires a clean TerminalScene in Edit Mode.");
        RequireBrg();
        Camera camera = Camera.main;
        if (camera == null || camera.gameObject.scene != scene || !camera.TryGetComponent(out Omni.RadialCamera radial))
            throw new InvalidOperationException("Terminal MainCamera with RadialCamera is required.");
        Renderer[] renderers = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Renderer>(false))
            .Where(renderer => renderer.enabled && renderer is MeshRenderer).ToArray();
        Renderer[] floors = renderers.Where(renderer =>
            renderer.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 &&
            renderer.sharedMaterials.Any(material => material != null && material.HasProperty("_BaseMap"))).ToArray();
        if (floors.Length == 0) throw new InvalidOperationException("Terminal floor renderers were not found.");
        DecalProjector[] projectors = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)).ToArray();
        bool[] enabled = projectors.Select(projector => projector.enabled).ToArray();
        Omni.Logical.ScalarField originalStep = radial.nearClip;
        var debug = UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings;
        DebugMaterialMode originalDebug = debug.materialDebugMode;
        var backups = new Dictionary<Material, MaterialBackup>();
        Texture2D ramp = CreateRamp();
        Texture2D rampShiftU = CreateRamp(ControlShift, 0f);
        Texture2D rampShiftV = CreateRamp(0f, ControlShift);
        string directory = Path.GetFullPath(Path.Combine("TestResults", "TerminalDecalInputs",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)));
        Directory.CreateDirectory(directory);
        var results = new List<Difference>();
        var uvStages = new List<UvStage>();
        Capture cameraReference = null;
        try
        {
            Material[] sourceMaterials = floors.SelectMany(floor => floor.sharedMaterials)
                .Where(material => material != null && material.HasProperty("_BaseMap")).Distinct().ToArray();
            Material[] floorMaterials = FindLoadedVariants(sourceMaterials.Where(material => !IsTransparent(material)));
            // TerminalのMeshDecals材質はFloorというRenderer名でないmeshにも使われる。
            Material[] meshDecalSources = sourceMaterials.Where(IsTransparent)
                .Concat(renderers.SelectMany(renderer => renderer.sharedMaterials).Where(material =>
                    material != null && IsTransparent(material) &&
                    (material.name == "MeshDecals_Mat" || material.name.StartsWith("MeshDecals_Mat (", StringComparison.Ordinal))))
                .Distinct().ToArray();
            Material[] meshDecalMaterials = FindLoadedVariants(meshDecalSources);
            Material[] projectorMaterials = projectors.Where(projector => projector.material != null)
                .Select(projector => projector.material).Distinct().ToArray();
            foreach (Material material in floorMaterials.Concat(meshDecalMaterials).Concat(projectorMaterials).Distinct())
                backups[material] = new MaterialBackup(material);
            var report = new Report
            {
                camera = camera.name, position = camera.transform.position.ToString("R"),
                rotation = camera.transform.rotation.ToString("R"),
                brgResidents = RadialSceneBatchRendererService.ResidentInstanceCount,
                floorRenderers = floors.Select(floor => floor.name).ToArray(),
                meshDecalRenderers = renderers.Where(renderer => renderer.sharedMaterials.Any(meshDecalSources.Contains))
                    .Select(renderer => renderer.name).ToArray()
            };
            report.projectorMaterials = projectorMaterials.Select(material => material.name + ": " +
                string.Join(",", material.GetTexturePropertyNames())).ToArray();
            debug.materialDebugMode = DebugMaterialMode.None;
            radial.SetViewScale(1f / (.01f));
            using Capture initial = Take("actual-initial");
            bool[] mask = VisibleFloorMask(camera, renderers, new HashSet<Renderer>(floors),
                initial, directory, out report.skippedPicking);
            report.maskPixels = mask.Count(value => value);
            if (report.maskPixels < 10000)
                throw new InvalidOperationException("Visible floor mask is too small: " + report.maskPixels);

            CompareSteps("actual", mask);
            debug.materialDebugMode = DebugMaterialMode.Albedo;
            CompareSteps("albedo-projectors-on", mask);
            debug.materialDebugMode = DebugMaterialMode.NormalTangentSpace;
            CompareSteps("normal-tangent-projectors-on", mask);
            // DBufferはnormalTSではなくinputData.normalWSを書き換える。
            debug.materialDebugMode = DebugMaterialMode.NormalWorldSpace;
            CompareSteps("normal-world-projectors-on", mask);
            foreach (DecalProjector projector in projectors) projector.enabled = false;
            debug.materialDebugMode = DebugMaterialMode.Albedo;
            CompareSteps("albedo-projectors-off", mask);
            RunUvStage("floor-uv", floorMaterials, false);
            RunUvStage("mesh-decal-uv", meshDecalMaterials, false);
            RunUvStage("projector-uv", projectorMaterials, true);

            foreach (MaterialBackup backup in backups.Values) backup.Restore();
            debug.materialDebugMode = DebugMaterialMode.None;
            for (int i = 0; i < projectors.Length; i++) projectors[i].enabled = enabled[i];
            Rebuild();
            radial.SetViewScale(1f / (.01f));
            using Capture restored = Take("actual-restored");
            results.Add(Measure("restoration", initial, restored, mask));
            CompareSteps("actual-final", mask);
            report.comparisons = results.ToArray();
            report.uvStages = uvStages.ToArray();
            File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(report, true));
            return "Terminal decal inputs (diagnostic-not-passed): " + directory + "; floorPixels=" + report.maskPixels;

            Capture Take(string stem)
            {
                RequireBrg();
                Capture frame = LightingVerificationCaptureService.CaptureHdr(camera, floors[0], directory,
                    stem, Width, Height, requireInputBuffers: true, captureRendererMask: false,
                    previewDisplayColor: true);
                if (!frame.RadialActive || Mathf.Abs(frame.RadialGpuFrame.Log2ViewScale - radial.EffectiveLog2ViewScale) > 1e-3f)
                    throw new InvalidOperationException("Capture did not use the requested Radial Step: " + stem);
                if (cameraReference == null) cameraReference = frame;
                else if (!frame.ViewMatrix.Equals(cameraReference.ViewMatrix) ||
                    !frame.CameraPosition.Equals(cameraReference.CameraPosition) ||
                    !SamePixelProjection(frame.ProjectionMatrix, cameraReference.ProjectionMatrix))
                    throw new InvalidOperationException("Camera pose or screen projection changed during the comparison: " + stem);
                return frame;
            }
            void CompareSteps(string stem, bool[] floorMask)
            {
                radial.SetViewScale(1f / (.01f));
                using Capture first = Take(stem + "-0p01");
                radial.SetViewScale(1f / (1f));
                using Capture one = Take(stem + "-1");
                radial.SetViewScale(1f / (.01f));
                using Capture returned = Take(stem + "-return");
                radial.SetViewScale(1f / (.1f));
                using Capture tenth = Take(stem + "-0p1");
                radial.SetViewScale(1f / (.01f));
                using Capture finalReturn = Take(stem + "-return-final");
                results.Add(Measure(stem + "-0p01-to-1", first, one, floorMask));
                results.Add(Measure(stem + "-0p01-to-0p1", first, tenth, floorMask));
                results.Add(Measure(stem + "-return", first, returned, floorMask));
                results.Add(Measure(stem + "-return-final", first, finalReturn, floorMask));
            }

            void RunUvStage(string stem, Material[] selected, bool projectorStage)
            {
                var stage = new UvStage
                {
                    name = stem, status = "diagnostic-not-passed",
                    materials = selected.Select(material => AssetDatabase.GetAssetPath(material) + " | " +
                        material.name + " | " + material.shader.name).ToArray()
                };
                uvStages.Add(stage);
                if (selected.Length == 0) { stage.reason = "No selected material; not a zero-difference success."; return; }
                foreach (MaterialBackup backup in backups.Values) backup.Restore();
                foreach (DecalProjector projector in projectors) projector.enabled = false;
                foreach (Material material in floorMaterials) SetBase(material, Texture2D.blackTexture, Color.white);
                // Debug Albedoはalpha=1を返す。黒にするだけでは透過meshが床を隠すためclipで隔離する。
                foreach (Material material in meshDecalMaterials)
                {
                    SetBase(material, Texture2D.blackTexture, Color.clear);
                    material.SetFloat("_AlphaClip", 1f);
                    material.SetFloat("_Cutoff", .5f);
                    material.EnableKeyword("_ALPHATEST_ON");
                }
                if (projectorStage)
                    for (int i = 0; i < projectors.Length; i++) projectors[i].enabled = enabled[i];
                debug.materialDebugMode = DebugMaterialMode.Albedo;
                radial.SetViewScale(1f / (.01f));
                SetSelected(Texture2D.blackTexture);
                using Capture black = Take(stem + "-signal-black");
                SetSelected(Texture2D.whiteTexture);
                using Capture white = Take(stem + "-signal-white");
                SetSelected(ramp);
                using Capture first = Take(stem + "-0p01");
                using Capture repeat = Take(stem + "-same-step-repeat");
                radial.SetViewScale(1f / (1f));
                using Capture one = Take(stem + "-1");
                radial.SetViewScale(1f / (.01f));
                using Capture returned = Take(stem + "-return");
                radial.SetViewScale(1f / (.1f));
                using Capture tenth = Take(stem + "-0p1");
                radial.SetViewScale(1f / (.01f));
                using Capture finalReturn = Take(stem + "-return-final");
                SetSelected(rampShiftU);
                using Capture positiveU = Take(stem + "-positive-u");
                SetSelected(rampShiftV);
                using Capture positiveV = Take(stem + "-positive-v");
                SetSelected(ramp);
                using Capture controlRestored = Take(stem + "-control-restored");
                bool[] eligible = BuildUvSignalMask(mask, black, white, first, stage, directory, stem);
                var comparisons = new[]
                {
                    MeasureNormalizedUv(stem + "-repeat", first, repeat, black, white, eligible),
                    MeasureNormalizedUv(stem + "-0p01-to-1", first, one, black, white, eligible),
                    MeasureNormalizedUv(stem + "-return", first, returned, black, white, eligible),
                    MeasureNormalizedUv(stem + "-0p01-to-0p1", first, tenth, black, white, eligible),
                    MeasureNormalizedUv(stem + "-return-final", first, finalReturn, black, white, eligible),
                    MeasureNormalizedUv(stem + "-positive-u-residual", first, positiveU, black, white, eligible,
                        new Vector2(ControlShift, 0f)),
                    MeasureNormalizedUv(stem + "-positive-v-residual", first, positiveV, black, white, eligible,
                        new Vector2(0f, ControlShift)),
                    MeasureNormalizedUv(stem + "-control-restored", first, controlRestored, black, white, eligible)
                };
                stage.normalizedUvComparisons = comparisons;
                if (stage.eligiblePixels > 0)
                {
                    stage.observedURange = comparisons[0].maxRed - comparisons[0].minRed;
                    stage.observedVRange = comparisons[0].maxGreen - comparisons[0].minGreen;
                }
                results.Add(Measure(stem + "-positive-u", first, positiveU, eligible));
                results.Add(Measure(stem + "-positive-v", first, positiveV, eligible));
                if (stage.eligiblePixels < 1024)
                    stage.reason = "Insufficient independently visible UV signal (requires 1024 strong-signal non-seam pixels).";
                else if (stage.observedURange < 4f * ControlShift || stage.observedVRange < 4f * ControlShift)
                    stage.reason = "Insufficient spatial U/V range; a constant-coordinate or tiny visible patch is not accepted.";
                else if (comparisons.Any(comparison => comparison.maximum > RampUvTolerance))
                    stage.reason = "Step/return/repeat or known U/V-shift residual exceeds one ramp texel; inspect individual comparisons.";
                else
                {
                    stage.status = "diagnostic-stable-within-one-ramp-texel";
                    stage.reason = projectorStage
                        ? "Composite visible Projector signal is stable and both U/V controls respond; this does not independently verify every overlapping Projector. Final actual-material acceptance remains required."
                        : "Visible isolated input is stable and both U/V controls respond; final actual-material acceptance remains required.";
                }
                File.WriteAllText(Path.Combine(directory, stem + "-stage.json"), JsonUtility.ToJson(stage, true));

                void SetSelected(Texture texture)
                {
                    foreach (Material material in selected) SetBase(material, texture, Color.white);
                    Rebuild();
                }
            }
        }
        finally
        {
            var failures = new List<Exception>();
            foreach (MaterialBackup backup in backups.Values)
            {
                try { backup.Dispose(); } catch (Exception error) { failures.Add(error); }
            }
            Restore(() => radial.nearClip = originalStep);
            Restore(() => debug.materialDebugMode = originalDebug);
            for (int i = 0; i < projectors.Length; i++)
            {
                int index = i;
                Restore(() => projectors[index].enabled = enabled[index]);
            }
            Restore(() => UnityEngine.Object.DestroyImmediate(ramp));
            Restore(() => UnityEngine.Object.DestroyImmediate(rampShiftU));
            Restore(() => UnityEngine.Object.DestroyImmediate(rampShiftV));
            Restore(Rebuild);
            if (failures.Count > 0) throw new AggregateException("Terminal diagnostic restoration failed.", failures);
            var clearDirty = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (clearDirty == null) throw new InvalidOperationException("Scene dirty restoration API unavailable.");
            clearDirty.Invoke(null, new object[] { scene });

            void Restore(Action action)
            {
                try { action(); } catch (Exception error) { failures.Add(error); }
            }
        }
    }
    private static bool IsTransparent(Material material) =>
        material.HasProperty("_Surface") && material.GetFloat("_Surface") > .5f;

    private static void RequireBrg()
    {
        if (RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.BatchRendererGroup ||
            !RadialSceneBatchRendererService.IsActive || RadialSceneBatchRendererService.ResidentInstanceCount <= 0)
            throw new InvalidOperationException("Terminal input capture requires active BRG; no Legacy fallback.");
    }
    private static void Rebuild()
    {
        RadialSceneBatchRendererService.RequestRebuild();
        RadialSceneBatchRendererService.ProcessPendingChanges();
        RequireBrg();
    }
    private static Material[] FindLoadedVariants(IEnumerable<Material> materials)
    {
        Material[] sources = materials.Where(material => material != null && material.HasProperty("_BaseMap")).Distinct().ToArray();
        var owned = new HashSet<Material>(sources);
        var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(
            "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
        if (manifest == null) throw new InvalidOperationException("BRG material manifest is missing.");
        foreach (var entry in manifest.Entries)
        {
            if (entry.SourceMaterial == null || entry.SidecarMaterial == null) continue;
            if (!sources.Any(source => source == entry.SourceMaterial ||
                source.shader == entry.SourceMaterial.shader && source.name == entry.SourceMaterial.name + " (Omni Runtime)")) continue;
            owned.Add(entry.SourceMaterial);
            owned.Add(entry.SidecarMaterial);
        }
        Material[] bases = owned.ToArray();
        foreach (Material material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || !material.HasProperty("_BaseMap")) continue;
            if (bases.Any(source => material.shader == source.shader &&
                material.name.StartsWith(source.name + " (", StringComparison.Ordinal))) owned.Add(material);
        }
        return owned.ToArray();
    }
    private static void SetBase(Material material, Texture texture, Color color)
    {
        bool applied = false;
        foreach (string property in new[] { "_BaseMap", "Base_Map" })
        {
            if (!material.HasProperty(property)) continue;
            material.SetTexture(property, texture);
            applied = true;
        }
        if (!applied) throw new InvalidOperationException("UV ramp property unsupported: " + material.name);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("Base_Color")) material.SetColor("Base_Color", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
    }
    private static Texture2D CreateRamp(float shiftU = 0f, float shiftV = 0f)
    {
        const int size = RampSize;
        var texture = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true)
        { name = "Terminal UV diagnostic ramp", hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
        var colors = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            colors[y * size + x] = new Color(Mathf.Repeat((x + .5f) / size + shiftU, 1f),
                Mathf.Repeat((y + .5f) / size + shiftV, 1f), .25f, 1f);
        texture.SetPixels(colors);
        texture.Apply(false, false);
        return texture;
    }
    private static Difference Measure(string name, Capture first, Capture second, bool[] mask)
    {
        var difference = new Difference { name = name, minRed = float.MaxValue, minGreen = float.MaxValue };
        var errors = new List<float>();
        for (int i = 0; i < mask.Length; i++)
        {
            if (!mask[i]) continue;
            Color a = first.Pixels[i], b = second.Pixels[i];
            float maximum = Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));
            if (!float.IsFinite(maximum)) throw new InvalidOperationException("Nonfinite capture: " + name);
            errors.Add(maximum);
            difference.samples++;
            if (maximum > .002f) difference.changed++;
            difference.maximum = Mathf.Max(difference.maximum, maximum);
            difference.mean += maximum;
            difference.minRed = Mathf.Min(difference.minRed, a.r);
            difference.maxRed = Mathf.Max(difference.maxRed, a.r);
            difference.minGreen = Mathf.Min(difference.minGreen, a.g);
            difference.maxGreen = Mathf.Max(difference.maxGreen, a.g);
        }
        errors.Sort();
        difference.mean /= Math.Max(1, difference.samples);
        difference.p99 = errors.Count > 0 ? errors[(int)((errors.Count - 1) * .99f)] : float.PositiveInfinity;
        return difference;
    }

    private static bool SamePixelProjection(Matrix4x4 first, Matrix4x4 second)
    {
        // Depth行のnear/far変化と画面のXY/W投影を区別する。
        foreach (int row in new[] { 0, 1, 3 })
        for (int column = 0; column < 4; column++)
            if (!float.IsFinite(first[row, column]) || !float.IsFinite(second[row, column]) ||
                Mathf.Abs(first[row, column] - second[row, column]) > 1e-6f) return false;
        return true;
    }

    private static bool[] BuildUvSignalMask(bool[] floorMask, Capture black, Capture white,
        Capture ramp, UvStage stage, string directory, string stem)
    {
        var candidate = new bool[floorMask.Length];
        const float margin = ControlShift + 4f / RampSize;
        for (int index = 0; index < floorMask.Length; index++)
        {
            if (!floorMask[index]) continue;
            Color gain = white.Pixels[index] - black.Pixels[index];
            if (float.IsFinite(gain.r) && float.IsFinite(gain.g) && Mathf.Max(gain.r, gain.g) > .01f)
                stage.signalPixels++;
            // 低いopacityでhalf量子化誤差が過大に増幅する点と、repeatの不連続部を対象外にする。
            if (!float.IsFinite(gain.r) || !float.IsFinite(gain.g) || !float.IsFinite(gain.b) ||
                gain.r < .5f || gain.g < .5f || gain.b < .5f) continue;
            Color uv = NormalizeSignal(ramp.Pixels[index], black.Pixels[index], gain);
            candidate[index] = float.IsFinite(uv.r) && float.IsFinite(uv.g) && float.IsFinite(uv.b) &&
                uv.r > margin && uv.r < 1f - margin && uv.g > margin && uv.g < 1f - margin &&
                Mathf.Abs(uv.b - .25f) <= RampUvTolerance;
        }
        var mask = new bool[candidate.Length];
        var pixels = new Color32[candidate.Length];
        for (int y = 1; y < Height - 1; y++)
        for (int x = 1; x < Width - 1; x++)
        {
            int index = y * Width + x;
            bool interior = true;
            for (int dy = -1; dy <= 1 && interior; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (!candidate[(y + dy) * Width + x + dx]) { interior = false; break; }
            mask[index] = interior;
            if (interior) stage.eligiblePixels++;
            pixels[index] = interior ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
        }
        var preview = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
        try
        {
            preview.SetPixels32(pixels);
            preview.Apply(false, false);
            File.WriteAllBytes(Path.Combine(directory, stem + "-signal-mask.png"), preview.EncodeToPNG());
        }
        finally { UnityEngine.Object.DestroyImmediate(preview); }
        return mask;
    }

    private static Color NormalizeSignal(Color value, Color black, Color gain) =>
        new Color((value.r - black.r) / gain.r, (value.g - black.g) / gain.g,
            (value.b - black.b) / gain.b, 1f);

    private static Difference MeasureNormalizedUv(string name, Capture first, Capture second,
        Capture black, Capture white, bool[] mask, Vector2 expectedShift = default)
    {
        var difference = new Difference { name = name, minRed = float.MaxValue, minGreen = float.MaxValue };
        var errors = new List<float>();
        for (int index = 0; index < mask.Length; index++)
        {
            if (!mask[index]) continue;
            Color gain = white.Pixels[index] - black.Pixels[index];
            Color a = NormalizeSignal(first.Pixels[index], black.Pixels[index], gain);
            Color b = NormalizeSignal(second.Pixels[index], black.Pixels[index], gain);
            float error = Mathf.Max(Mathf.Abs(b.r - a.r - expectedShift.x),
                Mathf.Abs(b.g - a.g - expectedShift.y), Mathf.Abs(b.b - a.b));
            if (!float.IsFinite(error)) throw new InvalidOperationException("Nonfinite UV input: " + name);
            errors.Add(error);
            difference.samples++;
            if (error > RampUvTolerance) difference.changed++;
            difference.mean += error;
            difference.maximum = Mathf.Max(difference.maximum, error);
            difference.minRed = Mathf.Min(difference.minRed, a.r);
            difference.maxRed = Mathf.Max(difference.maxRed, a.r);
            difference.minGreen = Mathf.Min(difference.minGreen, a.g);
            difference.maxGreen = Mathf.Max(difference.maxGreen, a.g);
        }
        errors.Sort();
        difference.mean /= Math.Max(1, difference.samples);
        difference.p99 = errors.Count > 0 ? errors[(int)((errors.Count - 1) * .99f)] : float.PositiveInfinity;
        return difference;
    }

    private static bool[] VisibleFloorMask(Camera camera, Renderer[] renderers, HashSet<Renderer> floors,
        Capture capture, string directory, out string[] skipped)
    {
        var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
        var depthTarget = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var depthReadback = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);
        var command = new CommandBuffer { name = "Terminal visible floor identification" };
        var missing = new List<string>();
        var floorDraws = new List<FloorDrawState>();
        var diagnostics = new FloorMaskDiagnostics
        {
            cameraId = capture.RadialSnapshot.CameraInstanceId.ToString(),
            frameRevision = capture.RadialSnapshot.FrameRevision.ToString(CultureInfo.InvariantCulture),
            radialScale = capture.RadialGpuFrame.RadialScale,
            viewMatrix = capture.ViewMatrix.ToString("R"),
            gpuProjectionMatrix = capture.GpuProjectionMatrix.ToString("R")
        };
        RenderTexture previous = RenderTexture.active;
        try
        {
            target.Create();
            command.SetRenderTarget(target);
            command.ClearRenderTarget(true, true, Color.clear);
            using (var surfaceDraw = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
            {
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                for (int sub = 0; sub < filter.sharedMesh.subMeshCount; sub++)
                {
                    Material material = materials.Length == 0 ? null : materials[Math.Min(sub, materials.Length - 1)];
                    int pass = material == null ? -1 : material.FindPass("ScenePickingPass");
                    if (pass < 0) { missing.Add(renderer.name); continue; }
                    surfaceDraw.Draw(renderer, material, sub, pass,
                        floors.Contains(renderer) ? Vector4.one : new Vector4(0f, 0f, 0f, 1f));
                    diagnostics.pickingDraws++;
                }
            }
            }
            Graphics.ExecuteCommandBuffer(command);
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            Color32[] pixels = texture.GetPixels32();
            File.WriteAllBytes(Path.Combine(directory, "visible-floor-raw-id.png"), texture.EncodeToPNG());
            // 実CameraのDepthと床DepthOnlyの値を同じ画素で照合し、Pickingだけの偽の床を除く。
            depthTarget.Create();
            command.Clear();
            command.SetRenderTarget(depthTarget);
            command.ClearRenderTarget(true, true, new Color(-1f, -1f, -1f, -1f));
            using (var surfaceDraw = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
            {
            foreach (Renderer floor in floors)
            {
                if (!floor.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                Material[] materials = floor.sharedMaterials;
                for (int sub = 0; sub < filter.sharedMesh.subMeshCount; sub++)
                {
                    Material material = materials.Length == 0 ? null : materials[Math.Min(sub, materials.Length - 1)];
                    int pass = material == null ? -1 : material.FindPass("DepthOnly");
                    if (pass < 0 || !material.GetShaderPassEnabled("DepthOnly")) continue;
                    if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > .5f) continue;
                    var sourceBlock = new MaterialPropertyBlock();
                    floor.GetPropertyBlock(sourceBlock, Math.Min(sub, materials.Length - 1));
                    if (sourceBlock.isEmpty) floor.GetPropertyBlock(sourceBlock);
                    floorDraws.Add(new FloorDrawState
                    {
                        renderer = floor.name, shader = material.shader.name, subMesh = sub, pass = pass,
                        forceRenderingOff = floor.forceRenderingOff,
                        warpExcluded = Omni.RadialGlobalRenderSystem.IsWarpExcluded(floor),
                        sourceUseRadialTransform = sourceBlock.GetFloat("_RadialGlobal_UseRadialTransform")
                    });
                    surfaceDraw.Draw(floor, material, sub, pass);
                }
            }
            }
            Graphics.ExecuteCommandBuffer(command);
            RenderTexture.active = depthTarget;
            depthReadback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            depthReadback.Apply();
            Color[] floorDepth = depthReadback.GetPixels();
            File.WriteAllBytes(Path.Combine(directory, "visible-floor-raw-depth.exr"),
                depthReadback.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
            if (capture.DepthPixels.Length != pixels.Length)
                throw new InvalidOperationException("Floor ID and actual camera depth dimensions differ.");
            diagnostics.floorDraws = floorDraws.ToArray();
            for (int index = 0; index < pixels.Length; index++)
            {
                bool id = pixels[index].r >= 128;
                bool depth = IsWrittenDepth(floorDepth[index].r);
                bool bottom = index / Width < Height * .41f;
                if (id) diagnostics.idAll++;
                if (depth) diagnostics.depthWrittenAll++;
                if (bottom && id) diagnostics.idBottom++;
                if (bottom && depth) diagnostics.depthWrittenBottom++;
                if (bottom && id && depth) diagnostics.idAndDepthBottom++;
            }
            diagnostics.sameY = MeasureDepthErrors(pixels, floorDepth, capture.DepthPixels, false);
            diagnostics.flippedY = MeasureDepthErrors(pixels, floorDepth, capture.DepthPixels, true);
            diagnostics.cameraHalfRounded = MeasureDepthErrors(pixels, floorDepth, capture.DepthPixels, false, true);
            bool[] mask = new bool[pixels.Length];
            var visible = new Color32[pixels.Length];
            // 下側41%のみ。対象外の球、台座、床境界は深度テストと2px侵食で除外する。
            for (int y = 2; y < Height * .41f - 2; y++)
            for (int x = 2; x < Width - 2; x++)
            {
                bool interior = true;
                bool idInterior = true;
                for (int dy = -2; dy <= 2 && idInterior; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (pixels[(y + dy) * Width + x + dx].r < 128) { idInterior = false; break; }
                if (idInterior) diagnostics.erodedIdBottom++;
                for (int dy = -2; dy <= 2 && interior; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int sample = (y + dy) * Width + x + dx;
                    if (pixels[sample].r < 128 || !IsWrittenDepth(floorDepth[sample].r) ||
                        !float.IsFinite(capture.DepthPixels[sample].g) ||
                        Mathf.Abs(floorDepth[sample].r - capture.DepthPixels[sample].g) > 1e-5f)
                    { interior = false; break; }
                }
                mask[y * Width + x] = interior;
                if (interior) diagnostics.finalMask++;
                visible[y * Width + x] = interior ? new Color32(255,255,255,255) : new Color32(0,0,0,255);
            }
            texture.SetPixels32(visible); texture.Apply();
            File.WriteAllBytes(Path.Combine(directory, "visible-floor-mask.png"), texture.EncodeToPNG());
            File.WriteAllText(Path.Combine(directory, "visible-floor-diagnostics.json"), JsonUtility.ToJson(diagnostics, true));
            skipped = missing.Distinct().ToArray();
            return mask;
        }
        finally
        {
            RenderTexture.active = previous;
            command.Dispose(); target.Release();
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(texture);
            depthTarget.Release();
            UnityEngine.Object.DestroyImmediate(depthTarget);
            UnityEngine.Object.DestroyImmediate(depthReadback);
        }
    }

    private static bool IsWrittenDepth(float value) => float.IsFinite(value) && value >= 0f && value <= 1f;

    private static DepthErrors MeasureDepthErrors(Color32[] id, Color[] floor, Color[] actual, bool flipY,
        bool roundCameraToHalf = false)
    {
        var result = new DepthErrors();
        var errors = new List<float>();
        for (int y = 0; y < Height * .41f; y++)
        for (int x = 0; x < Width; x++)
        {
            int index = y * Width + x;
            int cameraIndex = (flipY ? Height - 1 - y : y) * Width + x;
            if (id[index].r < 128 || !IsWrittenDepth(floor[index].r) ||
                !IsWrittenDepth(actual[cameraIndex].g)) continue;
            float cameraDepth = actual[cameraIndex].g;
            if (roundCameraToHalf) cameraDepth = Mathf.HalfToFloat(Mathf.FloatToHalf(cameraDepth));
            float error = Mathf.Abs(floor[index].r - cameraDepth);
            errors.Add(error);
            result.mean += error;
            if (error <= 1e-5f) result.match1e5++;
            if (error <= 5e-4f) result.match5e4++;
        }
        errors.Sort();
        result.samples = errors.Count;
        if (errors.Count > 0)
        {
            result.mean /= errors.Count;
            result.p50 = errors[(int)((errors.Count - 1) * .50f)];
            result.p95 = errors[(int)((errors.Count - 1) * .95f)];
            result.p99 = errors[(int)((errors.Count - 1) * .99f)];
            result.maximum = errors[errors.Count - 1];
        }
        return result;
    }
}
