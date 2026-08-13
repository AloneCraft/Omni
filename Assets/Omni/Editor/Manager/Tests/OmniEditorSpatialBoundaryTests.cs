using NUnit.Framework;
using UnityEngine;
using Omni.Editor.SceneViewLogical;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 境界キューブの画面投影補助ロジックを検証します。
    /// </summary>
    public sealed class OmniEditorSpatialBoundaryTests
    {
        [Test]
        public void BoundaryCube_ContainsAllTwelveEdges()
        {
            Assert.That(OmniEditorSpatialBoundary.BoundaryEdgeCount, Is.EqualTo(12));
        }

        [Test]
        public void ClipSegmentToFrontHemisphere_CrossingCameraPlane_RemainsFiniteAndInFront()
        {
            Vector3 a = new Vector3(0.0f, 0.0f, 1.0f);
            Vector3 b = new Vector3(0.0f, 0.0f, -1.0f);

            bool clipped = OmniEditorSpatialBoundary.TryClipSegmentToFrontHemisphere(
                Matrix4x4.identity, a, b, out Vector3 clippedA, out Vector3 clippedB);

            Assert.That(clipped, Is.True);
            Assert.That(clippedA.z, Is.LessThanOrEqualTo(-0.000099f));
            Assert.That(clippedB.z, Is.EqualTo(-1.0f).Within(0.000001f));
            Assert.That(float.IsFinite(clippedA.x), Is.True);
            Assert.That(float.IsFinite(clippedA.y), Is.True);
            Assert.That(float.IsFinite(clippedA.z), Is.True);
        }

        [Test]
        public void ClipSegmentToFrontHemisphere_BehindCamera_ReturnsFalse()
        {
            bool clipped = OmniEditorSpatialBoundary.TryClipSegmentToFrontHemisphere(
                Matrix4x4.identity,
                new Vector3(0.0f, 0.0f, 1.0f),
                new Vector3(1.0f, 0.0f, 2.0f),
                out _,
                out _);

            Assert.That(clipped, Is.False);
        }

        [Test]
        public void ProjectPointIgnoringClipPlanes_DoesNotApplyNearOrFarRange()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 10.0f);
            Rect guiRect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);

            bool beforeNear = OmniEditorSpatialBoundary.TryProjectPointIgnoringClipPlanes(
                Matrix4x4.identity,
                projection,
                guiRect,
                new Vector3(0.0f, 0.0f, -0.01f),
                out Vector2 nearPoint);
            bool beyondFar = OmniEditorSpatialBoundary.TryProjectPointIgnoringClipPlanes(
                Matrix4x4.identity,
                projection,
                guiRect,
                new Vector3(0.0f, 0.0f, -1000.0f),
                out Vector2 farPoint);

            Assert.That(beforeNear, Is.True);
            Assert.That(beyondFar, Is.True);
            Assert.That(nearPoint.x, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(nearPoint.y, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(farPoint.x, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(farPoint.y, Is.EqualTo(50.0f).Within(0.000001f));
        }

        [Test]
        public void ClipGuiSegmentToRect_CrossingViewport_ClipsOnlyToGuiBounds()
        {
            Vector2 a = new Vector2(-10.0f, 50.0f);
            Vector2 b = new Vector2(110.0f, 50.0f);

            bool clipped = OmniEditorSpatialBoundary.TryClipGuiSegmentToRect(
                new Rect(0.0f, 0.0f, 100.0f, 100.0f), ref a, ref b);

            Assert.That(clipped, Is.True);
            Assert.That(a.x, Is.EqualTo(0.0f).Within(0.000001f));
            Assert.That(b.x, Is.EqualTo(100.0f).Within(0.000001f));
            Assert.That(a.y, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(b.y, Is.EqualTo(50.0f).Within(0.000001f));
        }

        [Test]
        public void ClipGuiSegmentToRect_OutsideParallelSegment_ReturnsFalse()
        {
            Vector2 a = new Vector2(-10.0f, -5.0f);
            Vector2 b = new Vector2(110.0f, -5.0f);

            bool clipped = OmniEditorSpatialBoundary.TryClipGuiSegmentToRect(
                new Rect(0.0f, 0.0f, 100.0f, 100.0f), ref a, ref b);

            Assert.That(clipped, Is.False);
        }
    }
}
