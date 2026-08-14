using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
using Omni.Editor.Overlay;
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
        public void SharedGridScale_CoversLogicalRangeAndKeepsPrimaryTierSafe()
        {
            int maximum = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
            Assert.That(maximum, Is.GreaterThanOrEqualTo(-4));
            Assert.That(OmniEditorSpatialBoundary.TryGetGridBaseScale(-4, out LogicalScalar minimum), Is.True);
            Assert.That(minimum.ToDouble(), Is.EqualTo(0.0001).Within(1.0e-12));
            Assert.That(OmniEditorSpatialBoundary.TryGetGridBaseScale(maximum, out LogicalScalar maximumScale), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(1000.0, out LogicalScalar thousand), Is.True);
            Assert.That(LogicalScalar.TryMultiply(maximumScale, thousand, out _), Is.True);
        }

        [Test]
        public void GridScaleState_IsSharedByStandardAndRadialModes()
        {
            var state = new OmniViewState();
            int previous = state.GridScaleExponent;
            try
            {
                state.GridScaleExponent = -4;
                state.SceneViewMode = SceneViewWarpMode.Unity;
                Assert.That(state.GridScaleExponent, Is.EqualTo(-4));
                state.SceneViewMode = SceneViewWarpMode.Radial;
                Assert.That(state.GridScaleExponent, Is.EqualTo(-4));
            }
            finally
            {
                state.GridScaleExponent = previous;
            }
        }

        [Test]
        public void Overlay_RegistersOnlyOneSharedGridScaleField()
        {
            Assert.That(OmniSceneOverlay.GridScaleFieldName, Is.EqualTo("omni-grid-scale"));
            Assert.That(typeof(OmniSceneOverlay).GetField(
                "StandardGridScaleFieldName",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic), Is.Null);
            Assert.That(typeof(OmniSceneOverlay).GetField(
                "RadialGridScaleFieldName",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic), Is.Null);
        }

        [Test]
        public void DenseProjectedGridSpacing_UsesStrideInsteadOfRemovingTheWholeFamily()
        {
            Assert.That(OmniEditorSpatialBoundary.CalculateGridLineStride(40.0f), Is.EqualTo(1));
            Assert.That(OmniEditorSpatialBoundary.CalculateGridLineStride(20.0f), Is.EqualTo(2));
            Assert.That(OmniEditorSpatialBoundary.CalculateGridLineStride(5.0f), Is.EqualTo(8));
            Assert.That(OmniEditorSpatialBoundary.CalculateGridLineStride(float.NaN), Is.EqualTo(1));
        }

        [Test]
        public void GetGridLineIndex_ThinsSymmetricallyAndWidensCoverage()
        {
            {
                //間引き無しでは中心から1刻みで対称に並ぶ
                Assert.That(OmniEditorSpatialBoundary.GetGridLineIndex(70.0, 0, 1), Is.EqualTo(70.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridLineIndex(70.0, 3, 1), Is.EqualTo(73.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridLineIndex(70.0, -3, 1), Is.EqualTo(67.0));
            }
            {
                //間引き幅は刻みに掛かるため、線の本数を保ったまま被覆範囲が広がる
                var indices = new List<double>();
                for (int ordinal = -3; ordinal <= 3; ordinal++)
                {
                    indices.Add(OmniEditorSpatialBoundary.GetGridLineIndex(70.0, ordinal, 3));
                }

                Assert.That(indices, Is.EqualTo(new[] { 61.0, 64.0, 67.0, 70.0, 73.0, 76.0, 79.0 }));
            }
            {
                //間引き幅が飽和しても、1本だけ残らず等間隔で画面全体を覆う
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLineIndex(0.0, 100, 201), Is.EqualTo(20100.0));
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLineIndex(0.0, -100, 201), Is.EqualTo(-20100.0));
            }
        }

        [Test]
        public void GridTierDeduplication_KeepsThinnedLinesEvenlySpaced()
        {
            {
                //間引き幅が10倍以上なら線位置が上位階層と完全に一致するので階層ごと委ねる
                Assert.That(OmniEditorSpatialBoundary.IsGridTierCoveredByCoarserTier(0, 10), Is.True);
                Assert.That(OmniEditorSpatialBoundary.IsGridTierCoveredByCoarserTier(0, 1), Is.False);
                Assert.That(OmniEditorSpatialBoundary.IsGridTierCoveredByCoarserTier(0, 3), Is.False);
            }
            {
                //最上位階層には委ね先が無いので、間引き幅に関わらず自分で描く
                Assert.That(OmniEditorSpatialBoundary.IsGridTierCoveredByCoarserTier(3, 10), Is.False);
            }
            {
                //間引き無しのときだけ、上位階層と重なる10の倍数を省いて等間隔を保つ
                Assert.That(
                    OmniEditorSpatialBoundary.ShouldSkipCoarserTierGridLine(0, 1, 70.0), Is.True);
                Assert.That(
                    OmniEditorSpatialBoundary.ShouldSkipCoarserTierGridLine(0, 1, 71.0), Is.False);
                Assert.That(
                    OmniEditorSpatialBoundary.ShouldSkipCoarserTierGridLine(3, 1, 70.0), Is.False);
            }
            {
                //間引き中の省略は不等間隔を生むため行わない
                Assert.That(
                    OmniEditorSpatialBoundary.ShouldSkipCoarserTierGridLine(0, 2, 70.0), Is.False);
                Assert.That(
                    OmniEditorSpatialBoundary.ShouldSkipCoarserTierGridLine(0, 5, 70.0), Is.False);
            }
        }

        [Test]
        public void TryClipParameterizedLineToRect_KeepsInfiniteLinesWithoutTruncation()
        {
            var rect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            {
                //矩形内を起点にした半直線は、進行方向の辺まで伸びる
                bool clipped = OmniEditorSpatialBoundary.TryClipParameterizedLineToRect(
                    rect, new double2(50.0, 50.0), new double2(1.0, 0.0),
                    0.0, double.PositiveInfinity, out double enter, out double exit);

                Assert.That(clipped, Is.True);
                Assert.That(enter, Is.EqualTo(0.0).Within(1.0e-9));
                Assert.That(exit, Is.EqualTo(50.0).Within(1.0e-9));
            }
            {
                //端点を持たない直線でも、矩形と交わる区間が有限値として求まる
                bool clipped = OmniEditorSpatialBoundary.TryClipParameterizedLineToRect(
                    rect, new double2(50.0, 50.0), new double2(0.0, 1.0),
                    double.NegativeInfinity, double.PositiveInfinity, out double enter, out double exit);

                Assert.That(clipped, Is.True);
                Assert.That(enter, Is.EqualTo(-50.0).Within(1.0e-9));
                Assert.That(exit, Is.EqualTo(50.0).Within(1.0e-9));
            }
            {
                //矩形から外れる向きの半直線は描画対象にならない
                bool clipped = OmniEditorSpatialBoundary.TryClipParameterizedLineToRect(
                    rect, new double2(-10.0, 50.0), new double2(-1.0, 0.0),
                    0.0, double.PositiveInfinity, out _, out _);

                Assert.That(clipped, Is.False);
            }
        }

        [Test]
        public void ProjectedLineSpacing_UsesInfiniteLinesNearViewportCenter()
        {
            bool measured = OmniEditorSpatialBoundary.TryGetProjectedLineSpacing(
                new Rect(0.0f, 0.0f, 100.0f, 100.0f),
                new Vector2(10.0f, -1000.0f),
                new Vector2(10.0f, 1000.0f),
                new Vector2(50.0f, -1000.0f),
                new Vector2(50.0f, 1000.0f),
                out float spacing);

            Assert.That(measured, Is.True);
            Assert.That(spacing, Is.EqualTo(40.0f).Within(0.0001f));
        }

        [Test]
        public void ProjectedLineSpacing_DoesNotCollapseAtTheVanishingPoint()
        {
            //地平線を向くと2本の格子線は画面中央の消失点へ収束する。
            //中央だけで測ると間隔が0へ潰れ、間引き幅が飽和して線が1本しか残らなくなる。
            var guiRect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            bool measured = OmniEditorSpatialBoundary.TryGetProjectedLineSpacing(
                guiRect,
                new Vector2(50.0f, 50.0f),
                new Vector2(0.0f, 100.0f),
                new Vector2(50.0f, 50.0f),
                new Vector2(100.0f, 100.0f),
                out float spacing);

            Assert.That(measured, Is.True);
            Assert.That(spacing, Is.GreaterThan(40.0f));
        }
        [Test]
        public void GridCameraPosition_UsesOnlyTheSceneViewPhysicalPosition()
        {
            var unityPosition = new Vector3(123.25f, -456.5f, 789.75f);

            bool converted = OmniEditorSpatialBoundary.TryCreateGridCameraPosition(
                unityPosition, out LogicalPosition3 logicalPosition);

            Assert.That(converted, Is.True);
            Assert.That(double.IsFinite(logicalPosition.Value.X.ToDouble()), Is.True);
            Assert.That(double.IsFinite(logicalPosition.Value.Y.ToDouble()), Is.True);
            Assert.That(double.IsFinite(logicalPosition.Value.Z.ToDouble()), Is.True);
        }

        [Test]
        public void CameraLocalInfiniteLine_RemainsFiniteAtLogicalMaximum()
        {
            var cameraPosition = new LogicalPosition3(new LogicalVector3(
                LogicalScalar.MaxValue, LogicalScalar.Zero, LogicalScalar.Zero));

            bool created = OmniEditorSpatialBoundary.TryCreateCameraLocalLogicalLine(
                cameraPosition,
                0,
                1,
                LogicalScalar.Zero,
                2,
                out LogicalPosition3 start,
                out LogicalPosition3 end);

            Assert.That(created, Is.True);
            Assert.That(LogicalPosition3.TryDifference(end, start, out LogicalVector3 difference), Is.True);
            Assert.That(Math.Abs(difference.X.ToDouble()), Is.EqualTo(1.0).Within(1.0e-12));
        }
        [Test]
        public void LogicalLimit_EqualsLogicalScalarMaximum()
        {
            Assert.That(OmniEditorSpatialBoundary.LogicalLimit, Is.EqualTo(LogicalScalar.MaxValue));
        }

        [Test]
        public void FixedGrid_UsesFourIncreasingLineWidths()
        {
            Assert.That(OmniEditorSpatialBoundary.FixedGridTierCount, Is.EqualTo(4));
            Assert.That(OmniEditorSpatialBoundary.GetFixedGridTierWidth(0), Is.EqualTo(1.0f));
            Assert.That(OmniEditorSpatialBoundary.GetFixedGridTierWidth(1), Is.EqualTo(2.0f));
            Assert.That(OmniEditorSpatialBoundary.GetFixedGridTierWidth(2), Is.EqualTo(3.0f));
            Assert.That(OmniEditorSpatialBoundary.GetFixedGridTierWidth(3), Is.EqualTo(4.0f));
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