using System;
using System.IO;
using Omni.Lighting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    /// <summary>独立照明シーンの比較対象、ベイク状態、リアルタイム更新を管理します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class LightingVerificationController : MonoBehaviour
    {
        public const float ProductOctaveStep = 1.0f;
        public const float StressOctaveStep = 0.01f;

        [SerializeField] private LightingVerificationFeature feature;
        [SerializeField] private Camera captureCamera;
        [SerializeField] private Camera standardCaptureCamera;
        [SerializeField] private Renderer standardWitness;
        [SerializeField] private Renderer omniWitness;
        [SerializeField] private Material standardWitnessMaterial;
        [SerializeField] private Material omniWitnessMaterial;
        [SerializeField] private Transform movingReflectionTarget;
        [SerializeField] private ReflectionProbe bakedProbe;
        [SerializeField] private ReflectionProbe realtimeProbe;
        [SerializeField] private ReflectionProbe overlapProbe;
        [SerializeField] private OmniLightingSpace lightingSpace;
        [SerializeField] private RenderPipelineAsset requiredPipelineAsset;
        [SerializeField] private UnityEngine.Object bakedDataAsset;

        private RenderPipelineAsset previousPipelineAsset;
        private bool ownsPipelineOverride;
        private int realtimeRenderId = -1;

        public LightingVerificationFeature Feature => feature;
        public Camera CaptureCamera => captureCamera;
        public Camera StandardCaptureCamera => standardCaptureCamera;
        public Renderer StandardWitness => standardWitness;
        public Renderer OmniWitness => omniWitness;
        public Material StandardWitnessMaterial => standardWitnessMaterial;
        public Material OmniWitnessMaterial => omniWitnessMaterial;
        public ReflectionProbe BakedProbe => bakedProbe;
        public ReflectionProbe RealtimeProbe => realtimeProbe;
        public ReflectionProbe OverlapProbe => overlapProbe;
        public OmniLightingSpace LightingSpace => lightingSpace;
        public UnityEngine.Object BakedDataAsset => bakedDataAsset;
        public float OctaveStep => captureCamera != null &&
            captureCamera.TryGetComponent(out Omni.RadialCamera radial)
                ? radial.octaveStep
                : 0f;
        public bool RealtimeProbeFinished => realtimeProbe == null ||
            realtimeRenderId < 0 || realtimeProbe.IsFinishedRendering(realtimeRenderId);

        public void Configure(
            LightingVerificationFeature sceneFeature,
            Camera camera,
            Renderer reference,
            Renderer candidate,
            OmniLightingSpace sceneLightingSpace,
            Transform movingTarget = null,
            ReflectionProbe baked = null,
            ReflectionProbe realtime = null,
            ReflectionProbe overlap = null,
            RenderPipelineAsset pipelineAsset = null,
            UnityEngine.Object lightingData = null,
            Camera referenceCamera = null,
            Material referenceMaterial = null,
            Material candidateMaterial = null)
        {
            feature = sceneFeature;
            captureCamera = camera;
            standardCaptureCamera = referenceCamera != null ? referenceCamera : camera;
            standardWitness = reference;
            omniWitness = candidate;
            standardWitnessMaterial =
                referenceMaterial != null ? referenceMaterial : reference.sharedMaterial;
            omniWitnessMaterial =
                candidateMaterial != null ? candidateMaterial : candidate.sharedMaterial;
            lightingSpace = sceneLightingSpace;
            movingReflectionTarget = movingTarget;
            bakedProbe = baked;
            realtimeProbe = realtime;
            overlapProbe = overlap;
            requiredPipelineAsset = pipelineAsset;
            bakedDataAsset = lightingData;
            SelectOmni(true);
            ApplyOctaveStep(ProductOctaveStep);
        }

        public void ApplyOctaveStep(float value)
        {
            if (captureCamera == null) return;
            Omni.RadialCamera radial = Omni.RadialCamera.GetOrAdd(captureCamera);
            radial.autoRadialScale = false;
            radial.octaveStep = Mathf.Max(value, 1.0e-6f);
            radial.SetIdentityViewScale();
        }

        public void SelectOmni(bool useOmni)
        {
            if (standardWitness != null && standardWitness == omniWitness)
            {
                standardWitness.gameObject.SetActive(true);
                standardWitness.sharedMaterial =
                    useOmni ? omniWitnessMaterial : standardWitnessMaterial;
                Omni.RadialGlobalRenderSystem.MarkDirty();
                return;
            }
            if (standardWitness != null) standardWitness.gameObject.SetActive(!useOmni);
            if (omniWitness != null) omniWitness.gameObject.SetActive(useOmni);
        }

        /// <summary>動的反射対象を決定的な位置へ移し、ViaScripting probeを更新します。</summary>
        public int RenderRealtimeProbe()
        {
            if (realtimeProbe == null) return -1;
            if (movingReflectionTarget != null)
                movingReflectionTarget.localPosition = new Vector3(2.5f, 1.25f, 1.5f);
            realtimeRenderId = realtimeProbe.RenderProbe();
            return realtimeRenderId;
        }

        /// <summary>標準URPとOmniを同じ位置で順次描画し、HDR比較証跡を保存します。</summary>
        public LightingVerificationMetrics CaptureComparison(
            string runId,
            string rendererMode,
            string artifactSuffix = "")
        {
            if (captureCamera == null || standardWitness == null || omniWitness == null)
                throw new InvalidOperationException("Lighting comparison references are incomplete.");
            string safeRunId = string.IsNullOrWhiteSpace(runId)
                ? DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")
                : runId;
            string output = Path.Combine(
                Application.persistentDataPath, "OmniLighting", safeRunId);
            string artifactStem = feature + (artifactSuffix ?? string.Empty);
            bool standardActive = standardWitness.gameObject.activeSelf;
            bool omniActive = omniWitness.gameObject.activeSelf;
            Bounds physicalWitnessBounds = ResolvePhysicalBounds(standardWitness);
            try
            {
                SelectOmni(false);
                using LightingVerificationCaptureService.Capture reference =
                    LightingVerificationCaptureService.CaptureHdr(
                        standardCaptureCamera, standardWitness,
                        output, artifactStem + "-standard",
                        physicalBounds: physicalWitnessBounds);
                SelectOmni(true);
                using LightingVerificationCaptureService.Capture omniLinear =
                    LightingVerificationCaptureService.CaptureHdr(
                        standardCaptureCamera, omniWitness,
                        output, artifactStem + "-omni-linear-camera",
                        physicalBounds: physicalWitnessBounds);
                using LightingVerificationCaptureService.Capture candidate =
                    LightingVerificationCaptureService.CaptureHdr(
                        captureCamera, omniWitness, output, artifactStem + "-omni",
                        physicalBounds: physicalWitnessBounds);
                LightingVerificationMetrics shaderParity =
                    LightingVerificationCaptureService.ComparePhysicalSurface(
                        reference, standardCaptureCamera,
                        omniLinear, standardCaptureCamera,
                        standardWitness,
                        safeRunId, feature, rendererMode + "-ShaderParity", 0f);
                LightingVerificationCaptureService.WriteMetrics(
                    shaderParity, output, artifactStem + "-shader-parity");
                LightingVerificationInputMetrics shaderInputParity =
                    LightingVerificationCaptureService.ComparePhysicalInputs(
                        reference, standardCaptureCamera,
                        omniLinear, standardCaptureCamera,
                        standardWitness,
                        safeRunId, feature, rendererMode + "-ShaderParity");
                LightingVerificationCaptureService.WriteInputMetrics(
                    shaderInputParity, output, artifactStem + "-shader-parity");
                LightingVerificationMetrics metrics =
                    LightingVerificationCaptureService.ComparePhysicalSurface(
                        reference, standardCaptureCamera,
                        candidate, captureCamera,
                        standardWitness,
                        safeRunId, feature, rendererMode, OctaveStep);
                LightingVerificationCaptureService.WriteMetrics(
                    metrics, output, artifactStem);
                LightingVerificationInputMetrics inputMetrics =
                    LightingVerificationCaptureService.ComparePhysicalInputs(
                        reference, standardCaptureCamera,
                        candidate, captureCamera,
                        standardWitness,
                        safeRunId, feature, rendererMode);
                LightingVerificationCaptureService.WriteInputMetrics(
                    inputMetrics, output, artifactStem);
                return metrics;
            }
            finally
            {
                standardWitness.gameObject.SetActive(standardActive);
                omniWitness.gameObject.SetActive(omniActive);
            }
        }

        private static Bounds ResolvePhysicalBounds(Renderer renderer)
        {
            MeshFilter filter = renderer != null
                ? renderer.GetComponent<MeshFilter>()
                : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                throw new InvalidOperationException(
                    "Lighting comparison requires a MeshFilter physical witness.");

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

        public string DescribeState()
        {
            string bakedState = feature switch
            {
                LightingVerificationFeature.ReflectionProbes =>
                    bakedProbe != null && bakedProbe.bakedTexture != null
                        ? "Baked reflection ready"
                        : "Baked reflection missing",
                LightingVerificationFeature.AdaptiveProbeVolumes =>
                    bakedDataAsset is ProbeVolumeBakingSet bakingSet
                        ? bakingSet.HasBakedData()
                            ? "APV baked data ready"
                            : "APV Baking Set assigned but unbaked"
                        : "APV Baking Set missing",
                LightingVerificationFeature.TerminalLighting =>
                    bakedDataAsset is ProbeVolumeBakingSet terminalBakingSet &&
                    terminalBakingSet.HasBakedData()
                        ? "Terminal lighting fixture; APV baked data ready"
                        : "Terminal lighting fixture; APV baked data missing",
                LightingVerificationFeature.Lightmaps =>
                    LightmapSettings.lightmaps != null && LightmapSettings.lightmaps.Length > 0
                        ? $"Lightmaps={LightmapSettings.lightmaps.Length}"
                        : "Lightmaps missing",
                _ => "Unknown"
            };
            return $"{feature}; {bakedState}; octave={OctaveStep:G6}; " +
                $"realtimeComplete={RealtimeProbeFinished}";
        }

        private void OnEnable()
        {
            if (requiredPipelineAsset == null) return;

            RenderPipelineAsset currentPipeline = QualitySettings.renderPipeline;
            if (currentPipeline == requiredPipelineAsset)
            {
                previousPipelineAsset = null;
                ownsPipelineOverride = false;
                return;
            }

            previousPipelineAsset = currentPipeline;
            ownsPipelineOverride = true;
            QualitySettings.renderPipeline = requiredPipelineAsset;
        }

        private void OnDisable()
        {
            if (requiredPipelineAsset == null || !ownsPipelineOverride) return;
            if (QualitySettings.renderPipeline == requiredPipelineAsset)
                QualitySettings.renderPipeline = previousPipelineAsset;
            previousPipelineAsset = null;
            ownsPipelineOverride = false;
        }
    }
}
