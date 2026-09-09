using System;
using Omni.Logical;

namespace Omni.Units
{
    /// <summary>
    /// 秒を保持する符号付きQ63.64固定小数点値です。
    /// シーケンス・物理・音声時刻のCPU側Source of Truthに使用します。
    /// </summary>
    public readonly struct Duration : IEquatable<Duration>, IComparable<Duration>
    {
        public const int FractionalBits = 64;
        private readonly IntRaw m_Raw;

        public static readonly Duration Zero = new Duration(IntRaw.Zero);
        public static readonly Duration OneSecond = CreateOne();

        private Duration(in IntRaw raw)
        {
            this.m_Raw = raw;
        }

        internal static Duration FromRaw(in IntRaw raw)
        {
            return new Duration(raw);
        }

        public bool IsNegative => this.m_Raw.IsNegative;
        public bool IsZero => this.m_Raw.IsZero;

        public static bool TryFromSeconds(string text, out Duration result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryParse(text, FractionalBits, out IntRaw raw))
            {
                return false;
            }

            result = new Duration(raw);
            return true;
        }

        public static bool TryFromSeconds(double value, out Duration result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryFromDouble(value, FractionalBits, out IntRaw raw))
            {
                return false;
            }

            result = new Duration(raw);
            return true;
        }

        public bool TryToSeconds(out double result)
        {
            return Fixed128Kernel.TryToDouble(this.m_Raw, FractionalBits, out result);
        }

        public bool TryToSecondsFloat(out float result)
        {
            return Fixed128Kernel.TryToFloat(this.m_Raw, FractionalBits, out result);
        }

        public static bool TryAdd(in Duration left, in Duration right, out Duration result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryAdd(left.m_Raw, right.m_Raw, out IntRaw raw))
            {
                return false;
            }

            result = new Duration(raw);
            return true;
        }

        public static bool TrySubtract(in Duration left, in Duration right, out Duration result)
        {
            result = Zero;
            if (!Fixed128Kernel.TrySubtract(left.m_Raw, right.m_Raw, out IntRaw raw))
            {
                return false;
            }

            result = new Duration(raw);
            return true;
        }

        public static bool TryScale(
            in Duration value,
            in TimeScale scale,
            out Duration result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryMultiply(
                    value.m_Raw,
                    scale.Raw,
                    TimeScale.FractionalBits,
                    out IntRaw raw))
            {
                return false;
            }

            result = new Duration(raw);
            return true;
        }

        /// <summary>2つの非負Durationの比を切り捨て、Int64へ返します。</summary>
        public static bool TryDivideToFloor(
            in Duration numerator,
            in Duration denominator,
            out long quotient)
        {
            quotient = 0L;
            if (numerator.IsNegative || denominator.IsNegative || denominator.IsZero)
            {
                return false;
            }

            IntRaw remainder = IntRaw.Zero;
            ulong quotientBits = 0UL;
            for (int bit = 127; bit >= 0; bit--)
            {
                ulong low = remainder.Limb0 << 1;
                ulong high = (remainder.Limb1 << 1) | (remainder.Limb0 >> 63);
                low |= (numerator.m_Raw.GetLimb(bit / 64) >> (bit & 63)) & 1UL;
                remainder = new IntRaw(low, high);

                if (remainder.CompareTo(denominator.m_Raw) < 0)
                {
                    continue;
                }

                if (!IntRaw.TrySubtract(
                        remainder,
                        denominator.m_Raw,
                        out remainder))
                {
                    return false;
                }

                if (bit >= 63)
                {
                    return false;
                }

                quotientBits |= 1UL << bit;
            }

            quotient = (long)quotientBits;
            return true;
        }

        public static bool TryMultiply(
            in Duration value,
            long multiplier,
            out Duration result)
        {
            result = Zero;
            IntRaw multiplierRaw = new IntRaw(
                unchecked((ulong)multiplier),
                multiplier < 0L ? ulong.MaxValue : 0UL);
            WideInt product = WideInt.FromSignedProduct(value.m_Raw, multiplierRaw);
            if (!WideInt.TryRoundToScaleInt(product, 0, out IntRaw raw))
            {
                return false;
            }

            result = new Duration(raw);
            return true;
        }

        internal IntRaw Raw => this.m_Raw;

        public int CompareTo(Duration other) => this.m_Raw.CompareTo(other.m_Raw);
        public bool Equals(Duration other) => this.m_Raw.Equals(other.m_Raw);
        public override bool Equals(object obj) => obj is Duration other && this.Equals(other);
        public override int GetHashCode() => this.m_Raw.GetHashCode();
        public override string ToString() => Fixed128Kernel.Format(this.m_Raw, FractionalBits);

        public static bool operator ==(Duration left, Duration right) => left.Equals(right);
        public static bool operator !=(Duration left, Duration right) => !left.Equals(right);
        public static bool operator <(Duration left, Duration right) => left.CompareTo(right) < 0;
        public static bool operator >(Duration left, Duration right) => left.CompareTo(right) > 0;
        public static bool operator <=(Duration left, Duration right) => left.CompareTo(right) <= 0;
        public static bool operator >=(Duration left, Duration right) => left.CompareTo(right) >= 0;

        private static Duration CreateOne()
        {
            return Fixed128Kernel.TryFromUInt64(1UL, FractionalBits, out IntRaw raw)
                ? new Duration(raw)
                : Zero;
        }
    }
}
