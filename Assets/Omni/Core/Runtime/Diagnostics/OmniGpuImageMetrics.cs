using System;
using UnityEngine;

namespace Omni.Diagnostics
{
    /// <summary>
    /// 実GPU比較で共通利用する、割り当てを発生させない画素統計です。
    /// mask が false の画素は背景・UIとして比較から除外します。
    /// </summary>
    public static class OmniGpuImageMetrics
    {
        public static bool TryCompute(
            Color32[] reference,
            Color32[] candidate,
            bool[] mask,
            int width,
            int height,
            out OmniGpuImageMetricResult result)
        {
            result = default;
            if (reference == null || candidate == null || mask == null ||
                width <= 0 || height <= 0 ||
                reference.Length != width * height ||
                candidate.Length != reference.Length ||
                mask.Length != reference.Length)
            {
                return false;
            }

            long count = 0L;
            double error = 0.0;
            double referenceMean = 0.0;
            double candidateMean = 0.0;
            double referenceSquared = 0.0;
            double candidateSquared = 0.0;
            double cross = 0.0;
            double referenceLuminanceCentroidX = 0.0;
            double referenceLuminanceCentroidY = 0.0;
            double candidateLuminanceCentroidX = 0.0;
            double candidateLuminanceCentroidY = 0.0;

            for (int index = 0; index < reference.Length; index++)
            {
                if (!mask[index])
                {
                    continue;
                }

                Color32 left = reference[index];
                Color32 right = candidate[index];
                double leftLuminance = Luminance(left);
                double rightLuminance = Luminance(right);
                double leftNormalized = leftLuminance / 255.0;
                double rightNormalized = rightLuminance / 255.0;
                double redError = Math.Abs(left.r - right.r) / 255.0;
                double greenError = Math.Abs(left.g - right.g) / 255.0;
                double blueError = Math.Abs(left.b - right.b) / 255.0;
                error += (redError + greenError + blueError) / 3.0;
                referenceMean += leftNormalized;
                candidateMean += rightNormalized;
                referenceSquared += leftNormalized * leftNormalized;
                candidateSquared += rightNormalized * rightNormalized;
                cross += leftNormalized * rightNormalized;

                int x = index % width;
                int y = index / width;
                referenceLuminanceCentroidX += x * leftNormalized;
                referenceLuminanceCentroidY += y * leftNormalized;
                candidateLuminanceCentroidX += x * rightNormalized;
                candidateLuminanceCentroidY += y * rightNormalized;
                count++;
            }

            if (count == 0L)
            {
                return false;
            }

            double meanLeft = referenceMean / count;
            double meanRight = candidateMean / count;
            double varianceLeft = Math.Max(0.0, referenceSquared / count - meanLeft * meanLeft);
            double varianceRight = Math.Max(0.0, candidateSquared / count - meanRight * meanRight);
            double covariance = cross / count - meanLeft * meanRight;
            const double c1 = 0.01 * 0.01;
            const double c2 = 0.03 * 0.03;
            double ssim = ((2.0 * meanLeft * meanRight + c1) *
                           (2.0 * covariance + c2)) /
                          ((meanLeft * meanLeft + meanRight * meanRight + c1) *
                           (varianceLeft + varianceRight + c2));

            result = new OmniGpuImageMetricResult(
                count,
                error / count,
                Math.Max(0.0, Math.Min(1.0, ssim)),
                new Vector2(
                    (float)(referenceLuminanceCentroidX / Math.Max(1e-12, referenceMean)),
                    (float)(referenceLuminanceCentroidY / Math.Max(1e-12, referenceMean))),
                new Vector2(
                    (float)(candidateLuminanceCentroidX / Math.Max(1e-12, candidateMean)),
                    (float)(candidateLuminanceCentroidY / Math.Max(1e-12, candidateMean))),
                HasNonFinite(reference) || HasNonFinite(candidate),
                HasBlackClipped(candidate, mask),
                HasWhiteClipped(candidate, mask));
            return true;
        }

        private static double Luminance(Color32 value)
        {
            return 0.2126 * value.r + 0.7152 * value.g + 0.0722 * value.b;
        }

        private static bool HasNonFinite(Color32[] pixels)
        {
            // Color32 は有限バイト値しか持たないため、GPU Readback後のNaNは
            // EncodeToPNG/RGB8化以前に検出できない。契約上の明示判定を残す。
            return pixels == null;
        }

        private static bool HasBlackClipped(Color32[] pixels, bool[] mask)
        {
            for (int index = 0; index < pixels.Length; index++)
            {
                if (mask[index] && pixels[index].r == 0 &&
                    pixels[index].g == 0 && pixels[index].b == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasWhiteClipped(Color32[] pixels, bool[] mask)
        {
            for (int index = 0; index < pixels.Length; index++)
            {
                if (mask[index] && pixels[index].r == 255 &&
                    pixels[index].g == 255 && pixels[index].b == 255)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public readonly struct OmniGpuImageMetricResult
    {
        public OmniGpuImageMetricResult(
            long comparedPixelCount,
            double meanAbsoluteRgbError,
            double ssim,
            Vector2 referenceLuminanceCentroid,
            Vector2 candidateLuminanceCentroid,
            bool hasNonFinite,
            bool hasBlackClipping,
            bool hasWhiteClipping)
        {
            ComparedPixelCount = comparedPixelCount;
            MeanAbsoluteRgbError = meanAbsoluteRgbError;
            Ssim = ssim;
            ReferenceLuminanceCentroid = referenceLuminanceCentroid;
            CandidateLuminanceCentroid = candidateLuminanceCentroid;
            HasNonFinite = hasNonFinite;
            HasBlackClipping = hasBlackClipping;
            HasWhiteClipping = hasWhiteClipping;
        }

        public long ComparedPixelCount { get; }
        public double MeanAbsoluteRgbError { get; }
        public double Ssim { get; }
        public Vector2 ReferenceLuminanceCentroid { get; }
        public Vector2 CandidateLuminanceCentroid { get; }
        public bool HasNonFinite { get; }
        public bool HasBlackClipping { get; }
        public bool HasWhiteClipping { get; }

        public float LuminanceCentroidDistance =>
            Vector2.Distance(ReferenceLuminanceCentroid, CandidateLuminanceCentroid);
    }
}
