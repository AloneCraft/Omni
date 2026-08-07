using System;

namespace Omni.Core
{
    /// <summary>
    /// 「扱いたい最大距離」と「欲しい最小分解能」から、必要なビットの配分を導出します。
    /// <para>
    /// 設定画面が「整数部と小数部を何ビットにするか」を直接聞くと、127:128 のような
    /// 数字の意味がわからないまま入力することになり、128bit で小数部125（＝範囲 ±4 m）
    /// のような実用にならない構成を選べてしまいます。作りたい世界の大きさから逆算すれば、
    /// そもそもその種の入力が起きません。
    /// </para>
    /// </summary>
    public static class LogicalPrecisionRequirement
    {
        /// <summary>観測可能な宇宙の直径（m）。</summary>
        public const double ObservableUniverseDiameter = 8.8e26;

        /// <summary>プランク長（m）。物理的に意味のある最小長さ。</summary>
        public const double PlanckLength = 1.616255e-35;

        /// <summary>
        /// 要件を満たす構成を導出します。
        /// </summary>
        /// <param name="maxDistance">扱いたい最大距離（m）。正の有限値。</param>
        /// <param name="minResolution">欲しい最小分解能（m）。正の有限値。</param>
        /// <param name="totalBits">導出された総ビット数。</param>
        /// <param name="fractionalBits">導出された小数部ビット数。</param>
        /// <returns>
        /// 対応している総ビット数の範囲で要件を満たせる場合はtrue。
        /// 要件が大きすぎて最大幅でも足りない場合はfalse（その場合も最大幅での
        /// 最善の配分を返すので、どれだけ足りないかを提示できます）。
        /// </returns>
        public static bool TryDerive(
            double maxDistance, double minResolution, out int totalBits, out int fractionalBits)
        {
            totalBits = 0;
            fractionalBits = 0;

            if (!IsUsable(maxDistance) || !IsUsable(minResolution))
            {
                return false;
            }

            int requiredIntegerBits = RequiredIntegerBits(maxDistance);
            int requiredFractionalBits = RequiredFractionalBits(minResolution);

            // 符号ビットの分を足したものが最低限必要な幅。
            int requiredTotalBits = 1 + requiredIntegerBits + requiredFractionalBits;

            int[] supported = LogicalPrecisionValidation.SupportedTotalBits;
            int chosen = supported[supported.Length - 1];
            bool satisfied = false;
            for (int i = 0; i < supported.Length; i++)
            {
                if (supported[i] >= requiredTotalBits)
                {
                    chosen = supported[i];
                    satisfied = true;
                    break;
                }
            }

            totalBits = chosen;

            // 余ったビットは上下へ均等に配る。端数は整数部（範囲）へ寄せる。
            // 分解能はすでに要件を満たしているので、余りは扱える広さに回した方が使い勝手がある。
            int slack = chosen - requiredTotalBits;
            fractionalBits = satisfied
                ? requiredFractionalBits + (slack / 2)
                : chosen - 1 - requiredIntegerBits;

            // 除算の正規化に必要な定数が作れる範囲へ収める。
            fractionalBits = Math.Max(1, Math.Min(fractionalBits, chosen - 3));
            return satisfied;
        }

        /// <summary>
        /// <paramref name="maxDistance"/> を表現するのに必要な整数部ビット数
        /// （2^n が maxDistance 以上になる最小の n）です。
        /// </summary>
        public static int RequiredIntegerBits(double maxDistance)
        {
            if (!IsUsable(maxDistance))
            {
                return 0;
            }

            return Math.Max(CeilLog2(maxDistance), 0);
        }

        /// <summary>
        /// <paramref name="minResolution"/> 以下の刻みを得るのに必要な小数部ビット数
        /// （2^-n が minResolution 以下になる最小の n）です。
        /// </summary>
        public static int RequiredFractionalBits(double minResolution)
        {
            if (!IsUsable(minResolution))
            {
                return 0;
            }

            // m = 2^e * (1+f), 0<=f<1 のとき ceil(-log2(m)) は常に -e になる。
            return Math.Max(-FloorLog2(minResolution), 0);
        }

        /// <summary>
        /// <paramref name="integerBits"/> ビットの整数部で表現できる距離の目安（2^integerBits m）です。
        /// <see cref="RequiredIntegerBits"/> の逆変換で、UI で距離とビット数を相互に
        /// 入力できるようにするために用意します（ビット欄を編集したら距離欄をこれで更新する）。
        /// 負の値は 0 として扱います。
        /// </summary>
        public static double MetresForIntegerBits(int integerBits)
        {
            return LogicalPrecisionValidation.PowerOfTwo(Math.Max(integerBits, 0));
        }

        /// <summary>
        /// <paramref name="fractionalBits"/> ビットの小数部で得られる分解能の目安（2^-fractionalBits m）です。
        /// <see cref="RequiredFractionalBits"/> の逆変換です。負の値は 0 として扱います。
        /// </summary>
        public static double MetresForFractionalBits(int fractionalBits)
        {
            return LogicalPrecisionValidation.PowerOfTwo(-Math.Max(fractionalBits, 0));
        }

        private static bool IsUsable(double value)
        {
            return value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>
        /// 2^n が value 以上になる最小の n です。
        /// <c>Math.Log(value, 2)</c> は超越関数の近似なので、べき乗ちょうどの入力で
        /// 1ビットずれることがあります。IEEE754 の指数部から直接求めます。
        /// </summary>
        private static int CeilLog2(double value)
        {
            int exponent = FloorLog2(value);
            return IsPowerOfTwo(value) ? exponent : exponent + 1;
        }

        /// <summary>2^n が value 以下になる最大の n（value の2進指数）です。</summary>
        private static int FloorLog2(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            int biasedExponent = (int)((bits >> 52) & 0x7FFL);
            if (biasedExponent == 0)
            {
                // 非正規化数。ここで扱う長さスケールとしては 2^-1022 未満であり、
                // どの構成でも表現できないので下限で飽和させる。
                return -1022;
            }

            return biasedExponent - 1023;
        }

        private static bool IsPowerOfTwo(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            return (bits & 0xFFFFFFFFFFFFFL) == 0L;
        }
    }
}
