using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    public sealed class LightingVerificationShadowParityTests
    {
        [Test]
        public void CompareShadowDifferenceMasks_ReportsOverlapBoundsAndCentroid()
        {
            const int width = 4;
            const int height = 2;
            var enabledMask = new bool[width * height];
            for (int index = 0; index < enabledMask.Length; index++)
                enabledMask[index] = true;

            Color[] referenceOn = CreatePixels(width * height, 1, 2);
            Color[] candidateOn = CreatePixels(width * height, 2, 3);
            var shadowOff = new Color[width * height];
            LightingVerificationShadowDifferenceMask reference =
                LightingVerificationCaptureService.CreateShadowDifferenceMask(
                    referenceOn,
                    enabledMask,
                    shadowOff,
                    enabledMask,
                    width,
                    height,
                    useReceiverMask: true,
                    changedThreshold: 0.0001f);
            LightingVerificationShadowDifferenceMask candidate =
                LightingVerificationCaptureService.CreateShadowDifferenceMask(
                    candidateOn,
                    enabledMask,
                    shadowOff,
                    enabledMask,
                    width,
                    height,
                    useReceiverMask: true,
                    changedThreshold: 0.0001f);

            LightingVerificationShadowParityMetrics metrics =
                LightingVerificationCaptureService.CompareShadowDifferenceMasks(
                    reference,
                    candidate,
                    "run",
                    "octave-1",
                    "standard",
                    "omni",
                    minimumIntersectionOverUnion: 0.3f,
                    maximumCentroidDistancePixels: 1f);

            Assert.That(reference.AffectedPixelCount, Is.EqualTo(2));
            Assert.That(reference.Bounds, Is.EqualTo(new RectInt(1, 0, 2, 1)));
            Assert.That(reference.Centroid, Is.EqualTo(new Vector2(1.5f, 0f)));
            Assert.That(metrics.intersectionPixelCount, Is.EqualTo(1));
            Assert.That(metrics.unionPixelCount, Is.EqualTo(3));
            Assert.That(metrics.intersectionOverUnion, Is.EqualTo(1f / 3f).Within(1e-6f));
            Assert.That(metrics.centroidDistancePixels, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(metrics.passed, Is.True);
        }

        [Test]
        public void CreateShadowDifferenceMask_RequiresDrawnPixelsForAcceptance()
        {
            const int width = 2;
            const int height = 2;
            var pixels = new Color[width * height];
            var mask = new[] { true, true, true, true };
            LightingVerificationShadowDifferenceMask empty =
                LightingVerificationCaptureService.CreateShadowDifferenceMask(
                    pixels,
                    mask,
                    pixels,
                    mask,
                    width,
                    height,
                    useReceiverMask: true,
                    changedThreshold: 0.0001f);

            LightingVerificationShadowParityMetrics metrics =
                LightingVerificationCaptureService.CompareShadowDifferenceMasks(
                    empty,
                    empty,
                    "run",
                    "octave-1",
                    "standard",
                    "omni");

            Assert.That(metrics.intersectionOverUnion, Is.EqualTo(1f));
            Assert.That(metrics.passed, Is.False);
            Assert.That(metrics.failureReason, Does.Contain("mask was empty"));
        }

        private static Color[] CreatePixels(int length, params int[] enabledIndices)
        {
            var pixels = new Color[length];
            foreach (int index in enabledIndices)
                pixels[index] = Color.white;
            return pixels;
        }
    }
}
