using System;
using Omni.Logical;

namespace Omni.Units
{
    /// <summary>時間倍率を保持する符号付きQ31.96固定小数点値です。</summary>
    public readonly struct TimeScale : IEquatable<TimeScale>, IComparable<TimeScale>
    {
        public const int FractionalBits = 96;
        private readonly IntRaw m_Raw;

        public static readonly TimeScale Zero = new TimeScale(IntRaw.Zero);
        public static readonly TimeScale One = CreateOne();

        private TimeScale(in IntRaw raw)
        {
            this.m_Raw = raw;
        }

        internal IntRaw Raw => this.m_Raw;
        public bool IsNegative => this.m_Raw.IsNegative;
        public bool IsZero => this.m_Raw.IsZero;

        public static bool TryParse(string text, out TimeScale result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryParse(text, FractionalBits, out IntRaw raw))
            {
                return false;
            }

            result = new TimeScale(raw);
            return true;
        }

        public static bool TryFromDouble(double value, out TimeScale result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryFromDouble(value, FractionalBits, out IntRaw raw))
            {
                return false;
            }

            result = new TimeScale(raw);
            return true;
        }

        public bool TryToDouble(out double result)
        {
            return Fixed128Kernel.TryToDouble(this.m_Raw, FractionalBits, out result);
        }

        public int CompareTo(TimeScale other) => this.m_Raw.CompareTo(other.m_Raw);
        public bool Equals(TimeScale other) => this.m_Raw.Equals(other.m_Raw);
        public override bool Equals(object obj) => obj is TimeScale other && this.Equals(other);
        public override int GetHashCode() => this.m_Raw.GetHashCode();
        public override string ToString() => Fixed128Kernel.Format(this.m_Raw, FractionalBits);

        public static bool operator ==(TimeScale left, TimeScale right) => left.Equals(right);
        public static bool operator !=(TimeScale left, TimeScale right) => !left.Equals(right);
        public static bool operator <(TimeScale left, TimeScale right) => left.CompareTo(right) < 0;
        public static bool operator >(TimeScale left, TimeScale right) => left.CompareTo(right) > 0;
        public static bool operator <=(TimeScale left, TimeScale right) => left.CompareTo(right) <= 0;
        public static bool operator >=(TimeScale left, TimeScale right) => left.CompareTo(right) >= 0;

        private static TimeScale CreateOne()
        {
            return Fixed128Kernel.TryFromUInt64(1UL, FractionalBits, out IntRaw raw)
                ? new TimeScale(raw)
                : Zero;
        }
    }
}
