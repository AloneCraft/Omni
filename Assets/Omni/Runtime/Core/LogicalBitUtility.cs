using System;

namespace Omni.Core
{
    /// <summary>
    /// <see cref="LogicalScalar"/>と<see cref="LogicalRotationScalar"/>が共有する、
    /// 生のビット操作ヘルパーです（doubleとの相互変換で使う配置・丸め・最上位ビット検索）。
    /// 両型は小数部ビット数が異なるだけで同じ<see cref="LogicalPrecision.TotalBits"/>ビット
    /// 2の補数レイアウトを使うため、ここに丸め処理を一本化してビット操作のバグ面を減らします。
    /// </summary>
    internal static class LogicalBitUtility
    {
        /// <summary>
        /// IEEE754倍精度の53ビット有効数字（暗黙の先頭1込み）を、非負のシフト量だけ
        /// 左へ配置した符号なし<see cref="LogicalPrecision.TotalBits"/>ビット絶対値を試みます。
        /// 符号ビット（最上位limbのbit63）まで到達する場合は失敗します。
        /// </summary>
        public static bool TryPlaceLeftShifted(ulong significand, int shift, out LogicalIntRaw result)
        {
            result = LogicalIntRaw.Zero;
            if (shift < 0)
            {
                return false;
            }

            int limbShift = shift / 64;
            int bitShift = shift % 64;

            ulong low = bitShift == 0 ? significand : unchecked(significand << bitShift);
            ulong high = bitShift == 0 ? 0UL : significand >> (64 - bitShift);

            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
            if (!TryPlace(limbs, limbShift, low) ||
                !TryPlace(limbs, limbShift + 1, high))
            {
                return false;
            }

            var placed = new LogicalIntRaw(limbs);

            // 符号ビットまで到達した場合は符号なし絶対値として表現できないため
            // オーバーフロー扱いにする。
            if (placed.IsNegative)
            {
                return false;
            }

            result = placed;
            return true;
        }

        /// <summary>
        /// 非ゼロの値を配置できればtrueです。範囲外へはみ出す非ゼロはオーバーフローです
        /// （ゼロなら範囲外でも情報が失われないのでtrueを返します）。
        /// </summary>
        private static bool TryPlace(Span<ulong> limbs, int index, ulong value)
        {
            if (value == 0UL)
            {
                return true;
            }

            if (index < 0 || index >= limbs.Length)
            {
                return false;
            }

            limbs[index] = value;
            return true;
        }

        /// <summary>
        /// 53ビット有効数字を右へ最近接偶数丸めでシフトします
        /// （53ビット未満へシフトし切ると常にゼロへ丸められます）。
        /// <para>
        /// 入力がdoubleの53ビット有効数字である前提なので単一limbで完結し、
        /// <see cref="LogicalPrecision.TotalBits"/>には依存しません。
        /// </para>
        /// </summary>
        public static bool TryShiftRightRoundToNearestEven(
            ulong significand, int rightShift, out LogicalIntRaw result)
        {
            if (rightShift >= 64)
            {
                result = LogicalIntRaw.Zero;
                return true;
            }

            ulong truncated = significand >> rightShift;
            ulong remainderMask = rightShift == 0 ? 0UL : (1UL << rightShift) - 1UL;
            ulong remainder = significand & remainderMask;
            ulong halfway = rightShift == 0 ? 0UL : 1UL << (rightShift - 1);

            ulong rounded = truncated;
            if (remainder > halfway || (remainder == halfway && (truncated & 1UL) == 1UL))
            {
                rounded = truncated + 1UL;
            }

            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
            limbs[0] = rounded;
            result = new LogicalIntRaw(limbs);
            return true;
        }

        /// <summary>
        /// 指定したビット位置のみが立った正のべき乗2を<see cref="LogicalIntRaw"/>として構築します。
        /// 有効範囲は 0 ? <see cref="LogicalPrecision.TotalBits"/>-2 です
        /// （最上位ビットは符号ビットのため除外）。
        /// </summary>
        public static bool TryBuildPositivePowerOfTwoRaw(int bitPosition, out LogicalIntRaw result)
        {
            result = LogicalIntRaw.Zero;
            if (bitPosition < 0 || bitPosition > LogicalPrecision.TotalBits - 2)
            {
                return false;
            }

            int limbIndex = bitPosition / 64;
            int bitIndex = bitPosition % 64;
            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
            limbs[limbIndex] = 1UL << bitIndex;
            result = new LogicalIntRaw(limbs);
            return true;
        }

        /// <summary>
        /// <see cref="LogicalPrecision.TotalBits"/>ビット2の補数値の符号なし絶対値をdoubleへ変換します。
        /// 32ビットずつ分割して合成することでulongからdoubleへの直接キャストによる精度欠落を避け、
        /// べき乗2の重みは<see cref="ExactPowerOfTwo"/>で厳密に計算します
        /// （Math.Powは指数関数近似のため整数べき乗2でもビット単位で厳密とは限らず、
        /// 桁の大きい重みで誤差が生じるため使いません）。
        /// </summary>
        public static double MagnitudeToDouble(in LogicalIntRaw magnitude)
        {
            double total = 0.0;
            for (int i = 0; i < LogicalPrecision.LimbCount; i++)
            {
                total += LimbToDouble(magnitude.GetLimb(i), i);
            }

            return total;
        }

        private static double LimbToDouble(ulong limb, int limbIndex)
        {
            double low = (uint)limb;
            double high = limb >> 32;
            double lowWeight = ExactPowerOfTwo(32 * (2 * limbIndex));
            double highWeight = ExactPowerOfTwo(32 * (2 * limbIndex + 1));
            return (low * lowWeight) + (high * highWeight);
        }

        /// <summary>
        /// 2^exponentをdoubleのIEEE754ビットパターンを直接構築して厳密に計算します
        /// （Math.Powは超越関数近似のため整数べき乗2でもビット単位で厳密とは限りません）。
        /// exponentはdoubleの正規化数の指数範囲（-1022?1023）に収まる前提で、
        /// <see cref="LogicalPrecision.TotalBits"/>が1024を超えない限りこの条件は満たされます。
        /// </summary>
        public static double PowerOfTwo(int exponent)
        {
            long bits = ((long)(exponent + 1023)) << 52;
            return BitConverter.Int64BitsToDouble(bits);
        }

        private static double ExactPowerOfTwo(int exponent) => PowerOfTwo(exponent);

        /// <summary>
        /// 符号なし絶対値の最上位セットビット位置
        /// （0 ? <see cref="LogicalPrecision.TotalBits"/>-1）を返します。
        /// magnitudeがゼロの場合は0を返します。
        /// </summary>
        public static int HighestSetBitPosition(in LogicalIntRaw magnitude)
        {
            for (int i = LogicalPrecision.LimbCount - 1; i >= 0; i--)
            {
                ulong limb = magnitude.GetLimb(i);
                if (limb != 0UL)
                {
                    return (i * 64) + HighestSetBitInUlong(limb);
                }
            }

            return 0;
        }

        private static int HighestSetBitInUlong(ulong value)
        {
            int position = 63;
            while (position >= 0 && ((value >> position) & 1UL) == 0UL)
            {
                position--;
            }

            return Math.Max(position, 0);
        }

        /// <summary>
        /// numeratorを2で割った結果を負の無限大方向へ切り捨てます（floor除算）。
        /// C#の整数除算はゼロ方向切り捨てのため、負の奇数で結果が1つずれることを補正します。
        /// </summary>
        public static int FloorDivideByTwo(int numerator)
        {
            if (numerator >= 0 || (numerator % 2) == 0)
            {
                return numerator / 2;
            }

            return (numerator / 2) - 1;
        }
    }
}
