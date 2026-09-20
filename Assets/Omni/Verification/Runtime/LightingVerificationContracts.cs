using System;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>照明検証シーンが担当する機能です。</summary>
    public enum LightingVerificationFeature
    {
        ReflectionProbes,
        AdaptiveProbeVolumes,
        Lightmaps
    }

    /// <summary>標準URPとOmniの線形HDR比較結果です。</summary>
    [Serializable]
    public sealed class LightingVerificationMetrics
    {
        public string runId;
        public string feature;
        public string rendererMode;
        public string comparisonMode;
        public float octaveStep;
        public int measuredPixelCount;
        public int measuredSurfaceSampleCount;
        public float referenceMeanLuminance;
        public float candidateMeanLuminance;
        public float meanLuminanceRatio;
        public float normalizedRgbErrorP95;
        public bool targetWasDrawn;
        public bool passed;
        public string failureReason;

        /// <summary>既定の受入閾値を適用します。</summary>
        public void Evaluate(float minimumRatio = 0.95f, float maximumRatio = 1.05f,
            float maximumP95Error = 0.05f)
        {
            targetWasDrawn = measuredPixelCount > 0 && referenceMeanLuminance > 0.0001f;
            passed = targetWasDrawn &&
                meanLuminanceRatio >= minimumRatio &&
                meanLuminanceRatio <= maximumRatio &&
                normalizedRgbErrorP95 <= maximumP95Error;
            failureReason = passed
                ? string.Empty
                : !targetWasDrawn
                    ? "Target ID mask did not contain a rendered reference sample."
                    : $"ratio={meanLuminanceRatio:F4}, p95={normalizedRgbErrorP95:F4}";
        }
    }

    /// <summary>同じ物理表面点で採取したCamera Depth/Normals入力の比較結果です。</summary>
    [Serializable]
    public sealed class LightingVerificationInputMetrics
    {
        public string runId;
        public string feature;
        public string rendererMode;
        public int projectedDepthSampleCount;
        public int referenceVisibleDepthSampleCount;
        public int candidateVisibleDepthSampleCount;
        public int measuredDepthSampleCount;
        public int rejectedDepthSampleCount;
        public int measuredNormalSampleCount;
        public float referenceRawDepthMeanAbsoluteError;
        public float referenceRawDepthP95AbsoluteError;
        public float candidateRawDepthMeanAbsoluteError;
        public float candidateRawDepthP95AbsoluteError;
        public float referenceMeanLinearEyeDepth;
        public float candidateMeanLinearEyeDepth;
        public float referenceCandidateDepthMeanAbsoluteError;
        public float referenceCandidateDepthP95AbsoluteError;
        public float referenceExpectedDepthMeanAbsoluteError;
        public float referenceExpectedDepthP95AbsoluteError;
        public float candidateExpectedDepthMeanAbsoluteError;
        public float candidateExpectedDepthP95AbsoluteError;
        public float candidateRasterExpectedDepthMeanAbsoluteError;
        public float candidateRasterExpectedDepthP95AbsoluteError;
        public float referenceCameraNearClipPlane;
        public float referenceProjectionNearClipPlane;
        public float referenceCameraFarClipPlane;
        public float referenceProjectionFarClipPlane;
        public float candidateCameraNearClipPlane;
        public float candidateProjectionNearClipPlane;
        public float candidateCameraFarClipPlane;
        public float candidateProjectionFarClipPlane;
        public bool candidateRadialActive;
        public bool candidateRadialEyeAtWarpCenter;
        public float candidateRadialScale;
        public float candidateRadialMode;
        public float candidateLinearRadius;
        public float candidateLog2ViewScale;
        public float referenceCandidateNormalMeanAngle;
        public float referenceCandidateNormalP95Angle;
        public float referenceExpectedNormalMeanAngle;
        public float referenceExpectedNormalP95Angle;
        public float candidateExpectedNormalMeanAngle;
        public float candidateExpectedNormalP95Angle;
    }

    /// <summary>照明検証で共有するシーンと出力の規約です。</summary>
    public static class LightingVerificationPaths
    {
        public const string Root = "Assets/Omni/Verification/Functions/Lighting";
        public const string ReflectionScene = Root + "/ReflectionProbes.unity";
        public const string RealtimeShadowScene = Root + "/RealtimeShadows.unity";
        public const string TerminalShadowIsolationScene =
            Root + "/TerminalShadowIsolation.unity";
        public const string AdaptiveProbeVolumeScene = Root + "/AdaptiveProbeVolumes.unity";
        public const string LightmapScene = Root + "/Lightmaps.unity";

        public static string SceneFor(LightingVerificationFeature feature)
        {
            switch (feature)
            {
                case LightingVerificationFeature.ReflectionProbes:
                    return ReflectionScene;
                case LightingVerificationFeature.AdaptiveProbeVolumes:
                    return AdaptiveProbeVolumeScene;
                case LightingVerificationFeature.Lightmaps:
                    return LightmapScene;
                default:
                    throw new ArgumentOutOfRangeException(nameof(feature), feature, null);
            }
        }
    }
}
