using System;
using NUnit.Framework;
using ScaleSpace;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialSettings"/> の View Scale (M) 写像テストです。
    /// <para>
    /// 中心的な回帰対象は「Mを対数の<b>内側</b>（mappedDist = curve(d*M)）へ適用すること」です。
    /// S・Rは描画単位として解釈され、線形→対数の切り替わる論理距離は R/M・S/M とMに追従します。
    /// </para>
    /// <para>
    /// 外側（mappedDist = M * curve(d)、S/Rを論理メートル固定）にすると、極小スケールを見るために
    /// Mを上げても線形域の論理距離が動かず、見える範囲が全部線形域へ入って対数圧縮が効かなく
    /// なります。論理NearClip=1e-9（M=3e8）・R=10論理メートルでは far=1000 に収まるのが
    /// 論理3.3e-6m以下だけになり、巨大側が丸ごとフレーム外へ出ます
    /// （<c>RadialWarp.hlsl</c> の <c>RadialWarp</c> 本体コメント参照）。
    /// </para>
    /// </summary>
    [TestFixture]
    public class RadialSettingsTests
    {
        private const double LinearRadius = 10.0;

        private static RadialSettings Make(RadialMode mode, double viewScale)
        {
            double radialScale = mode == RadialMode.ThresholdLinearLog
                ? RadialSettings.SeamlessRadialScale(LinearRadius)
                : RadialSettings.DefaultRadialScale;

            return new RadialSettings(mode, radialScale, LinearRadius, viewScale);
        }

        [Test]
        public void TryMap_TransitionDistanceFollowsViewScale()
        {
            double[] viewScales = { 1.0, 10.0, 1.0e6, 3.0e8 };

            {
                // ThresholdLinearLog: 線形→対数の切り替わりは論理距離 R/M で起きる。
                // 境界そのもの（d = R/M）では mapped == R になる。
                foreach (double m in viewScales)
                {
                    RadialSettings settings = Make(RadialMode.ThresholdLinearLog, m);
                    double transition = LinearRadius / m;

                    Assert.IsTrue(settings.TryMapDistance(transition, out double atTransition), $"M={m}");
                    Assert.AreEqual(LinearRadius, atTransition, LinearRadius * 1e-9,
                        $"M={m}: 境界 d=R/M で mapped=R になりません。");

                    // 境界の内側は線形（mapped == d*M）。
                    double inside = transition * 0.5;
                    Assert.IsTrue(settings.TryMapDistance(inside, out double insideMapped), $"M={m}");
                    Assert.AreEqual(inside * m, insideMapped, Math.Max(1e-9, inside * m * 1e-9),
                        $"M={m}: 境界の内側が線形になっていません。");

                    // 境界の外側は圧縮されるので、線形外挿より必ず小さい。
                    double outside = transition * 4.0;
                    Assert.IsTrue(settings.TryMapDistance(outside, out double outsideMapped), $"M={m}");
                    Assert.Less(outsideMapped, outside * m,
                        $"M={m}: 境界の外側で対数圧縮が効いていません。");
                    Assert.Greater(outsideMapped, LinearRadius,
                        $"M={m}: 境界の外側が境界値Rを下回りました。");
                }
            }
            {
                // 極小デモの成立条件そのもの: 論理NearClip=1e-9（M=3e8）でも、
                // 論理1e-9mから論理6.3e29mまでが far=1000 の内側へ収まること。
                // M-outsideだと巨大側がフレーム外（1e11オーダー）へ飛ぶ。
                const double m = 3.0e8;
                RadialSettings settings = Make(RadialMode.ThresholdLinearLog, m);

                Assert.IsTrue(settings.TryMapDistance(1.0e-9, out double nano));
                Assert.AreEqual(0.3, nano, 1e-9, "論理1nmが近クリップ面(0.3)へ来ません。");

                Assert.IsTrue(settings.TryMapDistance(6.33825300114115e29, out double huge));
                Assert.Less(huge, 1000.0, "巨大側がfar=1000の外側になりました。");
                Assert.Greater(huge, nano, "巨大側が極小側より手前に来ました。");
            }
        }

        [Test]
        public void TryMap_ViewScaleOne_MatchesLegacyBehavior()
        {
            // M=1のとき、ThresholdLinearLogの線形域はd自身、対数域はR+S*log2(d/R)と一致する
            // （M-outside化前のM=1挙動と数式的に同一であることの直接確認）。
            RadialSettings settings = Make(RadialMode.ThresholdLinearLog, 1.0);

            settings.TryMapDistance(5.0, out double linear);
            Assert.AreEqual(5.0, linear, 1e-9);

            double far = 40.0;
            settings.TryMapDistance(far, out double log);
            double s = RadialSettings.SeamlessRadialScale(LinearRadius);
            double expected = LinearRadius + s * (Math.Log(far / LinearRadius) / Math.Log(2.0));
            Assert.AreEqual(expected, log, 1e-6);
        }

        [Test]
        public void TryMap_ScalesInputByViewScale()
        {
            // M-insideの定義そのもの: Map_M(d) == Map_1(d*M)。
            double[] ms = { 0.001, 0.1, 1.0, 10.0, 1000.0 };
            double[] distances = { 0.01, 1.0, 10.0, 100.0, 1.0e6 };

            foreach (RadialMode mode in new[]
                     {
                         RadialMode.SmoothLinearLog, RadialMode.ThresholdLinearLog,
                     })
            {
                RadialSettings baseline = Make(mode, 1.0);
                foreach (double d in distances)
                {
                    foreach (double m in ms)
                    {
                        if (!baseline.TryMapDistance(d * m, out double expected))
                        {
                            continue;
                        }

                        RadialSettings scaled = Make(mode, m);
                        Assert.IsTrue(scaled.TryMapDistance(d, out double mapped), $"{mode} d={d} M={m}");
                        Assert.AreEqual(expected, mapped,
                            Math.Max(1e-9, Math.Abs(expected) * 1e-9),
                            $"{mode} d={d} M={m}: Map_M(d) が Map_1(d*M) と一致しません。");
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
                         RadialMode.SmoothLinearLog, RadialMode.ThresholdLinearLog,
                     })
            {
                foreach (double m in ms)
                {
                    RadialSettings settings = Make(mode, m);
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
                             RadialMode.SmoothLinearLog, RadialMode.ThresholdLinearLog,
                         })
                {
                    RadialSettings settings = Make(mode, hugeM);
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
                             RadialMode.SmoothLinearLog, RadialMode.ThresholdLinearLog,
                         })
                {
                    RadialSettings settings = Make(mode, tinyM);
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
            // M-insideなので mapped = S * log2(1 + d*M/S) となり、逆に解くと
            // logicalNearClip = S * (2^(nearClip / S) - 1) / M。
            // （自然対数版 S*(exp(x)-1) を、本実装のlog2ベースに合わせて底2へ変形したもの。
            // ln版のexpは、引数へln2を掛けたexp(ln2*x) = 2^xで置き換えられる。）
            double s = RadialSettings.DefaultRadialScale;
            double m = 1000.0;
            double mappedNearClip = 0.1;

            RadialSettings settings = new RadialSettings(
                RadialMode.SmoothLinearLog, s, LinearRadius, m);

            Assert.IsTrue(settings.TryUnmapDistance(mappedNearClip, out double logicalNear));

            double expected = s * (Math.Pow(2.0, mappedNearClip / s) - 1.0) / m;
            Assert.AreEqual(expected, logicalNear, Math.Max(1e-12, expected * 1e-6));
        }

        [Test]
        public void TryUnmapDistance_ThresholdLinearLog_RecoversLogicalNearClip()
        {
            // カリング錐台のnear逆写像とInspectorの「Logical Near Clip」表示が共有する経路です。
            // 線形域では 論理NearClip = Camera.nearClipPlane / M になり、
            // LogicalCamera.UnityUnitsPerLogicalMeter と整合します。
            double[] ms = { 1.0, 10.0, 3.0e8 };
            const double cameraNearClipPlane = 0.3;

            foreach (double m in ms)
            {
                RadialSettings settings = Make(RadialMode.ThresholdLinearLog, m);
                Assert.IsTrue(settings.TryUnmapDistance(cameraNearClipPlane, out double logicalNear), $"M={m}");
                Assert.AreEqual(cameraNearClipPlane / m, logicalNear,
                    Math.Max(1e-15, (cameraNearClipPlane / m) * 1e-9),
                    $"M={m}: 論理NearClipが nearClipPlane/M になりません。");
            }
        }

        [Test]
        public void TryGetScaleFactor_OriginLimit_ScalesWithViewScale()
        {
            RadialSettings baseline = Make(RadialMode.ThresholdLinearLog, 1.0);
            baseline.TryGetScaleFactor(0.0, out double baselineFactor);

            RadialSettings scaled = Make(RadialMode.ThresholdLinearLog, 10.0);
            scaled.TryGetScaleFactor(0.0, out double scaledFactor);

            Assert.AreEqual(baselineFactor * 10.0, scaledFactor, 1e-9);
        }

        [Test]
        public void ApplyTo_FromDriver_RoundTrips()
        {
            var go = new GameObject("RadialSettingsTests_ApplyTo");
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.nearClipPlane = 0.1f;
                var driver = go.AddComponent<RadialCamera>();

                {
                    // 通常範囲のMでの往復は誤差なく一致する。
                    // ApplyToはMから論理Nearを逆算するので、Camera.nearClipPlane=0.1・M=5なら
                    // 論理Near=0.02になる。
                    RadialSettings original = Make(RadialMode.ThresholdLinearLog, 5.0);
                    Assert.IsTrue(original.ApplyTo(driver));

                    Assert.AreEqual(0.02, driver.nearClip, 1e-9);

                    RadialSettings roundTripped = RadialSettings.FromDriver(driver);
                    Assert.AreEqual(original.ViewScale, roundTripped.ViewScale, 1e-4);
                }
                {
                    // 論理 Far Clip も往復すること。
                    RadialSettings withFar = new RadialSettings(
                        RadialMode.ThresholdLinearLog,
                        RadialSettings.SeamlessRadialScale(LinearRadius),
                        LinearRadius,
                        1.0,
                        1.0e20);
                    Assert.IsTrue(withFar.ApplyTo(driver));

                    Assert.AreEqual(1.0e20, driver.farClip, 1.0e20 * 1e-12);
                    Assert.AreEqual(1.0e20, RadialSettings.FromDriver(driver).LogicalFarClip, 1.0e20 * 1e-12);
                }
                {
                    // 極端なM（2^173）をApplyToしても、論理NearがNaN/Infinityにならないこと。
                    // 旧構成はfloatのnearClipScaleへ逆数を書いていたためクランプが必要だったが、
                    // 論理Nearはdoubleなので 0.1 / 1.2e52 ≈ 8.3e-54 をそのまま保持できる。
                    double hugeM = Math.Pow(2.0, 173);
                    RadialSettings extreme = Make(RadialMode.ThresholdLinearLog, hugeM);
                    Assert.IsTrue(extreme.ApplyTo(driver));

                    Assert.IsFalse(double.IsNaN(driver.nearClip) || double.IsInfinity(driver.nearClip));
                    Assert.Greater(driver.nearClip, 0.0);
                    Assert.AreEqual(hugeM, driver.EffectiveViewScale, hugeM * 1e-9);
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
            RadialSettings settings = Make(RadialMode.ThresholdLinearLog, 1024.0);
            Assert.AreEqual(10.0, settings.Log2ViewScale, 1e-9);
        }
    }
}
