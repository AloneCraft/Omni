using System;
using Omni.Logical;
using Omni.Numerics;

namespace Omni.Units
{
    /// <summary>
    /// 重力パラメータμをm³/s²で保持する10進科学表記型です。
    /// 桁域はScientific128、軌道演算への変換先は既存Q95.32 Scalarです。
    /// </summary>
    public readonly struct GravitationalParameter :
        IEquatable<GravitationalParameter>,
        IComparable<GravitationalParameter>
    {
        private readonly Scientific128 m_MetersCubedPerSecondSquared;

        private GravitationalParameter(Scientific128 value)
        {
            this.m_MetersCubedPerSecondSquared = value;
        }

        public bool IsZero => this.m_MetersCubedPerSecondSquared.IsZero;

        public static bool TryFromMetersCubedPerSecondSquared(
            string text,
            out GravitationalParameter result)
        {
            result = default;
            if (!Scientific128.TryParse(text, out Scientific128 value) ||
                value.IsNegative ||
                value.IsZero)
            {
                return false;
            }

            result = new GravitationalParameter(value);
            return true;
        }

        public bool TryToLogicalScalar(out Scalar result)
        {
            return Scalar.TryParse(this.m_MetersCubedPerSecondSquared.ToString(), out result);
        }

        public bool TryToDouble(out double result)
        {
            return double.TryParse(
                this.m_MetersCubedPerSecondSquared.ToString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out result);
        }

        public int CompareTo(GravitationalParameter other) =>
            this.m_MetersCubedPerSecondSquared.CompareTo(other.m_MetersCubedPerSecondSquared);

        public bool Equals(GravitationalParameter other) =>
            this.m_MetersCubedPerSecondSquared.Equals(other.m_MetersCubedPerSecondSquared);

        public override bool Equals(object obj) =>
            obj is GravitationalParameter other && this.Equals(other);

        public override int GetHashCode() => this.m_MetersCubedPerSecondSquared.GetHashCode();
        public override string ToString() => this.m_MetersCubedPerSecondSquared.ToString();

        public static bool operator ==(
            GravitationalParameter left,
            GravitationalParameter right) => left.Equals(right);

        public static bool operator !=(
            GravitationalParameter left,
            GravitationalParameter right) => !left.Equals(right);

        public static bool operator <(
            GravitationalParameter left,
            GravitationalParameter right) => left.CompareTo(right) < 0;

        public static bool operator >(
            GravitationalParameter left,
            GravitationalParameter right) => left.CompareTo(right) > 0;
    }
}
