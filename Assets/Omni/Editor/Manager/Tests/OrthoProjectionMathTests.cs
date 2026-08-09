using NUnit.Framework;
using Omni.Editor.SceneViewOrtho;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OrthoProjectionMath"/> の純粋関数群のテストです。
    /// X/Y独立軸（矩形）とZ独立軸（符号付き）による、共通の有界カーブ（Smaxへ漸近する
    /// 対数圧縮）の線形域・対数域・境界連続性（位置・傾き）・有界性・往復一致・軸独立性の
    /// 特性を検証します（ScaleView_Plan N節: X/Yはr=max(|qx|,|qy|)による単一スカラー圧縮から、
    /// X/Y独立の圧縮へ変更済み）。
    /// </summary>
    [TestFixture]
    public class OrthoProjectionMathTests
    {
        private const double Hw = 16.0;
        private const double Hh = 9.0;
        private const double Dz = 9.0;
        private const double Smax = 2.0;

        [Test]
        public void TryMapRectangleHybridLinearLog()
        {
            {
                // 線形域（qx<=1かつqy<=1）では写像は恒等。
                var relative = new double2(Hw * 0.5, Hh * 0.25);
                bool ok = OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    relative, Hw, Hh, Smax, Smax, out double2 mapped);

                Assert.IsTrue(ok);
                Assert.AreEqual(relative.x, mapped.x, 1e-9);
                Assert.AreEqual(relative.y, mapped.y, 1e-9);
            }
            {
                // 境界ちょうど（qx=1, qy=0）は線形域の端点として恒等。
                var atEdge = new double2(Hw, 0.0);
                bool ok = OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    atEdge, Hw, Hh, Smax, Smax, out double2 mapped);

                Assert.IsTrue(ok);
                Assert.AreEqual(Hw, mapped.x, 1e-9);
                Assert.AreEqual(0.0, mapped.y, 1e-9);
            }
            {
                // 原点（qx=qy=0）はゼロを返す。
                bool ok = OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    double2.zero, Hw, Hh, Smax, Smax, out double2 mapped);

                Assert.IsTrue(ok);
                Assert.AreEqual(0.0, mapped.x, 1e-12);
                Assert.AreEqual(0.0, mapped.y, 1e-12);
            }
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_BoundaryPositionContinuity()
        {
            // r=1の境界を軸方向・対角線方向の双方から近づけ、位置連続性（C0）を確認する。
            // X/Y独立の圧縮でも、各軸のBounded(q)自体がq=1で連続なため、この性質は保たれる。
            {
                var atBoundary = new double2(Hw, 0.0);
                var justAbove = new double2(Hw * 1.0000001, 0.0);

                OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    atBoundary, Hw, Hh, Smax, Smax, out double2 mappedAt);
                OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    justAbove, Hw, Hh, Smax, Smax, out double2 mappedAbove);

                Assert.AreEqual(mappedAt.x, mappedAbove.x, 1e-3);
            }
            {
                // 対角線方向（矩形の角、qx=qy=1）。X/Y独立でも各軸が同時に境界を通過するため連続。
                var atCorner = new double2(Hw, Hh);
                var justOutsideCorner = new double2(Hw * 1.0000001, Hh * 1.0000001);

                OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    atCorner, Hw, Hh, Smax, Smax, out double2 mappedAt);
                OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    justOutsideCorner, Hw, Hh, Smax, Smax, out double2 mappedAbove);

                Assert.AreEqual(mappedAt.x, mappedAbove.x, 1e-2);
                Assert.AreEqual(mappedAt.y, mappedAbove.y, 1e-2);
            }
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_BoundaryDerivativeContinuity()
        {
            // r=1±δでの数値微分がX/Y双方で一致し、1に近いことを確認する
            // （継ぎ目なし条件 k=ln2/(Smax-1) の導出の回帰ロック、ScaleView_Plan A-2節）。
            const double delta = 1.0e-4;

            foreach (int axis in new[] { 0, 1 })
            {
                double2 Sample(double r)
                {
                    double2 relative = axis == 0 ? new double2(Hw * r, 0.0) : new double2(0.0, Hh * r);
                    OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                        relative, Hw, Hh, Smax, Smax, out double2 mapped);
                    return mapped;
                }

                double2 below = Sample(1.0 - delta);
                double2 at = Sample(1.0);
                double2 above = Sample(1.0 + delta);

                double halfExtent = axis == 0 ? Hw : Hh;
                double Component(double2 v) => axis == 0 ? v.x : v.y;

                double normalizedSlopeBelow = (Component(at) - Component(below)) / halfExtent / delta;
                double normalizedSlopeAbove = (Component(above) - Component(at)) / halfExtent / delta;

                Assert.AreEqual(1.0, normalizedSlopeBelow, 1e-2, $"axis={axis}: 線形側の傾き");
                Assert.AreEqual(1.0, normalizedSlopeAbove, 1e-2, $"axis={axis}: 対数側の傾き（継ぎ目なし条件）");
                Assert.AreEqual(normalizedSlopeBelow, normalizedSlopeAbove, 1e-2, $"axis={axis}: 境界での傾き一致");
            }
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_IsBoundedAndMonotonic()
        {
            // r = 10^3, 10^6, 10^50, 10^100 で mappedR < Smax かつ単調増加、Smaxへ漸近する。
            double[] rs = { 1.0e3, 1.0e6, 1.0e50, 1.0e100 };
            double previousMappedR = 1.0;

            foreach (double r in rs)
            {
                bool ok = OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    new double2(Hw * r, 0.0), Hw, Hh, Smax, Smax, out double2 mapped);

                Assert.IsTrue(ok, $"r={r}: map failed");
                double mappedR = mapped.x / Hw;

                Assert.Less(mappedR, Smax, $"r={r}: Smax未満であるべき");
                Assert.Greater(mappedR, previousMappedR, $"r={r}: 単調増加であるべき");
                previousMappedR = mappedR;
            }

            // Smaxへの漸近（ScaleView_Plan A-3節の数値表と一致）。
            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(Hw * 1.0e6, 0.0), Hw, Hh, Smax, Smax, out double2 mapped1e6);
            Assert.AreEqual(1.932, mapped1e6.x / Hw, 1e-2);
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_AspectAnisotropy()
        {
            // Hw != Hh のとき、各軸の圧縮率がそれぞれ単独の1D曲線と一致することを確認する。
            double r = 5.0;
            var onXAxis = new double2(Hw * r, 0.0);
            var onYAxis = new double2(0.0, Hh * r);

            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                onXAxis, Hw, Hh, Smax, Smax, out double2 mappedX);
            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                onYAxis, Hw, Hh, Smax, Smax, out double2 mappedY);

            // 同じ正規化距離rは、軸によらず同じmappedRへ写像される（smaxX=smaxYのとき）。
            Assert.AreEqual(mappedX.x / Hw, mappedY.y / Hh, 1e-9);
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_AxisIndependence()
        {
            // X/Y独立の圧縮（ScaleView_Plan N節）の核心的性質: mappedXはyに、mappedYはxに、
            // それぞれ一切依存しない。かつ、smaxX/smaxYが異なるとき、各軸は自分のsmaxにだけ従う。
            const double smaxX = 3.0;
            const double smaxY = 1.5;

            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(Hw * 4.0, 0.0), Hw, Hh, smaxX, smaxY, out double2 mappedYZero);
            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(Hw * 4.0, Hh * 100.0), Hw, Hh, smaxX, smaxY, out double2 mappedYLarge);

            // yがどれだけ変わっても、mappedXは変化しない。
            Assert.AreEqual(mappedYZero.x, mappedYLarge.x, 1e-6, "mappedXはyに依存しないはず");

            // 各軸は自分のsmaxへ漸近する（他方のsmaxの影響を受けない）。
            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(Hw * 1.0e100, Hh * 1.0e100), Hw, Hh, smaxX, smaxY, out double2 mappedFar);
            Assert.Less(mappedFar.x / Hw, smaxX);
            Assert.Greater(mappedFar.x / Hw, smaxX * 0.9);
            Assert.Less(mappedFar.y / Hh, smaxY);
            Assert.Greater(mappedFar.y / Hh, smaxY * 0.9);
        }

        [Test]
        public void TryUnmapRectangleHybridLinearLog()
        {
            double[] radii = { 0.1, 0.5, 1.0, 2.0, 10.0, 1.0e6 };
            foreach (double r in radii)
            {
                var relative = new double2(Hw * r, Hh * r * 0.5);
                Assert.IsTrue(
                    OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                        relative, Hw, Hh, Smax, Smax, out double2 mapped),
                    $"r={r}: map failed");
                Assert.IsTrue(
                    OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                        mapped, Hw, Hh, Smax, Smax, out double2 unmapped),
                    $"r={r}: unmap failed");

                Assert.AreEqual(relative.x, unmapped.x, System.Math.Max(1e-6, System.Math.Abs(relative.x) * 1e-6), $"r={r}: x round trip");
                Assert.AreEqual(relative.y, unmapped.y, System.Math.Max(1e-6, System.Math.Abs(relative.y) * 1e-6), $"r={r}: y round trip");
            }
        }

        [Test]
        public void TryUnmapRectangleHybridLinearLog_BeyondScreenEdgeFails()
        {
            // mappedXがsmaxX以上（画面右端以遠、漸近線上）は逆写像不能。
            bool ok = OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                new double2(Hw * Smax, 0.0), Hw, Hh, Smax, Smax, out _);
            Assert.IsFalse(ok);
        }

        [Test]
        public void TryMapRectangleSignLog_MatchesHybridLinearLogWhenSmaxEqual()
        {
            // SignLog版は元々X/Y独立の圧縮（比較検証専用、ScaleView_Plan D節）だった。
            // N節でTryMapRectangleHybridLinearLog自体をX/Y独立へ変更したため、
            // smaxX=smaxY=smaxのとき、両者は同一の結果になる（アルゴリズムが収束した）。
            var relative = new double2(Hw * 3.0, Hh * 0.2);

            OrthoProjectionMath.TryMapRectangleSignLog(
                relative, Hw, Hh, Smax, out double2 signLog);
            OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                relative, Hw, Hh, Smax, Smax, out double2 hybrid);

            Assert.AreEqual(signLog.x, hybrid.x, 1e-9);
            Assert.AreEqual(signLog.y, hybrid.y, 1e-9);
        }

        [Test]
        public void TryMapRectangleSignLog_PreservesAxisAlignedLines()
        {
            // SignLog版・HybridLinearLog版（N節でX/Y独立化済み）とも、中心を通らない水平線上で
            // y'が一定に保たれる（直線性を保つ）。
            double fixedY = Hh * 0.3; // 線形域内のY
            double[] xs = { Hw * 0.5, Hw * 2.0, Hw * 5.0 };

            double? previousSignLogMappedY = null;
            double? previousHybridMappedY = null;
            foreach (double x in xs)
            {
                OrthoProjectionMath.TryMapRectangleSignLog(
                    new double2(x, fixedY), Hw, Hh, Smax, out double2 signLog);
                OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    new double2(x, fixedY), Hw, Hh, Smax, Smax, out double2 hybrid);

                if (previousSignLogMappedY.HasValue)
                {
                    Assert.AreEqual(previousSignLogMappedY.Value, signLog.y, 1e-9, "SignLog版は水平線のY成分を保つ");
                    Assert.AreEqual(previousHybridMappedY.Value, hybrid.y, 1e-9, "HybridLinearLog版（X/Y独立化後）も水平線のY成分を保つ");
                }

                previousSignLogMappedY = signLog.y;
                previousHybridMappedY = hybrid.y;
            }
        }

        [Test]
        public void TryMapDepthBounded()
        {
            {
                // 線形域（|z| <= Dz）は恒等。
                bool ok = OrthoProjectionMath.TryMapDepthBounded(Dz * 0.5, Dz, Smax, out double mapped);
                Assert.IsTrue(ok);
                Assert.AreEqual(Dz * 0.5, mapped, 1e-9);
            }
            {
                // 符号対称性: +z と -z で絶対値が一致する。
                OrthoProjectionMath.TryMapDepthBounded(Dz * 5.0, Dz, Smax, out double mappedPositive);
                OrthoProjectionMath.TryMapDepthBounded(-Dz * 5.0, Dz, Smax, out double mappedNegative);
                Assert.AreEqual(mappedPositive, -mappedNegative, 1e-9);
            }
            {
                // 単調性: 前後関係（深度ソート）が写像後も保たれる。
                double[] zs = { -1.0e6, -100.0, -1.0, 0.0, 1.0, 100.0, 1.0e6 };
                double previous = double.NegativeInfinity;
                foreach (double z in zs)
                {
                    OrthoProjectionMath.TryMapDepthBounded(z, Dz, Smax, out double mapped);
                    Assert.Greater(mapped, previous, $"z={z}: 単調増加であるべき");
                    previous = mapped;
                }
            }
            {
                // 有界性: |mapped| < Smax*Dz。
                OrthoProjectionMath.TryMapDepthBounded(1.0e100, Dz, Smax, out double mapped);
                Assert.Less(mapped, Smax * Dz);
            }
        }

        [Test]
        public void TryUnmapDepthBounded_RoundTrips()
        {
            double[] zs = { -1.0e6, -100.0, -Dz, -0.1, 0.0, 0.1, Dz, 100.0, 1.0e6 };
            foreach (double z in zs)
            {
                Assert.IsTrue(
                    OrthoProjectionMath.TryMapDepthBounded(z, Dz, Smax, out double mapped),
                    $"z={z}: map failed");
                Assert.IsTrue(
                    OrthoProjectionMath.TryUnmapDepthBounded(mapped, Dz, Smax, out double unmapped),
                    $"z={z}: unmap failed");
                Assert.AreEqual(z, unmapped, System.Math.Max(1e-6, System.Math.Abs(z) * 1e-6), $"z={z}: round trip");
            }
        }

        [Test]
        public void NanAndInfinitySafety()
        {
            Assert.IsFalse(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(1.0, 1.0), 0.0, Hh, Smax, Smax, out _), "Hw<=0は失敗すべき");
            Assert.IsFalse(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(1.0, 1.0), Hw, Hh, 1.0, Smax, out _), "smaxX<=1は失敗すべき");
            Assert.IsFalse(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(1.0, 1.0), Hw, Hh, Smax, 1.0, out _), "smaxY<=1は失敗すべき");
            Assert.IsFalse(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(double.NaN, 1.0), Hw, Hh, Smax, Smax, out _), "NaN入力は失敗すべき");
            Assert.IsFalse(OrthoProjectionMath.TryMapDepthBounded(double.PositiveInfinity, Dz, Smax, out _));
        }

        [Test]
        public void NumericalStability_ExtremeAspect()
        {
            // 極端なアスペクト比。
            bool ok = OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                new double2(1000.0, 0.0), 1.0e-3, 1.0e6, Smax, Smax, out double2 mappedWide);
            Assert.IsTrue(ok);
            Assert.IsFalse(double.IsNaN(mappedWide.x));
            Assert.IsFalse(double.IsInfinity(mappedWide.x));
        }
    }
}
