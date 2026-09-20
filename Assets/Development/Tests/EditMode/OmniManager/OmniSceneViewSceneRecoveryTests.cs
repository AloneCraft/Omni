using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Scene generation 切替後の条件付き Scene View 復帰判定を検証します。</summary>
    [TestFixture]
    public sealed class OmniSceneViewSceneRecoveryTests
    {
        [Test]
        public void ShouldRecover_NoVisibleBoundsAndFarPivot_ReturnsTrue()
        {
            Assert.That(
                OmniSceneViewSceneRecovery.ShouldRecoverForTests(
                    anySceneBoundsVisible: false,
                    navigationInputActive: false,
                    explicitRestoreActive: false,
                    pivotDistanceFromBounds: 8000.0f,
                    sceneViewSize: 1000.0f,
                    boundsRadius: 500.0f),
                Is.True);
        }

        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        public void ShouldRecover_VisibleInputOrExplicitRestore_ReturnsFalse(
            bool visible,
            bool input,
            bool restoring)
        {
            Assert.That(
                OmniSceneViewSceneRecovery.ShouldRecoverForTests(
                    visible,
                    input,
                    restoring,
                    pivotDistanceFromBounds: 8000.0f,
                    sceneViewSize: 1000.0f,
                    boundsRadius: 500.0f),
                Is.False);
        }

        [Test]
        public void ShouldRecover_PivotInsideThreshold_ReturnsFalse()
        {
            Assert.That(
                OmniSceneViewSceneRecovery.ShouldRecoverForTests(
                    anySceneBoundsVisible: false,
                    navigationInputActive: false,
                    explicitRestoreActive: false,
                    pivotDistanceFromBounds: 3999.0f,
                    sceneViewSize: 1000.0f,
                    boundsRadius: 500.0f),
                Is.False);
        }
    }
}
