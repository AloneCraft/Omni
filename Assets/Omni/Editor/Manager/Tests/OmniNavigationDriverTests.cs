using System.Reflection;
using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationDriver"/>の定数速度モード（Hit無し時）の回帰テストです。
    /// </summary>
    /// <remarks>
    /// 「何もない方向へ動かそうとすると速度が張り付く」不具合の再発を、実際のフレーム列を
    /// シミュレートして検証します。<c>TryComputeConstantSpeedTranslation</c>は非公開なので
    /// リフレクションで直接呼びます（<c>SceneViewLogicalRenderContextCacheTests</c>と同じ手法）。
    /// </remarks>
    [TestFixture]
    public sealed class OmniNavigationDriverTests
    {
        private static readonly MethodInfo TryComputeConstantSpeedTranslationMethod =
            typeof(OmniNavigationDriver).GetMethod(
                "TryComputeConstantSpeedTranslation",
                BindingFlags.NonPublic | BindingFlags.Static);

        [Test]
        public void TryComputeConstantSpeedTranslation()
        {
            Assert.That(TryComputeConstantSpeedTranslationMethod, Is.Not.Null);

            {
                //Hit無し・移動実績も無い状態から動かし始めると、目標速度(既定1m/s)へ
                //即座に合わせる（繋げる先が無いため）ことのテスト
                var navigation = new OmniNavigationState();
                navigation.SetCentreHit(false, null, SurfaceHitKind.FrontFace, 0);

                double now = 0.0;
                double speed = SimulateOneFrame(navigation, ref now, 0.1);

                Assert.That(speed, Is.EqualTo(1.0).Within(1e-6));
            }
            {
                //直前の実速度が小さい状態から入ると、rampSeconds(既定2秒)程度で
                //目標速度へ収束すること。収束に本来の設計を大きく超える時間が
                //かかっていた不具合（デルタタイムを累積経過時間ではなく1フレームぶんの
                //dtとして毎回渡していたため、指数関数的な減衰にしかならず、開始値と
                //目標の比が大きいほど際限なく時間がかかっていた）の直接の回帰テスト。
                var navigation = new OmniNavigationState();
                navigation.SetCentreHit(false, null, SurfaceHitKind.FrontFace, 0);
                navigation.SetLastAppliedSpeed(0.01);

                double now = 0.0;
                double speed = SimulateOneFrame(navigation, ref now, 0.1);
                Assert.That(
                    speed, Is.LessThan(0.5),
                    "開始直後はまだ目標へ到達していないはずです。");

                while (now < 2.0)
                {
                    speed = SimulateOneFrame(navigation, ref now, 0.1);
                }

                Assert.That(
                    speed, Is.EqualTo(1.0).Within(0.05),
                    $"経過2秒でrampSeconds(2秒)へ到達しているはずですが、{speed}m/sでした。" +
                    "旧実装のバグが再発すると、ここが1cm/s近辺のまま止まります。");
            }
            {
                //ホイールで目標速度の段を変えると、その時点から新しいランプとして
                //新しい目標へ再び滑らかに近づくことのテスト
                var navigation = new OmniNavigationState();
                navigation.SetCentreHit(false, null, SurfaceHitKind.FrontFace, 0);

                double now = 0.0;
                double speed = SimulateOneFrame(navigation, ref now, 0.1);
                Assert.That(speed, Is.EqualTo(1.0).Within(1e-6));

                //段を1つ進める(既定比率4.0倍)。目標は1.0→4.0になるはず。
                navigation.AdvanceSpeedStep(true, false, 4.0);

                speed = SimulateOneFrame(navigation, ref now, 0.01);
                Assert.That(
                    speed, Is.LessThan(4.0),
                    "段を変えた直後は新しい目標(4m/s)へ向けて加速し始めた直後のはずです。");

                double stepChangedAt = now;
                while (now - stepChangedAt < 2.0)
                {
                    speed = SimulateOneFrame(navigation, ref now, 0.1);
                }

                Assert.That(
                    speed, Is.EqualTo(4.0).Within(0.2),
                    $"段を上げてから2秒後には新しい目標(4m/s)へ到達しているはずですが、" +
                    $"{speed}m/sでした。");
            }
        }

        /// <summary>
        /// 1フレームぶんの<c>TryComputeConstantSpeedTranslation</c>を呼び、
        /// 呼び出し後の<see cref="OmniNavigationState.RampedConstantSpeed"/>を返します。
        /// </summary>
        private static double SimulateOneFrame(
            OmniNavigationState navigation, ref double now, double frameDeltaTime)
        {
            now += frameDeltaTime;
            navigation.AdvanceFrameClock(now, 1.0);

            object[] args = { navigation, double3.zero, null };
            object result = TryComputeConstantSpeedTranslationMethod.Invoke(null, args);

            Assert.That((bool)result, Is.True, "定数速度モードの並進計算が失敗しました。");
            return navigation.RampedConstantSpeed;
        }
    }
}
