using System.Numerics;

namespace Omni.Core
{
    /// <summary>
    /// 保存済みのlimb配列を、別のビット構成（総ビット数・小数点位置）から
    /// 現在の <see cref="LogicalPrecision"/> の構成へ読み替えます。
    /// <para>
    /// 同じビット列でも小数点位置が変われば表す数値が変わるため、Project Settings で
    /// 構成を変えた瞬間に既存シーンの座標は「別の数」になります。各コンポーネントへ
    /// 保存時の構成を刻んでおき、読み込み時にここで数値として等価な新しいビット列へ
    /// 変換することで、開いていないシーンも開いた瞬間に正しくなります。
    /// </para>
    /// <para>
    /// 実装に <see cref="BigInteger"/> を使うのは、任意幅どうしのシフトを手で書くと
    /// 境界条件を落としやすいためです。ここは設定変更後の初回読み込みでしか走らない
    /// コールドパスなので、確実さを優先します。
    /// </para>
    /// </summary>
    public static class LogicalPrecisionMigration
    {
        /// <summary>
        /// 位置・スケール用スカラーのlimb配列を現在の構成へ変換します。
        /// </summary>
        public static bool TryConvertScalar(
            ulong[] source, int sourceTotalBits, int sourceFractionalBits, out ulong[] result)
        {
            return TryConvert(
                source,
                sourceTotalBits,
                sourceFractionalBits,
                LogicalPrecision.TotalBits,
                LogicalPrecision.FractionalBits,
                out result);
        }

        /// <summary>
        /// 回転成分のlimb配列を現在の構成へ変換します。
        /// 回転の小数点位置は常に「総ビット数-2」なので、変換元の小数部も
        /// <paramref name="sourceTotalBits"/> から導出します。
        /// </summary>
        public static bool TryConvertRotation(
            ulong[] source, int sourceTotalBits, out ulong[] result)
        {
            return TryConvert(
                source,
                sourceTotalBits,
                sourceTotalBits - 2,
                LogicalPrecision.TotalBits,
                LogicalPrecision.RotationFractionalBits,
                out result);
        }

        /// <summary>
        /// 2の補数limb配列を、別のビット構成へ数値として等価な形で変換します。
        /// </summary>
        /// <param name="source">変換元のlimb配列（Limb0が最下位）。</param>
        /// <param name="sourceTotalBits">変換元の総ビット数。64の倍数。</param>
        /// <param name="sourceFractionalBits">変換元の小数部ビット数。</param>
        /// <param name="targetTotalBits">変換先の総ビット数。64の倍数。</param>
        /// <param name="targetFractionalBits">変換先の小数部ビット数。</param>
        /// <param name="result">変換結果。失敗時はnull。</param>
        /// <returns>
        /// 変換先で表現できた場合はtrue。整数部が足りず桁があふれる場合はfalseで、
        /// 呼び出し側は元の値を保持したうえで利用者へ知らせます（Silent Clampを避けるため）。
        /// </returns>
        public static bool TryConvert(
            ulong[] source,
            int sourceTotalBits,
            int sourceFractionalBits,
            int targetTotalBits,
            int targetFractionalBits,
            out ulong[] result)
        {
            result = null;

            if (!IsValidWidth(sourceTotalBits) || !IsValidWidth(targetTotalBits))
            {
                return false;
            }

            int sourceLimbCount = sourceTotalBits / 64;
            if (source == null || source.Length != sourceLimbCount)
            {
                return false;
            }

            BigInteger value = FromLimbs(source, sourceTotalBits);

            // 値 = raw / 2^FractionalBits なので、小数部の差だけ raw をずらせば
            // 表す数値は変わらない。
            int shift = targetFractionalBits - sourceFractionalBits;
            BigInteger scaled = shift >= 0
                ? value << shift
                : ShiftRightRoundToNearestEven(value, -shift);

            BigInteger maximum = (BigInteger.One << (targetTotalBits - 1)) - BigInteger.One;
            BigInteger minimum = -(BigInteger.One << (targetTotalBits - 1));
            if (scaled > maximum || scaled < minimum)
            {
                return false;
            }

            result = ToLimbs(scaled, targetTotalBits);
            return true;
        }

        /// <summary>総ビット数として妥当（正で64の倍数）ならtrueです。</summary>
        public static bool IsValidWidth(int totalBits)
        {
            return totalBits >= 64 && (totalBits % 64) == 0;
        }

        /// <summary>
        /// limb配列を符号付き2の補数として <see cref="BigInteger"/> へ読み出します。
        /// </summary>
        private static BigInteger FromLimbs(ulong[] limbs, int totalBits)
        {
            BigInteger unsigned = BigInteger.Zero;
            for (int i = limbs.Length - 1; i >= 0; i--)
            {
                unsigned = (unsigned << 64) | limbs[i];
            }

            // 最上位ビットが立っていれば負数。2^totalBits を引いて符号付きへ戻す。
            BigInteger signBit = BigInteger.One << (totalBits - 1);
            if ((unsigned & signBit) != BigInteger.Zero)
            {
                unsigned -= BigInteger.One << totalBits;
            }

            return unsigned;
        }

        /// <summary>
        /// 符号付き値を、指定ビット幅の2の補数limb配列へ書き出します。
        /// </summary>
        private static ulong[] ToLimbs(BigInteger value, int totalBits)
        {
            BigInteger modulus = BigInteger.One << totalBits;
            BigInteger normalized = ((value % modulus) + modulus) % modulus;

            int limbCount = totalBits / 64;
            var limbs = new ulong[limbCount];
            BigInteger mask = ulong.MaxValue;
            for (int i = 0; i < limbCount; i++)
            {
                limbs[i] = (ulong)(normalized & mask);
                normalized >>= 64;
            }

            return limbs;
        }

        /// <summary>
        /// 絶対値に対して最近接偶数丸めで右シフトし、符号を戻します。
        /// 2の補数のまま算術シフトすると負側へ偏るため、
        /// <see cref="LogicalWideInt.TryRoundToScaleInt"/> と同じ方針を取ります。
        /// </summary>
        private static BigInteger ShiftRightRoundToNearestEven(BigInteger value, int shift)
        {
            if (shift <= 0)
            {
                return value;
            }

            bool negative = value.Sign < 0;
            BigInteger magnitude = negative ? -value : value;

            BigInteger truncated = magnitude >> shift;
            BigInteger remainder = magnitude - (truncated << shift);
            BigInteger half = BigInteger.One << (shift - 1);

            if (remainder > half || (remainder == half && !truncated.IsEven))
            {
                truncated += BigInteger.One;
            }

            return negative ? -truncated : truncated;
        }
    }
}
