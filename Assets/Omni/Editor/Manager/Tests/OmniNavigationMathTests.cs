using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationMath"/>の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniNavigationMathTests
    {
        [Test]
        public void ResolveSpeedMultiplier()
        {
            {
                //既定比率でstep=0が1倍になることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(0, 2.0);

                Assert.That(result, Is.EqualTo(1.0).Within(1e-12));
            }
            {
                //正のstepで加速側になることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(3, 2.0);

                Assert.That(result, Is.EqualTo(8.0).Within(1e-9));
            }
            {
                //負のstepで減速側になることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(-2, 2.0);

                Assert.That(result, Is.EqualTo(0.25).Within(1e-12));
            }
            {
                //比率が不正(<=0)なら既定比率へフォールバックすることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(1, -1.0);

                Assert.That(
                    result, Is.EqualTo(OmniNavigationMath.DefaultSpeedStepRatio).Within(1e-12));
            }
            {
                //比率が1なら既定比率へフォールバックすることのテスト（1だと倍率が常に1で段の意味が消える）
                double result = OmniNavigationMath.ResolveSpeedMultiplier(2, 1.0);

                Assert.That(
                    result,
                    Is.EqualTo(OmniNavigationMath.DefaultSpeedStepRatio * OmniNavigationMath.DefaultSpeedStepRatio)
                        .Within(1e-9));
            }
        }

        [Test]
        public void AdvanceSpeedStep()
        {
            {
                //fasterで1段進むことのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(0, true, false, 2.0);

                Assert.That(result, Is.EqualTo(1));
            }
            {
                //slowerで1段戻ることのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(0, false, true, 2.0);

                Assert.That(result, Is.EqualTo(-1));
            }
            {
                //fasterとslowerが同時のときは据え置くことのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(5, true, true, 2.0);

                Assert.That(result, Is.EqualTo(5));
            }
            {
                //どちらも偽のときは据え置くことのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(5, false, false, 2.0);

                Assert.That(result, Is.EqualTo(5));
            }
        }

        [Test]
        public void ResolveScrollSteps()
        {
            {
                //閾値未満は0段で、蓄積値がそのまま残ることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(0.5, 1.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(0));
                Assert.That(remaining, Is.EqualTo(0.5));
            }
            {
                //閾値を跨いだ分だけ正の段数が進むことのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(2.5, 1.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(2));
                Assert.That(remaining, Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //逆方向は負の段数になることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(-2.5, 1.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(-2));
                Assert.That(remaining, Is.EqualTo(-0.5).Within(1e-9));
            }
            {
                //maxStepsPerEventで頭打ちになり、端数を捨てることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(100.0, 1.0, 3, out double remaining);

                Assert.That(steps, Is.EqualTo(3));
                Assert.That(remaining, Is.EqualTo(0.0));
            }
            {
                //しきい値が不正(<=0)なら0段のままであることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(10.0, 0.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(0));
                Assert.That(remaining, Is.EqualTo(10.0));
            }
        }

        [Test]
        public void ResolveDeltaTime()
        {
            {
                //通常のフレーム間隔をそのまま返すことのテスト
                double result = OmniNavigationMath.ResolveDeltaTime(10.5, 10.483, 0.25);

                Assert.That(result, Is.EqualTo(0.017).Within(1e-9));
            }
            {
                //経過が負またはゼロなら0を返すことのテスト
                double result = OmniNavigationMath.ResolveDeltaTime(10.0, 10.0, 0.25);

                Assert.That(result, Is.EqualTo(0.0));
            }
            {
                //Domain Reload明け等で経過が上限を超えたら上限へ丸めることのテスト
                double result = OmniNavigationMath.ResolveDeltaTime(100.0, 10.0, 0.25);

                Assert.That(result, Is.EqualTo(0.25));
            }
        }

        [Test]
        public void TryResolveApproachDistance()
        {
            {
                //1ノッチで残り距離が30%縮む（ApproachStepRatio=1/0.7相当）ことのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 1, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.EqualTo(70.0).Within(1e-9));
            }
            {
                //30%×48ノッチで2.5e7m規模から1m未満まで踏破できることのテスト
                //（本仕様の数値的根拠そのもの。旧仕様の「23,000年かかる」問題の解決を示す）
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    2.5e7, 48, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.LessThan(1.0));
            }
            {
                //離れる方向(steps<0)が寄る方向の逆写像になることのテスト
                bool approachOk = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 5, 1.0 / 0.7, 1e-6, out double approached);
                bool recedeOk = OmniNavigationMath.TryResolveApproachDistance(
                    approached, -5, 1.0 / 0.7, 1e-6, out double receded);

                Assert.That(approachOk, Is.True);
                Assert.That(recedeOk, Is.True);
                Assert.That(receded, Is.EqualTo(100.0).Within(1e-6));
            }
            {
                //離れる方向は上限なく距離が伸びることのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    1.0, -50, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.GreaterThan(1.0e6));
            }
            {
                //残り距離が0または負でも、下限へ丸められ符号が破綻しないことのテスト
                //（下限に達している状態でさらに寄ろうとしても、結果は下限未満にはならない）
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    -5.0, 1, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.EqualTo(1e-6).Within(1e-12));
            }
            {
                //比率が不正(<=0または1)なら失敗することのテスト
                bool ok1 = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 1, 0.0, 1e-6, out double _);
                bool ok2 = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 1, 1.0, 1e-6, out double _);

                Assert.That(ok1, Is.False);
                Assert.That(ok2, Is.False);
            }
            {
                //非有限な入力では失敗することのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    double.NaN, 1, 1.0 / 0.7, 1e-6, out double _);

                Assert.That(ok, Is.False);
            }
        }
    }
}
