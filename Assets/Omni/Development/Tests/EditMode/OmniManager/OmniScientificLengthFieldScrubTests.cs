using NUnit.Framework;
using Omni.Editor.Overlay;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>位置・速度欄のラベルドラッグ(スクラブ)の計算規則を固定します。</summary>
    public sealed class OmniScientificLengthFieldScrubTests
    {
        private static Omni.Logical.Scalar S(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }

        private static double D(Omni.Logical.Scalar value)
        {
            Assert.That(value.TryToDouble(out double d), Is.True);
            return d;
        }

        [Test]
        public void Scrub_FromZeroMovesByOneMetreBasis()
        {
            Assert.That(
                OmniScientificLengthField.TryScrub(
                    Omni.Logical.Scalar.Zero, 100.0, 1.0, true, true, out Omni.Logical.Scalar actual),
                Is.True);
            Assert.That(D(actual), Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void Scrub_LargeValueMovesProportionally()
        {
            Assert.That(
                OmniScientificLengthField.TryScrub(
                    S("1000000"), 10.0, 1.0, true, true, out Omni.Logical.Scalar actual),
                Is.True);
            Assert.That(D(actual), Is.EqualTo(1100000.0).Within(1e-3));
        }

        [Test]
        public void Scrub_ModifierMultipliesStep()
        {
            OmniScientificLengthField.TryScrub(
                S("100"), 10.0, 10.0, true, true, out Omni.Logical.Scalar fast);
            OmniScientificLengthField.TryScrub(
                S("100"), 10.0, 0.1, true, true, out Omni.Logical.Scalar fine);
            Assert.That(D(fast), Is.EqualTo(200.0).Within(1e-6));
            Assert.That(D(fine), Is.EqualTo(101.0).Within(1e-6));
        }

        [Test]
        public void Scrub_NegativeIsClampedWhenNotAllowed()
        {
            Assert.That(
                OmniScientificLengthField.TryScrub(
                    S("1"), -500.0, 1.0, false, true, out Omni.Logical.Scalar actual),
                Is.True);
            Assert.That(D(actual), Is.EqualTo(0.0));

            Assert.That(
                OmniScientificLengthField.TryScrub(
                    S("1"), -500.0, 1.0, false, false, out _),
                Is.False, "ゼロ不可の欄は0へ落とさず変更しません。");
        }

        [Test]
        public void Scrub_NegativeStartScalesByMagnitude()
        {
            OmniScientificLengthField.TryScrub(
                S("-1000"), 10.0, 1.0, true, true, out Omni.Logical.Scalar actual);
            Assert.That(D(actual), Is.EqualTo(-900.0).Within(1e-6));
        }
    }
}
