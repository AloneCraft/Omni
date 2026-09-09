
namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Logic", sourceAssembly: null, sourceClassName: "Math")]
    /// <summary>
    /// 論理数値の共通数学処理です。すべて固定長整数で処理し、
    /// Runtimeでは可変長整数、float、double、ヒープ割当を使用しません。
    /// </summary>
    public static class Math
    {
        public static Omni.Logical.Scalar Pi => Omni.Logical.MathConstants.Pi;
        public static Omni.Logical.Scalar Tau => Omni.Logical.MathConstants.Tau;
        public static Omni.Logical.Scalar E => Omni.Logical.MathConstants.E;
        public static Omni.Logical.Scalar Phi => Omni.Logical.MathConstants.Phi;
        public static Omni.Logical.Scalar Sqrt2 => Omni.Logical.MathConstants.Sqrt2;

        public static bool TryAbs(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            if (input.IsNegative)
            {
                return Omni.Logical.Scalar.TryNegate(input, out result);
            }

            result = input;
            return true;
        }

        public static Omni.Logical.Scalar Min(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b) => a < b ? a : b;

        public static Omni.Logical.Scalar Max(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b) => a > b ? a : b;

        public static bool TryClamp(
            in Omni.Logical.Scalar value,
            in Omni.Logical.Scalar min,
            in Omni.Logical.Scalar max,
            out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            Omni.Logical.Scalar lower = min;
            Omni.Logical.Scalar upper = max;
            if (lower > upper)
            {
                result = Omni.Logical.Scalar.Zero;
                return false;
            }

            result = Min(Max(input, lower), upper);
            return true;
        }

        /// <summary>負の無限大方向へ整数化します。</summary>
        public static bool TryFloor(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result) =>
            Omni.Logical.FixedUnsigned.TryFloor(value, out result);

        /// <summary>正の無限大方向へ整数化します。表現範囲超過は失敗します。</summary>
        public static bool TryCeiling(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result) =>
            Omni.Logical.FixedUnsigned.TryCeiling(value, out result);

        /// <summary>最近接偶数の整数へ丸めます。</summary>
        public static bool TryRound(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result) =>
            Omni.Logical.FixedUnsigned.TryRound(value, out result);

        /// <summary>
        /// 逆数を経由せずQ形式の商を求め、最近接偶数へ丸めます。
        /// 成功時の誤差は最大半量子です。
        /// </summary>
        public static bool TryDivideRounded(
            in Omni.Logical.Scalar numerator,
            in Omni.Logical.Scalar denominator,
            out Omni.Logical.Scalar result) =>
            Omni.Logical.FixedUnsigned.TryDivideRounded(numerator, denominator, out result);

        /// <summary>
        /// 非負値の平方根を固定長整数Newton法で求め、最近接偶数へ丸めます。
        /// sqrt(0)は成功して0、負数と表現範囲超過は失敗します。
        /// </summary>
        public static bool TrySqrt(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result) =>
            Omni.Logical.FixedUnsigned.TrySqrt(value, out result);

        /// <summary>
        /// 整数べき乗です。各乗算と負指数の逆数はQ形式の最近接偶数丸めを行います。
        /// 0^0、ゼロの負数乗、中間結果の表現範囲超過は失敗します。
        /// </summary>
        public static bool TryPowInteger(in Omni.Logical.Scalar value, long exponent, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            result = Omni.Logical.Scalar.Zero;
            if (input.IsZero && exponent <= 0)
            {
                return false;
            }

            if (Omni.Logical.FixedUnsigned.TryPowTwoFast(input, exponent, out result, out bool handled))
            {
                return true;
            }

            if (handled)
            {
                return false;
            }

            Omni.Logical.Scalar factor = input;
            ulong remaining = exponent < 0
                ? (ulong)(-(exponent + 1)) + 1UL
                : (ulong)exponent;

            if (exponent < 0 &&
                !TryDivideRounded(Omni.Logical.Scalar.One, factor, out factor))
            {
                return false;
            }

            Omni.Logical.Scalar candidate = Omni.Logical.Scalar.One;
            while (remaining != 0UL)
            {
                if ((remaining & 1UL) != 0UL &&
                    !Omni.Logical.Scalar.TryMultiply(candidate, factor, out candidate))
                {
                    return false;
                }

                remaining >>= 1;
                if (remaining != 0UL &&
                    !Omni.Logical.Scalar.TryMultiply(factor, factor, out factor))
                {
                    return false;
                }
            }

            result = candidate;
            return true;
        }

        public static bool TryLerp(
            in Omni.Logical.Scalar a,
            in Omni.Logical.Scalar b,
            in Omni.Logical.Scalar t,
            out Omni.Logical.Scalar result) =>
            Omni.Logical.Scalar.TryLerp(a, b, t, out result);
    }
}