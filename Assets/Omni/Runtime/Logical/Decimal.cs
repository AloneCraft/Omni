using System;
using System.Globalization;
using System.Text;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Core", sourceAssembly: null, sourceClassName: "LogicalDecimal")]
    /// <summary>
    /// Logical固定小数点とカルチャ非依存10進文字列の変換です。
    /// 数字列を直接処理し、可変長整数や浮動小数点を使用しません。
    /// </summary>
    internal static class Decimal
    {
        private const int RawWordCount = Omni.Logical.Precision.TotalBits / 32;
        private const int WorkingWordCount = RawWordCount + 2;
        private const int MaximumInputCharacters = 4096;
        private const int MaximumFractionDigits = 4288;

        internal static bool TryParse(string text, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (!TryParseRaw(text, Omni.Logical.Scalar.FractionalBits, out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        /// <summary>
        /// 任意の小数部ビット数を持つ固定小数点（<see cref="Omni.Logical.Precision.TotalBits"/>ビット）の生値へ、10進文字列を直接変換します。
        /// 浮動小数点を経由せず、最近接偶数で丸めます。
        /// </summary>
        internal static bool TryParseRaw(
            string text,
            int fractionalBits,
            out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            if (fractionalBits < 0 || fractionalBits > Omni.Logical.Precision.TotalBits - 1)
            {
                return false;
            }

            if (string.IsNullOrEmpty(text) || text.Length > MaximumInputCharacters)
            {
                return false;
            }

            int start = 0;
            int end = text.Length;
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            if (start == end)
            {
                return false;
            }

            bool negative = false;
            if (text[start] == '+' || text[start] == '-')
            {
                negative = text[start] == '-';
                start++;
                if (start == end)
                {
                    return false;
                }
            }

            Span<byte> digits = stackalloc byte[MaximumInputCharacters];
            int digitCount = 0;
            int integerDigitCount = 0;
            bool sawDigit = false;
            bool sawPoint = false;
            int index = start;
            while (index < end)
            {
                char character = text[index];
                if (character >= '0' && character <= '9')
                {
                    sawDigit = true;
                    digits[digitCount++] = (byte)(character - '0');
                    if (!sawPoint) integerDigitCount++;
                    index++;
                    continue;
                }

                if (character == '.' && !sawPoint)
                {
                    sawPoint = true;
                    index++;
                    continue;
                }

                break;
            }

            if (!sawDigit)
            {
                return false;
            }

            long decimalExponent = 0;
            if (index < end && (text[index] == 'e' || text[index] == 'E'))
            {
                index++;
                bool exponentNegative = false;
                if (index < end && (text[index] == '+' || text[index] == '-'))
                {
                    exponentNegative = text[index] == '-';
                    index++;
                }

                int exponentStart = index;
                long magnitude = 0;
                while (index < end && text[index] >= '0' && text[index] <= '9')
                {
                    int digit = text[index] - '0';
                    magnitude = magnitude <= (long.MaxValue - digit) / 10
                        ? magnitude * 10 + digit
                        : long.MaxValue;
                    index++;
                }

                if (index == exponentStart)
                {
                    return false;
                }

                decimalExponent = exponentNegative ? -magnitude : magnitude;
            }

            if (index != end)
            {
                return false;
            }

            int firstNonZero = 0;
            while (firstNonZero < digitCount && digits[firstNonZero] == 0)
            {
                firstNonZero++;
            }

            if (firstNonZero == digitCount)
            {
                return true;
            }

            long decimalPoint;
            if (decimalExponent > long.MaxValue - integerDigitCount)
            {
                decimalPoint = long.MaxValue;
            }
            else if (decimalExponent < long.MinValue + integerDigitCount)
            {
                decimalPoint = long.MinValue;
            }
            else
            {
                decimalPoint = integerDigitCount + decimalExponent;
            }

            int maximumIntegerDigits =
                ((Omni.Logical.Precision.TotalBits - fractionalBits) * 30103) / 100000 + 3;
            if (decimalPoint > maximumIntegerDigits)
            {
                return false;
            }

            int maximumLeadingFractionZeros =
                (fractionalBits * 30103) / 100000 + 3;
            if (decimalPoint < -maximumLeadingFractionZeros)
            {
                return true;
            }

            Span<uint> integer = stackalloc uint[WorkingWordCount];
            int integerLength = 0;
            if (decimalPoint > 0)
            {
                int sourceIntegerDigits = (int)System.Math.Min(decimalPoint, digitCount);
                for (int i = 0; i < sourceIntegerDigits; i++)
                {
                    if (!MultiplyAddSmall(integer, ref integerLength, 10U, digits[i]))
                    {
                        return false;
                    }
                }

                for (long i = sourceIntegerDigits; i < decimalPoint; i++)
                {
                    if (!MultiplyAddSmall(integer, ref integerLength, 10U, 0U))
                    {
                        return false;
                    }
                }
            }

            Span<uint> raw = stackalloc uint[WorkingWordCount];
            int rawLength = ShiftLeft(
                integer,
                integerLength,
                fractionalBits,
                raw);
            if (rawLength < 0)
            {
                return false;
            }

            Span<byte> fraction = stackalloc byte[MaximumFractionDigits];
            int fractionLength = 0;
            if (decimalPoint < 0)
            {
                int leadingZeros = (int)(-decimalPoint);
                for (int i = 0; i < leadingZeros; i++) fraction[fractionLength++] = 0;
                for (int i = 0; i < digitCount; i++) fraction[fractionLength++] = digits[i];
            }
            else if (decimalPoint < digitCount)
            {
                for (int i = (int)decimalPoint; i < digitCount; i++)
                    fraction[fractionLength++] = digits[i];
            }

            for (int bit = fractionalBits - 1; bit >= 0; bit--)
            {
                if (DoubleDecimalFraction(fraction, fractionLength) != 0)
                {
                    raw[bit / 32] |= 1U << (bit & 31);
                    rawLength = System.Math.Max(rawLength, bit / 32 + 1);
                }
            }

            bool roundBit = DoubleDecimalFraction(fraction, fractionLength) != 0;
            bool sticky = false;
            for (int i = 0; i < fractionLength; i++)
            {
                if (fraction[i] != 0)
                {
                    sticky = true;
                    break;
                }
            }

            if (roundBit && (sticky || (raw[0] & 1U) != 0U))
            {
                if (!Increment(raw, ref rawLength))
                {
                    return false;
                }
            }

            return TryCreateRaw(raw, rawLength, negative, out result);
        }

        internal static string FormatInvariant(
            in Omni.Logical.IntRaw rawValue,
            int fractionalBits)
        {
            bool negative = rawValue.IsNegative;
            Span<uint> magnitude = stackalloc uint[WorkingWordCount];
            int magnitudeLength = CopyMagnitude(rawValue, magnitude);

            Span<uint> integer = stackalloc uint[RawWordCount];
            int integerLength = ShiftRight(
                magnitude,
                magnitudeLength,
                fractionalBits,
                integer);

            Span<uint> chunks = stackalloc uint[64];
            int chunkCount = 0;
            while (integerLength != 0)
            {
                chunks[chunkCount++] = DivideByUInt(integer, ref integerLength, 1_000_000_000U);
            }

            var builder = new StringBuilder(
                (negative ? 1 : 0) + System.Math.Max(1, chunkCount * 9) + fractionalBits + 1);
            if (negative && magnitudeLength != 0) builder.Append('-');
            if (chunkCount == 0)
            {
                builder.Append('0');
            }
            else
            {
                builder.Append(chunks[chunkCount - 1].ToString(CultureInfo.InvariantCulture));
                for (int i = chunkCount - 2; i >= 0; i--)
                    builder.Append(chunks[i].ToString("D9", CultureInfo.InvariantCulture));
            }

            ClearAboveBit(magnitude, fractionalBits);
            int remainderLength = Trim(magnitude, magnitudeLength);
            if (remainderLength == 0)
            {
                return builder.ToString();
            }

            builder.Append('.');
            while (remainderLength != 0)
            {
                MultiplyAddSmall(magnitude, ref remainderLength, 10U, 0U);
                uint digit = GetShiftedLow(magnitude, remainderLength, fractionalBits);
                builder.Append((char)('0' + digit));
                ClearAboveBit(magnitude, fractionalBits);
                remainderLength = Trim(magnitude, remainderLength);
            }

            return builder.ToString();
        }
        private static int DoubleDecimalFraction(Span<byte> digits, int length)
        {
            int carry = 0;
            for (int i = length - 1; i >= 0; i--)
            {
                int value = digits[i] * 2 + carry;
                digits[i] = (byte)(value % 10);
                carry = value / 10;
            }

            return carry;
        }

        private static bool MultiplyAddSmall(
            Span<uint> value,
            ref int length,
            uint multiplier,
            uint addend)
        {
            ulong carry = addend;
            for (int i = 0; i < length; i++)
            {
                ulong product = (ulong)value[i] * multiplier + carry;
                value[i] = (uint)product;
                carry = product >> 32;
            }

            while (carry != 0)
            {
                if (length >= value.Length)
                {
                    return false;
                }

                value[length++] = (uint)carry;
                carry >>= 32;
            }

            return true;
        }

        private static uint DivideByUInt(
            Span<uint> value,
            ref int length,
            uint divisor)
        {
            ulong remainder = 0;
            for (int i = length - 1; i >= 0; i--)
            {
                ulong current = (remainder << 32) | value[i];
                value[i] = (uint)(current / divisor);
                remainder = current % divisor;
            }

            length = Trim(value, length);
            return (uint)remainder;
        }

        private static int ShiftLeft(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount,
            Span<uint> destination)
        {
            sourceLength = Trim(source, sourceLength);
            if (sourceLength == 0)
            {
                return 0;
            }

            int wordShift = bitCount / 32;
            int innerShift = bitCount & 31;
            int required = sourceLength + wordShift + (innerShift == 0 ? 0 : 1);
            if (required > destination.Length)
            {
                return -1;
            }

            ulong carry = 0;
            for (int i = 0; i < sourceLength; i++)
            {
                ulong shifted = ((ulong)source[i] << innerShift) | carry;
                destination[i + wordShift] = (uint)shifted;
                carry = shifted >> 32;
            }

            int length = sourceLength + wordShift;
            if (carry != 0)
            {
                destination[length++] = (uint)carry;
            }

            return Trim(destination, length);
        }

        private static int ShiftRight(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount,
            Span<uint> destination)
        {
            int wordShift = bitCount / 32;
            int innerShift = bitCount & 31;
            if (wordShift >= sourceLength)
            {
                return 0;
            }

            int length = sourceLength - wordShift;
            for (int i = 0; i < length; i++)
            {
                ulong value = source[i + wordShift];
                if (innerShift != 0 && i + wordShift + 1 < sourceLength)
                    value |= (ulong)source[i + wordShift + 1] << 32;
                destination[i] = innerShift == 0
                    ? (uint)value
                    : (uint)(value >> innerShift);
            }

            return Trim(destination, length);
        }

        private static uint GetShiftedLow(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount)
        {
            int word = bitCount / 32;
            int bit = bitCount & 31;
            if (word >= sourceLength)
            {
                return 0;
            }

            ulong value = source[word];
            if (bit != 0 && word + 1 < sourceLength)
                value |= (ulong)source[word + 1] << 32;
            return bit == 0 ? (uint)value : (uint)(value >> bit);
        }

        private static void ClearAboveBit(Span<uint> value, int bitCount)
        {
            int word = bitCount / 32;
            int bit = bitCount & 31;
            int clearFrom;
            if (bit == 0)
            {
                clearFrom = word;
            }
            else
            {
                value[word] &= (1U << bit) - 1U;
                clearFrom = word + 1;
            }

            for (int i = clearFrom; i < value.Length; i++)
                value[i] = 0;
        }

        private static int CopyMagnitude(
            in Omni.Logical.IntRaw raw,
            Span<uint> destination)
        {
            for (int limb = 0; limb < Omni.Logical.Precision.LimbCount; limb++)
            {
                ulong value = raw.GetLimb(limb);
                destination[limb * 2] = (uint)value;
                destination[limb * 2 + 1] = (uint)(value >> 32);
            }

            if (raw.IsNegative)
            {
                ulong carry = 1;
                for (int i = 0; i < RawWordCount; i++)
                {
                    ulong converted = (ulong)(~destination[i]) + carry;
                    destination[i] = (uint)converted;
                    carry = converted >> 32;
                }
            }

            return Trim(destination, RawWordCount);
        }

        private static bool TryCreateRaw(
            ReadOnlySpan<uint> magnitude,
            int magnitudeLength,
            bool negative,
            out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            magnitudeLength = Trim(magnitude, magnitudeLength);
            if (magnitudeLength == 0)
            {
                return true;
            }

            if (magnitudeLength > RawWordCount)
            {
                return false;
            }

            uint top = magnitudeLength == RawWordCount
                ? magnitude[RawWordCount - 1]
                : 0;
            if (!negative)
            {
                if ((top & 0x80000000U) != 0)
                {
                    return false;
                }
            }
            else if ((top & 0x80000000U) != 0)
            {
                if (top != 0x80000000U)
                {
                    return false;
                }

                for (int i = 0; i < RawWordCount - 1; i++)
                    if (magnitude[i] != 0) return false;
            }

            Span<uint> bits = stackalloc uint[RawWordCount];
            for (int i = 0; i < magnitudeLength; i++) bits[i] = magnitude[i];
            if (negative)
            {
                ulong carry = 1;
                for (int i = 0; i < RawWordCount; i++)
                {
                    ulong converted = (ulong)(~bits[i]) + carry;
                    bits[i] = (uint)converted;
                    carry = converted >> 32;
                }
            }

            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
                limbs[i] = bits[i * 2] | ((ulong)bits[i * 2 + 1] << 32);
            result = new Omni.Logical.IntRaw(limbs);
            return true;
        }

        private static bool Increment(Span<uint> value, ref int length)
        {
            ulong carry = 1;
            int index = 0;
            while (carry != 0 && index < length)
            {
                ulong sum = value[index] + carry;
                value[index++] = (uint)sum;
                carry = sum >> 32;
            }

            if (carry != 0)
            {
                if (length >= value.Length)
                {
                    return false;
                }

                value[length++] = (uint)carry;
            }
            else if (length == 0)
            {
                value[0] = 1;
                length = 1;
            }

            return true;
        }

        private static int Trim(ReadOnlySpan<uint> value, int length)
        {
            int bounded = System.Math.Min(length, value.Length);
            while (bounded > 0 && value[bounded - 1] == 0) bounded--;
            return bounded;
        }
    }
}
