using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Omni.Logical
{
    /// <summary>固定Q95.32の境界と、大きな座標を扱う除算・平方根を検証します。</summary>
    public sealed class FixedPrecisionTests
    {
        [Test]
        public void Storage_Is128BitWith256BitIntermediate()
        {
            Assert.That(Precision.TotalBits, Is.EqualTo(128));
            Assert.That(Precision.FractionalBits, Is.EqualTo(32));
            Assert.That(Precision.IntegerBits, Is.EqualTo(95));
            Assert.That(Precision.RotationFractionalBits, Is.EqualTo(126));
            Assert.That(Marshal.SizeOf<IntRaw>(), Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<WideInt>(), Is.EqualTo(32));
            Assert.That(Marshal.SizeOf<Scalar>(), Is.EqualTo(16));
        }

        [Test]
        public void Divide_LargeEqualOperands_DoesNotRoundReciprocalFirst()
        {
            Assert.That(Scalar.TryParse("1e24", out var large), Is.True);
            Assert.That(Scalar.TryDivide(large, large, out var quotient), Is.True);
            Assert.That(quotient, Is.EqualTo(Scalar.One));
            Assert.That(Scalar.TryReciprocal(Scalar.MinValue, out var reciprocal), Is.True);
            Assert.That(reciprocal, Is.EqualTo(Scalar.Zero));
        }

        [Test]
        public void Divide_HalfUlp_RoundsToEven()
        {
            Assert.That(Scalar.TryParse("2", out var two), Is.True);
            Assert.That(Scalar.TryDivide(Precision.CurrentResolution, two, out var half), Is.True);
            Assert.That(half, Is.EqualTo(Scalar.Zero));
            var threeUlps = new Scalar(new IntRaw(new ulong[] { 3, 0 }));
            Assert.That(Scalar.TryDivide(threeUlps, two, out var rounded), Is.True);
            Assert.That(rounded.Raw.Limb0, Is.EqualTo(2UL));
        }

        [Test]
        public void Sqrt_LargePerfectSquare_RemainsRepresentable()
        {
            Assert.That(Scalar.TryParse("1e24", out var square), Is.True);
            Assert.That(Scalar.TryParse("1e12", out var expected), Is.True);
            Assert.That(Scalar.TrySqrt(square, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(expected));
        }

        [Test]
        public void FloatingInput_RoundsToNearestEvenAtQuantumBoundary()
        {
            double quantum = 1.0 / 4294967296.0;
            Assert.That(Scalar.TryFromDouble(quantum * 0.5, out var half), Is.True);
            Assert.That(half, Is.EqualTo(Scalar.Zero));
            Assert.That(Scalar.TryFromDouble(quantum * 1.5, out var positive), Is.True);
            Assert.That(positive.Raw.Limb0, Is.EqualTo(2UL));
            Assert.That(Scalar.TryFromDouble(-quantum * 1.5, out var negative), Is.True);
            Assert.That(Scalar.TryNegate(positive, out var expected), Is.True);
            Assert.That(negative, Is.EqualTo(expected));
            Assert.That(Scalar.TryFromFloat(float.Epsilon, out var tiny), Is.True);
            Assert.That(tiny, Is.EqualTo(Scalar.Zero));
            Assert.That(Scalar.TryFromFloat(0.1f, out _), Is.True);
            Assert.That(Scalar.TryFromFloat(float.MaxValue, out _), Is.False);
        }

        [Test]
        public void Boundaries_RejectOverflowAndZeroDivisor()
        {
            Assert.That(Scalar.TryParse("1e30", out _), Is.False);
            Assert.That(Scalar.TryAdd(Scalar.MaxValue, Precision.CurrentResolution, out _), Is.False);
            Assert.That(Scalar.TryDivide(Scalar.One, Scalar.Zero, out _), Is.False);
            Assert.That(Scalar.TryParse("0.00000000023283064365386962890625", out var resolution), Is.True);
            Assert.That(resolution, Is.EqualTo(Precision.CurrentResolution));
        }
    }
}
