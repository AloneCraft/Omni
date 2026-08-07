using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="ScaleProjectionMath"/> の純粋関数群のテストです。
    /// <see cref="ScaleProjectionMath.TryMapHybridLinearLog"/> / <see cref="ScaleProjectionMath.TryUnmapHybridLinearLog"/>
    /// は View Scale (M) の M-outside化に伴い viewScale 引数を削除したため、
    /// ここでは新シグネチャでの線形域・対数域・境界連続性・往復一致を検証します。
    /// </summary>
    [TestFixture]
    public class ScaleProjectionMathTests
    {
        private const double LinearRadius = 10.0;
        private const double OctaveUnits = 6.9314718055994531; // R * ln2（境界で傾きが1に一致する既定値）

        [Test]
        public void TryMapHybridLinearLog()
        {
            {
                // 線形域（d <= R）では写像は恒等（mapped == relativePosition）。
                var relative = new double3(5.0, 0.0, 0.0);
                bool ok = ScaleProjectionMath.TryMapHybridLinearLog(
                    relative, LinearRadius, OctaveUnits, out double3 mapped);

                Assert.IsTrue(ok);
                Assert.AreEqual(relative.x, mapped.x, 1e-9);
                Assert.AreEqual(0.0, mapped.y, 1e-9);
                Assert.AreEqual(0.0, mapped.z, 1e-9);
            }
            {
                // 対数域（d > R）では mapped = R + O * log2(d / R)。
                double d = 40.0;
                var relative = new double3(d, 0.0, 0.0);
                bool ok = ScaleProjectionMath.TryMapHybridLinearLog(
                    relative, LinearRadius, OctaveUnits, out double3 mapped);

                double expected = LinearRadius + OctaveUnits * (System.Math.Log(d / LinearRadius) / System.Math.Log(2.0));
                Assert.IsTrue(ok);
                Assert.AreEqual(expected, mapped.x, 1e-6);
            }
            {
                // 境界 d == R では線形側と対数側の結果が一致する（連続性）。
                var atBoundary = new double3(LinearRadius, 0.0, 0.0);
                var justAbove = new double3(LinearRadius * 1.0000001, 0.0, 0.0);

                ScaleProjectionMath.TryMapHybridLinearLog(atBoundary, LinearRadius, OctaveUnits, out double3 mappedAt);
                ScaleProjectionMath.TryMapHybridLinearLog(justAbove, LinearRadius, OctaveUnits, out double3 mappedAbove);

                Assert.AreEqual(mappedAt.x, mappedAbove.x, 1e-3);
            }
        }

        [Test]
        public void TryUnmapHybridLinearLog()
        {
            double[] distances = { 0.1, 5.0, LinearRadius, 40.0, 1.0e6 };
            foreach (double d in distances)
            {
                var relative = new double3(d, 0.0, 0.0);
                Assert.IsTrue(
                    ScaleProjectionMath.TryMapHybridLinearLog(relative, LinearRadius, OctaveUnits, out double3 mapped),
                    $"d={d}: map failed");
                Assert.IsTrue(
                    ScaleProjectionMath.TryUnmapHybridLinearLog(mapped, LinearRadius, OctaveUnits, out double3 unmapped),
                    $"d={d}: unmap failed");

                Assert.AreEqual(d, unmapped.x, System.Math.Max(1e-6, d * 1e-9), $"d={d}: round trip mismatch");
            }
        }
    }
}
