using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 何も選んでいないときの飛行(Unity 標準の速度)が、近くの物までの距離に比べて小さすぎるかの判定です。
    /// 2026-11-24、CosmicHierarchy で座標が 10¹⁴ m の桁なのに飛行速度が 16 m/s で、WASD で座標が動かなかった。
    /// </summary>
    public sealed class OmniSlowFlightHintTests
    {
        private static Omni.Logical.Scalar Value(double value)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(value, out Omni.Logical.Scalar scalar), Is.True);
            return scalar;
        }

        [Test]
        public void ACosmicDistanceAtUnitySpeedIsTooSlow()
        {
            // CosmicHierarchy: 近い物まで 1.8E+14 m、飛行速度 16.4 m/s。
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Value(16.4), Value(1.8e14), OmniFreeFlightDriver.SlowFlightHintSeconds), Is.True);
            // 銀河の大きさ(10²³ m)でも溢れない。
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Value(16.4), Value(1.0e23), OmniFreeFlightDriver.SlowFlightHintSeconds), Is.True);
        }

        [Test]
        public void OrdinarySceneDistancesDoNotShowTheHint()
        {
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Value(16.4), Value(100.0), OmniFreeFlightDriver.SlowFlightHintSeconds), Is.False);
            // 1 時間かかる距離の手前(16.4 m/s × 3600 s = 59 km)。
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Value(16.4), Value(5.0e4), OmniFreeFlightDriver.SlowFlightHintSeconds), Is.False);
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Value(16.4), Value(6.0e4), OmniFreeFlightDriver.SlowFlightHintSeconds), Is.True);
        }

        [Test]
        public void AZeroSpeedOrDistanceNeverShowsTheHint()
        {
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Omni.Logical.Scalar.Zero, Value(1.0e14), OmniFreeFlightDriver.SlowFlightHintSeconds), Is.False,
                "a zero speed means flight is off, not slow");
            Assert.That(OmniFreeFlightDriver.IsFlightTooSlowToReach(
                Value(16.4), Omni.Logical.Scalar.Zero, OmniFreeFlightDriver.SlowFlightHintSeconds), Is.False);
        }
    }
}
