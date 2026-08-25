using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 境界キューブの画面投影補助ロジックを検証します。
    /// </summary>
    public sealed class OmniEditorSpatialBoundaryTests
    {
        private Color m_OriginalGridXAxisColor;
        private Color m_OriginalGridYAxisColor;
        private Color m_OriginalGridZAxisColor;
        private float m_OriginalGridXAxisStrength;
        private float m_OriginalGridYAxisStrength;
        private float m_OriginalGridZAxisStrength;

        /// <summary>
        /// グリッド軸の色・強さはUnityの<c>SessionState</c>で永続化されるため、
        /// <c>new OmniViewState()</c>してもプロセス生存中ずっと残る同じグローバルキーを読み書きする。
        /// 退避せずに書き換えると、このテストクラスの実行が実機のScene Viewが読む「既定色」そのものを
        /// 恒久的に上書きしてしまう（実機で確認済みの不具合）。
        /// </summary>
        /// <remarks>
        /// 退避だけでは足りない。既に他の実行（別のテスト実行やライブのEditorセッション）で
        /// SessionStateが汚染済みの場合、退避した値そのものが既定値ではなくなっているため、
        /// 既定値に依存するテスト（<c>GridColors_MatchTheirPlanes</c>等）が汚染を引き継いで
        /// 失敗し続ける。<b>各テストの開始時点でコード側の既定値へ強制してから</b>実行する。
        /// </remarks>
        [SetUp]
        public void SetUp()
        {
            var probe = new OmniViewState();
            m_OriginalGridXAxisColor = probe.GridXAxisColor;
            m_OriginalGridYAxisColor = probe.GridYAxisColor;
            m_OriginalGridZAxisColor = probe.GridZAxisColor;
            m_OriginalGridXAxisStrength = probe.GridXAxisStrength;
            m_OriginalGridYAxisStrength = probe.GridYAxisStrength;
            m_OriginalGridZAxisStrength = probe.GridZAxisStrength;

            probe.GridXAxisColor = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0);
            probe.GridYAxisColor = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1);
            probe.GridZAxisColor = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2);
            probe.GridXAxisStrength = OmniEditorSpatialBoundary.DefaultGridStrength;
            probe.GridYAxisStrength = OmniEditorSpatialBoundary.DefaultGridStrength;
            probe.GridZAxisStrength = OmniEditorSpatialBoundary.DefaultGridStrength;
        }

        [TearDown]
        public void TearDown()
        {
            var probe = new OmniViewState();
            probe.GridXAxisColor = m_OriginalGridXAxisColor;
            probe.GridYAxisColor = m_OriginalGridYAxisColor;
            probe.GridZAxisColor = m_OriginalGridZAxisColor;
            probe.GridXAxisStrength = m_OriginalGridXAxisStrength;
            probe.GridYAxisStrength = m_OriginalGridYAxisStrength;
            probe.GridZAxisStrength = m_OriginalGridZAxisStrength;
        }

        [Test]
        public void BoundaryCube_ContainsAllSixFaces()
        {
            Assert.That(OmniEditorSpatialBoundary.BoundaryFaceCount, Is.EqualTo(6));
        }

        [Test]
        public void BoundaryCube_ContainsAllTwelveEdges()
        {
            Assert.That(OmniEditorSpatialBoundary.BoundaryEdgeCount, Is.EqualTo(12));
        }

        [Test]
        public void BoundaryEdgeColor_AddsTheOtherTwoAxisColorsAndForcesOpaque()
        {
            var state = new OmniViewState();
            state.GridXAxisStrength = 1.0f;
            state.GridYAxisStrength = 1.0f;
            state.GridZAxisStrength = 1.0f;

            Color xColor = OmniEditorSpatialBoundary.GetGridPlaneColor(state, 0);
            Color yColor = OmniEditorSpatialBoundary.GetGridPlaneColor(state, 1);
            Color zColor = OmniEditorSpatialBoundary.GetGridPlaneColor(state, 2);
            {
                //X方向に伸びる辺(varyingAxis=0)はY面+Z面の境界
                Color edgeColor = OmniEditorSpatialBoundary.GetBoundaryEdgeColor(state, 0);
                Assert.That(edgeColor.r, Is.EqualTo(Mathf.Clamp01(yColor.r + zColor.r)).Within(0.0001f));
                Assert.That(edgeColor.g, Is.EqualTo(Mathf.Clamp01(yColor.g + zColor.g)).Within(0.0001f));
                Assert.That(edgeColor.b, Is.EqualTo(Mathf.Clamp01(yColor.b + zColor.b)).Within(0.0001f));
                Assert.That(edgeColor.a, Is.EqualTo(1.0f), "辺は常に不透明");
            }
            {
                //Y方向に伸びる辺(varyingAxis=1)はX面+Z面の境界
                Color edgeColor = OmniEditorSpatialBoundary.GetBoundaryEdgeColor(state, 1);
                Assert.That(edgeColor.r, Is.EqualTo(Mathf.Clamp01(xColor.r + zColor.r)).Within(0.0001f));
                Assert.That(edgeColor.g, Is.EqualTo(Mathf.Clamp01(xColor.g + zColor.g)).Within(0.0001f));
                Assert.That(edgeColor.b, Is.EqualTo(Mathf.Clamp01(xColor.b + zColor.b)).Within(0.0001f));
                Assert.That(edgeColor.a, Is.EqualTo(1.0f), "辺は常に不透明");
            }
            {
                //Z方向に伸びる辺(varyingAxis=2)はX面+Y面の境界
                Color edgeColor = OmniEditorSpatialBoundary.GetBoundaryEdgeColor(state, 2);
                Assert.That(edgeColor.r, Is.EqualTo(Mathf.Clamp01(xColor.r + yColor.r)).Within(0.0001f));
                Assert.That(edgeColor.g, Is.EqualTo(Mathf.Clamp01(xColor.g + yColor.g)).Within(0.0001f));
                Assert.That(edgeColor.b, Is.EqualTo(Mathf.Clamp01(xColor.b + yColor.b)).Within(0.0001f));
                Assert.That(edgeColor.a, Is.EqualTo(1.0f), "辺は常に不透明");
            }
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
            Color expectedX = new Color(255.0f / 255.0f, 127.0f / 255.0f, 127.0f / 255.0f, 1.0f);
            Color expectedY = new Color(95.0f / 255.0f, 191.0f / 255.0f, 95.0f / 255.0f, 1.0f);
            Color expectedZ = new Color(127.0f / 255.0f, 127.0f / 255.0f, 255.0f / 255.0f, 1.0f);
            {
                //軸色そのものは彩度を落としたR/G/B配色（強さ1.0でも主張しすぎないための組み合わせ）
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0), Is.EqualTo(expectedX));
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1), Is.EqualTo(expectedY));
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2), Is.EqualTo(expectedZ));
                Assert.That(OmniEditorSpatialBoundary.DefaultGridStrength, Is.EqualTo(1.0f));
            }
            {
                //平面色は「線の向き」ではなく「平面の法線＝固定軸」で決まる。
                //YZ(法線X) / XZ(法線Y) / XY(法線Z)。
                var state = new OmniViewState();
                state.GridXAxisStrength = 1.0f;
                state.GridYAxisStrength = 1.0f;
                state.GridZAxisStrength = 1.0f;

                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 0),
                    Is.EqualTo(expectedX), "YZ平面はX軸色");
                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 1),
                    Is.EqualTo(expectedY), "XZ平面はY軸色");
                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 2),
                    Is.EqualTo(expectedZ), "XY平面はZ軸色");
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

            Color defaultY = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1);
            Assert.That(x, Is.EqualTo(new Color(0.2f, 0.3f, 0.4f, 0.65f)));
            Assert.That(y.a, Is.EqualTo(0.15f));
            Assert.That(y, Is.EqualTo(new Color(defaultY.r, defaultY.g, defaultY.b, 0.15f)));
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
        public void TryResolveObserverModeGizmoPivot()
        {
            GameObject gameObject = new GameObject("Observer Mode Gizmo Pivot Test Camera");
            try
            {
                Camera camera = gameObject.AddComponent<Camera>();
                RadialCamera driver = gameObject.AddComponent<RadialCamera>();
                gameObject.transform.position = new Vector3(100f, 200f, 300f);
                driver.linearRadius = 1000.0f;

                OmniViewState state = new OmniViewState();
                state.UseGameCameraAsWarpCenter = true;
                state.WarpCameraOverride = camera;

                {
                    //Rの近く(線形域)では、素の相対位置をそのまま足したものに近似するテスト
                    Assert.That(LogicalScalar.TryFromDouble(150.0, out LogicalScalar nearX), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(200.0, out LogicalScalar nearY), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(300.0, out LogicalScalar nearZ), Is.True);
                    var nearPivot = new LogicalPosition3(new LogicalVector3(nearX, nearY, nearZ));

                    bool ok = SceneViewLogicalViewportController.TryResolveObserverModeGizmoPivot(
                        state, null, in SceneViewLogicalRenderContext.None, in nearPivot,
                        Vector3.zero, out Vector3 unityPivot);

                    Assert.That(ok, Is.True);
                    Assert.That(unityPivot.x, Is.EqualTo(150.0f).Within(0.5f));
                    Assert.That(unityPivot.y, Is.EqualTo(200.0f).Within(0.5f));
                    Assert.That(unityPivot.z, Is.EqualTo(300.0f).Within(0.5f));
                }
                {
                    //Rから遥か遠く(対数圧縮域、1,000,000mを超える)でも、必ず有限な値を返す
                    //テスト(ピン留めが不要になることの直接の回帰テスト)
                    Assert.That(
                        LogicalScalar.TryFromDouble(100.0 + 5_000_000.0, out LogicalScalar farX), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(200.0, out LogicalScalar farY), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(300.0, out LogicalScalar farZ), Is.True);
                    var farPivot = new LogicalPosition3(new LogicalVector3(farX, farY, farZ));

                    bool ok = SceneViewLogicalViewportController.TryResolveObserverModeGizmoPivot(
                        state, null, in SceneViewLogicalRenderContext.None, in farPivot,
                        Vector3.zero, out Vector3 unityPivot);

                    Assert.That(ok, Is.True);
                    Assert.That(float.IsFinite(unityPivot.x), Is.True);
                    Assert.That(float.IsFinite(unityPivot.y), Is.True);
                    Assert.That(float.IsFinite(unityPivot.z), Is.True);
                    Assert.That(
                        Mathf.Abs(unityPivot.x - camera.transform.position.x), Is.LessThan(5_000_000f),
                        "対数圧縮域では、素の相対位置(500万m)よりずっと小さい値になるはず");
                }
                {
                    //自己中心モード(基準カメラ未選択)では、常にfalseを返し、既存経路への
                    //フォールスルーを許すテスト
                    var selfCenteredState = new OmniViewState();
                    selfCenteredState.UseGameCameraAsWarpCenter = false;

                    bool ok = SceneViewLogicalViewportController.TryResolveObserverModeGizmoPivot(
                        selfCenteredState, null, in SceneViewLogicalRenderContext.None,
                        in LogicalPosition3.Zero, Vector3.zero, out Vector3 _);

                    Assert.That(ok, Is.False);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void Overlay_RegistersOnlyOneSharedGridScaleField()
        {
            // グリッド設定はOmni Settingsオーバーレイへ移設済み。Omni Navigator
            // （旧OmniSceneOverlay）にはグリッド関連のフィールド名が一切残っていないことを確認する。
            Assert.That(OmniSettingsOverlay.GridScaleFieldName, Is.EqualTo("omni-settings-grid-scale"));
            Assert.That(typeof(OmniSceneOverlay).GetField(
                "GridScaleFieldName",
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic), Is.Null);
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
            const float min = 100.0f;
            {
                //十分空いていれば間引かない
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(200.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(100.0f, min), Is.EqualTo(0));
            }
            {
                //間隔が10分の1になるごとに1段ずつ粗くなる（10の冪）
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(50.0f, min), Is.EqualTo(1));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(1.0f, min), Is.EqualTo(2));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(0.5f, min), Is.EqualTo(3));
            }
            {
                //10の冪ちょうどでは切り上げが1段余分に働かない（log10の丸め誤差対策）
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(10.0f, min), Is.EqualTo(1));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(30.0f, min), Is.EqualTo(1));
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
                    OmniEditorSpatialBoundary.CalculateGridLodExponent(float.Epsilon, float.MaxValue),
                    Is.EqualTo(OmniEditorSpatialBoundary.MaximumGridLodExponent));
            }
        }

        [Test]
        public void GetGridLineStride()
        {
            Assert.That(OmniEditorSpatialBoundary.GetGridLineStride(0), Is.EqualTo(1.0));
            Assert.That(OmniEditorSpatialBoundary.GetGridLineStride(1), Is.EqualTo(10.0));
            Assert.That(OmniEditorSpatialBoundary.GetGridLineStride(3), Is.EqualTo(1000.0));
            //intを溢れる段でも有限のまま
            Assert.That(
                double.IsFinite(OmniEditorSpatialBoundary.GetGridLineStride(
                    OmniEditorSpatialBoundary.MaximumGridLodExponent)), Is.True);
        }

        [Test]
        public void GetGridAnchorIndex_LocksThePhaseToTheOrigin()
        {
            {
                //中心はカメラ側の生索引ではなく、原点固定の格子へ寄る
                Assert.That(OmniEditorSpatialBoundary.GetGridAnchorIndex(71.0, 10.0), Is.EqualTo(70.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridAnchorIndex(76.0, 10.0), Is.EqualTo(80.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridAnchorIndex(-71.0, 10.0), Is.EqualTo(-70.0));
            }
            {
                //どこから見ても索引0（＝原点）が必ず格子へ含まれ、中心からのズレは半stride以内
                double stride = OmniEditorSpatialBoundary.GetGridLineStride(3);
                foreach (double center in new[] { 0.0, 1.0, -1.0, 12345.0, -98765.0 })
                {
                    double anchor = OmniEditorSpatialBoundary.GetGridAnchorIndex(center, stride);
                    Assert.That(anchor % stride, Is.EqualTo(0.0));
                    Assert.That(Math.Abs(anchor - center), Is.LessThanOrEqualTo(stride * 0.5));
                }
            }
            {
                //異常値は原点へ倒す
                Assert.That(OmniEditorSpatialBoundary.GetGridAnchorIndex(double.NaN, 10.0), Is.EqualTo(0.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridAnchorIndex(70.0, 0.0), Is.EqualTo(0.0));
            }
        }

        [Test]
        public void GetGridLevelIndexSpan_GrowsWithTheLevelSoLevelsNeverLeaveGaps()
        {
            const double ratio = 2.0;
            const double planeDistance = 100.0;
            {
                //10^k が見かけ間隔比に届かない階層では1本も許されない
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLevelIndexSpan(ratio, planeDistance, 0),
                    Is.EqualTo(0.0));
            }
            {
                //|b/step| <= q*sqrt(10^k/r - 1)
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLevelIndexSpan(ratio, planeDistance, 1),
                    Is.EqualTo(planeDistance * Math.Sqrt(4.0)).Within(1.0e-9));
            }
            {
                //階層について単調増加。粗い階層の線は必ず細かい階層のスパンより外まで届くので、
                //「1段上の倍数を飛ばす」重複除去をしても取りこぼしが生じない
                double previous = 0.0;
                for (int level = 1; level <= 12; level++)
                {
                    double span = OmniEditorSpatialBoundary.GetGridLevelIndexSpan(
                        ratio, planeDistance, level);
                    Assert.That(span, Is.GreaterThan(previous));
                    previous = span;
                }
            }
            {
                //異常値は描かない側へ倒す
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLevelIndexSpan(0.0, planeDistance, 3),
                    Is.EqualTo(0.0));
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLevelIndexSpan(ratio, 0.0, 3),
                    Is.EqualTo(0.0));
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLevelIndexSpan(double.NaN, planeDistance, 3),
                    Is.EqualTo(0.0));
            }
        }

        [Test]
        public void TryFindFinestGridLevel_FallsBackWhenEveryLevelIsNumericallyBroken()
        {
            {
                //通常ケース: 最初のstartLevelで既に描ける(spacingRatio<1なら10^0で足りる)
                bool found = OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    0.5, 100.0, 0, out int finestLevel);
                Assert.That(found, Is.True);
                Assert.That(finestLevel, Is.EqualTo(0));
            }
            {
                //startLevelでは描けず、粗い階層まで探して見つかるケース
                bool found = OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    1.0e7, 100.0, 0, out int finestLevel);
                Assert.That(found, Is.True);
                Assert.That(finestLevel, Is.GreaterThan(0));
            }
            {
                //視点を右へ回すと突然グリッドが全消えする不具合の再現条件:
                //spacingRatioが極端に大きく、MaximumGridLodExponentまで探しても1本も許されない
                //(=代表ペア1組だけの近似が実質破綻したケース)
                bool found = OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    1.0e60, 100.0, 0, out int finestLevel);
                Assert.That(found, Is.False);
                Assert.That(finestLevel, Is.EqualTo(OmniEditorSpatialBoundary.MaximumGridLodExponent));
            }
            {
                //planeDistanceInStepsが不正なら常に破綻する
                bool found = OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    2.0, 0.0, 0, out int _);
                Assert.That(found, Is.False);
            }
        }

        [Test]
        public void IsGridDecadeMultiple()
        {
            {
                //1段上の階層が既に描いている索引を見分ける
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridDecadeMultiple(0.0, 10.0));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridDecadeMultiple(-30.0, 10.0));
                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridDecadeMultiple(5.0, 10.0));
            }
            {
                //10^kがdoubleに厳密収容できない桁でも、比で判定するので破綻しない
                double coarseStride = Math.Pow(10.0, 25);
                Assert.IsTrue(
                    OmniEditorSpatialBoundary.IsGridDecadeMultiple(coarseStride * 7.0, coarseStride));
                Assert.IsFalse(
                    OmniEditorSpatialBoundary.IsGridDecadeMultiple(coarseStride * 0.3, coarseStride));
            }
            {
                //異常値は「重複していない」側へ倒す（描く方を優先）
                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridDecadeMultiple(double.NaN, 10.0));
                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridDecadeMultiple(10.0, 0.0));
            }
        }

        [Test]
        public void GetGridLineIndex_ThinsSymmetricallyAndWidensCoverage()
        {
            //中心には GetGridAnchorIndex でスナップ済みの索引が渡る前提。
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
                    indices.Add(OmniEditorSpatialBoundary.GetGridLineIndex(70.0, ordinal, 10.0));
                }

                Assert.That(indices, Is.EqualTo(new[] { 40.0, 50.0, 60.0, 70.0, 80.0, 90.0, 100.0 }));
            }
            {
                //間引き幅が大きくても、1本だけ残らず等間隔で画面全体を覆う。
                //中心が原点なら位相はそのまま原点固定になる
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLineIndex(0.0, 100, 1000.0), Is.EqualTo(100000.0));
                Assert.That(
                    OmniEditorSpatialBoundary.GetGridLineIndex(0.0, -100, 1000.0), Is.EqualTo(-100000.0));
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
        public void AnalyticBasePixelSpacing_DoesNotDependOnCameraRotation()
        {
            //要求1の核心: グリッドの見た目はカメラの位置だけで決まるべきで、回転で
            //変わってはいけない。basePixelSpacingはprojectionMatrix.m11とpixelHeightだけで
            //決まり、どちらもカメラの向きを参照しないため、回転しても同じ値になるはずである。
            var testCamera = new GameObject("AnalyticBasePixelSpacingTestCamera").AddComponent<Camera>();
            try
            {
                testCamera.fieldOfView = 60.0f;
                testCamera.orthographic = false;
                testCamera.pixelRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

                testCamera.transform.rotation = Quaternion.identity;
                bool measuredA = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, 250.0, out float spacingA);

                testCamera.transform.rotation = Quaternion.Euler(2.14f, 339.2f, -1.64f);
                bool measuredB = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, 250.0, out float spacingB);

                testCamera.transform.rotation = Quaternion.Euler(0.0f, 331.0f, 0.0f);
                bool measuredC = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, 250.0, out float spacingC);

                Assert.That(measuredA, Is.True);
                Assert.That(measuredB, Is.True);
                Assert.That(measuredC, Is.True);
                Assert.That(spacingB, Is.EqualTo(spacingA).Within(0.0001f));
                Assert.That(spacingC, Is.EqualTo(spacingA).Within(0.0001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testCamera.gameObject);
            }
        }

        [Test]
        public void AnalyticBasePixelSpacing_GrowsAsThePlaneGetsCloser()
        {
            //距離が半分になれば見かけ間隔は2倍になる（透視投影の基本性質）。
            var testCamera = new GameObject("AnalyticBasePixelSpacingDistanceTestCamera").AddComponent<Camera>();
            try
            {
                testCamera.fieldOfView = 60.0f;
                testCamera.orthographic = false;
                testCamera.pixelRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

                bool measuredFar = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, 200.0, out float spacingFar);
                bool measuredNear = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, 100.0, out float spacingNear);

                Assert.That(measuredFar, Is.True);
                Assert.That(measuredNear, Is.True);
                Assert.That(spacingNear, Is.EqualTo(spacingFar * 2.0f).Within(0.01f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testCamera.gameObject);
            }
        }

        [Test]
        public void AnalyticBasePixelSpacing_RejectsInvalidInput()
        {
            var testCamera = new GameObject("AnalyticBasePixelSpacingInvalidTestCamera").AddComponent<Camera>();
            try
            {
                testCamera.fieldOfView = 60.0f;
                testCamera.pixelRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

                Assert.That(
                    OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                        null, 100.0, out float _),
                    Is.False, "カメラ無しは拒否する");
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                        testCamera, 0.0, out float _),
                    Is.False, "距離0は拒否する");
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                        testCamera, double.NaN, out float _),
                    Is.False, "非有限な距離は拒否する");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testCamera.gameObject);
            }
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
        public void PlaneVanishingLine_IsTheHorizonOfThePlane()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 1000.0f);
            var rect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            {
                //水平に構えたカメラでは、XZ平面（法線Y）の消失線は画面中央の水平線になる
                Assert.IsTrue(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                    projection, new double3(0.0, 1.0, 0.0), out double3 clipLine));
                Assert.IsTrue(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                    rect, clipLine, out Vector2 a, out Vector2 b));
                Assert.That(a.y, Is.EqualTo(50.0f).Within(0.001f));
                Assert.That(b.y, Is.EqualTo(50.0f).Within(0.001f));
                Assert.That(Math.Abs(a.x - b.x), Is.EqualTo(100.0f).Within(0.001f));
            }
            {
                //平面の法線を正面に見る（face-on）と消失線は無限遠へ去り、画面には現れない
                Assert.IsTrue(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                    projection, new double3(0.0, 0.0, 1.0), out double3 clipLine));
                Assert.IsFalse(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                    rect, clipLine, out _, out _));
            }
            {
                //平行投影に消失線は存在しない
                Matrix4x4 ortho = Matrix4x4.Ortho(-1.0f, 1.0f, -1.0f, 1.0f, 0.1f, 1000.0f);
                OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                    ortho, new double3(0.0, 1.0, 0.0), out double3 clipLine);
                Assert.IsFalse(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                    rect, clipLine, out _, out _));
            }
            {
                //異常値は描かない側へ倒す
                Assert.IsFalse(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                    projection, double3.zero, out _));
            }
        }

        [Test]
        public void PlaneVanishingLine_PassesThroughTheVanishingPointsOfInPlaneDirections()
        {
            //傾いた平面でも、平面内の2方向の消失点が同じ直線上に載ることを直接確認する。
            //消失点を個別に求めない実装が正しいことの根拠になる。
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 1000.0f);
            var rect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);

            //消失線が画面内に収まり、かつ検証用2方向の消失点が有限になる（d.z≠0）法線を選ぶ
            var normal = new double3(0.0, 2.0, 1.0);

            Assert.IsTrue(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                projection, normal, out double3 clipLine));
            Assert.IsTrue(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                rect, clipLine, out Vector2 a, out Vector2 b));

            //n·d=0 を満たす平面内の2方向
            Vector2 first = ProjectVanishingPoint(projection, rect, new double3(0.0, 1.0, -2.0));
            Vector2 second = ProjectVanishingPoint(projection, rect, new double3(1.0, 1.0, -2.0));
            Assert.That(Cross(b - a, first - a), Is.EqualTo(0.0f).Within(0.05f));
            Assert.That(Cross(b - a, second - a), Is.EqualTo(0.0f).Within(0.05f));
        }

        /// <summary>方向ベクトル（無限遠点）をGUI座標の消失点へ投影します。</summary>
        private static Vector2 ProjectVanishingPoint(
            Matrix4x4 projection, Rect guiRect, double3 direction)
        {
            double x = (projection.m00 * direction.x) + (projection.m01 * direction.y) +
                (projection.m02 * direction.z);
            double y = (projection.m10 * direction.x) + (projection.m11 * direction.y) +
                (projection.m12 * direction.z);
            double w = (projection.m30 * direction.x) + (projection.m31 * direction.y) +
                (projection.m32 * direction.z);
            return new Vector2(
                (float)(guiRect.xMin + (((x / w) + 1.0) * 0.5 * guiRect.width)),
                (float)(guiRect.yMin + ((1.0 - (((y / w) + 1.0) * 0.5)) * guiRect.height)));
        }

        /// <summary>2Dの外積。0なら3点が同一直線上にあります。</summary>
        private static float Cross(Vector2 left, Vector2 right)
        {
            return (left.x * right.y) - (left.y * right.x);
        }

        [Test]
        public void GridLineHalfLengthIndex_NeverExceedsTheLevelRadius()
        {
            {
                //(offset, halfLength) は常に半径 indexSpan の円周上（ピタゴラスの定理）に載る
                foreach ((double indexSpan, double offset) in new (double, double)[]
                    { (10.0, 0.0), (10.0, 6.0), (10.0, 10.0), (1000.0, 999.0), (0.5, 0.3) })
                {
                    double halfLength = OmniEditorSpatialBoundary.GetGridLineHalfLengthIndex(indexSpan, offset);
                    double reconstructed = Math.Sqrt((offset * offset) + (halfLength * halfLength));
                    Assert.That(reconstructed, Is.EqualTo(indexSpan).Within(1.0e-9));
                }
            }
            {
                //offsetが半径ちょうどなら長さ0（円のふちで打ち切り、線は事実上消える）
                Assert.That(OmniEditorSpatialBoundary.GetGridLineHalfLengthIndex(10.0, 10.0), Is.EqualTo(0.0));
            }
            {
                //異常値・前提破りは描かない側（0）へ倒す
                Assert.That(OmniEditorSpatialBoundary.GetGridLineHalfLengthIndex(0.0, 0.0), Is.EqualTo(0.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridLineHalfLengthIndex(double.NaN, 0.0), Is.EqualTo(0.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridLineHalfLengthIndex(10.0, 11.0), Is.EqualTo(0.0));
                Assert.That(OmniEditorSpatialBoundary.GetGridLineHalfLengthIndex(10.0, -11.0), Is.EqualTo(0.0));
            }
        }

        [Test]
        public void TryCreateBoundedCameraLocalLogicalLine_ReturnsSymmetricFinitePoints()
        {
            Assert.That(LogicalScalar.TryFromDouble(100.0, out LogicalScalar cameraX), Is.True);
            var cameraPosition = new LogicalPosition3(new LogicalVector3(
                cameraX, LogicalScalar.Zero, LogicalScalar.Zero));
            Assert.That(LogicalScalar.TryFromDouble(5.0, out LogicalScalar halfLength), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(7.0, out LogicalScalar coordinateValue), Is.True);

            //directionAxis=0(X)。カメラX=100を中心に±5だけ前後対称に伸びる
            bool created = OmniEditorSpatialBoundary.TryCreateBoundedCameraLocalLogicalLine(
                cameraPosition, 0, 1, coordinateValue, 2, LogicalScalar.Zero, halfLength,
                out LogicalPosition3 start, out LogicalPosition3 end);

            Assert.That(created, Is.True);
            Assert.That(start.Value.X.ToDouble(), Is.EqualTo(95.0).Within(1.0e-9));
            Assert.That(end.Value.X.ToDouble(), Is.EqualTo(105.0).Within(1.0e-9));
            Assert.That(start.Value.Y.ToDouble(), Is.EqualTo(7.0).Within(1.0e-9));
            Assert.That(end.Value.Y.ToDouble(), Is.EqualTo(7.0).Within(1.0e-9));
            Assert.That(start.Value.Z.ToDouble(), Is.EqualTo(0.0).Within(1.0e-9));
            Assert.That(end.Value.Z.ToDouble(), Is.EqualTo(0.0).Within(1.0e-9));
        }

        [Test]
        public void TryClipCameraSegmentToFrontHemisphere_MatchesTheFloatVersionBehavior()
        {
            {
                //両端が背面に潜り込む線分はfalse（float版と同じ）
                bool clipped = OmniEditorSpatialBoundary.TryClipCameraSegmentToFrontHemisphere(
                    new double3(0.0, 0.0, 1.0), new double3(1.0, 0.0, 2.0), out _, out _);
                Assert.That(clipped, Is.False);
            }
            {
                //片方だけ背面に潜り込む場合はクリップして前面に留める
                bool clipped = OmniEditorSpatialBoundary.TryClipCameraSegmentToFrontHemisphere(
                    new double3(0.0, 0.0, 1.0), new double3(0.0, 0.0, -1.0),
                    out double3 clippedA, out double3 clippedB);

                Assert.That(clipped, Is.True);
                Assert.That(clippedA.z, Is.LessThanOrEqualTo(-0.000099));
                Assert.That(clippedB.z, Is.EqualTo(-1.0).Within(0.000001));
                Assert.That(double.IsFinite(clippedA.x), Is.True);
                Assert.That(double.IsFinite(clippedA.y), Is.True);
                Assert.That(double.IsFinite(clippedA.z), Is.True);
            }
            {
                //両端が前面なら変更せずそのまま返す
                bool clipped = OmniEditorSpatialBoundary.TryClipCameraSegmentToFrontHemisphere(
                    new double3(0.0, 0.0, -1.0), new double3(0.0, 0.0, -2.0),
                    out double3 clippedA, out double3 clippedB);

                Assert.That(clipped, Is.True);
                Assert.That(clippedA, Is.EqualTo(new double3(0.0, 0.0, -1.0)));
                Assert.That(clippedB, Is.EqualTo(new double3(0.0, 0.0, -2.0)));
            }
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
                    logical.ExactLocalPosition = Vector(1234.5, 0.0, 0.0);
                    logical.SyncUnityTransform();

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Unity),
                        Is.False);
                }
                {
                    //安全域外の対象はモードによらずロックすることのテスト。
                    //Unity Transformには精度を落とした実値（またはプレースホルダ）が入るため、
                    //値ベースの判定では「安全域内」に見えかねず、最も守るべき対象が
                    //素通りしないよう、フラグで判定する。
                    logical.ExactLocalPosition = Vector(12289.5, 0.0, 0.0);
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

        [Test]
        public void ShouldHideInSceneView()
        {
            var target = new GameObject("Hide in scene view test");
            try
            {
                LogicalTransform logical = target.AddComponent<LogicalTransform>();
                {
                    //安全域内は両モードで隠さないことのテスト
                    logical.ExactLocalPosition = Vector(1234.5, 0.0, 0.0);
                    logical.SyncUnityTransform();

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Unity),
                        Is.False);
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Radial),
                        Is.False);
                }
                {
                    //安全域外だがUnityネイティブが表現できる範囲内の対象は、標準モードでも
                    //隠さないことのテスト。Transformには精度を落とした実値が書かれているため、
                    //標準Scene Viewでもおよそ正しい位置に描ける。IsPositionOutsideの生値判定を
                    //素通りさせるのが目的であり、これは意図した挙動（回帰ではない）。
                    logical.ExactLocalPosition = Vector(12289.5, 0.0, 0.0);
                    logical.SyncUnityTransform();
                    Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                    Assert.That(logical.IsUnityTransformPlaceholder, Is.False);

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Unity),
                        Is.False);
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Radial),
                        Is.False);
                }
                {
                    //Unityネイティブが実際に破綻する限界を超えプレースホルダ(0/1)になった対象は
                    //標準モードで隠すことのテスト。Unity Transformは0/1のプレースホルダになるため、
                    //IsPositionOutsideだけでは「安全域内」に見えて素通りし、
                    //原点へ集まって描かれてしまう。
                    logical.ExactLocalPosition = Vector(5.0e19, 0.0, 0.0);
                    logical.SyncUnityTransform();
                    Assert.That(logical.IsUnityTransformPlaceholder, Is.True);

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Unity),
                        Is.True);

                    //対数モードではRadial経路がMPB経由で正しい位置へ描くので隠さない
                    //（非対応マテリアルはRadialGlobalRenderSystem側の互換性層が隠す）。
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Radial),
                        Is.False);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void ResolveTrueBoundaryCameraPosition()
        {
            var cameraObject = new GameObject("ResolveTrueBoundaryCameraPositionTestCamera");
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(1.0f, 2.0f, 3.0f);

                {
                    //標準モード(radial=false)ではcamera.transform.positionをそのまま返すテスト
                    Vector3 result = OmniEditorSpatialBoundary.ResolveTrueBoundaryCameraPosition(
                        camera, false, in LogicalPosition3.Zero);

                    Assert.That(result, Is.EqualTo(camera.transform.position));
                }
                {
                    //対数モードでは固定小数点の正本から導出した値を使うテスト。
                    //物理ピボットがピン留め(camera.transform.position≈原点)されていても、
                    //安全域の外の真の位置が正しく反映されなければならない
                    //(境界キューブが常にカメラの近くにあるように描かれていた不具合の
                    //直接の回帰テスト)。
                    Assert.That(LogicalScalar.TryFromDouble(179119.0, out LogicalScalar x), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(-205335.0, out LogicalScalar y), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(720514.0, out LogicalScalar z), Is.True);
                    var farLogical = new LogicalPosition3(new LogicalVector3(x, y, z));

                    Vector3 result = OmniEditorSpatialBoundary.ResolveTrueBoundaryCameraPosition(
                        camera, true, in farLogical);

                    Assert.That(result.x, Is.EqualTo(179119.0f).Within(1.0f));
                    Assert.That(result.y, Is.EqualTo(-205335.0f).Within(1.0f));
                    Assert.That(result.z, Is.EqualTo(720514.0f).Within(1.0f));
                }
                {
                    //floatで表現できないほど巨大な値では、例外を投げずcamera.transform.positionへ
                    //安全にフォールバックするテスト
                    Assert.That(LogicalScalar.TryFromDouble(1.0e40, out LogicalScalar hugeX), Is.True);
                    var huge = new LogicalPosition3(
                        new LogicalVector3(hugeX, LogicalScalar.Zero, LogicalScalar.Zero));

                    Vector3 result = OmniEditorSpatialBoundary.ResolveTrueBoundaryCameraPosition(
                        camera, true, in huge);

                    Assert.That(result, Is.EqualTo(camera.transform.position));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void ResolveTrueGridCameraPosition()
        {
            var sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                {
                    //対数モードでは、sceneViewを一切参照せずradialCameraPositionをそのまま
                    //返すテスト（境界キューブの面と同じく、正本を優先する）
                    Assert.That(LogicalScalar.TryFromDouble(179119.0, out LogicalScalar x), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(-205335.0, out LogicalScalar y), Is.True);
                    Assert.That(LogicalScalar.TryFromDouble(720514.0, out LogicalScalar z), Is.True);
                    var farLogical = new LogicalPosition3(new LogicalVector3(x, y, z));

                    bool ok = OmniEditorSpatialBoundary.ResolveTrueGridCameraPosition(
                        null, true, in farLogical, out LogicalPosition3 result);

                    Assert.That(ok, Is.True);
                    Assert.That(result.Value.X.ToDouble(), Is.EqualTo(179119.0).Within(1.0));
                    Assert.That(result.Value.Y.ToDouble(), Is.EqualTo(-205335.0).Within(1.0));
                    Assert.That(result.Value.Z.ToDouble(), Is.EqualTo(720514.0).Within(1.0));
                }
                {
                    //標準モードでは、TryResolveGridCameraPosition(物理Transform基準)へ
                    //委譲するテスト
                    bool ok = OmniEditorSpatialBoundary.ResolveTrueGridCameraPosition(
                        sceneView, false, in LogicalPosition3.Zero, out LogicalPosition3 result);
                    Assert.That(ok, Is.True);

                    Assert.That(
                        OmniEditorSpatialBoundary.TryResolveGridCameraPosition(
                            sceneView, out LogicalPosition3 expected),
                        Is.True);
                    Assert.That(
                        result.Value.X.ToDouble(), Is.EqualTo(expected.Value.X.ToDouble()).Within(1e-6));
                    Assert.That(
                        result.Value.Y.ToDouble(), Is.EqualTo(expected.Value.Y.ToDouble()).Within(1e-6));
                    Assert.That(
                        result.Value.Z.ToDouble(), Is.EqualTo(expected.Value.Z.ToDouble()).Within(1e-6));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void WarpBoundaryCorner()
        {
            {
                //線形半径の内側はワープが恒等写像に近いため、隅の位置はほぼそのまま返るテスト
                var truePosition = Vector3.zero;
                var curve = new RadialSettings(
                    RadialMode.ThresholdLinearLog, RadialSettings.DefaultRadialScale, 100.0);
                var corner = new Vector3(0.0f, 0.0f, 5.0f);

                Vector3 warped = OmniEditorSpatialBoundary.WarpBoundaryCorner(corner, truePosition, in curve);

                Assert.That(warped.z, Is.EqualTo(corner.z).Within(0.1f));
            }
            {
                //線形半径の遥か外側では対数圧縮が効き、ワープ後の距離が実距離よりずっと
                //小さくなるテスト。truePositionを原点以外にして、相対位置基準であることも確認する
                var truePosition = new Vector3(1.0f, 2.0f, 3.0f);
                var curve = new RadialSettings(
                    RadialMode.ThresholdLinearLog, RadialSettings.DefaultRadialScale, 10.0);
                var corner = truePosition + new Vector3(0.0f, 0.0f, 10000.0f);

                Vector3 warped = OmniEditorSpatialBoundary.WarpBoundaryCorner(corner, truePosition, in curve);

                float rawDistance = Vector3.Distance(truePosition, corner);
                float warpedDistance = Vector3.Distance(truePosition, warped);
                Assert.That(warpedDistance, Is.LessThan(rawDistance * 0.1f),
                    "対数圧縮域ではワープ後の距離が実距離よりずっと小さくなるはず");
            }
        }

        private static LogicalVector3 Vector(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalVector3(sx, sy, sz);
        }
    }
}
