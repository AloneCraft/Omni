using System;
using NUnit.Framework;
using Omni.Editor.SceneViewOrtho;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OrthographicViewSettings"/> のテストです。X/Y（矩形距離）とZ（符号付き独立軸）が
    /// 同じ有界カーブで一貫して圧縮されること、恒等領域・往復・境界での振る舞いを検証します。
    /// </summary>
    [TestFixture]
    public class OrthographicViewSettingsTests
    {
        private const double Hw = 16.0;
        private const double Hh = 9.0;
        private const double Dz = 9.0;

        private static OrthographicViewSettings Make()
        {
            return new OrthographicViewSettings(Hw, Hh, Dz);
        }

        [Test]
        public void TryMap_IdentityWithinCentralRegion()
        {
            // X/Y/Zとも恒等領域内（q<=1）では写像は恒等。
            OrthographicViewSettings settings = Make();
            var relative = new double3(Hw * 0.5, Hh * 0.5, Dz * 0.5);

            Assert.IsTrue(settings.TryMap(relative, out double3 mapped));
            Assert.AreEqual(relative.x, mapped.x, 1e-9);
            Assert.AreEqual(relative.y, mapped.y, 1e-9);
            Assert.AreEqual(relative.z, mapped.z, 1e-9);
        }

        [Test]
        public void TryMap_TryUnmap_RoundTrips()
        {
            double3[] relatives =
            {
                new(Hw * 0.1, Hh * 0.1, Dz * 0.1),
                new(Hw * 1.0, Hh * 0.5, Dz * 2.0),
                new(Hw * 1.0e5, Hh * 1.0e5, -Dz * 1.0e5),
                new(-Hw * 3.0, -Hh * 3.0, -Dz * 3.0),
            };

            OrthographicViewSettings settings = Make();
            foreach (double3 relative in relatives)
            {
                if (!settings.TryMap(relative, out double3 mapped))
                {
                    continue;
                }

                Assert.IsTrue(settings.TryUnmap(mapped, out double3 back),
                    $"relative={relative}: unmap failed");
                Assert.AreEqual(relative.x, back.x, Math.Max(1e-6, Math.Abs(relative.x) * 1e-6),
                    $"relative={relative}: x往復が一致しません。");
                Assert.AreEqual(relative.y, back.y, Math.Max(1e-6, Math.Abs(relative.y) * 1e-6),
                    $"relative={relative}: y往復が一致しません。");
                Assert.AreEqual(relative.z, back.z, Math.Max(1e-6, Math.Abs(relative.z) * 1e-6),
                    $"relative={relative}: z往復が一致しません。");
            }
        }

        [Test]
        public void TryMap_ExtremeDistance_NeverProducesNaNOrInfinity()
        {
            OrthographicViewSettings settings = Make();
            double[] extremes = { 1.0e50, 1.0e100, 1.0e300 };

            foreach (double extreme in extremes)
            {
                bool ok = settings.TryMap(
                    new double3(Hw * extreme, Hh * extreme, Dz * extreme), out double3 mapped);
                if (ok)
                {
                    Assert.IsFalse(double.IsNaN(mapped.x) || double.IsInfinity(mapped.x), $"extreme={extreme}: x");
                    Assert.IsFalse(double.IsNaN(mapped.y) || double.IsInfinity(mapped.y), $"extreme={extreme}: y");
                    Assert.IsFalse(double.IsNaN(mapped.z) || double.IsInfinity(mapped.z), $"extreme={extreme}: z");
                }
            }
        }

        [Test]
        public void Default_HasPositiveDimensions()
        {
            OrthographicViewSettings settings = OrthographicViewSettings.Default;
            Assert.Greater(settings.LinearHalfWidth, 0.0);
            Assert.Greater(settings.LinearHalfHeight, 0.0);
            Assert.Greater(settings.HalfDepth, 0.0);
            Assert.Greater(settings.SmaxX, 1.0);
            Assert.Greater(settings.SmaxY, 1.0);
            Assert.Greater(settings.SmaxZ, 1.0);
        }

        [Test]
        public void InvalidValues_FallBackToDefaults()
        {
            // smaxX=0.5（無効）はDefaultSmaxへフォールバックする。smaxY/smaxZは省略時の既定値。
            var settings = new OrthographicViewSettings(-1.0, 0.0, -5.0, 0.5);
            Assert.Greater(settings.LinearHalfWidth, 0.0);
            Assert.Greater(settings.LinearHalfHeight, 0.0);
            Assert.Greater(settings.HalfDepth, 0.0);
            Assert.Greater(settings.SmaxX, 1.0);
            Assert.Greater(settings.SmaxY, 1.0);
            Assert.Greater(settings.SmaxZ, 1.0);
        }

        // 以下、ScaleView_Plan Q節（データ型の最大値・最小値に画面端を対応させる）のテストです。

        [Test]
        public void QMax_DefaultsAndFallBackToDefaultQMax()
        {
            OrthographicViewSettings settings = Make();
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, settings.QMaxX);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, settings.QMaxY);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, settings.QMaxZ);

            // 無効なqMax（0以下・NaN・Infinity）はDefaultQMaxへフォールバックする。
            var invalid = new OrthographicViewSettings(
                Hw, Hh, Dz, qMaxX: 0.0, qMaxY: double.NaN, qMaxZ: double.PositiveInfinity);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, invalid.QMaxX);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, invalid.QMaxY);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, invalid.QMaxZ);
        }

        [Test]
        public void SmaxCurve_FallsBackToDefaultSmax_WhenQMaxTooSmallForSmaxVisual()
        {
            // qMaxがsmaxVisualに対して小さすぎる（M-T+1<=0）と解析解が発散するため、
            // 既存の防御的フォールバック（DefaultSmax）を使う（ScaleView_Plan Q-4節）。
            var settings = new OrthographicViewSettings(
                Hw, Hh, Dz, smaxX: 50.0, smaxY: OrthographicViewSettings.DefaultSmax,
                smaxZ: OrthographicViewSettings.DefaultSmax,
                qMaxX: 2.0, qMaxY: OrthographicViewSettings.DefaultQMax, qMaxZ: OrthographicViewSettings.DefaultQMax);

            Assert.AreEqual(OrthographicViewSettings.DefaultSmax, settings.SmaxCurveX);
        }

        [Test]
        public void TryMap_ReachesSmaxVisualExactlyAtQMax()
        {
            // 恒等領域が既定（fraction=0.5、Smax=2）のとき、q=q_maxでmapped/HwがちょうどSmaxXへ
            // 到達すること（ScaleView_Plan Q-4節の中核的な要求、Q-3で発見した「有限のq_maxでは
            // 正確に到達しない」問題の解消確認）。
            const double qMax = 3.4028235e38; // float.MaxValue相当
            var settings = new OrthographicViewSettings(Hw, Hh, Dz, qMaxX: qMax, qMaxY: qMax, qMaxZ: qMax);

            Assert.IsTrue(settings.TryMap(new double3(Hw * qMax, 0.0, 0.0), out double3 mapped));
            Assert.AreEqual(settings.SmaxX, mapped.x / Hw, 1e-6);
        }

        [Test]
        public void TryMap_ReachesSmaxVisualExactlyAtQMax_EvenWithLargeSmaxVisual()
        {
            // Q-3で発見した問題: 恒等領域を四隅ドラッグで縮小するとSmaxVisualが大きくなり
            // （例: fraction=0.02でSmax=50）、旧式では同じq_maxでの到達度が約65%まで悪化していた。
            // Smax_curve方式では、Smaxが大きくても引き続きq_maxでちょうど到達する。
            const double qMax = 3.4028235e38;
            const double smaxVisual = 50.0;
            var settings = new OrthographicViewSettings(
                Hw, Hh, Dz, smaxX: smaxVisual, smaxY: smaxVisual, smaxZ: smaxVisual,
                qMaxX: qMax, qMaxY: qMax, qMaxZ: qMax);

            Assert.IsTrue(settings.TryMap(new double3(Hw * qMax, 0.0, 0.0), out double3 mapped));
            Assert.AreEqual(smaxVisual, mapped.x / Hw, 1e-4);
        }

        [Test]
        public void TryMap_QMax_IsMonotonicAndNeverExceedsSmaxVisual()
        {
            // Smax_curveへ差し替えても、Boundedの単調性・有界性（Smax_visual未満）は保たれる。
            const double qMax = 3.4028235e38;
            var settings = new OrthographicViewSettings(Hw, Hh, Dz, qMaxX: qMax, qMaxY: qMax, qMaxZ: qMax);

            double[] qs = { 1.0, 1.0e3, 1.0e10, 1.0e30, qMax };
            double previous = 0.0;
            foreach (double q in qs)
            {
                Assert.IsTrue(settings.TryMap(new double3(Hw * q, 0.0, 0.0), out double3 mapped));
                double mappedR = mapped.x / Hw;
                Assert.GreaterOrEqual(mappedR, previous, $"q={q}: 単調増加であるべき");
                Assert.LessOrEqual(mappedR, settings.SmaxX + 1e-6, $"q={q}: SmaxVisual以下であるべき");
                previous = mappedR;
            }
        }

        [Test]
        public void TryMap_BeyondQMax_NeverProducesNaNOrInfinity()
        {
            // グリッド線描画の対象外だが、念のためq_maxを超える範囲でも異常値を返さないこと
            // （Smax_curveが有限である限りBounded自体は元々全域で安全、ScaleView_Plan Q-6節）。
            const double qMax = 1.0e10;
            var settings = new OrthographicViewSettings(Hw, Hh, Dz, qMaxX: qMax, qMaxY: qMax, qMaxZ: qMax);

            Assert.IsTrue(settings.TryMap(new double3(Hw * qMax * 1.0e10, 0.0, 0.0), out double3 mapped));
            Assert.IsFalse(double.IsNaN(mapped.x) || double.IsInfinity(mapped.x));
        }
    }
}
