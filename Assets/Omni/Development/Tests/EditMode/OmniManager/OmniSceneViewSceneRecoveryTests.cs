using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Scene generation 切替後の条件付き Scene View 復帰判定を検証します。</summary>
    [TestFixture]
    public sealed class OmniSceneViewSceneRecoveryTests
    {
        [TestCase(false, false, false, 8000.0f, true, TestName = "ShouldRecover_NoVisibleBoundsAndFarPivot_ReturnsTrue")]
        [TestCase(true, false, false, 8000.0f, false, TestName = "ShouldRecover_VisibleBounds_ReturnsFalse")]
        [TestCase(false, true, false, 8000.0f, false, TestName = "ShouldRecover_NavigationInputActive_ReturnsFalse")]
        [TestCase(false, false, true, 8000.0f, false, TestName = "ShouldRecover_ExplicitRestoreActive_ReturnsFalse")]
        [TestCase(false, false, false, 3999.0f, false, TestName = "ShouldRecover_PivotInsideThreshold_ReturnsFalse")]
        public void ShouldRecover(
            bool visible,
            bool input,
            bool restoring,
            float pivotDistanceFromBounds,
            bool expected)
        {
            Assert.That(
                OmniSceneViewSceneRecovery.ShouldRecoverForTests(
                    visible,
                    input,
                    restoring,
                    pivotDistanceFromBounds: pivotDistanceFromBounds,
                    sceneViewSize: 1000.0f,
                    boundsRadius: 500.0f),
                Is.EqualTo(expected));
        }
    }
}
