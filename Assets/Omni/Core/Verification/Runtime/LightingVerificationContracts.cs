using System;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>照明検証シーンが担当する機能です。</summary>
    /// <remarks>Scene に数値で保存されるので、値を明示して固定します。</remarks>
    public enum LightingVerificationFeature
    {
        ReflectionProbes = 0,
        AdaptiveProbeVolumes = 1,
        TerminalLighting = 2,
        Lightmaps = 3
    }

    /// <summary>標準URPとOmniの線形HDR比較結果です。</summary>
    [Serializable]
    public sealed class LightingVerificationMetrics
    {
        public string runId;
        public string feature;
        public string rendererMode;
        public string comparisonMode;
        /// <summary>撮影カメラの View Scale（M）。写像は Smooth Log（S = 1）だけです。</summary>
        public float viewScale;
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
        public int meshVertexCount;
        public int meshTriangleCount;
        public int physicalSurfaceSampleCount;
        public int referenceProjectedSampleCount;
        public int candidateProjectedSampleCount;
        public Vector2 referenceProjectedPixelMin;
        public Vector2 referenceProjectedPixelMax;
        public Vector2 candidateProjectedPixelMin;
        public Vector2 candidateProjectedPixelMax;
        public Vector2 referenceGpuIdPixelMin;
        public Vector2 referenceGpuIdPixelMax;
        public Vector2 candidateGpuIdPixelMin;
        public Vector2 candidateGpuIdPixelMax;
        public int referenceGpuIdSampleCount;
        public int candidateGpuIdSampleCount;
        public int referenceDepthTextureSampleCount;
        public int candidateDepthTextureSampleCount;
        public int referenceExpectedDepthSampleCount;
        public int candidateExpectedDepthSampleCount;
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

    /// <summary>影ON/OFF差分マスクを、同じ物理配置の2経路間で比較した結果です。</summary>
    [Serializable]
    public sealed class LightingVerificationShadowParityMetrics
    {
        public string runId;
        public string octaveCondition;
        public string referenceRoute;
        public string candidateRoute;
        public int referenceSampleCount;
        public int candidateSampleCount;
        public int referenceAffectedPixelCount;
        public int candidateAffectedPixelCount;
        public int intersectionPixelCount;
        public int unionPixelCount;
        public float intersectionOverUnion;
        public Vector2 referenceCentroid;
        public Vector2 candidateCentroid;
        public float centroidDistancePixels;
        public RectInt referenceBounds;
        public RectInt candidateBounds;
        public bool passed;
        public string failureReason;

        /// <summary>製品条件で影の位置と形状が一致しているかを評価します。</summary>
        public void Evaluate(
            float minimumIntersectionOverUnion = 0.9f,
            float maximumCentroidDistancePixels = 2f)
        {
            bool wasDrawn = referenceAffectedPixelCount > 0 &&
                candidateAffectedPixelCount > 0;
            passed = wasDrawn &&
                intersectionOverUnion >= minimumIntersectionOverUnion &&
                centroidDistancePixels <= maximumCentroidDistancePixels;
            failureReason = passed
                ? string.Empty
                : !wasDrawn
                    ? "Reference or candidate shadow difference mask was empty."
                    : $"iou={intersectionOverUnion:F4}, " +
                      $"centroidDistance={centroidDistancePixels:F3}px";
        }
    }

    /// <summary>影ON/OFFから抽出した差分領域です。</summary>
    public sealed class LightingVerificationShadowDifferenceMask
    {
        internal readonly bool[] Pixels;

        public int Width { get; }
        public int Height { get; }
        public int SampleCount { get; }
        public int AffectedPixelCount { get; }
        public RectInt Bounds { get; }
        public Vector2 Centroid { get; }

        internal LightingVerificationShadowDifferenceMask(
            bool[] pixels,
            int width,
            int height,
            int sampleCount,
            int affectedPixelCount,
            RectInt bounds,
            Vector2 centroid)
        {
            Pixels = pixels;
            Width = width;
            Height = height;
            SampleCount = sampleCount;
            AffectedPixelCount = affectedPixelCount;
            Bounds = bounds;
            Centroid = centroid;
        }
    }

    /// <summary>照明検証で共有するシーンと出力の規約です。</summary>
    public static partial class LightingVerificationPaths
    {
        public const string RootRelative = "Verification/Functions/Lighting";
        public const string ReflectionSceneRelative = RootRelative + "/ReflectionProbes.unity";
        public const string LightmapSceneRelative = RootRelative + "/Lightmaps.unity";
        public static readonly string Root = OmniProductPaths.Combine(RootRelative);
        public static readonly string ReflectionScene = Root + "/ReflectionProbes.unity";
        public static readonly string RealtimeShadowScene = Root + "/RealtimeShadows.unity";
        public static readonly string LightmapScene = Root + "/Lightmaps.unity";

        public static string SceneFor(LightingVerificationFeature feature)
        {
            if (TryGetScene(feature, out string path))
                return path;
            throw new ArgumentOutOfRangeException(nameof(feature), feature, null);
        }

        /// <summary>この環境にその機能の検証 Scene があるときだけ true を返します。</summary>
        public static bool TryGetScene(LightingVerificationFeature feature, out string path)
        {
            switch (feature)
            {
                case LightingVerificationFeature.ReflectionProbes:
                    path = ReflectionScene;
                    return true;
                case LightingVerificationFeature.Lightmaps:
                    path = LightmapScene;
                    return true;
            }

            // APV と Terminal の Scene は開発環境（Assets/Omni/Development）にだけあります。
            path = null;
            GetDevelopmentScene(feature, ref path);
            return path != null;
        }

        static partial void GetDevelopmentScene(LightingVerificationFeature feature, ref string path);
    }
}
