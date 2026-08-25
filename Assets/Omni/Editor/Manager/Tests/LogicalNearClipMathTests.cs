using System;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 論理 Near Clip の数学（<see cref="LogicalNearClipMath"/>）のテストです。
    /// <para>
    /// 固定したいのは 3 点です。
    /// <list type="number">
    /// <item>判定が<b>放射距離ではなくカメラ前方平面</b>であること。</item>
    /// <item>安全 render near の最小が<b>四隅</b>で取れること（画面端の過剰クリップ防止）。</item>
    /// <item>恒等領域では安全 render near が <c>Camera.nearClipPlane</c> と<b>厳密に一致</b>し、
    /// 既存シーンの見え方が動かないこと。</item>
    /// </list>
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class LogicalNearClipMathTests
    {
        /// <summary>既定の垂直画角です。Unity Camera の既定値と揃えています。</summary>
        private const double VerticalFov = 60.0;

        /// <summary>既定のアスペクト比です（16:9）。</summary>
        private const double Aspect = 16.0 / 9.0;

        /// <summary>既定の描画空間 Near Clip です。Unity Camera の既定値と揃えています。</summary>
        private const double RenderNear = 0.3;

        /// <summary>既定の線形半径 R（描画単位）です。</summary>
        private const double LinearRadius = 10.0;

        /// <summary>継ぎ目のない放射スケール S（<c>R·ln2</c>）です。</summary>
        private static readonly double SeamlessScale = RadialSettings.SeamlessRadialScale(LinearRadius);

        [Test]
        public void TryGetLogicalViewDepth()
        {
            {
                //前方成分だけが取り出され、横方向の成分は寄与しないことのテスト。
                //放射距離 length(rel) ではなく dot(rel, F) であることの最小の確認。
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(100.0, 0.0, 5.0), new double3(0.0, 0.0, 1.0), out double depth),
                    Is.True);
                Assert.That(depth, Is.EqualTo(5.0).Within(1e-12));

                //同じ点を放射距離で測ると 100.1 になる。両者が別物であることを明示的に固定する。
                Assert.That(math.length(new double3(100.0, 0.0, 5.0)), Is.GreaterThan(100.0));
            }
            {
                //カメラが回転しても、その前方ベクトルに対する view depth が正しく出ることのテスト。
                //45度回した前方に対し、同じ方向へ 2m 離れた点の depth は 2m。
                double3 forward = math.normalize(new double3(1.0, 0.0, 1.0));
                double3 relative = forward * 2.0;
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(relative, forward, out double depth),
                    Is.True);
                Assert.That(depth, Is.EqualTo(2.0).Within(1e-12));

                //前方と直交する方向は depth 0（平面上）。
                double3 side = math.normalize(new double3(1.0, 0.0, -1.0));
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(side * 1000.0, forward, out double zero),
                    Is.True);
                Assert.That(zero, Is.EqualTo(0.0).Within(1e-9));
            }
            {
                //前方ベクトルが正規化されていなくても同じ結果になることのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(0.0, 0.0, 3.0), new double3(0.0, 0.0, 7.0), out double depth),
                    Is.True);
                Assert.That(depth, Is.EqualTo(3.0).Within(1e-12));
            }
            {
                //背面（前方の反対側）は負になることのテスト。クリップ側の符号を固定する。
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(0.0, 0.0, -2.0), new double3(0.0, 0.0, 1.0), out double depth),
                    Is.True);
                Assert.That(depth, Is.Negative);
            }
            {
                //オーバーフロー保護経路（1e150 超）でも有限値を返すことのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(1.0e200, 0.0, 0.0), new double3(1.0, 0.0, 0.0), out double depth),
                    Is.True);
                Assert.That(depth, Is.EqualTo(1.0e200).Within(1.0e190));
            }
            {
                //ゼロ相対（カメラ位置そのもの）は depth 0 で成功することのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        double3.zero, new double3(0.0, 0.0, 1.0), out double depth),
                    Is.True);
                Assert.That(depth, Is.EqualTo(0.0));
            }
            {
                //前方ベクトルが零、NaN、Infinity のときは失敗することのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(1.0, 0.0, 0.0), double3.zero, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(double.NaN, 0.0, 0.0), new double3(0.0, 0.0, 1.0), out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetLogicalViewDepth(
                        new double3(1.0, 0.0, 0.0),
                        new double3(0.0, 0.0, double.PositiveInfinity),
                        out _),
                    Is.False);
            }
        }

        [Test]
        public void TryGetSignedNearDistance()
        {
            {
                //N の手前・境界上・奥で符号が -, 0, + になることのテスト。
                //epsilon は絶対値と相対値の両方を使い、float の偶然で通らないようにする。
                const double near = 1.0;
                double3 forward = new double3(0.0, 0.0, 1.0);
                foreach (double epsilon in new[] { 1.0e-3, near * 1.0e-6 })
                {
                    Assert.That(
                        LogicalNearClipMath.TryGetSignedNearDistance(
                            new double3(0.0, 0.0, near - epsilon), forward, near, out double below),
                        Is.True);
                    Assert.That(below, Is.Negative, $"epsilon={epsilon}: N-eps は手前（負）のはず");

                    Assert.That(
                        LogicalNearClipMath.TryGetSignedNearDistance(
                            new double3(0.0, 0.0, near), forward, near, out double at),
                        Is.True);
                    Assert.That(at, Is.EqualTo(0.0).Within(1.0e-15));

                    Assert.That(
                        LogicalNearClipMath.TryGetSignedNearDistance(
                            new double3(0.0, 0.0, near + epsilon), forward, near, out double above),
                        Is.True);
                    Assert.That(above, Is.Positive, $"epsilon={epsilon}: N+eps は奥（正）のはず");
                }
            }
            {
                //画面端（横に大きくずれた点）でも、判定に使われるのは前方成分だけであることのテスト。
                //放射距離で判定していたらこの点は「遠い」と見なされて残ってしまう。
                const double near = 1.0;
                double3 forward = new double3(0.0, 0.0, 1.0);
                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(
                        new double3(1000.0, 1000.0, 0.5), forward, near, out double signed),
                    Is.True);
                Assert.That(signed, Is.EqualTo(-0.5).Within(1.0e-12));
            }
            {
                //ナノスケールの N でも符号が正しく出ることのテスト。
                foreach (double near in new[] { 1.0, 1.0e-3, 1.0e-6, 1.0e-7, 1.0e-8, 1.0e-9 })
                {
                    double3 forward = new double3(0.0, 0.0, 1.0);
                    Assert.That(
                        LogicalNearClipMath.TryGetSignedNearDistance(
                            new double3(0.0, 0.0, near * 0.5), forward, near, out double below),
                        Is.True);
                    Assert.That(below, Is.Negative, $"N={near}: 半分の距離は手前のはず");

                    Assert.That(
                        LogicalNearClipMath.TryGetSignedNearDistance(
                            new double3(0.0, 0.0, near * 2.0), forward, near, out double above),
                        Is.True);
                    Assert.That(above, Is.Positive, $"N={near}: 倍の距離は奥のはず");
                }
            }
            {
                //N が 0・負・NaN・Infinity のときは失敗することのテスト。
                double3 forward = new double3(0.0, 0.0, 1.0);
                double3 relative = new double3(0.0, 0.0, 1.0);
                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(relative, forward, 0.0, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(relative, forward, -1.0, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(relative, forward, double.NaN, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(
                        relative, forward, double.PositiveInfinity, out _),
                    Is.False);
            }
        }

        [Test]
        public void TryGetPerspectiveCosMinAngle()
        {
            {
                //既知値のテスト。FOV=60, aspect=16:9 の対角半画角の cos。
                //tanV=tan(30°)=0.5773503, tanH=tanV*16/9=1.0264005
                //cos = 1/sqrt(1 + 0.3333333 + 1.0535980) = 0.6472755
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                        VerticalFov, Aspect, out double cosMinAngle),
                    Is.True);
                Assert.That(cosMinAngle, Is.EqualTo(0.64727546).Within(1.0e-7));
            }
            {
                //画角が広いほど四隅は前方から外れる（cos が小さくなる）ことのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(30.0, 1.0, out double narrow),
                    Is.True);
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(120.0, 1.0, out double wide),
                    Is.True);
                Assert.That(wide, Is.LessThan(narrow));
            }
            {
                //アスペクト比が横長になるほど四隅は外れる（cos が小さくなる）ことのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                        VerticalFov, 1.0, out double square),
                    Is.True);
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                        VerticalFov, 2.39, out double wide),
                    Is.True);
                Assert.That(wide, Is.LessThan(square));
            }
            {
                //常に (0,1] に収まることのテスト。
                foreach (double fov in new[] { 1.0, 30.0, 60.0, 90.0, 150.0, 179.0 })
                {
                    Assert.That(
                        LogicalNearClipMath.TryGetPerspectiveCosMinAngle(fov, Aspect, out double cos),
                        Is.True,
                        $"fov={fov}");
                    Assert.That(cos, Is.GreaterThan(0.0).And.LessThanOrEqualTo(1.0), $"fov={fov}");
                }
            }
            {
                //不正入力（0度・180度・負のアスペクト・NaN）が失敗することのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(0.0, Aspect, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(180.0, Aspect, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(VerticalFov, 0.0, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(VerticalFov, -1.0, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetPerspectiveCosMinAngle(double.NaN, Aspect, out _),
                    Is.False);
            }
        }

        [Test]
        public void TryGetOrthographicCosMinAngle()
        {
            {
                //既知値のテスト。N=3, halfH=4, aspect=1 なら halfW=4 で
                //cos = 3/sqrt(9+16+16) = 3/sqrt(41) = 0.468521...
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(
                        3.0, 4.0, 1.0, out double cosMinAngle),
                    Is.True);
                Assert.That(cosMinAngle, Is.EqualTo(3.0 / Math.Sqrt(41.0)).Within(1.0e-12));
            }
            {
                //ビューボリュームが広いほど四隅は外れる（cos が小さくなる）ことのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(1.0, 1.0, 1.0, out double small),
                    Is.True);
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(1.0, 100.0, 1.0, out double large),
                    Is.True);
                Assert.That(large, Is.LessThan(small));
            }
            {
                //ナノスケールの N でも比だけで決まるので破綻しないことのテスト。
                //N と半高を同じ比で縮めれば cos は不変。
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(3.0, 4.0, 1.0, out double meters),
                    Is.True);
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(
                        3.0e-9, 4.0e-9, 1.0, out double nanometers),
                    Is.True);
                Assert.That(nanometers, Is.EqualTo(meters).Within(1.0e-12));
            }
            {
                //不正入力が失敗することのテスト。
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(0.0, 4.0, 1.0, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(3.0, 0.0, 1.0, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(3.0, 4.0, 0.0, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetOrthographicCosMinAngle(
                        double.NaN, 4.0, 1.0, out _),
                    Is.False);
            }
        }

        [Test]
        public void IsExactPlaneRegime()
        {
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out double cosMinAngle),
                Is.True);

            {
                //ThresholdLinearLog で恒等領域が Near 近傍を覆っていれば厳密になることのテスト。
                //renderNear/cos = 0.3/0.647 = 0.464 <= R=10。
                foreach (double logicalNear in NanoScaleNearValues())
                {
                    RadialSettings settings = CreateThresholdSettings(logicalNear);
                    Assert.That(
                        LogicalNearClipMath.IsExactPlaneRegime(in settings, logicalNear, cosMinAngle),
                        Is.True,
                        $"N={logicalNear}: 既定構成は厳密のはず");
                }
            }
            {
                //恒等条件が N に依存しないことのテスト。M·N = renderNear なので、
                //判定に効くのは renderNear/cos と R の比だけで、論理スケールには依らない。
                //（＝ナノへ下げても画面端の扱いは変わらない、という設計上の要点）
                RadialSettings meters = CreateThresholdSettings(1.0);
                RadialSettings nanometers = CreateThresholdSettings(1.0e-9);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in meters, 1.0, cosMinAngle),
                    Is.EqualTo(
                        LogicalNearClipMath.IsExactPlaneRegime(in nanometers, 1.0e-9, cosMinAngle)));
            }
            {
                //線形半径が Near 近傍を覆えないと厳密でなくなることのテスト。
                //renderNear/cos = 0.464 > R=0.1。
                const double logicalNear = 0.3;
                var settings = new RadialSettings(
                    RadialMode.ThresholdLinearLog,
                    RadialSettings.SeamlessRadialScale(0.1),
                    0.1,
                    RenderNear / logicalNear);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in settings, logicalNear, cosMinAngle),
                    Is.False);
            }
            {
                //SmoothLinearLog は原点でも傾きが 1/ln2 で恒等ではないため、常に非厳密。
                const double logicalNear = 0.3;
                var settings = new RadialSettings(
                    RadialMode.SmoothLinearLog, 1.0, LinearRadius, RenderNear / logicalNear);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in settings, logicalNear, cosMinAngle),
                    Is.False);
            }
            {
                //不正入力は厳密扱いしない（fail-open ではなく fail-safe 側）ことのテスト。
                RadialSettings settings = CreateThresholdSettings(1.0);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in settings, 0.0, cosMinAngle), Is.False);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in settings, 1.0, 0.0), Is.False);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in settings, 1.0, 1.5), Is.False);
                Assert.That(
                    LogicalNearClipMath.IsExactPlaneRegime(in settings, double.NaN, cosMinAngle),
                    Is.False);
            }
        }

        [Test]
        public void TryGetSafeRenderNear()
        {
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out double cosMinAngle),
                Is.True);

            {
                //恒等領域では Camera.nearClipPlane と厳密に一致することのテスト。
                //これが「既存の ThresholdLinearLog シーンの見え方が1ビットも動かない」根拠。
                //1e-6 の逃げ幅（SafeRenderNearGuard）ぶんだけ内側になる。
                foreach (double logicalNear in NanoScaleNearValues())
                {
                    RadialSettings settings = CreateThresholdSettings(logicalNear);
                    Assert.That(
                        LogicalNearClipMath.TryGetSafeRenderNear(
                            in settings, logicalNear, cosMinAngle, out double safeRenderNear),
                        Is.True,
                        $"N={logicalNear}");
                    Assert.That(
                        safeRenderNear,
                        Is.EqualTo(RenderNear * LogicalNearClipMath.SafeRenderNearGuard)
                            .Within(RenderNear * 1.0e-9),
                        $"N={logicalNear}: 恒等領域では M·N（= Camera Near）と一致するはず");
                }
            }
            {
                //解析解が視野内の全方向の最小値であることのテスト（＝四隅で最小になる）。
                //これが崩れると画面端で過剰クリップが起きる。
                foreach (RadialSettings settings in NonExactSettings())
                {
                    const double logicalNear = 0.3;
                    Assert.That(
                        LogicalNearClipMath.TryGetSafeRenderNear(
                            in settings, logicalNear, cosMinAngle, out double safeRenderNear),
                        Is.True);

                    const int sampleCount = 256;
                    double minimumSample = double.MaxValue;
                    for (int i = 0; i <= sampleCount; i++)
                    {
                        double cos = 1.0 + ((cosMinAngle - 1.0) * i / sampleCount);
                        Assert.That(
                            settings.TryMapDistance(logicalNear / cos, out double mapped), Is.True);
                        minimumSample = Math.Min(minimumSample, mapped * cos);
                    }

                    Assert.That(
                        safeRenderNear,
                        Is.LessThanOrEqualTo(minimumSample),
                        $"{settings}: 解析解が視野内のどこかの点より大きい＝過剰クリップになる");

                    //保守側へ倒しすぎてもいない（最小値のごく近傍にある）ことも固定する。
                    Assert.That(
                        safeRenderNear,
                        Is.GreaterThan(minimumSample * 0.999),
                        $"{settings}: 保守側へ倒しすぎ。深度精度を無駄に落とす");
                }
            }
            {
                //SmoothLinearLog では安全 near が Camera Near より大きくなることのテスト。
                //原点近傍の傾きが 1/ln2 なので、論理 Near の像は Camera Near より奥にある。
                //＝この構成は変更前まで「設定した Near より手前まで描いていた」。
                const double logicalNear = 0.3;
                var settings = new RadialSettings(
                    RadialMode.SmoothLinearLog, 1.0, LinearRadius, RenderNear / logicalNear);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(
                        in settings, logicalNear, cosMinAngle, out double safeRenderNear),
                    Is.True);
                Assert.That(safeRenderNear, Is.GreaterThan(RenderNear));
            }
            {
                //線形半径が足りない構成では安全 near が Camera Near より小さくなることのテスト
                //（対数域が Near 近傍へ食い込むので、四隅を守るには near を下げる必要がある）。
                const double logicalNear = 0.3;
                var settings = new RadialSettings(
                    RadialMode.ThresholdLinearLog,
                    RadialSettings.SeamlessRadialScale(0.1),
                    0.1,
                    RenderNear / logicalNear);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(
                        in settings, logicalNear, cosMinAngle, out double safeRenderNear),
                    Is.True);
                Assert.That(safeRenderNear, Is.LessThan(RenderNear));
                Assert.That(safeRenderNear, Is.GreaterThan(0.0));
            }
            {
                //FOV と aspect を変えても、安全 near は必ず中央の像 map(N) 以下であることのテスト。
                //map(N) をそのまま使う実装（禁止事項）との差がここに出る。
                const double logicalNear = 0.3;
                var settings = new RadialSettings(
                    RadialMode.SmoothLinearLog, 1.0, LinearRadius, RenderNear / logicalNear);
                Assert.That(settings.TryMapDistance(logicalNear, out double centerMapped), Is.True);
                foreach (double fov in new[] { 20.0, 60.0, 90.0, 140.0 })
                {
                    foreach (double aspect in new[] { 0.5, 1.0, 16.0 / 9.0, 2.39 })
                    {
                        Assert.That(
                            LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                                fov, aspect, out double cos),
                            Is.True);
                        Assert.That(
                            LogicalNearClipMath.TryGetSafeRenderNear(
                                in settings, logicalNear, cos, out double safeRenderNear),
                            Is.True);
                        Assert.That(
                            safeRenderNear,
                            Is.LessThanOrEqualTo(centerMapped),
                            $"fov={fov} aspect={aspect}: 中央の像より大きいと四隅が過剰クリップされる");
                    }
                }
            }
            {
                //線形域・対数域・接続境界のいずれでも有限値を返すことのテスト。
                //R=10（描画単位）に対し M=1 なので、論理 N がそのまま描画距離になる。
                var settings = new RadialSettings(
                    RadialMode.ThresholdLinearLog, SeamlessScale, LinearRadius, 1.0);
                foreach (double logicalNear in new[] { 1.0, LinearRadius * 0.5, LinearRadius, LinearRadius * 2.0, 1.0e6 })
                {
                    Assert.That(
                        LogicalNearClipMath.TryGetSafeRenderNear(
                            in settings, logicalNear, cosMinAngle, out double safeRenderNear),
                        Is.True,
                        $"N={logicalNear}");
                    Assert.That(safeRenderNear, Is.GreaterThan(0.0), $"N={logicalNear}");
                    Assert.That(double.IsFinite(safeRenderNear), Is.True, $"N={logicalNear}");
                }
            }
            {
                //不正入力が失敗することのテスト。
                RadialSettings settings = CreateThresholdSettings(1.0);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(in settings, 0.0, cosMinAngle, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(in settings, -1.0, cosMinAngle, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(in settings, double.NaN, cosMinAngle, out _),
                    Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(in settings, 1.0, 0.0, out _), Is.False);
                Assert.That(
                    LogicalNearClipMath.TryGetSafeRenderNear(in settings, 1.0, 1.5, out _), Is.False);
            }
        }

        [Test]
        public void TryGetCenterUnderClipRatio()
        {
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out double cosMinAngle),
                Is.True);

            {
                //恒等領域では過小クリップが 0 であることのテスト。
                foreach (double logicalNear in NanoScaleNearValues())
                {
                    RadialSettings settings = CreateThresholdSettings(logicalNear);
                    Assert.That(
                        LogicalNearClipMath.TryGetCenterUnderClipRatio(
                            in settings, logicalNear, cosMinAngle, out double ratio),
                        Is.True,
                        $"N={logicalNear}");
                    Assert.That(ratio, Is.EqualTo(0.0), $"N={logicalNear}");
                }
            }
            {
                //非厳密な構成でも過小クリップは小さく、[0,1) に収まることのテスト。
                //「過剰クリップはしないが、中央だけわずかに手前が残る」という仕様の量を固定する。
                foreach (RadialSettings settings in NonExactSettings())
                {
                    Assert.That(
                        LogicalNearClipMath.TryGetCenterUnderClipRatio(
                            in settings, 0.3, cosMinAngle, out double ratio),
                        Is.True,
                        settings.ToString());
                    Assert.That(
                        ratio,
                        Is.GreaterThanOrEqualTo(0.0).And.LessThan(1.0),
                        settings.ToString());
                    Assert.That(
                        ratio,
                        Is.LessThan(0.5),
                        $"{settings}: 過小クリップが 50% を超えるなら安全 near の取り方が誤っている");
                }
            }
        }

        [Test]
        public void ConservativeCullingNear()
        {
            {
                //通常のスケールではそのまま返ることのテスト。
                Assert.That(LogicalNearClipMath.ConservativeCullingNear(0.3), Is.EqualTo(0.3));
                Assert.That(LogicalNearClipMath.ConservativeCullingNear(1.0), Is.EqualTo(1.0));
            }
            {
                //ナノ以下でも「切り上げ」が起きないことのテスト（回帰対象）。
                //変更前は Clamp(near, 1.0e-9, 1.0e9) の下限で 1e-9 へ切り上げられ、
                //1nm 未満を見るときに手前が丸ごとカリングされていた。
                foreach (double logicalNear in new[]
                         {
                             1.0e-9, 1.0e-10, 1.0e-12, 1.0e-20,
                             LogicalPrecisionValidation.Resolution(LogicalPrecision.FractionalBits),
                         })
                {
                    Assert.That(
                        LogicalNearClipMath.ConservativeCullingNear(logicalNear),
                        Is.EqualTo(logicalNear),
                        $"N={logicalNear}: 切り上げてはいけない");
                }
            }
            {
                //丸めは必ず下方向であることのテスト（大きくすると可視物を刈るため）。
                foreach (double logicalNear in new[] { 1.0e-30, 1.0, 1.0e9, 1.0e12, 1.0e30 })
                {
                    Assert.That(
                        LogicalNearClipMath.ConservativeCullingNear(logicalNear),
                        Is.LessThanOrEqualTo(logicalNear),
                        $"N={logicalNear}");
                }
            }
            {
                //不正値はカリングしない側（0）へ倒すことのテスト。
                Assert.That(LogicalNearClipMath.ConservativeCullingNear(0.0), Is.EqualTo(0.0));
                Assert.That(LogicalNearClipMath.ConservativeCullingNear(-1.0), Is.EqualTo(0.0));
                Assert.That(LogicalNearClipMath.ConservativeCullingNear(double.NaN), Is.EqualTo(0.0));
                Assert.That(
                    LogicalNearClipMath.ConservativeCullingNear(double.PositiveInfinity),
                    Is.EqualTo(LogicalNearClipMath.MaximumCullingNear));
            }
        }

        /// <summary>
        /// 巨大な論理原点にカメラと対象があり、相対差だけがナノスケールという状況で、
        /// 論理 Near 判定がナノ精度を失わないことのテストです。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 要点は「どこで float / double へ落とすか」です。論理絶対座標を double にしてから
        /// 引き算すると、1e20 m 級の絶対値では double の分解能（約 1e4 m）に負けてナノ差分が
        /// 完全に消えます。<see cref="LogicalPosition3.TryDifference"/> で<b>固定小数点のまま</b>
        /// 引いてから double 化すれば、相対値は小さいので何も失われません。
        /// </para>
        /// <para>
        /// このテストは、失われる経路と失われない経路の<b>両方</b>を実際に走らせて差を固定します。
        /// 片方だけだと「たまたま通った」のか「経路が正しい」のかが区別できません。
        /// </para>
        /// </remarks>
        [Test]
        public void HugeLogicalOriginWithNanometerRelativeDifference()
        {
            const double hugeOrigin = 1.0e20;
            const double nanometerOffset = 1.0e-9;

            Assert.That(LogicalScalar.TryFromDouble(hugeOrigin, out LogicalScalar huge), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(nanometerOffset, out LogicalScalar nano), Is.True);
            Assert.That(LogicalScalar.TryAdd(huge, nano, out LogicalScalar hugePlusNano), Is.True);

            var cameraPosition = new LogicalPosition3(
                new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, huge));
            var targetPosition = new LogicalPosition3(
                new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, hugePlusNano));

            {
                //禁止されている経路（先に double 化してから引く）ではナノ差分が消えることのテスト。
                //これが「なぜ固定小数点のまま引くのか」の実測での根拠になる。
                double lossyRelative =
                    targetPosition.Value.Z.ToDouble() - cameraPosition.Value.Z.ToDouble();
                Assert.That(
                    lossyRelative,
                    Is.EqualTo(0.0),
                    "1e20 m 級を double で引くと 1nm は消える。ここが 0 でないなら前提が変わっている");
            }
            {
                //正しい経路（固定小数点で相対化してから double 化）ではナノ差分が残ることのテスト。
                Assert.That(
                    LogicalPosition3.TryDifference(
                        targetPosition, cameraPosition, out LogicalVector3 exactRelative),
                    Is.True);
                var relative = new double3(
                    exactRelative.X.ToDouble(),
                    exactRelative.Y.ToDouble(),
                    exactRelative.Z.ToDouble());
                Assert.That(relative.z, Is.EqualTo(nanometerOffset).Within(nanometerOffset * 1.0e-9));

                //その相対値で論理 Near 判定を行うと、N=1nm の前後を正しく分けられる。
                double3 forward = new double3(0.0, 0.0, 1.0);
                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(
                        relative, forward, nanometerOffset * 0.5, out double above),
                    Is.True);
                Assert.That(above, Is.Positive, "1nm 先の点は N=0.5nm より奥のはず");

                Assert.That(
                    LogicalNearClipMath.TryGetSignedNearDistance(
                        relative, forward, nanometerOffset * 2.0, out double below),
                    Is.True);
                Assert.That(below, Is.Negative, "1nm 先の点は N=2nm より手前のはず");
            }
        }

        /// <summary>
        /// Near と Far の関係が逆転している設定でも、Near 側の数学が破綻しないことのテストです。
        /// </summary>
        /// <remarks>
        /// Far &lt;= Near は「描画される論理距離の範囲が空」という設定ミスで、Inspector が警告します
        /// （<c>RadialCameraEditor.WarnIfFarNotBeyondNear</c>）。それでも Near 側の計算が
        /// NaN や Infinity を返すと、投影行列やカリング行列が壊れて Unity のアサートが出続けます。
        /// ここでは「壊れた設定でも有限で保守的な値になる」ことだけを固定します。
        /// </remarks>
        [Test]
        public void InvertedNearAndFar()
        {
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out double cosMinAngle),
                Is.True);

            var settings = new RadialSettings(
                RadialMode.ThresholdLinearLog, SeamlessScale, LinearRadius, 1.0, 0.001);
            const double logicalNear = 100.0;

            Assert.That(
                LogicalNearClipMath.TryGetSafeRenderNear(
                    in settings, logicalNear, cosMinAngle, out double safeRenderNear),
                Is.True);
            Assert.That(double.IsFinite(safeRenderNear), Is.True);
            Assert.That(safeRenderNear, Is.GreaterThan(0.0));

            double cullNear = LogicalNearClipMath.ConservativeCullingNear(logicalNear);
            Assert.That(cullNear, Is.LessThanOrEqualTo(logicalNear));
            Assert.That(double.IsFinite(cullNear), Is.True);
        }

        /// <summary>ナノデモで使う代表的な論理 Near 値です。</summary>
        private static double[] NanoScaleNearValues()
        {
            return new[] { 1.0, 1.0e-3, 1.0e-6, 1.0e-7, 1.0e-8, 1.0e-9 };
        }

        /// <summary>
        /// 既定構成（ThresholdLinearLog・R=10・自動 S）で、指定の論理 Near に対応する設定です。
        /// M は <c>Camera.nearClipPlane / N</c> なので、N を変えると M も一緒に動きます。
        /// </summary>
        private static RadialSettings CreateThresholdSettings(double logicalNear)
        {
            return new RadialSettings(
                RadialMode.ThresholdLinearLog, SeamlessScale, LinearRadius, RenderNear / logicalNear);
        }

        /// <summary>
        /// 恒等領域に収まらない（＝厳密な平面にできない）2種類の設定です。
        /// 原因はそれぞれ「モードが対数のみ」と「線形半径が足りない」で、別経路になります。
        /// </summary>
        private static RadialSettings[] NonExactSettings()
        {
            const double logicalNear = 0.3;
            return new[]
            {
                new RadialSettings(
                    RadialMode.SmoothLinearLog, 1.0, LinearRadius, RenderNear / logicalNear),
                new RadialSettings(
                    RadialMode.ThresholdLinearLog,
                    RadialSettings.SeamlessRadialScale(0.1),
                    0.1,
                    RenderNear / logicalNear),
            };
        }
    }
}
