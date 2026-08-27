using NUnit.Framework;
using Omni.Editor.SceneViewLogical;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>GPU深度グリッドのReversed-Z・fail-open契約を検証します。</summary>
    public sealed class OmniGridDepthRendererTests
    {
        [Test]
        public void ResolveDepthTests_SelectsOppositePasses()
        {
            OmniGridDepthRenderer.ResolveDepthTests(
                false, out CompareFunction normalVisible, out CompareFunction normalOccluded);
            Assert.That(normalVisible, Is.EqualTo(CompareFunction.LessEqual));
            Assert.That(normalOccluded, Is.EqualTo(CompareFunction.Greater));

            OmniGridDepthRenderer.ResolveDepthTests(
                true, out CompareFunction reversedVisible, out CompareFunction reversedOccluded);
            Assert.That(reversedVisible, Is.EqualTo(CompareFunction.GreaterEqual));
            Assert.That(reversedOccluded, Is.EqualTo(CompareFunction.Less));
        }

        [Test]
        public void IsGridInFrontOfSceneDepth_FailsOpenForNonFiniteValues()
        {
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                float.NaN, 0.5f, false), Is.True);
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                0.5f, float.PositiveInfinity, true), Is.True);
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                0.25f, 0.5f, false), Is.True);
            Assert.That(OmniGridDepthRenderer.IsGridInFrontOfSceneDepth(
                0.25f, 0.5f, true), Is.False);
        }
    }
}
