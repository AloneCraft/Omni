using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using ScaleSpace;
using ScaleSpace.Render;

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
        public void GridColors_MatchTheirPlanes()
        {
            {
                //軸色そのものはUnity慣習どおり
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0),
                    Is.EqualTo(Color.red));
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1),
                    Is.EqualTo(Color.green));
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2),
                    Is.EqualTo(new Color(0.0f, 0.45f, 1.0f, 1.0f)));
                Assert.That(OmniEditorSpatialBoundary.DefaultGridStrength, Is.EqualTo(0.22f));
            }
            {
                //平面色は「線の向き」ではなく「平面の法線＝固定軸」で決まる。
                //YZ(法線X)=赤 / XZ(法線Y)=緑 / XY(法線Z)=青。
                var state = new OmniViewState();
                state.GridXAxisStrength = 1.0f;
                state.GridYAxisStrength = 1.0f;
                state.GridZAxisStrength = 1.0f;

                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 0),
                    Is.EqualTo(new Color(1.0f, 0.0f, 0.0f, 1.0f)), "YZ平面はX軸色");
                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 1),
                    Is.EqualTo(new Color(0.0f, 1.0f, 0.0f, 1.0f)), "XZ平面はY軸色");
                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 2),
                    Is.EqualTo(new Color(0.0f, 0.45f, 1.0f, 1.0f)), "XY平面はZ軸色");
            }
        }

        [Test]
        public void IsGridPlaneVisible()
        {
            {
                //stateが無いときは全平面を描く
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(null, 0));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(null, 1));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(null, 2));
            }
            {
                //固定軸と平面トグルの対応
                var state = new OmniViewState();
                state.GridShowPlaneYZ = false;
                state.GridShowPlaneXZ = true;
                state.GridShowPlaneXY = false;

                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridPlaneVisible(state, 0));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(state, 1));
                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridPlaneVisible(state, 2));
            }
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
        public void EffectiveRadialCenter_UsesSelectedCameraLogicalPositionAndCurve()
        {
            GameObject gameObject=new GameObject("Effective Radial Camera Test");
            try
            {
                Camera camera=gameObject.AddComponent<Camera>();
                RadialCamera driver=gameObject.AddComponent<RadialCamera>();
                gameObject.transform.position=new Vector3(100f,200f,300f);
                driver.linearRadius=37f;
                driver.farClip=12345.0;

                OmniViewState state=new OmniViewState();
                state.UseGameCameraAsWarpCenter=true;
                state.WarpCameraOverride=camera;

                Assert.That(
                    LogicalWarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state,null,in SceneViewLogicalRenderContext.None,
                        out LogicalPosition3 floatCenter),
                    Is.True);
                Assert.That(floatCenter.Value.X.ToDouble(),Is.EqualTo(100.0).Within(1.0e-4));
                Assert.That(floatCenter.Value.Y.ToDouble(),Is.EqualTo(200.0).Within(1.0e-4));
                Assert.That(floatCenter.Value.Z.ToDouble(),Is.EqualTo(300.0).Within(1.0e-4));

                RadialSettings curve=LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state);
                Assert.That(curve.LinearRadius,Is.EqualTo(37f));
                Assert.That(curve.LogicalFarClip,Is.EqualTo(12345.0));

                LogicalTransform logical=gameObject.AddComponent<LogicalTransform>();
                Assert.That(LogicalScalar.TryFromDouble(200.0,out LogicalScalar logicalX),Is.True);
                logical.ExactLocalPosition=new LogicalVector3(
                    logicalX,LogicalScalar.Zero,LogicalScalar.Zero);

                Assert.That(
                    LogicalWarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state,null,in SceneViewLogicalRenderContext.None,
                        out LogicalPosition3 logicalCenter),
                    Is.True);
                Assert.That(logicalCenter.Value.X.ToDouble(),Is.EqualTo(200.0).Within(1.0e-4));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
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
        public void CalculateGridLodExponent()
        {
            const float min = 8.0f;
            {
                //十分空いていれば間引かない
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(16.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(8.0f, min), Is.EqualTo(0));
            }
            {
                //間隔が半分になるごとに1段ずつ粗くなる（2の冪）
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(4.0f, min), Is.EqualTo(1));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(2.0f, min), Is.EqualTo(2));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(1.0f, min), Is.EqualTo(3));
            }
            {
                //2の冪の中間は切り上げ。8/3≒2.67 → log2≒1.42 → 2段
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(3.0f, min), Is.EqualTo(2));
            }
            {
                //判定不能なら間引かず可視性を優先する
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(float.NaN, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(0.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(-1.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(4.0f, 0.0f), Is.EqualTo(0));
            }
            {
                //極端に潰れても上限でクランプし、索引計算を溢れさせない
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateGridLodExponent(float.Epsilon, min),
                    Is.EqualTo(OmniEditorSpatialBoundary.MaximumGridLodExponent));
            }
        }

        [Test]
        public void GetGridLineStride()
        {
            Assert.That(OmniEditorSpatialBoundary.GetGridLineStride(0), Is.EqualTo(1.0));
            Assert.That(OmniEditorSpatialBoundary.GetGridLineStride(1), Is.EqualTo(2.0));
            Assert.That(OmniEditorSpatialBoundary.GetGridLineStride(3), Is.EqualTo(8.0));
            //intを溢れる段でも有限のまま
            Assert.That(
                double.IsFinite(OmniEditorSpatialBoundary.GetGridLineStride(
                    OmniEditorSpatialBoundary.MaximumGridLodExponent)), Is.True);
        }

        [Test]
        public void IsMajorGridLine()
        {
            {
                //間引き無し・8本ごとの主線
                Assert.IsTrue(OmniEditorSpatialBoundary.IsMajorGridLine(0.0, 1.0, 8));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsMajorGridLine(16.0, 1.0, 8));
                Assert.IsFalse(OmniEditorSpatialBoundary.IsMajorGridLine(4.0, 1.0, 8));
            }
            {
                //LODが上がっても主線は2の冪単位で整理される（stride=4なら32ごと）
                Assert.IsTrue(OmniEditorSpatialBoundary.IsMajorGridLine(32.0, 4.0, 8));
                Assert.IsFalse(OmniEditorSpatialBoundary.IsMajorGridLine(16.0, 4.0, 8));
            }
            {
                //1以下なら全て主線として扱う
                Assert.IsTrue(OmniEditorSpatialBoundary.IsMajorGridLine(3.0, 1.0, 1));
            }
        }

        [Test]
        public void CalculateIntermediateLineFade()
        {
            const float min = 8.0f;
            const float width = 0.5f;
            {
                //自分の間隔が十分あるうちは完全に見える
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(8.0f, min, width),
                    Is.EqualTo(1.0f));
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(20.0f, min, width),
                    Is.EqualTo(1.0f));
            }
            {
                //min*(1-width)=4px まで下がると完全に消える
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(4.0f, min, width),
                    Is.EqualTo(0.0f));
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(1.0f, min, width),
                    Is.EqualTo(0.0f));
            }
            {
                //その間は単調に減る（ちらつきの原因になる段差を作らない）
                float mid = OmniEditorSpatialBoundary.CalculateIntermediateLineFade(6.0f, min, width);
                Assert.That(mid, Is.GreaterThan(0.0f).And.LessThan(1.0f));
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(7.0f, min, width),
                    Is.GreaterThan(mid));
            }
            {
                //fadeWidth=0 なら従来どおり境界で即座に消える
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(7.9f, min, 0.0f),
                    Is.EqualTo(0.0f));
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(8.0f, min, 0.0f),
                    Is.EqualTo(1.0f));
            }
            {
                //異常値は描かない側へ倒す
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateIntermediateLineFade(float.NaN, min, width),
                    Is.EqualTo(0.0f));
            }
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
                    indices.Add(OmniEditorSpatialBoundary.GetGridLineIndex(70.0, ordinal, 4.0));
                }

                Assert.That(indices, Is.EqualTo(new[] { 58.0, 62.0, 66.0, 70.0, 74.0, 78.0, 82.0 }));
            }
            {
                //間引き幅が大きくても、1本だけ残らず等間隔で画面全体を覆う
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLineIndex(0.0, 100, 256.0), Is.EqualTo(25600.0));
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLineIndex(0.0, -100, 256.0), Is.EqualTo(-25600.0));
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
        public void FixedGrid_MajorLinesAreThickerAndMoreOpaqueThanMinor()
        {
            //主線は補助線より太く濃いこと。逆転すると階層が読めなくなる。
            OmniEditorSettings settings = OmniEditorSettings.instance;
            Assert.That(settings.GridMajorLineThickness,
                Is.GreaterThan(settings.GridMinorLineThickness));
            Assert.That(settings.GridMinorLineOpacity, Is.GreaterThan(0.0f).And.LessThan(1.0f));
        }

        [Test]
        public void GridMajorLineEvery_IsRoundedToPowerOfTwo()
        {
            //2進LODと噛み合わせるため、主線間隔は2の冪に丸める。
            //噛み合わないとLODが上がるたびに主線位置がずれて格子が波打つ。
            OmniEditorSettings settings = OmniEditorSettings.instance;
            int previous = settings.GridMajorLineEvery;
            try
            {
                settings.GridMajorLineEvery = 5;
                Assert.That(settings.GridMajorLineEvery, Is.EqualTo(8));
                settings.GridMajorLineEvery = 8;
                Assert.That(settings.GridMajorLineEvery, Is.EqualTo(8));
                settings.GridMajorLineEvery = 0;
                Assert.That(settings.GridMajorLineEvery, Is.EqualTo(1));
            }
            finally
            {
                settings.GridMajorLineEvery = previous;
            }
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

        [Test]
        public void ShouldLockGizmo()
        {
            var target = new GameObject("Lock gizmo test");
            try
            {
                LogicalTransform logical = target.AddComponent<LogicalTransform>();
                {
                    //安全域内はロックしないことのテスト
                    logical.LogicalLocalPosition = new double3(1234.5, 0.0, 0.0);
                    logical.SyncUnityTransform();

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Unity),
                        Is.False);
                }
                {
                    //中立化された対象はモードによらずロックすることのテスト。
                    //Unity Transformは0/1のプレースホルダになるため、値ベースの判定では
                    //「安全域内」に見えてしまい、最も守るべき対象が素通りしていた。
                    target.transform.localPosition = Vector3.zero;
                    logical.LogicalLocalPosition = new double3(12289.5, 0.0, 0.0);
                    logical.SyncUnityTransform();
                    Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Unity),
                        Is.True);
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Radial),
                        Is.True);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
