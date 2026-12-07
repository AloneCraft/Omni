using System;
using System.Collections.Generic;
using System.IO;
using Omni.Lighting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification
{
    /// <summary>同じ照明状態で比較する間、停止と復元が必要な観察用の自動移動です。</summary>
    public interface ILightingVerificationMotion { }

    /// <summary>独立照明シーンの比較対象、ベイク状態、リアルタイム更新を管理します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class LightingVerificationController : MonoBehaviour
    {
        /// <summary>製品と同じ View Scale（M = 1）。</summary>
        public const float ProductViewScale = 1.0f;
        /// <summary>
        /// 強い圧縮の検証の View Scale（M = 100）。曲がり始めが論理距離 約 0.01 m になります
        /// （旧: S = 0.01・M = 1 と同じ形の曲線。2026-10-04 に S の設定を製品から消しました）。
        /// </summary>
        public const float StressViewScale = 100.0f;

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
        private int previousAntiAliasing;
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
        /// <summary>撮影カメラの View Scale（M）。RadialCamera が無ければ 0。</summary>
        public float ViewScale => captureCamera != null &&
            captureCamera.TryGetComponent(out Omni.RadialCamera radial)
                ? Mathf.Pow(2f, radial.EffectiveLog2ViewScale)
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
            ApplyViewScale(ProductViewScale);
        }

        public void ApplyViewScale(float value)
        {
            if (captureCamera == null) return;
            Omni.RadialCamera radial = Omni.RadialCamera.GetOrAdd(captureCamera);
            radial.SetViewScale(Mathf.Max(value, 1.0e-6f));
        }

        /// <summary>
        /// Omni側の見本で使うMaterialを差し替え、差し替える前のMaterialを返します。保存するのは元（URP）のMaterialで、
        /// 比較スコープ（撮影・Play・Player Build）がRadial版を渡します。Omni側を表示中なら見本へすぐ反映します。
        /// </summary>
        public Material ReplaceOmniWitnessMaterial(Material material)
        {
            Material previous = omniWitnessMaterial;
            omniWitnessMaterial = material;
            if (standardWitness != null && standardWitness == omniWitness &&
                standardWitness.sharedMaterial == previous)
            {
                standardWitness.sharedMaterial = material;
                Omni.RadialGlobalRenderSystem.MarkDirty();
            }
            return previous;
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
                        safeRunId, feature, rendererMode, ViewScale);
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
            string pipelineState = this.TryValidateActivePipeline(out string pipelineReason)
                ? "pipeline ready"
                : pipelineReason;
            return $"{feature}; {bakedState}; viewScale={ViewScale:G6}; " +
                $"realtimeComplete={RealtimeProbeFinished}; {pipelineState}";
        }

        /// <summary>
        /// この検証が使うURP資産（専用の資産が無ければ有効な資産）が、必要な設定を持つかを確かめます。
        /// </summary>
        public bool TryValidateActivePipeline(out string reason)
        {
            RenderPipelineAsset pipeline = requiredPipelineAsset != null
                ? requiredPipelineAsset
                : GraphicsSettings.currentRenderPipeline;
            return TryValidatePipeline(feature, pipeline, out reason);
        }

        /// <summary>
        /// Lightmapの検証は従来のLight ProbeとMixed Lighting、Reflection Probeの検証はBlendingとBox Projectionを
        /// URP資産に要求します。LightmapとReflection ProbeのSceneは専用のURP資産へ切り替えず、導入先のプロジェクトの
        /// 資産で描くため、設定が足りなければ理由を返します（撮影はFail Closedにします）。
        /// </summary>
        public static bool TryValidatePipeline(
            LightingVerificationFeature feature,
            RenderPipelineAsset pipeline,
            out string reason)
        {
            reason = string.Empty;
            if (feature != LightingVerificationFeature.Lightmaps &&
                feature != LightingVerificationFeature.ReflectionProbes)
            {
                return true;
            }

            if (pipeline is not UniversalRenderPipelineAsset urp)
            {
                reason = $"{feature} verification requires an active URP asset.";
                return false;
            }

            var missing = new List<string>();
            if (feature == LightingVerificationFeature.Lightmaps)
            {
                if (urp.lightProbeSystem != LightProbeSystem.LegacyLightProbes)
                {
                    missing.Add("Light Probe System: Light Probe Groups");
                }
                if (!urp.supportsMixedLighting)
                {
                    missing.Add("Mixed Lighting");
                }
            }
            else
            {
                if (!urp.reflectionProbeBlending)
                {
                    missing.Add("Reflection Probe Blending");
                }
                if (!urp.reflectionProbeBoxProjection)
                {
                    missing.Add("Reflection Probe Box Projection");
                }
            }

            if (missing.Count == 0)
            {
                return true;
            }

            reason = $"{feature} verification needs {string.Join(", ", missing)} in URP asset '{urp.name}'.";
            return false;
        }

        private void OnEnable()
        {
            // 差し替えを持ったまま呼ばれても、二重に数えず、控えた元の資産も上書きしない。
            if (ownsPipelineOverride) return;

            if (requiredPipelineAsset == null)
            {
                if (!this.TryValidateActivePipeline(out string reason))
                {
                    Debug.LogWarning("[Omni Verification] " + reason, this);
                }
                return;
            }

            RenderPipelineAsset currentPipeline = QualitySettings.renderPipeline;
            if (currentPipeline == requiredPipelineAsset)
            {
                previousPipelineAsset = null;
                return;
            }

            previousPipelineAsset = currentPipeline;
            // URP は差し替えた資産でパイプラインを作るときに、その MSAA を antiAliasing へ書き写す。
            previousAntiAliasing = QualitySettings.antiAliasing;
            ownsPipelineOverride = true;
            OmniPipelineOverrideRegistry.Acquire();
            QualitySettings.renderPipeline = requiredPipelineAsset;
        }

        private void OnDisable()
        {
            if (!ownsPipelineOverride) return;
            if (requiredPipelineAsset != null && QualitySettings.renderPipeline == requiredPipelineAsset)
            {
                QualitySettings.renderPipeline = previousPipelineAsset;
                // 元の資産で URP が描き直す前に保存されても、差し替え中の値を残さない。
                QualitySettings.antiAliasing = previousAntiAliasing;
            }
            previousPipelineAsset = null;
            ownsPipelineOverride = false;
            OmniPipelineOverrideRegistry.Release();
        }
    }
}
