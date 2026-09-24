using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary>背景一致や遮蔽物の奥のID drawを描画成功として扱わない契約。</summary>
    public sealed class LightingVerificationGpuIdEvidenceTests
    {
        [Test]
        public void DrawnRendererAtMatchingMainDepth_IsEvidence()
        {
            bool[] mask = new bool[16];
            Color[] mainDepth = new Color[16];
            mask[5] = true;
            mainDepth[5].g = .42f;

            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    mask, mainDepth, 4, 4, 1, 1, .42f),
                Is.True);
        }

        [Test]
        public void MatchingBackgroundDepthWithoutTargetId_IsNotEvidence()
        {
            bool[] mask = new bool[16];
            Color[] mainDepth = new Color[16];
            mainDepth[5].g = .42f;

            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    mask, mainDepth, 4, 4, 1, 1, .42f),
                Is.False);
        }

        [Test]
        public void OccludedTargetIdWithDifferentMainDepth_IsNotEvidence()
        {
            bool[] mask = new bool[16];
            Color[] mainDepth = new Color[16];
            mask[5] = true;
            mainDepth[5].g = .7f;

            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    mask, mainDepth, 4, 4, 1, 1, .42f),
                Is.False);
        }

        [Test]
        public void MissingOrNonfiniteBuffers_AreNotEvidence()
        {
            bool[] mask = new bool[16];
            Color[] mainDepth = new Color[16];
            mask[5] = true;
            mainDepth[5].g = float.NaN;

            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    mask, mainDepth, 4, 4, 1, 1, .42f),
                Is.False);
            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    mask, mainDepth, 4, 4, 1, 1, float.PositiveInfinity),
                Is.False);
            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    new bool[0], mainDepth, 4, 4, 1, 1, .42f),
                Is.False);
            Assert.That(
                LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    mask, mainDepth, 4, 4, 4, 1, .42f),
                Is.False);
        }
    }
}
