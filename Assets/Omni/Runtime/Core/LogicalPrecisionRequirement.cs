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
