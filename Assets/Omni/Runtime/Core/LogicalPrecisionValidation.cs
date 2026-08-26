using System;
using Omni.Localization;

namespace Omni.Core
{
    /// <summary>設定値の問題の重さです。</summary>
    public enum LogicalPrecisionSeverity
    {
        /// <summary>問題ありません。</summary>
        Valid,

        /// <summary>使えますが、精度や範囲が実用上厳しい構成です。</summary>
        Warning,

        /// <summary>一部の演算が成立しない構成です。</summary>
        Error,
    }

    /// <summary>
    /// Logical固定小数点の構成（総ビット数・小数点位置）が成立するかを判定します。
    /// Project Settings の UI と、構成を変えたときの回帰テストの双方から使います。
    /// </summary>
    public static class LogicalPrecisionValidation
    {
        /// <summary>ドロップダウンで選べる総ビット数です。</summary>
        public static readonly int[] SupportedTotalBits = { 64, 128, 192, 256, 320, 384, 448, 512 };

        /// <summary>
        /// 小数部が少なすぎると分解能が実用に足りないため警告する下限です。
        /// 2^-32 m ≈ 0.23 nm で、可視光の波長より細かい程度。
        /// </summary>
        public const int RecommendedMinimumFractionalBits = 32;

        /// <summary>
        /// 整数部が少なすぎると扱える座標が狭すぎるため警告する下限です。
        /// 2^16 m = 65 km 程度で、これを下回るとありふれたシーンの座標すら保持できません。
        /// </summary>
        public const int RecommendedMinimumIntegerBits = 16;

        /// <summary>現在コンパイル済みのLogicalScalarで表現できる最小の正値です。</summary>
        public static LogicalScalar CurrentResolution =>
            new LogicalScalar(LogicalIntRaw.One);

        /// <summary>構成を検証します。</summary>
        public static LogicalPrecisionSeverity Validate(
            int totalBits,
            int fractionalBits,
            out string message)
        {
            if (!IsSupportedTotalBits(totalBits))
            {
                message = OmniL10n.Tr(
                    "Total bit count {0} is not usable. Choose one of the multiples of 64 ({1}).",
                    totalBits, string.Join(" / ", SupportedTotalBits));
                return LogicalPrecisionSeverity.Error;
            }

            if (fractionalBits < 0 || fractionalBits > totalBits - 1)
            {
                message = OmniL10n.Tr(
                    "Fractional bit count must be in the range 0 to {0} (the top bit is the sign bit).",
                    totalBits - 1);
                return LogicalPrecisionSeverity.Error;
            }

            // Newton-Raphson の逆数・逆平方根は定数 2.0 / 1.5 / 0.5 を必要とする。
            if (fractionalBits > totalBits - 3)
            {
                message = OmniL10n.Tr(
                    "Too many fractional bits (integer part is {0} bits). The constant 2.0 needed for " +
                    "reciprocal, division, and quaternion normalization cannot be represented, so all of " +
                    "these operations will fail. Use {1} or fewer fractional bits.",
                    totalBits - 1 - fractionalBits, totalBits - 3);
                return LogicalPrecisionSeverity.Error;
            }

            if (fractionalBits < 1)
            {
                message = OmniL10n.Tr(
                    "Fractional bit count is 0. The constant 0.5 cannot be represented, so reciprocal, " +
                    "division, and quaternion normalization will all fail.");
                return LogicalPrecisionSeverity.Error;
            }

            int integerBits = totalBits - 1 - fractionalBits;
            if (integerBits < RecommendedMinimumIntegerBits)
            {
                message = OmniL10n.Tr(
                    "With {0} integer bits, the representable coordinate range is only ±{1}. Coordinates " +
                    "beyond this cannot be stored, and migrating existing scenes will also fail to convert. " +
                    "Use {2} or fewer fractional bits.",
                    integerBits, FormatMaxMagnitudeMetres(totalBits, fractionalBits),
                    totalBits - 1 - RecommendedMinimumIntegerBits);
                return LogicalPrecisionSeverity.Warning;
            }

            if (fractionalBits < RecommendedMinimumFractionalBits)
            {
                message = OmniL10n.Tr(
                    "With {0} fractional bits, the resolution is only {1}. Quantization of render positions " +
                    "may become visible.",
                    fractionalBits, FormatResolutionMetres(fractionalBits));
                return LogicalPrecisionSeverity.Warning;
            }

            message = OmniL10n.Tr(
                "Range ±{0} / Resolution {1} / Rotation resolution ≈ {2} rad",
                FormatMaxMagnitudeMetres(totalBits, fractionalBits),
                FormatResolutionMetres(fractionalBits),
                Resolution(totalBits - 2).ToScientificString(3));
            return LogicalPrecisionSeverity.Valid;
        }

        /// <summary>ドロップダウンに載せている総ビット数ならtrueです。</summary>
        public static bool IsSupportedTotalBits(int totalBits)
        {
            return Array.IndexOf(SupportedTotalBits, totalBits) >= 0;
        }

        /// <summary>表現できる絶対値の上限2^(totalBits-1-fractionalBits)です。</summary>
        public static DecimalMagnitude MaxMagnitude(int totalBits, int fractionalBits)
        {
            long exponent = (long)totalBits - 1L - fractionalBits;
            if (exponent < int.MinValue || exponent > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(totalBits));
            }

            return DecimalMagnitude.FromPowerOfTwo((int)exponent);
        }

        /// <summary>指定した小数部bit数の分解能2^-fractionalBitsです。</summary>
        public static DecimalMagnitude Resolution(int fractionalBits)
        {
            long exponent = -(long)fractionalBits;
            if (exponent < int.MinValue || exponent > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(fractionalBits));
            }

            return DecimalMagnitude.FromPowerOfTwo((int)exponent);
        }

        /// <summary>表現範囲をdoubleへ落とさず、4桁の科学表記で返します。</summary>
        public static string FormatMaxMagnitudeMetres(int totalBits, int fractionalBits)
        {
            return FormatMetres(MaxMagnitude(totalBits, fractionalBits));
        }

        /// <summary>分解能をdoubleへ落とさず、4桁の科学表記で返します。</summary>
        public static string FormatResolutionMetres(int fractionalBits)
        {
            return FormatMetres(Resolution(fractionalBits));
        }

        /// <summary>
        /// 正のLogical値が厳密な2の冪なら、その2進指数を返します。
        /// </summary>
        public static bool TryGetPowerOfTwoExponent(
            in LogicalScalar value,
            out int binaryExponent)
        {
            binaryExponent = 0;
            if (value <= LogicalScalar.Zero)
            {
                return false;
            }

            ulong[] limbs = value.Raw.ToLimbArray();
            int setBitPosition = -1;
            for (int limbIndex = 0; limbIndex < limbs.Length; limbIndex++)
            {
                ulong limb = limbs[limbIndex];
                if (limb == 0UL)
                {
                    continue;
                }

                if (setBitPosition >= 0 || (limb & (limb - 1UL)) != 0UL)
                {
                    return false;
                }

                int bitInLimb = 0;
                while ((limb & 1UL) == 0UL)
                {
                    limb >>= 1;
                    bitInLimb++;
                }

                setBitPosition = (limbIndex * 64) + bitInLimb;
            }

            if (setBitPosition < 0)
            {
                return false;
            }

            binaryExponent = setBitPosition - LogicalScalar.FractionalBits;
            return true;
        }

        private static string FormatMetres(DecimalMagnitude value)
        {
            return value.ToScientificString(4) + " m";
        }
    }
}
