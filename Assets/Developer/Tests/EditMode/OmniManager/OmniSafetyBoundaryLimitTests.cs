using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.Viewport;
using Omni.Logical;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 安全境界の距離は <see cref="PhysicalSafety.Limit"/> の 1 つだけで、Overlay の表示（一辺の長さ）、境界面の大きさ、
    /// 標準 Scene View の「floatで表現できません」のしきい値が同じ値に従うことを確かめます。
    /// </summary>
    [TestFixture]
    public sealed class OmniSafetyBoundaryLimitTests
    {
        private float m_PreviousLimit;

        [SetUp]
        public void SetUp() => m_PreviousLimit = PhysicalSafety.Limit;

        [TearDown]
        public void TearDown() => PhysicalSafety.Limit = m_PreviousLimit;

        [TestCase(10000f, "20,000")]
        [TestCase(25000f, "50,000")]
        [TestCase(100000f, "200,000")]
        public void FacesLabel_ShowsTheSideLengthOfTheBoundaryCube(float limit, string expectedSide)
        {
            PhysicalSafety.Limit = limit;

            string label = OmniSettingsOverlay.SafetyBoundaryFacesLabel();

            StringAssert.Contains(expectedSide, label);
            Assert.That(OmniEditorSpatialBoundary.FloatLimit, Is.EqualTo(limit));
        }

        [Test]
        public void StandardSceneViewWarningThreshold_IsTheBoundaryDistance()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null)
            {
                Assert.Inconclusive("No Scene View is open.");
            }

            if (SceneViewViewportController.UsesVirtualViewport(sceneView))
            {
                Assert.Inconclusive("The Scene View is in logarithmic mode; its viewpoint limit is a separate setting.");
            }

            PhysicalSafety.Limit = 25000f;

            Assert.That(SceneViewViewportController.ResolveCameraPivotFloatLimit(sceneView), Is.EqualTo(25000f));
        }
    }
}
