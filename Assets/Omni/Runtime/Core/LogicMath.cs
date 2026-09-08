using Omni.Core;

namespace Omni.Logic
{
    /// <summary>
    /// 論理数値の共通数学処理です。すべて固定長整数で処理し、
    /// Runtimeでは可変長整数、float、double、ヒープ割当を使用しません。
    /// </summary>
    public static class Math
    {
        public static LogicalScalar Pi => LogicalMathConstants.Pi;
        public static LogicalScalar Tau => LogicalMathConstants.Tau;
        public static LogicalScalar E => LogicalMathConstants.E;
        public static LogicalScalar Phi => LogicalMathConstants.Phi;
        public static LogicalScalar Sqrt2 => LogicalMathConstants.Sqrt2;

        public static bool TryAbs(in LogicalScalar value, out LogicalScalar result)
        {
            LogicalScalar input = value;
            if (input.IsNegative)
            {
                return LogicalScalar.TryNegate(input, out result);
            }

            result = input;
            return true;
        }

        public static LogicalScalar Min(in LogicalScalar a, in LogicalScalar b) => a < b ? a : b;

        public static LogicalScalar Max(in LogicalScalar a, in LogicalScalar b) => a > b ? a : b;

        public static bool TryClamp(
            in LogicalScalar value,
            in LogicalScalar min,
            in LogicalScalar max,
            out LogicalScalar result)
        {
            LogicalScalar input = value;
            LogicalScalar lower = min;
            LogicalScalar upper = max;
            if (lower > upper)
            {
                result = LogicalScalar.Zero;
                return false;
            }

            result = Min(Max(input, lower), upper);
            return true;
        }

        /// <summary>負の無限大方向へ整数化します。</summary>
        public static bool TryFloor(in LogicalScalar value, out LogicalScalar result) =>
            LogicalFixedUnsigned.TryFloor(value, out result);

        /// <summary>正の無限大方向へ整数化します。表現範囲超過は失敗します。</summary>
        public static bool TryCeiling(in LogicalScalar value, out LogicalScalar result) =>
            LogicalFixedUnsigned.TryCeiling(value, out result);

        /// <summary>最近接偶数の整数へ丸めます。</summary>
        public static bool TryRound(in LogicalScalar value, out LogicalScalar result) =>
            LogicalFixedUnsigned.TryRound(value, out result);

        /// <summary>
        /// 逆数を経由せずQ形式の商を求め、最近接偶数へ丸めます。
        /// 成功時の誤差は最大半量子です。
        /// </summary>
        public static bool TryDivideRounded(
            in LogicalScalar numerator,
            in LogicalScalar denominator,
            out LogicalScalar result) =>
            LogicalFixedUnsigned.TryDivideRounded(numerator, denominator, out result);

        /// <summary>
        /// 非負値の平方根を固定長整数Newton法で求め、最近接偶数へ丸めます。
        /// sqrt(0)は成功して0、負数と表現範囲超過は失敗します。
        /// </summary>
        public static bool TrySqrt(in LogicalScalar value, out LogicalScalar result) =>
            LogicalFixedUnsigned.TrySqrt(value, out result);

        /// <summary>
        /// 整数べき乗です。各乗算と負指数の逆数はQ形式の最近接偶数丸めを行います。
        /// 0^0、ゼロの負数乗、中間結果の表現範囲超過は失敗します。
        /// </summary>
        public static bool TryPowInteger(in LogicalScalar value, long exponent, out LogicalScalar result)
        {
            LogicalScalar input = value;
            result = LogicalScalar.Zero;
            if (input.IsZero && exponent <= 0)
            {
                return false;
            }

            if (LogicalFixedUnsigned.TryPowTwoFast(input, exponent, out result, out bool handled))
            {
                return true;
            }

            if (handled)
            {
                return false;
            }

            LogicalScalar factor = input;
            ulong remaining = exponent < 0
                ? (ulong)(-(exponent + 1)) + 1UL
                : (ulong)exponent;

            if (exponent < 0 &&
                !TryDivideRounded(LogicalScalar.One, factor, out factor))
            {
                return false;
            }

            LogicalScalar candidate = LogicalScalar.One;
            while (remaining != 0UL)
            {
                if ((remaining & 1UL) != 0UL &&
                    !LogicalScalar.TryMultiply(candidate, factor, out candidate))
                {
                    return false;
                }

                remaining >>= 1;
                if (remaining != 0UL &&
                    !LogicalScalar.TryMultiply(factor, factor, out factor))
                {
                    return false;
                }
            }

            result = candidate;
            return true;
        }

        public static bool TryLerp(
            in LogicalScalar a,
            in LogicalScalar b,
            in LogicalScalar t,
            out LogicalScalar result) =>
            LogicalScalar.TryLerp(a, b, t, out result);
    }
}