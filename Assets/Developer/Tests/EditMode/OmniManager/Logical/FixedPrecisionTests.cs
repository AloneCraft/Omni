using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Omni.Logical
{
    /// <summary>固定Q95.96（192ビット）の境界と、大きな座標を扱う除算・平方根を検証します。回転の成分は128ビット（Q1.126）のままです。</summary>
    public sealed class FixedPrecisionTests
    {
        [Test]
        public void Storage_Is192BitWith384BitIntermediate()
        {
            Assert.That(Precision.TotalBits, Is.EqualTo(192));
            Assert.That(Precision.FractionalBits, Is.EqualTo(96));
            Assert.That(Precision.IntegerBits, Is.EqualTo(95));
            Assert.That(Precision.LimbCount, Is.EqualTo(3));
            Assert.That(Precision.RotationFractionalBits, Is.EqualTo(126));
            Assert.That(Marshal.SizeOf<IntRaw>(), Is.EqualTo(24));
            Assert.That(Marshal.SizeOf<WideInt>(), Is.EqualTo(48));
            Assert.That(Marshal.SizeOf<Scalar>(), Is.EqualTo(24));
            Assert.That(Marshal.SizeOf<IntRaw128>(), Is.EqualTo(16));
            Assert.That(Marshal.SizeOf<WideInt256>(), Is.EqualTo(32));
            Assert.That(Marshal.SizeOf<RotationScalar>(), Is.EqualTo(16));
        }

        [Test]
        public void Divide_LargeEqualOperands_DoesNotRoundReciprocalFirst()
        {
            Assert.That(Scalar.TryParse("1e24", out var large), Is.True);
            Assert.That(Scalar.TryDivide(large, large, out var quotient), Is.True);
            Assert.That(quotient, Is.EqualTo(Scalar.One));
            // 最小値 −2^95 の逆数 −2^-95 は、Q95.96 ではちょうど2量子で表せます（Q95.32では0へ丸まっていた）。
            Assert.That(Scalar.TryReciprocal(Scalar.MinValue, out var reciprocal), Is.True);
            Assert.That(Scalar.TryNegate(new Scalar(new IntRaw(2UL, 0UL)), out var minusTwoQuanta), Is.True);
            Assert.That(reciprocal, Is.EqualTo(minusTwoQuanta));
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
        public void Divide_EstimateClampedWithLargeRemainder_DoesNotUnderestimateTheQuotientWord()
        {
            // 推定商が 2^32 以上でクランプされた直後は、推定余りが 2^32 以上になり得る。そのとき補正の比較（余り << 32）が
            // 64 ビットで溢れ、推定商を1つ余計に減らして、商が約 2^-64 小さくなっていた（VirtualGeometry の報告）。
            var dividend = BigInteger.Parse("22766045805726834331774088019");
            var divisor = BigInteger.Parse("75886816336951627176545601601");
            Assert.That(Scalar.TryDivide(ScalarFromRaw(dividend), ScalarFromRaw(divisor), out var quotient), Is.True);
            Assert.That(RawOf(quotient), Is.EqualTo(ReferenceDivide(dividend, divisor)));
            Assert.That(RawOf(quotient), Is.EqualTo(BigInteger.Parse("23768449698752597850893971454")));
        }

        [Test]
        public void Divide_RandomOperands_MatchBigIntegerReference()
        {
            var random = new System.Random(20261011);
            for (int i = 0; i < 20000; i++)
            {
                BigInteger dividend = RandomRaw(random, 1 + random.Next(150));
                BigInteger divisor = RandomRaw(random, 1 + random.Next(150));
                if (dividend.IsZero || divisor.IsZero)
                {
                    continue;
                }

                BigInteger expected = ReferenceDivide(dividend, divisor);
                if (expected >= (BigInteger.One << 191))
                {
                    continue;
                }

                Assert.That(Scalar.TryDivide(ScalarFromRaw(dividend), ScalarFromRaw(divisor), out var quotient), Is.True);
                Assert.That(RawOf(quotient), Is.EqualTo(expected), $"{dividend} / {divisor}");
            }
        }

        private static BigInteger RandomRaw(System.Random random, int bits)
        {
            var bytes = new byte[(bits + 7) / 8 + 1];
            random.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;
            return (new BigInteger(bytes) & ((BigInteger.One << bits) - 1)) | (BigInteger.One << (bits - 1));
        }

        private static BigInteger ReferenceDivide(BigInteger dividend, BigInteger divisor)
        {
            // floor(a * 2^96 / b) を、最近接偶数へ丸める。
            BigInteger numerator = dividend << Precision.FractionalBits;
            BigInteger quotient = BigInteger.DivRem(numerator, divisor, out BigInteger remainder);
            int comparison = (remainder << 1).CompareTo(divisor);
            if (comparison > 0 || (comparison == 0 && !quotient.IsEven))
            {
                quotient += 1;
            }

            return quotient;
        }

        private static Scalar ScalarFromRaw(BigInteger raw)
        {
            return new Scalar(new IntRaw(
                (ulong)(raw & ulong.MaxValue),
                (ulong)((raw >> 64) & ulong.MaxValue),
                (ulong)((raw >> 128) & ulong.MaxValue)));
        }

        private static BigInteger RawOf(Scalar value)
        {
            return ((BigInteger)value.Raw.Limb2 << 128) | ((BigInteger)value.Raw.Limb1 << 64) | value.Raw.Limb0;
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
            double quantum = System.Math.Pow(2.0, -Precision.FractionalBits);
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
            Assert.That(Scalar.TryParse("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625", out var resolution), Is.True);
            Assert.That(resolution, Is.EqualTo(Precision.CurrentResolution));
        }
    }
}
