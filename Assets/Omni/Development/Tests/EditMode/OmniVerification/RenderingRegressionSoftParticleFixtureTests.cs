using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary><see cref="RenderingRegressionSoftParticleFixture"/> の期待値と読み取りを確かめます。</summary>
    public sealed class RenderingRegressionSoftParticleFixtureTests
    {
        [Test]
        public void ExpectedFade()
        {
            {
                // fixtureの配置（深度差＝薄める距離の半分）では、smoothstepの中点で0.5
                Assert.That(RenderingRegressionSoftParticleFixture.ExpectedFade(
                        RenderingRegressionSoftParticleFixture.ReceiverOffset,
                        RenderingRegressionSoftParticleFixture.FadeDistance),
                    Is.EqualTo(0.5f).Within(1e-6f));
            }
            {
                // 受け面に接していれば0、薄める距離より離れていれば1（saturate）
                Assert.That(RenderingRegressionSoftParticleFixture.ExpectedFade(0f, 1f), Is.EqualTo(0f));
                Assert.That(RenderingRegressionSoftParticleFixture.ExpectedFade(2f, 1f), Is.EqualTo(1f));
            }
            {
                // 薄める距離が正でなければ薄めない
                Assert.That(RenderingRegressionSoftParticleFixture.ExpectedFade(0.5f, 0f), Is.EqualTo(1f));
            }
        }

        [Test]
        public void MeasureFade()
        {
            var black = new Color32(0, 0, 0, 255);
            var receiver = new Color32(0, 0, 255, 255);
            {
                // 粒子の中心（不透明度0.5で受け面に重なる）が最大値になり、縁や受け面だけの画素はそれより小さい
                Color32[] pixels =
                {
                    black, receiver, new Color32(0, 64, 191, 255), new Color32(0, 128, 127, 255), receiver,
                };
                Assert.That(RenderingRegressionSoftParticleFixture.MeasureFade(pixels),
                    Is.EqualTo(128f / 255f).Within(1e-6f));
            }
            {
                // 赤を含む画素（Hubで受け面へ投影されるDecalの模様、線形で255,147,5）は読まない
                Color32[] pixels =
                {
                    receiver, new Color32(0, 128, 127, 255), new Color32(255, 147, 5, 255),
                };
                Assert.That(RenderingRegressionSoftParticleFixture.MeasureFade(pixels),
                    Is.EqualTo(128f / 255f).Within(1e-6f));
            }
            {
                // 粒子が描かれていなければ0
                Assert.That(RenderingRegressionSoftParticleFixture.MeasureFade(
                    new[] { black, receiver, receiver }), Is.EqualTo(0f));
            }
            {
                // 受け面が無い（粒子が背景の上にある）と薄まらず1になり、期待値から外れる
                Assert.That(RenderingRegressionSoftParticleFixture.MeasureFade(
                    new[] { black, new Color32(0, 200, 0, 255) }), Is.EqualTo(1f));
            }
            {
                // 背景だけ、または画素が無ければ0
                Assert.That(RenderingRegressionSoftParticleFixture.MeasureFade(new[] { black }), Is.EqualTo(0f));
                Assert.That(RenderingRegressionSoftParticleFixture.MeasureFade(null), Is.EqualTo(0f));
            }
        }
    }
}
