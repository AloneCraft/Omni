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
    }
}
