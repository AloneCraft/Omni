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
    /// Scale 固定小数点の構成（総ビット数・小数点位置）が成立するかを判定します。
    /// Project Settings の UI と、構成を変えたときの回帰テストの双方から使います。
    /// </summary>
    public static class LogicalPrecisionValidation
    {
        /// <summary>ドロップダウンで選べる総ビット数です。</summary>
        public static readonly int[] SupportedTotalBits = { 64, 128, 192, 256, 320, 384, 448, 512 };

        /// <summary>
        /// 小数部が少なすぎると分解能が実用に足りないため警告する下限です。
        /// 2^-32 m ? 0.23 nm で、可視光の波長より細かい程度。
        /// </summary>
        public const int RecommendedMinimumFractionalBits = 32;

        /// <summary>
        /// 整数部が少なすぎると扱える座標が狭すぎるため警告する下限です。
        /// 2^16 m = 65 km 程度で、これを下回るとありふれたシーンの座標すら保持できません。
        /// </summary>
        public const int RecommendedMinimumIntegerBits = 16;

        /// <summary>
        /// 構成を検証します。
        /// </summary>
        /// <param name="totalBits">符号を含む総ビット数。</param>
        /// <param name="fractionalBits">位置・スケール用スカラーの小数部ビット数。</param>
        /// <param name="message">利用者へ見せる説明。問題が無ければ構成の要約。</param>
        /// <returns>問題の重さ。</returns>
        public static LogicalPrecisionSeverity Validate(int totalBits, int fractionalBits, out string message)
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
            // 2.0 = 2^(F+1) が符号ビットに達すると作れず、0.5 = 2^(F-1) は F=0 で消える。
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
                    integerBits, FormatMetres(MaxMagnitude(totalBits, fractionalBits)),
                    totalBits - 1 - RecommendedMinimumIntegerBits);
                return LogicalPrecisionSeverity.Warning;
            }

            if (fractionalBits < RecommendedMinimumFractionalBits)
            {
                message = OmniL10n.Tr(
                    "With {0} fractional bits, the resolution is only {1}. Quantization of render positions " +
                    "may become visible.",
                    fractionalBits, FormatMetres(Resolution(fractionalBits)));
                return LogicalPrecisionSeverity.Warning;
            }

            message = OmniL10n.Tr(
                "Range ±{0} / Resolution {1} / Rotation resolution ≈ {2} rad",
                FormatMetres(MaxMagnitude(totalBits, fractionalBits)),
                FormatMetres(Resolution(fractionalBits)),
                Resolution(totalBits - 2).ToString("G3", System.Globalization.CultureInfo.InvariantCulture));
            return LogicalPrecisionSeverity.Valid;
        }

        /// <summary>ドロップダウンに載せている総ビット数ならtrueです。</summary>
        public static bool IsSupportedTotalBits(int totalBits)
        {
            return Array.IndexOf(SupportedTotalBits, totalBits) >= 0;
        }

        /// <summary>表現できる絶対値の上限の概算（2^(totalBits-1-fractionalBits)）です。</summary>
        public static double MaxMagnitude(int totalBits, int fractionalBits)
        {
            return PowerOfTwo(totalBits - 1 - fractionalBits);
        }

        /// <summary>分解能（2^-fractionalBits）です。</summary>
        public static double Resolution(int fractionalBits)
        {
            return PowerOfTwo(-fractionalBits);
        }

        /// <summary>
        /// doubleの指数範囲を超えるビット数でも表示できるよう、
        /// 範囲外は無限大ではなく 10 のべき乗表記の文字列にします。
        /// </summary>
        private static string FormatMetres(double value)
        {
            if (double.IsInfinity(value) || value == 0.0)
            {
                return OmniL10n.Tr("Out of display range");
            }

            return $"{value:G4} m";
        }

        /// <summary>
        /// <see cref="LogicalPrecisionRequirement"/>（Project Settings のbit⇔距離相互入力）
        /// からも使うため internal にしてあります。
        /// </summary>
        internal static double PowerOfTwo(int exponent)
        {
            // doubleの正規化数の指数範囲を外れる構成（総ビット数1024超など）は
            // 現状のドロップダウンでは選べないが、念のため飽和させる。
            if (exponent > 1023)
            {
                return double.PositiveInfinity;
            }

            if (exponent < -1022)
            {
                return 0.0;
            }

            long bits = ((long)(exponent + 1023)) << 52;
            return BitConverter.Int64BitsToDouble(bits);
        }

        /// <summary>
        /// <paramref name="value"/>が正の有限な2の冪（正規化数）であれば、
        /// その厳密なlog2をout引数へ返します。<see cref="PowerOfTwo"/>の逆変換です。
        /// </summary>
        /// <remarks>
        /// <c>Math.Log(value,2)</c>や<c>Math.Log(value)*(1/Math.Log(2))</c>は超越関数の
        /// 近似なので、べき乗ちょうどの入力でも1ビットずれることがあります
        /// （<see cref="LogicalPrecisionRequirement"/>が同じ理由でIEEE754の指数部から
        /// 直接求めているのと同じ問題です）。仮数部がすべて0（＝厳密に2の冪）のときだけ
        /// IEEE754の指数部からビット単位で厳密な整数を返し、それ以外はfalseを返して
        /// 呼び出し側に近似計算へフォールバックさせます。
        /// <c>RadialCamera</c>・<c>RadialSettings</c>（同一Runtimeアセンブリ）に加え、
        /// <c>OmniEditorSettings</c>（Editorアセンブリ、Near Clip設定の2の冪警告）からも
        /// 呼ぶため、RuntimeとEditorの間に<c>InternalsVisibleTo</c>が無いことを踏まえて
        /// publicにしています。
        /// </remarks>
        public static bool TryGetExactLog2(double value, out double exactLog2)
        {
            exactLog2 = 0.0;
            if (!(value > 0.0) || double.IsNaN(value) || double.IsInfinity(value))
            {
                return false;
            }

            long bits = BitConverter.DoubleToInt64Bits(value);
            if ((bits & 0xFFFFFFFFFFFFFL) != 0L)
            {
                // 仮数部が0でない＝厳密な2の冪ではない。近似計算へ委ねる。
                return false;
            }

            int biasedExponent = (int)((bits >> 52) & 0x7FFL);
            if (biasedExponent == 0)
            {
                // 非正規化数。ここでは厳密な2の冪として扱わない。
                return false;
            }

            exactLog2 = biasedExponent - 1023;
            return true;
        }
    }
}
