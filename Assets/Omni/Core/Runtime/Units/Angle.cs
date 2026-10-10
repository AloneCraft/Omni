using System;
using Omni.Logical;

namespace Omni.Units
{
    /// <summary>
    /// 1回転を2^64分割した循環角です。0を含み1 turnを含まないQ0.64表現です。
    /// </summary>
    public readonly struct Angle : IEquatable<Angle>, IComparable<Angle>
    {
        private const double RadiansPerTurn = 6.283185307179586476925286766559;
        private readonly ulong m_TurnsRaw;

        public static readonly Angle Zero = new Angle(0UL);

        private Angle(ulong turnsRaw)
        {
            this.m_TurnsRaw = turnsRaw;
        }

        public ulong RawTurns => this.m_TurnsRaw;

        internal static Angle FromWrappedTurnsRaw(ulong raw)
        {
            return new Angle(raw);
        }

        public static Angle FromSector(int sectorIndex, uint phaseWithinSectorQ32, int sectorCount)
        {
            if (sectorCount <= 0 || sectorIndex < 0 || sectorIndex >= sectorCount)
            {
                throw new ArgumentOutOfRangeException(nameof(sectorIndex));
            }

            ulong numeratorQ32 = ((ulong)(uint)sectorIndex << 32) | phaseWithinSectorQ32;
            ulong whole = numeratorQ32 / (uint)sectorCount;
            ulong remainder = numeratorQ32 % (uint)sectorCount;
            ulong fraction = (remainder << 32) / (uint)sectorCount;
            return new Angle((whole << 32) | fraction);
        }

        public static Angle Add(in Angle left, in Angle right)
        {
            return new Angle(unchecked(left.m_TurnsRaw + right.m_TurnsRaw));
        }

        public double ToTurns()
        {
            return this.m_TurnsRaw / 18446744073709551616.0;
        }

        public double ToRadians()
        {
            return this.ToTurns() * RadiansPerTurn;
        }

        public int GetCellIndex(int cellCount)
        {
            if (cellCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cellCount));
            }

            ulong lowProduct = (ulong)(uint)this.m_TurnsRaw * (uint)cellCount;
            ulong highProduct = (this.m_TurnsRaw >> 32) * (uint)cellCount;
            ulong low = lowProduct + (highProduct << 32);
            ulong carry = low < lowProduct ? 1UL : 0UL;
            ulong high = (highProduct >> 32) + carry;
            return high >= (ulong)cellCount ? cellCount - 1 : (int)high;
        }

        /// <summary>
        /// CORDIC整数演算だけでsin/cosをScalar（Q95.96）へ評価します。
        /// 浮動小数点は使用しません。
        /// </summary>
        public bool TrySinCos(out Scalar sine, out Scalar cosine)
        {
            return FixedAngleTrig.TrySinCos(this.m_TurnsRaw, out sine, out cosine);
        }

        public int CompareTo(Angle other) => this.m_TurnsRaw.CompareTo(other.m_TurnsRaw);
        public bool Equals(Angle other) => this.m_TurnsRaw == other.m_TurnsRaw;
        public override bool Equals(object obj) => obj is Angle other && this.Equals(other);
        public override int GetHashCode() => this.m_TurnsRaw.GetHashCode();
        public override string ToString() => this.ToTurns().ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        public static bool operator ==(Angle left, Angle right) => left.Equals(right);
        public static bool operator !=(Angle left, Angle right) => !left.Equals(right);
        public static bool operator <(Angle left, Angle right) => left.CompareTo(right) < 0;
        public static bool operator >(Angle left, Angle right) => left.CompareTo(right) > 0;
        public static bool operator <=(Angle left, Angle right) => left.CompareTo(right) <= 0;
        public static bool operator >=(Angle left, Angle right) => left.CompareTo(right) >= 0;
    }
}
