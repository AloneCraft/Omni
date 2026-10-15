using System;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Core", sourceAssembly: null, sourceClassName: "LogicalBitUtility")]
    /// <summary>
    /// <see cref="Omni.Logical.Scalar"/>と<see cref="Omni.Logical.RotationScalar"/>が共有する、
    /// 生のビット操作ヘルパーです（floatとの相互変換で使う配置・丸め・最上位ビット検索）。
    /// 両型は小数部ビット数が異なるだけで同じ<see cref="Omni.Logical.Precision.TotalBits"/>ビット
    /// 2の補数レイアウトを使うため、ここに丸め処理を一本化してビット操作のバグ面を減らします。
    /// </summary>
    internal static class BitUtility
    {
        /// <summary>
        /// IEEE 754単精度値を固定小数点の分解能へ最近接偶数で丸めます。
        /// 非有限値と範囲外は失敗し、半量子以下の微小値はゼロになります。
        /// </summary>
        public static bool TryFromFloat(float value, int fractionalBits, out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;

            int bits = BitConverter.SingleToInt32Bits(value);
            bool isNegative = (bits & int.MinValue) != 0;
            int exponentBits = (bits >> 23) & 0xff;
            ulong fractionBits = (uint)bits & 0x007fffffU;
            if (exponentBits == 0xff)
            {
                return false;
            }

            if (exponentBits == 0 && fractionBits == 0UL)
            {
                return true;
            }

            ulong significand;
            int binaryExponent;
            if (exponentBits == 0)
            {
                significand = fractionBits;
                binaryExponent = -149;
            }
            else
            {
                significand = 0x00800000UL | fractionBits;
                binaryExponent = exponentBits - 127 - 23;
            }

            int shift = binaryExponent + fractionalBits;
            Omni.Logical.IntRaw magnitude;
            bool placed;
            if (shift >= 0)
            {
                placed = TryPlaceLeftShifted(significand, shift, isNegative, out magnitude);
            }
            else
            {
                placed = TryShiftRightRounded(significand, -shift, out magnitude);
            }

            if (!placed)
            {
                return false;
            }

            if (magnitude.IsZero)
            {
                return true;
            }

            if (!isNegative)
            {
                result = magnitude;
                return true;
            }

            if (magnitude == Omni.Logical.IntRaw.MinValue)
            {
                result = Omni.Logical.IntRaw.MinValue;
                return true;
            }

            return Omni.Logical.IntRaw.TryNegate(magnitude, out result);
        }

        /// <summary>
        /// IEEE 754倍精度値を固定小数点の分解能へ最近接偶数で丸めます。
        /// 非有限値と範囲外は失敗し、半量子以下の微小値はゼロになります。
        /// </summary>
        public static bool TryFromDouble(double value,int fractionalBits,out Omni.Logical.IntRaw result)
        {
            result=Omni.Logical.IntRaw.Zero;

            long signedBits=BitConverter.DoubleToInt64Bits(value);
            ulong bits=unchecked((ulong)signedBits);
            bool isNegative=(bits&0x8000000000000000UL)!=0UL;
            int exponentBits=(int)((bits>>52)&0x7ffUL);
            ulong fractionBits=bits&0x000fffffffffffffUL;
            if(exponentBits==0x7ff)
            {
                return false;
            }

            if(exponentBits==0&&fractionBits==0UL)
            {
                return true;
            }

            ulong significand;
            int binaryExponent;
            if(exponentBits==0)
            {
                significand=fractionBits;
                binaryExponent=-1074;
            }
            else
            {
                significand=0x0010000000000000UL|fractionBits;
                binaryExponent=exponentBits-1023-52;
            }

            int shift=binaryExponent+fractionalBits;
            Omni.Logical.IntRaw magnitude;
            bool placed=shift>=0
                ? TryPlaceLeftShifted(significand,shift,isNegative,out magnitude)
                : TryShiftRightRounded(significand,-shift,out magnitude);
            if(!placed)
            {
                return false;
            }

            if(magnitude.IsZero)
            {
                return true;
            }

            if(!isNegative)
            {
                result=magnitude;
                return true;
            }

            if(magnitude==Omni.Logical.IntRaw.MinValue)
            {
                result=Omni.Logical.IntRaw.MinValue;
                return true;
            }

            return Omni.Logical.IntRaw.TryNegate(magnitude,out result);
        }

        /// <summary>
        /// 固定小数点の生値を有限なIEEE 754単精度値へ変換します。
        /// 有効桁から外れるビットは最近接偶数へ丸め、有限範囲を超える場合は失敗します。
        /// </summary>
        public static bool TryToFloat(
            in Omni.Logical.IntRaw raw, int fractionalBits, out float result)
        {
            result = 0f;
            if (raw.IsZero)
            {
                return true;
            }

            bool isNegative = raw.IsNegative;
            Omni.Logical.IntRaw magnitude = raw;
            if (isNegative)
            {
                magnitude = Omni.Logical.IntRaw.NegateWrapped(raw);
            }
            int highestBit = HighestSetBitPosition(magnitude);
            int unbiasedExponent = highestBit - fractionalBits;

            uint floatBits;
            if (unbiasedExponent >= -126)
            {
                int rightShift = highestBit - 23;
                ulong significand = RoundMagnitudeToUInt64(magnitude, rightShift);
                if (significand == (1UL << 24))
                {
                    significand >>= 1;
                    unbiasedExponent++;
                }

                if (unbiasedExponent > 127)
                {
                    return false;
                }

                uint exponentBits = (uint)(unbiasedExponent + 127);
                floatBits = (exponentBits << 23) |
                            ((uint)significand & 0x007fffffU);
            }
            else
            {
                int rightShift = fractionalBits - 149;
                ulong significand = RoundMagnitudeToUInt64(magnitude, rightShift);
                if (significand == 0UL)
                {
                    return true;
                }

                if (significand >= (1UL << 23))
                {
                    floatBits = 0x00800000U;
                }
                else
                {
                    floatBits = (uint)significand;
                }
            }

            if (isNegative)
            {
                floatBits |= 0x80000000U;
            }

            result = BitConverter.Int32BitsToSingle(unchecked((int)floatBits));
            return true;
        }

        /// <summary>
        /// 固定小数点の生値を有限なIEEE 754倍精度値へ変換します。
        /// 有効桁から外れるビットは最近接偶数へ丸めます。
        /// </summary>
        public static bool TryToDouble(
            in Omni.Logical.IntRaw raw,int fractionalBits,out double result)
        {
            result=0.0;
            if(raw.IsZero)
            {
                return true;
            }

            bool isNegative=raw.IsNegative;
            Omni.Logical.IntRaw magnitude=isNegative
                ? Omni.Logical.IntRaw.NegateWrapped(raw)
                : raw;
            int highestBit=HighestSetBitPosition(magnitude);
            int unbiasedExponent=highestBit-fractionalBits;

            ulong doubleBits;
            if(unbiasedExponent>=-1022)
            {
                int rightShift=highestBit-52;
                ulong significand=RoundMagnitudeToUInt64(magnitude,rightShift);
                if(significand==(1UL<<53))
                {
                    significand>>=1;
                    unbiasedExponent++;
                }

                if(unbiasedExponent>1023)
                {
                    return false;
                }

                ulong exponent=(ulong)(unbiasedExponent+1023);
                doubleBits=(exponent<<52)|(significand&0x000fffffffffffffUL);
            }
            else
            {
                int rightShift=fractionalBits-1074;
                ulong significand=RoundMagnitudeToUInt64(magnitude,rightShift);
                if(significand==0UL)
                {
                    return true;
                }

                doubleBits=significand>=(1UL<<52)
                    ? 0x0010000000000000UL
                    : significand;
            }

            if(isNegative)
            {
                doubleBits|=0x8000000000000000UL;
            }

            result=BitConverter.Int64BitsToDouble(unchecked((long)doubleBits));
            return true;
        }

        /// <summary>
        /// 符号なし有効数字を、非負のシフト量だけ
        /// 左へ配置した符号なし<see cref="Omni.Logical.Precision.TotalBits"/>ビット絶対値を試みます。
        /// 符号ビット（最上位limbのbit63）まで到達する場合は、負の最小値を構築するときだけ許可します。
        /// </summary>
        public static bool TryPlaceLeftShifted(
            ulong significand, int shift, bool allowMinValue, out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            if (shift < 0)
            {
                return false;
            }

            int limbShift = shift / 64;
            int bitShift = shift % 64;

            ulong low = bitShift == 0 ? significand : unchecked(significand << bitShift);
            ulong high = bitShift == 0 ? 0UL : significand >> (64 - bitShift);

            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            if (!TryPlace(limbs, limbShift, low) ||
                !TryPlace(limbs, limbShift + 1, high))
            {
                return false;
            }

            var placed = new Omni.Logical.IntRaw(limbs);

            // 符号ビットまで到達した絶対値は、負の最小値を構築する場合だけ許可する。
            if (placed.IsNegative && (!allowMinValue || placed != Omni.Logical.IntRaw.MinValue))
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

        private static bool TryShiftRightRounded(
            ulong significand, int rightShift, out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            if (rightShift >= 64)
            {
                // C#の64bitシフト折り返しを避け、ちょうど半分は偶数のゼロへ丸めます。
                if (rightShift == 64 && significand > (1UL << 63))
                {
                    result = new Omni.Logical.IntRaw(1UL, 0UL);
                }
                return true;
            }

            ulong quotient = significand >> rightShift;
            if (rightShift > 0)
            {
                ulong remainder = significand & ((1UL << rightShift) - 1UL);
                ulong half = 1UL << (rightShift - 1);
                if (remainder > half || (remainder == half && (quotient & 1UL) != 0UL))
                {
                    quotient++;
                }
            }

            result = new Omni.Logical.IntRaw(quotient, 0UL);
            return true;
        }

        /// <summary>
        /// 指定したビット位置のみが立った正のべき乗2を<see cref="Omni.Logical.IntRaw"/>として構築します。
        /// 有効範囲は 0 〜 <see cref="Omni.Logical.Precision.TotalBits"/>-2 です
        /// （最上位ビットは符号ビットのため除外）。
        /// </summary>
        public static bool TryBuildPositivePowerOfTwoRaw(int bitPosition, out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            if (bitPosition < 0 || bitPosition > Omni.Logical.Precision.TotalBits - 2)
            {
                return false;
            }

            int limbIndex = bitPosition / 64;
            int bitIndex = bitPosition % 64;
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            limbs[limbIndex] = 1UL << bitIndex;
            result = new Omni.Logical.IntRaw(limbs);
            return true;
        }

        /// <summary>
        /// 符号なし絶対値を指定ビット数だけ右へずらし、最近接偶数で丸めた下位64ビットを返します。
        /// 負のシフトは左シフトとして扱います。
        /// </summary>
        private static ulong RoundMagnitudeToUInt64(
            in Omni.Logical.IntRaw magnitude, int rightShift)
        {
            if (rightShift <= 0)
            {
                return magnitude.GetLimb(0) << -rightShift;
            }

            int limbIndex = rightShift / 64;
            int bitIndex = rightShift % 64;
            ulong truncated = magnitude.GetLimb(limbIndex) >> bitIndex;
            if (bitIndex != 0)
            {
                truncated |= magnitude.GetLimb(limbIndex + 1) << (64 - bitIndex);
            }

            bool halfwayBit = IsBitSet(magnitude, rightShift - 1);
            bool hasLowerBits = HasAnySetBitBelow(magnitude, rightShift - 1);
            if (halfwayBit && (hasLowerBits || (truncated & 1UL) != 0UL))
            {
                truncated++;
            }

            return truncated;
        }

        private static bool IsBitSet(in Omni.Logical.IntRaw value, int bitPosition)
        {
            if (bitPosition < 0 || bitPosition >= Omni.Logical.Precision.TotalBits)
            {
                return false;
            }

            int limbIndex = bitPosition / 64;
            int bitIndex = bitPosition % 64;
            return (value.GetLimb(limbIndex) & (1UL << bitIndex)) != 0UL;
        }

        private static bool HasAnySetBitBelow(
            in Omni.Logical.IntRaw value, int bitPositionExclusive)
        {
            if (bitPositionExclusive <= 0)
            {
                return false;
            }

            int fullLimbs = bitPositionExclusive / 64;
            for (int i = 0; i < fullLimbs; i++)
            {
                if (value.GetLimb(i) != 0UL)
                {
                    return true;
                }
            }

            int remainingBits = bitPositionExclusive % 64;
            if (remainingBits == 0)
            {
                return false;
            }

            ulong mask = (1UL << remainingBits) - 1UL;
            return (value.GetLimb(fullLimbs) & mask) != 0UL;
        }

        /// <summary>
        /// 符号なし絶対値の最上位セットビット位置
        /// （0 〜 <see cref="Omni.Logical.Precision.TotalBits"/>-1）を返します。
        /// magnitudeがゼロの場合は0を返します。
        /// </summary>
        public static int HighestSetBitPosition(in Omni.Logical.IntRaw magnitude)
        {
            for (int i = Omni.Logical.Precision.LimbCount - 1; i >= 0; i--)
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

            return global::System.Math.Max(position, 0);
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
