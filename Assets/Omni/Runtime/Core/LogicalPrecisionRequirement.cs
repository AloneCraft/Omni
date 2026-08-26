using System;
using System.Globalization;
using System.Numerics;

namespace Omni.Core
{
    /// <summary>
    /// 正の10進値を「整数mantissa × 10^decimalExponent」で保持します。
    /// </summary>
    /// <remarks>
    /// Project Settings の距離・分解能はdoubleへ変換せず、この型の整数比として評価します。
    /// そのためdoubleの指数範囲外でも、必要bit数と表示用の科学表記を失いません。
    /// </remarks>
    public readonly struct DecimalMagnitude : IEquatable<DecimalMagnitude>
    {
        /// <summary>正の10進mantissaです。</summary>
        public BigInteger Mantissa { get; }

        /// <summary>10を底とする指数です。</summary>
        public int DecimalExponent { get; }

        /// <summary>正の有効値ならtrueです。</summary>
        public bool IsPositive => Mantissa.Sign > 0;

        /// <summary>正の10進mantissaと指数から値を構築します。</summary>
        public DecimalMagnitude(BigInteger mantissa, int decimalExponent)
        {
            if (mantissa.Sign <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mantissa), "Decimal magnitude mantissa must be positive.");
            }

            // 同じ値を常に同じ組へ正規化し、ランドマーク比較と表示を決定的にします。
            while (decimalExponent < int.MaxValue && mantissa % 10 == 0)
            {
                mantissa /= 10;
                decimalExponent++;
            }

            Mantissa = mantissa;
            DecimalExponent = decimalExponent;
        }

        /// <summary>指定した有効数字へ最近接偶数丸めした科学表記を返します。</summary>
        public string ToScientificString(int significantDigits)
        {
            if (significantDigits < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(significantDigits));
            }

            if (!IsPositive)
            {
                return "0";
            }

            string digits = Mantissa.ToString(CultureInfo.InvariantCulture);
            long scientificExponent = (long)DecimalExponent + digits.Length - 1L;
            BigInteger rounded = Mantissa;
            if (digits.Length > significantDigits)
            {
                BigInteger divisor = BigInteger.Pow(10, digits.Length - significantDigits);
                rounded = BigInteger.DivRem(Mantissa, divisor, out BigInteger remainder);
                int midpointComparison = (remainder << 1).CompareTo(divisor);
                if (midpointComparison > 0 ||
                    (midpointComparison == 0 && !rounded.IsEven))
                {
                    rounded += BigInteger.One;
                }

                if (rounded.ToString(CultureInfo.InvariantCulture).Length > significantDigits)
                {
                    rounded /= 10;
                    scientificExponent++;
                }
            }

            string significantText = rounded.ToString(CultureInfo.InvariantCulture);
            string fraction = significantText.Length > 1
                ? significantText.Substring(1).TrimEnd('0')
                : string.Empty;
            string mantissaText = fraction.Length > 0
                ? significantText[0] + "." + fraction
                : significantText[0].ToString();
            return mantissaText + "e" +
                scientificExponent.ToString(CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public bool Equals(DecimalMagnitude other)
        {
            return Mantissa.Equals(other.Mantissa) &&
                DecimalExponent == other.DecimalExponent;
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is DecimalMagnitude other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return HashCode.Combine(Mantissa, DecimalExponent);
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            if (!IsPositive)
            {
                return "0";
            }

            string digits = Mantissa.ToString(CultureInfo.InvariantCulture);
            long scientificExponent = (long)DecimalExponent + digits.Length - 1L;
            string fraction = digits.Length > 1 ? digits.Substring(1) : string.Empty;
            string mantissaText = fraction.Length > 0
                ? digits[0] + "." + fraction
                : digits[0].ToString();
            return mantissaText + "e" +
                scientificExponent.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>2の整数冪を10進mantissaと指数へ厳密変換します。</summary>
        internal static DecimalMagnitude FromPowerOfTwo(int binaryExponent)
        {
            if (binaryExponent >= 0)
            {
                return new DecimalMagnitude(BigInteger.One << binaryExponent, 0);
            }

            if (binaryExponent == int.MinValue)
            {
                throw new ArgumentOutOfRangeException(nameof(binaryExponent));
            }

            int denominatorPower = -binaryExponent;
            // 2^-n = 5^n × 10^-n。除算や浮動小数点を経由しない有限10進表現です。
            return new DecimalMagnitude(
                BigInteger.Pow(5, denominatorPower), binaryExponent);
        }
    }

    /// <summary>
    /// 「扱いたい最大距離」と「欲しい最小分解能」から、必要なビットの配分を導出します。
    /// </summary>
    public static class LogicalPrecisionRequirement
    {
        /// <summary>観測可能な宇宙の直径（8.8e26 m）。</summary>
        public static readonly DecimalMagnitude ObservableUniverseDiameter =
            new DecimalMagnitude(new BigInteger(88), 25);

        /// <summary>プランク長（1.616255e-35 m）。</summary>
        public static readonly DecimalMagnitude PlanckLength =
            new DecimalMagnitude(new BigInteger(1_616_255), -41);

        /// <summary>maxDistanceを表現できる最小の整数部ビット数です。</summary>
        public static int RequiredIntegerBits(DecimalMagnitude maxDistance)
        {
            if (!maxDistance.IsPositive)
            {
                return 0;
            }

            ToPositiveRational(maxDistance, out BigInteger numerator, out BigInteger denominator);
            int floor = FloorLog2(numerator, denominator, out bool isPowerOfTwo);
            long ceiling = isPowerOfTwo ? floor : (long)floor + 1L;
            return ClampRequiredBits(ceiling);
        }

        /// <summary>minResolution以下の刻みを得る最小の小数部ビット数です。</summary>
        public static int RequiredFractionalBits(DecimalMagnitude minResolution)
        {
            if (!minResolution.IsPositive)
            {
                return 0;
            }

            ToPositiveRational(minResolution, out BigInteger numerator, out BigInteger denominator);
            int floor = FloorLog2(numerator, denominator, out _);
            return ClampRequiredBits(-(long)floor);
        }

        private static void ToPositiveRational(
            DecimalMagnitude value,
            out BigInteger numerator,
            out BigInteger denominator)
        {
            numerator = value.Mantissa;
            denominator = BigInteger.One;
            if (value.DecimalExponent >= 0)
            {
                numerator *= BigInteger.Pow(10, value.DecimalExponent);
                return;
            }

            if (value.DecimalExponent == int.MinValue)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            denominator = BigInteger.Pow(10, -value.DecimalExponent);
        }

        /// <summary>正の整数比numerator/denominatorのfloor(log2)を厳密に返します。</summary>
        private static int FloorLog2(
            BigInteger numerator,
            BigInteger denominator,
            out bool isPowerOfTwo)
        {
            int candidate = BitLength(numerator) - BitLength(denominator);
            int comparison = CompareRatioToPowerOfTwo(
                numerator, denominator, candidate);
            if (comparison < 0)
            {
                candidate--;
                comparison = CompareRatioToPowerOfTwo(
                    numerator, denominator, candidate);
            }

            isPowerOfTwo = comparison == 0;
            return candidate;
        }

        private static int CompareRatioToPowerOfTwo(
            BigInteger numerator,
            BigInteger denominator,
            int binaryExponent)
        {
            return binaryExponent >= 0
                ? numerator.CompareTo(denominator << binaryExponent)
                : (numerator << -binaryExponent).CompareTo(denominator);
        }

        private static int BitLength(BigInteger value)
        {
            byte[] bytes = value.ToByteArray();
            int lastIndex = bytes.Length - 1;
            while (lastIndex > 0 && bytes[lastIndex] == 0)
            {
                lastIndex--;
            }

            int highByteBits = 0;
            byte highByte = bytes[lastIndex];
            while (highByte != 0)
            {
                highByteBits++;
                highByte >>= 1;
            }

            return (lastIndex * 8) + highByteBits;
        }

        private static int ClampRequiredBits(long value)
        {
            if (value <= 0L)
            {
                return 0;
            }

            return value >= int.MaxValue ? int.MaxValue : (int)value;
        }
    }
}
