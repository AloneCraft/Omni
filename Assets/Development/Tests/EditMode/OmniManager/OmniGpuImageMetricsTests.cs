using NUnit.Framework;
using Omni.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniGpuImageMetricsTests
    {
        [Test]
        public void TryCompute_IdenticalMaskedImagesHaveZeroErrorAndUnitSsim()
        {
            Color32[] pixels =
            {
                new Color32(10, 20, 30, 255), new Color32(40, 50, 60, 255),
                new Color32(70, 80, 90, 255), new Color32(100, 110, 120, 255),
            };
            bool[] mask = { true, false, true, false };

            Assert.That(OmniGpuImageMetrics.TryCompute(
                pixels, pixels, mask, 2, 2, out OmniGpuImageMetricResult result), Is.True);
            Assert.That(result.ComparedPixelCount, Is.EqualTo(2));
            Assert.That(result.MeanAbsoluteRgbError, Is.EqualTo(0.0));
            Assert.That(result.Ssim, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(result.LuminanceCentroidDistance, Is.EqualTo(0.0f).Within(1e-6f));
        }

        [Test]
        public void TryCompute_ExcludesUnmaskedUiPixelsAndReportsCentroidShift()
        {
            Color32[] reference =
            {
                new Color32(255, 0, 0, 255), new Color32(0, 0, 0, 255),
                new Color32(0, 0, 0, 255), new Color32(0, 0, 0, 255),
            };
            Color32[] candidate =
            {
                new Color32(0, 0, 0, 255), new Color32(0, 0, 0, 255),
                new Color32(255, 0, 0, 255), new Color32(0, 0, 0, 255),
            };
            bool[] mask = { true, false, false, false };

            Assert.That(OmniGpuImageMetrics.TryCompute(
                reference, candidate, mask, 2, 2, out OmniGpuImageMetricResult result), Is.True);
            Assert.That(result.ComparedPixelCount, Is.EqualTo(1));
            Assert.That(result.MeanAbsoluteRgbError, Is.GreaterThan(0.0));
            Assert.That(result.LuminanceCentroidDistance, Is.EqualTo(0.0f).Within(1e-6f));
        }

        [Test]
        public void TryCompute_RejectsInvalidShapeAndEmptyMask()
        {
            Color32[] pixels = { new Color32(1, 2, 3, 255) };
            Assert.That(OmniGpuImageMetrics.TryCompute(
                pixels, pixels, new bool[0], 1, 1, out _), Is.False);
            Assert.That(OmniGpuImageMetrics.TryCompute(
                pixels, new Color32[0], new[] { true }, 1, 1, out _), Is.False);
            Assert.That(OmniGpuImageMetrics.TryCompute(
                pixels, pixels, new[] { false }, 1, 1, out _), Is.False);
        }

        [Test]
        public void TryCompute_ReportsBlackAndWhiteClippingInsideMask()
        {
            Color32[] reference =
            {
                new Color32(100, 100, 100, 255), new Color32(100, 100, 100, 255),
            };
            Color32[] candidate =
            {
                new Color32(0, 0, 0, 255), new Color32(255, 255, 255, 255),
            };

            Assert.That(OmniGpuImageMetrics.TryCompute(
                reference, candidate, new[] { true, true }, 2, 1,
                out OmniGpuImageMetricResult result), Is.True);
            Assert.That(result.HasBlackClipping, Is.True);
            Assert.That(result.HasWhiteClipping, Is.True);
        }
    }
}
