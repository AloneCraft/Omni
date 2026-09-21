#if UNITY_EDITOR
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class ProductSceneInteractionSmokeTests
    {
        [TestCase(false, true, true, false, false)]
        [TestCase(true, false, true, false, false)]
        [TestCase(true, true, true, false, true)]
        [TestCase(true, true, false, false, false)]
        [TestCase(true, true, false, true, true)]
        public void EyeAcceptance_RequiresAvailableRawValues(
            bool start, bool end, bool same, bool travel, bool expected)
        {
            Assert.That(ProductSceneInteractionSmoke.HasValidEyeEvidenceForTesting(
                start, end, same, travel), Is.EqualTo(expected));
        }

        [Test]
        public void RenderingErrors_WorkerThreadsRetainCountsAndFirstEvidence()
        {
            var capture = new RenderingErrorCapture();
            System.Threading.Tasks.Parallel.For(0, 100, _ =>
            {
                capture.Observe("Screen position out of view frustum (sample)", "frustum-stack", LogType.Error);
                capture.Observe("Assertion failed on expression: 'IsFinite(distanceForSort)'", "sort-stack", LogType.Assert);
                capture.Observe("Assertion failed on expression: 'IsFinite(distanceAlongView)'", "view-stack", LogType.Assert);
            });
            var snapshot = capture.Read();
            Assert.That(snapshot.frustum, Is.EqualTo(100));
            Assert.That(snapshot.distanceForSort, Is.EqualTo(100));
            Assert.That(snapshot.distanceAlongView, Is.EqualTo(100));
            Assert.That(snapshot.firstStacks, Is.EqualTo(new[] { "frustum-stack", "sort-stack", "view-stack" }));
            capture.Observe("Assertion failed on expression: 'IsFinite(distanceForSort)'", "later", LogType.Assert);
            Assert.That(snapshot.distanceForSort, Is.EqualTo(100), "判定snapshotを後続ログで書き換えてはいけません。");
            Assert.That(capture.Read().distanceForSort, Is.EqualTo(101));
            Assert.That(capture.Read().firstStacks[1], Is.EqualTo("sort-stack"));
        }

        [TestCase(true, true, true, 3, true)]
        [TestCase(false, true, true, 3, false)]
        [TestCase(true, false, true, 3, false)]
        [TestCase(true, true, false, 3, false)]
        [TestCase(true, true, true, 2, false)]
        public void InputAcceptance_RequiresBridgeDownThreeDragsAndUp(
            bool bridge, bool down, bool up, int drags, bool expected)
        {
            Assert.That(ProductSceneInteractionSmoke.HasCompleteInputEvidenceForTesting(
                bridge, down, up, drags), Is.EqualTo(expected));
        }

        [TestCase("Assertion failed on expression: 'IsFinite(distanceForSort)'")]
        [TestCase("Assertion failed on expression: 'IsFinite(distanceAlongView)'")]
        public void RenderingError_SortAssertion_IsDetected(string message)
        {
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    message, LogType.Assert),
                Is.True, "描画ソートassertionも実入力受入を失敗にする必要があります。");
        }

        [Test]
        public void HorizontalLookDominance_PureYaw_Passes()
        {
            Quaternion start = Quaternion.Euler(23.0f, 47.0f, 11.0f);
            Quaternion actual = Quaternion.AngleAxis(8.0f, start * Vector3.up) * start;

            Assert.That(
                ProductSceneInteractionSmoke.IsHorizontalLookDominantForTesting(
                    start, actual, out string diagnostic),
                Is.True,
                diagnostic);
        }

        [Test]
        public void HorizontalLookDominance_PurePitch_Fails()
        {
            Quaternion start = Quaternion.Euler(23.0f, 47.0f, 11.0f);
            Quaternion actual = Quaternion.AngleAxis(8.0f, start * Vector3.right) * start;

            Assert.That(
                ProductSceneInteractionSmoke.IsHorizontalLookDominantForTesting(
                    start, actual, out string diagnostic),
                Is.False,
                diagnostic);
        }

        [Test]
        public void TargetFrustumError_RequiresErrorTypeAndExactPrefix()
        {
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    "Screen position out of view frustum (screen pos 0, 0, 1000000)",
                    LogType.Error),
                Is.True);
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    "[Omni] Screen position out of view frustum", LogType.Error),
                Is.False);
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    "Screen position out of view frustum", LogType.Warning),
                Is.False);
        }
    }
}
#endif
