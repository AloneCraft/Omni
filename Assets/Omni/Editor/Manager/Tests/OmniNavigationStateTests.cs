using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationState"/>のランプ状態（定数速度モードの対数補間用）のテストです。
    /// </summary>
    /// <remarks>
    /// <see cref="OmniNavigationMath.TryResolveRampedSpeed"/>は「ランプ開始からの累積経過時間」を
    /// 受け取る単発の補間関数であり、毎フレームの結果を次フレームの入力へ使い回す再帰関数として
    /// 呼んではいけません（そう呼ぶと開始値と目標の比が大きいほど収束に際限なく時間がかかる不具合
    /// になります。実機で「何もない方向へ動かそうとすると1cm/secに張り付く」として確認済み）。
    /// このテストは、その呼び出しに必要な開始値・経過時間・目標値の一組が正しく保持・初期化される
    /// ことだけを検証します（対数補間そのものの正しさは<see cref="OmniNavigationMathTests"/>が担当）。
    /// </remarks>
    [TestFixture]
    public sealed class OmniNavigationStateTests
    {
        [Test]
        public void SetRampState()
        {
            var state = new OmniNavigationState();
            {
                //既定ではランプ状態が全て未初期化(0)であることのテスト
                Assert.That(state.RampStartSpeed, Is.EqualTo(0.0));
                Assert.That(state.RampElapsedSeconds, Is.EqualTo(0.0));
                Assert.That(state.RampTargetSpeed, Is.EqualTo(0.0));
            }
            {
                //有限かつ正の値をまとめて保持することのテスト
                state.SetRampState(0.01, 1.5, 1.0);

                Assert.That(state.RampStartSpeed, Is.EqualTo(0.01).Within(1e-9));
                Assert.That(state.RampElapsedSeconds, Is.EqualTo(1.5).Within(1e-9));
                Assert.That(state.RampTargetSpeed, Is.EqualTo(1.0).Within(1e-9));
            }
            {
                //経過時間0は許容する（ランプ開始直後）ことのテスト
                state.SetRampState(0.5, 0.0, 2.0);

                Assert.That(state.RampElapsedSeconds, Is.EqualTo(0.0));
            }
            {
                //非有限・非正の入力は0へ丸めることのテスト
                //（開始値・目標値は速度なので0以下を許容しない。経過時間は0以上のみ許容する）
                state.SetRampState(0.01, 1.5, 1.0);
                state.SetRampState(double.NaN, double.NaN, double.NaN);

                Assert.That(state.RampStartSpeed, Is.EqualTo(0.0));
                Assert.That(state.RampElapsedSeconds, Is.EqualTo(0.0));
                Assert.That(state.RampTargetSpeed, Is.EqualTo(0.0));

                state.SetRampState(0.01, 1.5, 1.0);
                state.SetRampState(-1.0, -1.0, -1.0);

                Assert.That(state.RampStartSpeed, Is.EqualTo(0.0));
                Assert.That(state.RampElapsedSeconds, Is.EqualTo(0.0));
                Assert.That(state.RampTargetSpeed, Is.EqualTo(0.0));
            }
            {
                //Resetでランプ状態が初期化されることのテスト
                state.SetRampState(0.01, 1.5, 1.0);
                state.Reset(OmniNavigationState.FallbackDefaultScale);

                Assert.That(state.RampStartSpeed, Is.EqualTo(0.0));
                Assert.That(state.RampElapsedSeconds, Is.EqualTo(0.0));
                Assert.That(state.RampTargetSpeed, Is.EqualTo(0.0));
            }
            {
                //EndFlyでランプ状態が初期化されることのテスト
                state.SetRampState(0.01, 1.5, 1.0);
                state.EndFly();

                Assert.That(state.RampStartSpeed, Is.EqualTo(0.0));
                Assert.That(state.RampElapsedSeconds, Is.EqualTo(0.0));
                Assert.That(state.RampTargetSpeed, Is.EqualTo(0.0));
            }
        }
    }
}
