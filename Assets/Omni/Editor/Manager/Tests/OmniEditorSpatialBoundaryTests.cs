using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using ScaleSpace;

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
        public void AxisOverlay_UsesSixEndpointCirclesAndTwoPointRadialLines()
        {
            Assert.That(OmniEditorSpatialBoundary.AxisEndpointCount, Is.EqualTo(6));
            Assert.That(OmniEditorSpatialBoundary.ProjectedRadialLinePointCount, Is.EqualTo(2));
        }

        [Test]
        public void GridColors_MatchTheirLineDirections()
        {
            Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0),
                Is.EqualTo(Color.red));
            Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1),
                Is.EqualTo(Color.green));
            Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2),
                Is.EqualTo(new Color(0.0f, 0.45f, 1.0f, 1.0f)));
            Assert.That(OmniEditorSpatialBoundary.DefaultGridStrength, Is.EqualTo(0.22f));
        }

        [Test]
        public void GridColors_UseIndependentStrengthPerAxis()
        {
            var state = new OmniViewState();
            state.GridXAxisColor = new Color(0.2f, 0.3f, 0.4f, 1.0f);
            state.GridXAxisStrength = 0.65f;
            state.GridYAxisStrength = 0.15f;

            Color x = OmniEditorSpatialBoundary.GetGridAxisColor(state, 0);
            Color y = OmniEditorSpatialBoundary.GetGridAxisColor(state, 1);

            Assert.That(x, Is.EqualTo(new Color(0.2f, 0.3f, 0.4f, 0.65f)));
            Assert.That(y.a, Is.EqualTo(0.15f));
            Assert.That(y, Is.EqualTo(new Color(0.0f, 1.0f, 0.0f, 0.15f)));
        }

        [Test]
        public void LogicalLimit_EqualsLogicalScalarMaximum()
        {
            Assert.That(OmniEditorSpatialBoundary.LogicalLimit, Is.EqualTo(LogicalScalar.MaxValue));
        }

        [Test]
        public void RadialGraduations_StayInsideLogicalLimit_ForBothBases()
        {
            var decimalValues = new List<double>();
            var binaryValues = new List<double>();

            OmniEditorSpatialBoundary.GetRadialGraduationValues(
                RadialGridGraduation.Decimal, decimalValues);
            OmniEditorSpatialBoundary.GetRadialGraduationValues(
                RadialGridGraduation.Binary, binaryValues);

            Assert.That(decimalValues, Is.Not.Empty);
            Assert.That(binaryValues, Is.Not.Empty);
            Assert.That(decimalValues[0], Is.GreaterThan(OmniEditorSpatialBoundary.FloatLimit));
            Assert.That(binaryValues[0], Is.GreaterThan(OmniEditorSpatialBoundary.FloatLimit));
            Assert.That(decimalValues[^1], Is.LessThanOrEqualTo(
                OmniEditorSpatialBoundary.LogicalLimit.ToDouble()));
            Assert.That(binaryValues[^1], Is.LessThanOrEqualTo(
                OmniEditorSpatialBoundary.LogicalLimit.ToDouble()));
        }

        [Test]
        public void TryMapLogicalPoint_OppositeLogicalLimitsAndHugeViewScale_RemainsFinite()
        {
            Assert.That(LogicalScalar.TryNegate(
                OmniEditorSpatialBoundary.LogicalLimit, out LogicalScalar negativeLimit), Is.True);
            var point = new LogicalPosition3(new LogicalVector3(
                OmniEditorSpatialBoundary.LogicalLimit,
                LogicalScalar.Zero,
                LogicalScalar.Zero));
            var camera = new LogicalPosition3(new LogicalVector3(
                negativeLimit,
                LogicalScalar.Zero,
                LogicalScalar.Zero));
            var curve = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                RadialSettings.DefaultRadialScale,
                RadialSettings.DefaultLinearRadius,
                1.0e40);

            bool mapped = OmniEditorSpatialBoundary.TryMapLogicalPoint(
                point, camera, Vector3.zero, curve, out Vector3 result);

            Assert.That(mapped, Is.True);
            Assert.That(float.IsFinite(result.x), Is.True);
            Assert.That(float.IsFinite(result.y), Is.True);
            Assert.That(float.IsFinite(result.z), Is.True);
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

        [Test]
        public void SegmentRectInterval_AndCenterDepthOcclusion_UseScreenSpaceFrontOrdering()
        {
            bool intersects = OmniEditorSpatialBoundary.TryGetSegmentRectInterval(
                new Rect(25.0f, 25.0f, 50.0f, 50.0f),
                new Vector2(0.0f, 50.0f), new Vector2(100.0f, 50.0f),
                out float enter, out float exit);

            Assert.That(intersects, Is.True);
            Assert.That(enter, Is.EqualTo(0.25f).Within(0.000001f));
            Assert.That(exit, Is.EqualTo(0.75f).Within(0.000001f));
            Assert.That(OmniEditorSpatialBoundary.IsOccluderInFront(5.0f, 10.0f), Is.True);
            Assert.That(OmniEditorSpatialBoundary.IsOccluderInFront(10.0f, 5.0f), Is.False);
            Assert.That(OmniEditorSpatialBoundary.IsOccluderInFront(float.NaN, 5.0f), Is.False);
        }

        [Test]
        public void OverlayColor_OccludedRegionUsesFixedHalfAlpha()
        {
            Color source = new Color(0.2f, 0.4f, 0.6f, 0.8f);

            Assert.That(OmniEditorSpatialBoundary.GetOverlayColor(source, false), Is.EqualTo(source));
            Assert.That(OmniEditorSpatialBoundary.GetOverlayColor(source, true),
                Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 0.4f)));
        }
        [Test]
        public void InfiniteLine_BothFiniteEndpointsBehindCamera_ExtendsIntoFrontHemisphere()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 10.0f);
            Rect guiRect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            Vector3 finiteA = new Vector3(0.0f, 0.0f, 1.0f);
            Vector3 finiteB = new Vector3(0.1f, 0.0f, 2.0f);

            Assert.That(OmniEditorSpatialBoundary.TryClipSegmentToFrontHemisphere(
                Matrix4x4.identity, finiteA, finiteB, out _, out _), Is.False);

            bool projected = OmniEditorSpatialBoundary.TryProjectInfiniteLineIgnoringClipPlanes(
                Matrix4x4.identity,
                projection,
                guiRect,
                finiteA,
                finiteB,
                out Vector2 guiA,
                out Vector2 guiB,
                out float depthA,
                out float depthB);

            Assert.That(projected, Is.True);
            Assert.That(depthA, Is.GreaterThan(0.0f));
            Assert.That(depthB, Is.GreaterThan(0.0f));
            Assert.That(float.IsFinite(guiA.x) && float.IsFinite(guiA.y), Is.True);
            Assert.That(float.IsFinite(guiB.x) && float.IsFinite(guiB.y), Is.True);
            Assert.That((guiA - guiB).sqrMagnitude, Is.GreaterThan(0.000001f));
        }

        [Test]
        public void InfiniteLine_ParallelAndEntirelyBehindCamera_ReturnsFalse()
        {
            bool projected = OmniEditorSpatialBoundary.TryProjectInfiniteLineIgnoringClipPlanes(
                Matrix4x4.identity,
                Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 10.0f),
                new Rect(0.0f, 0.0f, 100.0f, 100.0f),
                new Vector3(0.0f, 0.0f, 1.0f),
                new Vector3(1.0f, 0.0f, 1.0f),
                out _,
                out _,
                out _,
                out _);

            Assert.That(projected, Is.False);
        }
    }
}