using System;
using Omni.Logical;

namespace Omni.Units
{
    /// <summary>
    /// 角速度を保持する符号付きQ31.96固定小数点値です。
    /// 公開入出力はrad/s、内部値は位相加算を正確に行えるturn/sです。
    /// </summary>
    public readonly struct AngularVelocity : IEquatable<AngularVelocity>, IComparable<AngularVelocity>
    {
        public const int FractionalBits = 96;
        private static readonly IntRaw TwoPiRadiansRaw = ParseTwoPi();
        private readonly IntRaw m_TurnsPerSecondRaw;

        public static readonly AngularVelocity Zero = new AngularVelocity(IntRaw.Zero);

        private AngularVelocity(in IntRaw turnsPerSecondRaw)
        {
            this.m_TurnsPerSecondRaw = turnsPerSecondRaw;
        }

        internal IntRaw TurnsPerSecondRaw => this.m_TurnsPerSecondRaw;
        public bool IsNegative => this.m_TurnsPerSecondRaw.IsNegative;
        public bool IsZero => this.m_TurnsPerSecondRaw.IsZero;

        public static bool TryFromRadiansPerSecond(string text, out AngularVelocity result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryParse(text, FractionalBits, out IntRaw radiansRaw) ||
                !Fixed128Kernel.TryDivide(
                    radiansRaw,
                    TwoPiRadiansRaw,
                    FractionalBits,
                    out IntRaw turnsRaw))
            {
                return false;
            }

            result = new AngularVelocity(turnsRaw);
            return true;
        }

        public static bool TryFromRadiansPerSecond(double value, out AngularVelocity result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryFromDouble(value, FractionalBits, out IntRaw radiansRaw) ||
                !Fixed128Kernel.TryDivide(
                    radiansRaw,
                    TwoPiRadiansRaw,
                    FractionalBits,
                    out IntRaw turnsRaw))
            {
                return false;
            }

            result = new AngularVelocity(turnsRaw);
            return true;
        }

        /// <summary>
        /// μと軌道半径からsqrt(μ/r³)を固定小数点だけで求めます。
        /// μ/rを先に求めることでScalarの中間値を範囲内に保ち、
        /// 最後の除算をQ31.96へ直接丸めます。
        /// </summary>
        public static bool TryFromKepler(
            in Scalar gravitationalParameter,
            in Scalar radiusMeters,
            out AngularVelocity result)
        {
            result = Zero;
            if (gravitationalParameter <= Scalar.Zero ||
                radiusMeters <= Scalar.Zero ||
                !Scalar.TryDivide(
                    gravitationalParameter,
                    radiusMeters,
                    out Scalar muOverRadius) ||
                !Scalar.TrySqrt(muOverRadius, out Scalar root) ||
                !Fixed128Kernel.TryDivide(
                    root.Raw,
                    radiusMeters.Raw,
                    FractionalBits,
                    out IntRaw radiansRaw) ||
                !Fixed128Kernel.TryDivide(
                    radiansRaw,
                    TwoPiRadiansRaw,
                    FractionalBits,
                    out IntRaw turnsRaw))
            {
                return false;
            }

            result = new AngularVelocity(turnsRaw);
            return true;
        }

        /// <summary>0.9〜1.0の軌道クラス係数をQ16で適用します。</summary>
        public static bool TryApplyOrbitClassQ16(
            in AngularVelocity value,
            ushort orbitClassQ16,
            out AngularVelocity result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryParse("0.9", FractionalBits, out IntRaw minimum) ||
                !Fixed128Kernel.TryParse("0.1", FractionalBits, out IntRaw range))
            {
                return false;
            }

            IntRaw classRatio = new IntRaw((ulong)orbitClassQ16 << 16, 0UL);
            if (!Fixed128Kernel.TryMultiply(
                    range,
                    classRatio,
                    32,
                    out IntRaw scaledRange) ||
                !Fixed128Kernel.TryAdd(minimum, scaledRange, out IntRaw factor) ||
                !Fixed128Kernel.TryMultiply(
                    value.m_TurnsPerSecondRaw,
                    factor,
                    FractionalBits,
                    out IntRaw scaledVelocity))
            {
                return false;
            }

            result = new AngularVelocity(scaledVelocity);
            return true;
        }

        /// <summary>2つの角速度をQ16比率で線形補間します。</summary>
        public static bool TryLerpQ16(
            in AngularVelocity from,
            in AngularVelocity to,
            ushort ratioQ16,
            out AngularVelocity result)
        {
            result = Zero;
            if (!Fixed128Kernel.TrySubtract(
                    to.m_TurnsPerSecondRaw,
                    from.m_TurnsPerSecondRaw,
                    out IntRaw delta))
            {
                return false;
            }

            IntRaw ratio = new IntRaw((ulong)ratioQ16 << 16, 0UL);
            if (!Fixed128Kernel.TryMultiply(delta, ratio, 32, out IntRaw scaled) ||
                !Fixed128Kernel.TryAdd(
                    from.m_TurnsPerSecondRaw,
                    scaled,
                    out IntRaw interpolated))
            {
                return false;
            }

            result = new AngularVelocity(interpolated);
            return true;
        }

        public static bool TryLerpQ32(
            in AngularVelocity from,
            in AngularVelocity to,
            uint ratioQ32,
            out AngularVelocity result)
        {
            result = Zero;
            if (!Fixed128Kernel.TrySubtract(
                    to.m_TurnsPerSecondRaw,
                    from.m_TurnsPerSecondRaw,
                    out IntRaw delta) ||
                !Fixed128Kernel.TryMultiply(
                    delta,
                    new IntRaw(ratioQ32, 0UL),
                    32,
                    out IntRaw scaled) ||
                !Fixed128Kernel.TryAdd(
                    from.m_TurnsPerSecondRaw,
                    scaled,
                    out IntRaw interpolated))
            {
                return false;
            }

            result = new AngularVelocity(interpolated);
            return true;
        }

        public static bool TryCalculateHalfCellWindow(
            int angularCellCount,
            in AngularVelocity maximumVelocity,
            out Duration result)
        {
            result = Duration.Zero;
            if (angularCellCount < 2 || maximumVelocity <= Zero)
            {
                return false;
            }

            ulong halfCellTurnsQ64 = (1UL << 63) / (uint)angularCellCount;
            if (!Fixed128Kernel.TryDivide(
                    new IntRaw(halfCellTurnsQ64, 0UL),
                    maximumVelocity.m_TurnsPerSecondRaw,
                    96,
                    out IntRaw durationRaw))
            {
                return false;
            }

            result = Duration.FromRaw(durationRaw);
            return result > Duration.Zero;
        }

        public bool TryToRadiansPerSecond(out double result)
        {
            result = 0.0;
            if (!Fixed128Kernel.TryMultiply(
                    this.m_TurnsPerSecondRaw,
                    TwoPiRadiansRaw,
                    FractionalBits,
                    out IntRaw radiansRaw))
            {
                return false;
            }

            return Fixed128Kernel.TryToDouble(radiansRaw, FractionalBits, out result);
        }

        public static bool TryScale(
            in AngularVelocity value,
            in TimeScale scale,
            out AngularVelocity result)
        {
            result = Zero;
            if (!Fixed128Kernel.TryMultiply(
                    value.m_TurnsPerSecondRaw,
                    scale.Raw,
                    FractionalBits,
                    out IntRaw raw))
            {
                return false;
            }

            result = new AngularVelocity(raw);
            return true;
        }

        public static bool TryMultiply(
            in AngularVelocity velocity,
            in Duration duration,
            out Angle result)
        {
            WideInt product = WideInt.FromSignedProduct(
                velocity.m_TurnsPerSecondRaw,
                duration.Raw);
            if (!WideInt.TryRoundToScaleInt(product, FractionalBits, out IntRaw turnsQ64))
            {
                result = Angle.Zero;
                return false;
            }

            result = Angle.FromWrappedTurnsRaw(turnsQ64.Limb0);
            return true;
        }

        public int CompareTo(AngularVelocity other) =>
            this.m_TurnsPerSecondRaw.CompareTo(other.m_TurnsPerSecondRaw);

        public bool Equals(AngularVelocity other) =>
            this.m_TurnsPerSecondRaw.Equals(other.m_TurnsPerSecondRaw);

        public override bool Equals(object obj) =>
            obj is AngularVelocity other && this.Equals(other);

        public override int GetHashCode() => this.m_TurnsPerSecondRaw.GetHashCode();

        public override string ToString()
        {
            return Fixed128Kernel.TryMultiply(
                    this.m_TurnsPerSecondRaw,
                    TwoPiRadiansRaw,
                    FractionalBits,
                    out IntRaw radiansRaw)
                ? Fixed128Kernel.Format(radiansRaw, FractionalBits)
                : "0";
        }

        public static bool operator ==(AngularVelocity left, AngularVelocity right) => left.Equals(right);
        public static bool operator !=(AngularVelocity left, AngularVelocity right) => !left.Equals(right);
        public static bool operator <(AngularVelocity left, AngularVelocity right) => left.CompareTo(right) < 0;
        public static bool operator >(AngularVelocity left, AngularVelocity right) => left.CompareTo(right) > 0;
        public static bool operator <=(AngularVelocity left, AngularVelocity right) => left.CompareTo(right) <= 0;
        public static bool operator >=(AngularVelocity left, AngularVelocity right) => left.CompareTo(right) >= 0;

        private static IntRaw ParseTwoPi()
        {
            return Fixed128Kernel.TryParse(
                    "6.28318530717958647692528676655900576839433879875021",
                    FractionalBits,
                    out IntRaw raw)
                ? raw
                : IntRaw.Zero;
        }
    }
}
