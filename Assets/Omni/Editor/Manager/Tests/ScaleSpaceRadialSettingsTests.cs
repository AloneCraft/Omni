using System;
using NUnit.Framework;
using ScaleSpace;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="ScaleSpaceRadialSettings"/> の View Scale (M) 写像テストです。
    /// <para>
    /// 中心的な回帰対象は「Mを対数の内側（x = d*M または d/V）ではなく外側
    /// （mappedDist = M * curve(d)）へ適用すること」です。内側へ入れると、Mを変えるたびに
    /// 線形→対数の切り替わる論理距離自体がズレます（<c>RadialWarp.hlsl</c> のコメント参照）。
    /// </para>
    /// </summary>
    [TestFixture]
    public class ScaleSpaceRadialSettingsTests
    {
        private const double LinearRadius = 10.0;
        private const double NearClip = 0.01;

        private static ScaleSpaceRadialSettings Make(RadialMode mode, double viewScale)
        {
            double radialScale = mode == RadialMode.ThresholdLinearLog
                ? ScaleSpaceRadialSettings.SeamlessRadialScale(LinearRadius)
                : ScaleSpaceRadialSettings.DefaultRadialScale;

            return new ScaleSpaceRadialSettings(mode, radialScale, LinearRadius, NearClip, viewScale);
        }

        [Test]
        public void TryMap_TransitionDistanceIsInvariantUnderViewScale()
        {
            double[] viewScales = { 1.0, 1.0e6 };
            double[] distances = { LinearRadius * 0.9999, LinearRadius * 1.0001 };

            {
                // ThresholdLinearLog: 境界R付近で、Mを変えても mapped/M が一致すること
                // （＝境界の位置そのものがMに応じてズレていないこと）を検証する。
                foreach (double d in distances)
                {
                    ScaleSpaceRadialSettings baseline = Make(RadialMode.ThresholdLinearLog, 1.0);
                    baseline.TryMapDistance(d, out double baselineMapped);

                    foreach (double m in viewScales)
                    {
                        ScaleSpaceRadialSettings scaled = Make(RadialMode.ThresholdLinearLog, m);
                        Assert.IsTrue(scaled.TryMapDistance(d, out double mapped), $"d={d} M={m}");
                        Assert.AreEqual(baselineMapped * m, mapped, Math.Max(1e-6, Math.Abs(baselineMapped * m) * 1e-6),
                            $"d={d} M={m}: 境界付近の写像がM-outsideの不変量を満たしません。");
                    }
                }
            }
            {
                // PureLog: nearClip境界でも同様にMを変えて不変量を検証する。
                double[] pureLogDistances = { NearClip * 0.9999, NearClip * 1.0001, 1.0 };
                foreach (double d in pureLogDistances)
                {
                    ScaleSpaceRadialSettings baseline = Make(RadialMode.PureLog, 1.0);
                    baseline.TryMapDistance(d, out double baselineMapped);

                    foreach (double m in viewScales)
                    {
                        ScaleSpaceRadialSettings scaled = Make(RadialMode.PureLog, m);
                        Assert.IsTrue(scaled.TryMapDistance(d, out double mapped), $"d={d} M={m}");
                        Assert.AreEqual(baselineMapped * m, mapped, Math.Max(1e-6, Math.Abs(baselineMapped * m) * 1e-6),
                            $"d={d} M={m}: PureLogの写像がM-outsideの不変量を満たしません。");
                    }
                }
            }
            {
                // SmoothLinearLog: 明確な境界は持たないが、原点近傍(線形近似域)と
                // 遠方(対数域)の双方で同じ不変量が成り立つことを検証する。
                double[] smoothDistances = { 0.001, ScaleSpaceRadialSettings.DefaultRadialScale * 100.0 };
                foreach (double d in smoothDistances)
                {
                    ScaleSpaceRadialSettings baseline = Make(RadialMode.SmoothLinearLog, 1.0);
                    baseline.TryMapDistance(d, out double baselineMapped);

                    foreach (double m in viewScales)
                    {
                        ScaleSpaceRadialSettings scaled = Make(RadialMode.SmoothLinearLog, m);
                        Assert.IsTrue(scaled.TryMapDistance(d, out double mapped), $"d={d} M={m}");
                        Assert.AreEqual(baselineMapped * m, mapped, Math.Max(1e-6, Math.Abs(baselineMapped * m) * 1e-6),
                            $"d={d} M={m}: SmoothLinearLogの写像がM-outsideの不変量を満たしません。");
                    }
                }
            }
        }

        [Test]
        public void TryMap_ViewScaleOne_MatchesLegacyBehavior()
        {
            // M=1のとき、ThresholdLinearLogの線形域はd自身、対数域はR+S*log2(d/R)と一致する
            // （M-outside化前のM=1挙動と数式的に同一であることの直接確認）。
            ScaleSpaceRadialSettings settings = Make(RadialMode.ThresholdLinearLog, 1.0);

            settings.TryMapDistance(5.0, out double linear);
            Assert.AreEqual(5.0, linear, 1e-9);

            double far = 40.0;
            settings.TryMapDistance(far, out double log);
            double s = ScaleSpaceRadialSettings.SeamlessRadialScale(LinearRadius);
            double expected = LinearRadius + s * (Math.Log(far / LinearRadius) / Math.Log(2.0));
            Assert.AreEqual(expected, log, 1e-6);
        }

        [Test]
        public void TryMap_OutputScalesLinearlyWithViewScale()
        {
            double[] ms = { 0.001, 0.1, 1.0, 10.0, 1000.0 };
            double[] distances = { 0.01, 1.0, 10.0, 100.0, 1.0e6 };

            foreach (RadialMode mode in new[]
                     {
                         RadialMode.SmoothLinearLog, RadialMode.PureLog, RadialMode.ThresholdLinearLog,
                     })
            {
                ScaleSpaceRadialSettings baseline = Make(mode, 1.0);
                foreach (double d in distances)
                {
                    if (!baseline.TryMapDistance(d, out double baselineMapped))
                    {
                        continue;
                    }

                    foreach (double m in ms)
                    {
                        ScaleSpaceRadialSettings scaled = Make(mode, m);
                        Assert.IsTrue(scaled.TryMapDistance(d, out double mapped), $"{mode} d={d} M={m}");
                        Assert.AreEqual(baselineMapped * m, mapped,
                            Math.Max(1e-9, Math.Abs(baselineMapped * m) * 1e-6),
                            $"{mode} d={d} M={m}: Map(r,M)/M が M=1 の結果と一致しません。");
                    }
                }
            }
        }

        [Test]
        public void TryMap_TryUnmap_RoundTrips()
        {
            double[] ms = { 1.0e-7, 1.0, 1.0e7 };
            double[] distances = { 0.01, 1.0, 10.0, 1.0e5 };

            foreach (RadialMode mode in new[]
                     {
                         RadialMode.SmoothLinearLog, RadialMode.PureLog, RadialMode.ThresholdLinearLog,
                     })
            {
                foreach (double m in ms)
                {
                    ScaleSpaceRadialSettings settings = Make(mode, m);
                    foreach (double d in distances)
                    {
                        if (!settings.TryMapDistance(d, out double mapped))
                        {
                            continue;
                        }

                        Assert.IsTrue(settings.TryUnmapDistance(mapped, out double back),
                            $"{mode} M={m} d={d}: unmap failed");
                        Assert.AreEqual(d, back, Math.Max(1e-6, d * 1e-6),
                            $"{mode} M={m} d={d}: 往復が一致しません。");
                    }
                }
            }
        }

        [Test]
        public void TryMap_ExtremeViewScale_NeverProducesNaNOrInfinity()
        {
            {
                // Fractional Bits=173相当（M ≈ 2^173 ≈ 1.2e52）。
                double hugeM = Math.Pow(2.0, 173);
                foreach (RadialMode mode in new[]
                         {
                             RadialMode.SmoothLinearLog, RadialMode.PureLog, RadialMode.ThresholdLinearLog,
                         })
                {
                    ScaleSpaceRadialSettings settings = Make(mode, hugeM);
                    bool ok = settings.TryMap(new double3(1.0, 0.0, 0.0), out double3 mapped);
                    if (ok)
                    {
                        Assert.IsFalse(double.IsNaN(mapped.x) || double.IsInfinity(mapped.x), $"{mode}: 巨大MでNaN/Infinity");
                    }
                }
            }
            {
                // アンダーフロー方向の極端なM。
                double tinyM = 1.0e-300;
                foreach (RadialMode mode in new[]
                         {
                             RadialMode.SmoothLinearLog, RadialMode.PureLog, RadialMode.ThresholdLinearLog,
                         })
                {
                    ScaleSpaceRadialSettings settings = Make(mode, tinyM);
                    bool ok = settings.TryMap(new double3(1.0, 0.0, 0.0), out double3 mapped);
                    if (ok)
                    {
                        Assert.IsFalse(double.IsNaN(mapped.x) || double.IsInfinity(mapped.x), $"{mode}: 極小MでNaN/Infinity");
                    }
                }
            }
        }

        [Test]
        public void TryUnmapDistance_MatchesSmoothLinearLogClosedForm()
        {
            // logicalNearClip = S * (2^(nearClip / (M * S)) - 1)
            // （自然対数版 S*(exp(x)-1) を、本実装のlog2ベースに合わせて底2へ変形したもの。
            // ln版のexpは、引数へln2を掛けたexp(ln2*x) = 2^xで置き換えられる。）
            double s = ScaleSpaceRadialSettings.DefaultRadialScale;
            double m = 1000.0;
            double mappedNearClip = 0.1;

            ScaleSpaceRadialSettings settings = new ScaleSpaceRadialSettings(
                RadialMode.SmoothLinearLog, s, LinearRadius, NearClip, m);

            Assert.IsTrue(settings.TryUnmapDistance(mappedNearClip, out double logicalNear));

            double expected = s * (Math.Pow(2.0, mappedNearClip / (m * s)) - 1.0);
            Assert.AreEqual(expected, logicalNear, Math.Max(1e-12, expected * 1e-6));
        }

        [Test]
        public void TryGetScaleFactor_OriginLimit_ScalesWithViewScale()
        {
            ScaleSpaceRadialSettings baseline = Make(RadialMode.ThresholdLinearLog, 1.0);
            baseline.TryGetScaleFactor(0.0, out double baselineFactor);

            ScaleSpaceRadialSettings scaled = Make(RadialMode.ThresholdLinearLog, 10.0);
            scaled.TryGetScaleFactor(0.0, out double scaledFactor);

            Assert.AreEqual(baselineFactor * 10.0, scaledFactor, 1e-9);
        }

        [Test]
        public void ApplyTo_FromDriver_RoundTrips()
        {
            var go = new GameObject("ScaleSpaceRadialSettingsTests_ApplyTo");
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.nearClipPlane = 0.1f;
                var driver = go.AddComponent<RadialCamera>();

                {
                    // 通常範囲のMでの往復は誤差なく一致する。
                    ScaleSpaceRadialSettings original = Make(RadialMode.ThresholdLinearLog, 5.0);
                    Assert.IsTrue(original.ApplyTo(driver));

                    ScaleSpaceRadialSettings roundTripped = ScaleSpaceRadialSettings.FromDriver(driver);
                    Assert.AreEqual(original.ViewScale, roundTripped.ViewScale, 1e-4);
                    Assert.AreEqual(ViewScaleMode.Manual, driver.viewScaleMode);
                }
                {
                    // FromFractionalBits由来の極端なM（2^173）をApplyToしても、NaN/Infinityにならず
                    // 有限値へ安全にクランプされること。
                    double hugeM = Math.Pow(2.0, 173);
                    ScaleSpaceRadialSettings extreme = Make(RadialMode.ThresholdLinearLog, hugeM);
                    Assert.IsTrue(extreme.ApplyTo(driver));

                    Assert.IsFalse(float.IsNaN(driver.viewScale) || float.IsInfinity(driver.viewScale));
                    Assert.Greater(driver.viewScale, 0f);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Log2ViewScale_MatchesLogOfViewScale()
        {
            ScaleSpaceRadialSettings settings = Make(RadialMode.ThresholdLinearLog, 1024.0);
            Assert.AreEqual(10.0, settings.Log2ViewScale, 1e-9);
        }
    }
}
