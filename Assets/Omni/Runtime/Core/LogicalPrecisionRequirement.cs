using System;

namespace Omni.Core
{
    /// <summary>
    /// 縲梧桶縺・◆縺・怙螟ｧ霍晞屬縲阪→縲梧ｬｲ縺励＞譛蟆丞・隗｣閭ｽ縲阪°繧峨∝ｿ・ｦ√↑繝薙ャ繝磯・蛻・ｒ蟆主・縺励∪縺吶・
    /// <para>
    /// 險ｭ螳夂判髱｢縺後梧紛謨ｰ驛ｨ縺ｨ蟆乗焚驛ｨ繧剃ｽ輔ン繝・ヨ縺ｫ縺吶ｋ縺九阪ｒ逶ｴ謗･閨槭￥縺ｨ縲・27:128 縺ｮ繧医≧縺ｪ
    /// 謨ｰ蟄励・諢丞袖縺悟・縺九ｉ縺ｪ縺・∪縺ｾ蜈･蜉帙☆繧九％縺ｨ縺ｫ縺ｪ繧翫・28bit 縺ｧ蟆乗焚驛ｨ125・茨ｼ晉ｯ・峇 ﾂｱ4 m・・
    /// 縺ｮ繧医≧縺ｪ螳溽畑縺ｫ縺ｪ繧峨↑縺・ｧ区・繧帝∈縺ｹ縺ｦ縺励∪縺・∪縺吶ゆｽ懊ｊ縺溘＞荳也阜縺ｮ螟ｧ縺阪＆縺九ｉ騾・ｮ励☆繧後・縲・
    /// 縺昴ｂ縺昴ｂ縺昴・遞ｮ縺ｮ蜈･蜉帙′襍ｷ縺阪∪縺帙ｓ縲・
    /// </para>
    /// </summary>
    public static class LogicalPrecisionRequirement
    {
        /// <summary>隕ｳ貂ｬ蜿ｯ閭ｽ縺ｪ螳・ｮ吶・逶ｴ蠕・ｼ・・峨・/summary>
        public const double ObservableUniverseDiameter = 8.8e26;

        /// <summary>繝励Λ繝ｳ繧ｯ髟ｷ・・・峨ら黄逅・噪縺ｫ諢丞袖縺ｮ縺ゅｋ譛蟆城聞縺輔・/summary>
        public const double PlanckLength = 1.616255e-35;

        /// <summary>
        /// 隕∽ｻｶ繧呈ｺ縺溘☆讒区・繧貞ｰ主・縺励∪縺吶・
        /// </summary>
        /// <param name="maxDistance">謇ｱ縺・◆縺・怙螟ｧ霍晞屬・・・峨よｭ｣縺ｮ譛蛾剞蛟､縲・/param>
        /// <param name="minResolution">谺ｲ縺励＞譛蟆丞・隗｣閭ｽ・・・峨よｭ｣縺ｮ譛蛾剞蛟､縲・/param>
        /// <param name="totalBits">蟆主・縺輔ｌ縺溽ｷ上ン繝・ヨ謨ｰ縲・/param>
        /// <param name="fractionalBits">蟆主・縺輔ｌ縺溷ｰ乗焚驛ｨ繝薙ャ繝域焚縲・/param>
        /// <returns>
        /// 蟇ｾ蠢懊＠縺ｦ縺・ｋ邱上ン繝・ヨ謨ｰ縺ｮ遽・峇縺ｧ隕∽ｻｶ繧呈ｺ縺溘○繧句ｴ蜷医・true縲・
        /// 隕∽ｻｶ縺悟､ｧ縺阪☆縺弱※譛螟ｧ蟷・〒繧りｶｳ繧翫↑縺・ｴ蜷医・false・医◎縺ｮ蝣ｴ蜷医ｂ譛螟ｧ蟷・〒縺ｮ
        /// 譛蝟・・驟榊・繧定ｿ斐☆縺ｮ縺ｧ縲√←繧後□縺題ｶｳ繧翫↑縺・°繧呈署遉ｺ縺ｧ縺阪∪縺呻ｼ峨・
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

            // 隨ｦ蜿ｷ繝薙ャ繝医・蛻・ｒ雜ｳ縺励◆繧ゅ・縺梧怙菴朱剞蠢・ｦ√↑蟷・・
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

            // 菴吶▲縺溘ン繝・ヨ縺ｯ荳贋ｸ九∈蝮・ｭ峨↓驟阪ｋ縲らｫｯ謨ｰ縺ｯ謨ｴ謨ｰ驛ｨ・育ｯ・峇・峨∈蟇・○繧・
            // 蛻・ｧ｣閭ｽ縺ｯ縺吶〒縺ｫ隕∽ｻｶ繧呈ｺ縺溘＠縺ｦ縺・ｋ縺ｮ縺ｧ縲∽ｽ吶ｊ縺ｯ謇ｱ縺医ｋ蠎・＆縺ｫ蝗槭＠縺滓婿縺御ｽｿ縺・・縺後≠繧九・
            int slack = chosen - requiredTotalBits;
            fractionalBits = satisfied
                ? requiredFractionalBits + (slack / 2)
                : chosen - 1 - requiredIntegerBits;

            // 髯､邂励・豁｣隕丞喧縺ｫ蠢・ｦ√↑螳壽焚縺御ｽ懊ｌ繧狗ｯ・峇縺ｸ蜿弱ａ繧九・
            fractionalBits = Math.Max(1, Math.Min(fractionalBits, chosen - 3));
            return satisfied;
        }

        /// <summary>
        /// <paramref name="maxDistance"/> 繧定｡ｨ迴ｾ縺吶ｋ縺ｮ縺ｫ蠢・ｦ√↑謨ｴ謨ｰ驛ｨ繝薙ャ繝域焚
        /// ・・^n 縺・maxDistance 莉･荳翫↓縺ｪ繧区怙蟆上・ n・峨〒縺吶・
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
        /// <paramref name="minResolution"/> 莉･荳九・蛻ｻ縺ｿ繧貞ｾ励ｋ縺ｮ縺ｫ蠢・ｦ√↑蟆乗焚驛ｨ繝薙ャ繝域焚
        /// ・・^-n 縺・minResolution 莉･荳九↓縺ｪ繧区怙蟆上・ n・峨〒縺吶・
        /// </summary>
        public static int RequiredFractionalBits(double minResolution)
        {
            if (!IsUsable(minResolution))
            {
                return 0;
            }

            // m = 2^e * (1+f), 0<=f<1 縺ｮ縺ｨ縺・ceil(-log2(m)) 縺ｯ蟶ｸ縺ｫ -e 縺ｫ縺ｪ繧九・
            return Math.Max(-FloorLog2(minResolution), 0);
        }

        /// <summary>
        /// <paramref name="integerBits"/> 繝薙ャ繝医・謨ｴ謨ｰ驛ｨ縺ｧ陦ｨ迴ｾ縺ｧ縺阪ｋ霍晞屬縺ｮ逶ｮ螳会ｼ・^integerBits m・峨〒縺吶・
        /// <see cref="RequiredIntegerBits"/> 縺ｮ騾・､画鋤縺ｧ縲ゞI 縺ｧ霍晞屬縺ｨ繝薙ャ繝域焚繧堤嶌莠偵↓
        /// 蜈･蜉帙〒縺阪ｋ繧医≧縺ｫ縺吶ｋ縺溘ａ縺ｫ逕ｨ諢上＠縺ｾ縺呻ｼ医ン繝・ヨ谺・ｒ邱ｨ髮・＠縺溘ｉ霍晞屬谺・ｒ縺薙ｌ縺ｧ譖ｴ譁ｰ縺吶ｋ・峨・
        /// 雋縺ｮ蛟､縺ｯ 0 縺ｨ縺励※謇ｱ縺・∪縺吶・
        /// </summary>
        public static double MetresForIntegerBits(int integerBits)
        {
            return LogicalPrecisionValidation.PowerOfTwo(Math.Max(integerBits, 0));
        }

        /// <summary>
        /// <paramref name="fractionalBits"/> 繝薙ャ繝医・蟆乗焚驛ｨ縺ｧ蠕励ｉ繧後ｋ蛻・ｧ｣閭ｽ縺ｮ逶ｮ螳会ｼ・^-fractionalBits m・峨〒縺吶・
        /// <see cref="RequiredFractionalBits"/> 縺ｮ騾・､画鋤縺ｧ縺吶りｲ縺ｮ蛟､縺ｯ 0 縺ｨ縺励※謇ｱ縺・∪縺吶・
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
        /// 2^n 縺・value 莉･荳翫↓縺ｪ繧区怙蟆上・ n 縺ｧ縺吶・
        /// <c>Math.Log(value, 2)</c> 縺ｯ雜・ｶ企未謨ｰ縺ｮ霑台ｼｼ縺ｪ縺ｮ縺ｧ縲√∋縺堺ｹ・縺｡繧・≧縺ｩ縺ｮ蜈･蜉帙〒
        /// 1繝薙ャ繝医★繧後ｋ縺薙→縺後≠繧翫∪縺吶・EEE754 縺ｮ謖・焚驛ｨ縺九ｉ逶ｴ謗･豎ゅａ縺ｾ縺吶・
        /// </summary>
        private static int CeilLog2(double value)
        {
            int exponent = FloorLog2(value);
            return IsPowerOfTwo(value) ? exponent : exponent + 1;
        }

        /// <summary>2^n 縺・value 莉･荳九↓縺ｪ繧区怙螟ｧ縺ｮ n・・alue 縺ｮ2騾ｲ謖・焚・峨〒縺吶・/summary>
        private static int FloorLog2(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            int biasedExponent = (int)((bits >> 52) & 0x7FFL);
            if (biasedExponent == 0)
            {
                // 髱樊ｭ｣隕丞喧謨ｰ縲ゅ％縺薙〒謇ｱ縺・聞縺輔せ繧ｱ繝ｼ繝ｫ縺ｨ縺励※縺ｯ 2^-1022 譛ｪ貅縺ｧ縺ゅｊ縲・
                // 縺ｩ縺ｮ讒区・縺ｧ繧り｡ｨ迴ｾ縺ｧ縺阪↑縺・・縺ｧ荳矩剞縺ｧ鬟ｽ蜥後＆縺帙ｋ縲・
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
