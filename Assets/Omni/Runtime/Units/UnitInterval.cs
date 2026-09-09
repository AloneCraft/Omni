using System;
using Omni.Logical;

namespace Omni.Units
{
    /// <summary>0以上1以下の比率を保持するQ1.126固定小数点値です。</summary>
    public readonly struct UnitInterval : IEquatable<UnitInterval>, IComparable<UnitInterval>
    {
        public const int FractionalBits = 126;
        private readonly IntRaw m_Raw;

        public static readonly UnitInterval Zero = new UnitInterval(IntRaw.Zero);
        public static readonly UnitInterval One = CreateOne();

        private UnitInterval(in IntRaw raw)
        {
            this.m_Raw = raw;
        }

        internal IntRaw Raw => this.m_Raw;

        public static bool TryParse(string text, out UnitInterval result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryParse(text, FractionalBits, out IntRaw raw) ||
                raw.IsNegative ||
                raw.CompareTo(One.m_Raw) > 0)
            {
                return false;
            }

            result = new UnitInterval(raw);
            return true;
        }

        public static UnitInterval FromQ32(uint value)
        {
            return new UnitInterval(new IntRaw((ulong)value << 32, 0UL));
        }

        public bool TryToDouble(out double result)
        {
            return Fixed128Kernel.TryToDouble(this.m_Raw, FractionalBits, out result);
        }

        public int CompareTo(UnitInterval other) => this.m_Raw.CompareTo(other.m_Raw);
        public bool Equals(UnitInterval other) => this.m_Raw.Equals(other.m_Raw);
        public override bool Equals(object obj) => obj is UnitInterval other && this.Equals(other);
        public override int GetHashCode() => this.m_Raw.GetHashCode();
        public override string ToString() => Fixed128Kernel.Format(this.m_Raw, FractionalBits);

        public static bool operator ==(UnitInterval left, UnitInterval right) => left.Equals(right);
        public static bool operator !=(UnitInterval left, UnitInterval right) => !left.Equals(right);
        public static bool operator <(UnitInterval left, UnitInterval right) => left.CompareTo(right) < 0;
        public static bool operator >(UnitInterval left, UnitInterval right) => left.CompareTo(right) > 0;
        public static bool operator <=(UnitInterval left, UnitInterval right) => left.CompareTo(right) <= 0;
        public static bool operator >=(UnitInterval left, UnitInterval right) => left.CompareTo(right) >= 0;

        private static UnitInterval CreateOne()
        {
            return Fixed128Kernel.TryFromUInt64(1UL, FractionalBits, out IntRaw raw)
                ? new UnitInterval(raw)
                : Zero;
        }
    }
}
