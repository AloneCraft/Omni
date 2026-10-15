using System;
#if UNITY_6000_0_OR_NEWER
using Unity.Burst.Intrinsics;
#endif

namespace Omni.Logical
{
    /// <summary>
    /// 符号付き<see cref="Omni.Logical.Precision.WideBits"/>ビット2の補数整数です。
    /// 64ビットlimbを<see cref="Omni.Logical.Precision.WideLimbCount"/>本並べて格納します。
    /// Scale系の乗算・Quaternion合成で使う中間Accumulatorです
    /// （<see cref="Omni.Logical.IntRaw"/>同士の積は最大でも 2*TotalBits-1 ビットで厳密に表現できるため、
    /// 倍幅は単一の積に加えて複数項の合成にも十分なheadroomを持ちます）。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly partial struct WideInt : IEquatable<Omni.Logical.WideInt>
    {
        /// <summary>最下位64ビット（bit0-63）です。</summary>
        public readonly ulong WLimb0;

        /// <summary>bit64-127です。</summary>
        public readonly ulong WLimb1;

        /// <summary>bit128-191です。</summary>
        public readonly ulong WLimb2;

        /// <summary>bit192-255です。</summary>
        public readonly ulong WLimb3;

        /// <summary>bit256-319です。</summary>
        public readonly ulong WLimb4;

        /// <summary>最上位64ビット（bit320-383、bit63が符号ビット）です。</summary>
        public readonly ulong WLimb5;


        /// <summary>
        /// 下位limbから順に並んだスパンから構築します。
        /// 要素が足りない分はゼロ、余った分は捨てます（呼び出し側の切り詰め忘れで
        /// 例外を投げるより、上位ビットの脱落を明示的に扱う各Try APIへ任せます）。
        /// </summary>
        public WideInt(ReadOnlySpan<ulong> limbs)
        {
            WLimb0 = limbs.Length > 0 ? limbs[0] : 0UL;
            WLimb1 = limbs.Length > 1 ? limbs[1] : 0UL;
            WLimb2 = limbs.Length > 2 ? limbs[2] : 0UL;
            WLimb3 = limbs.Length > 3 ? limbs[3] : 0UL;
            WLimb4 = limbs.Length > 4 ? limbs[4] : 0UL;
            WLimb5 = limbs.Length > 5 ? limbs[5] : 0UL;
        }


        /// <summary>
        /// 指定したlimbを返します。範囲外のインデックスはゼロを返します
        /// （シフト演算が範囲外を素の値として読むため）。
        /// </summary>
        public ulong GetLimb(int index)
        {
            switch (index)
            {
                case 0: return WLimb0;
                case 1: return WLimb1;
                case 2: return WLimb2;
                case 3: return WLimb3;
                case 4: return WLimb4;
                case 5: return WLimb5;
                default: return 0UL;
            }
        }


        /// <inheritdoc/>
        public bool Equals(Omni.Logical.WideInt other)
        {
            return WLimb0 == other.WLimb0 &&
                   WLimb1 == other.WLimb1 &&
                   WLimb2 == other.WLimb2 &&
                   WLimb3 == other.WLimb3 &&
                   WLimb4 == other.WLimb4 &&
                   WLimb5 == other.WLimb5;
        }


        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hashCode = default(HashCode);
            hashCode.Add(WLimb0);
            hashCode.Add(WLimb1);
            hashCode.Add(WLimb2);
            hashCode.Add(WLimb3);
            hashCode.Add(WLimb4);
            hashCode.Add(WLimb5);
            return hashCode.ToHashCode();
        }

        private const ulong SignBitMask = 0x8000000000000000UL;

        /// <summary>ゼロ値です。</summary>
        public static readonly Omni.Logical.WideInt Zero = default;

        /// <summary>表現可能な最小値（-2^(WideBits-1)）です。</summary>
        public static readonly Omni.Logical.WideInt MinValue = BuildMinValue();

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => (GetLimb(Omni.Logical.Precision.WideLimbCount - 1) & SignBitMask) != 0UL;

        /// <summary>
        /// 符号付き<see cref="Omni.Logical.Precision.TotalBits"/>ビット同士の積を厳密な倍幅結果として計算します。
        /// TotalBits × TotalBits の符号付き積は必ず倍幅に収まるため、
        /// このメソッドはオーバーフローしません（Try接頭辞なし）。
        /// </summary>
        /// <param name="left">左辺値。</param>
        /// <param name="right">右辺値。</param>
        /// <returns>厳密な積。</returns>
        public static Omni.Logical.WideInt FromSignedProduct(in Omni.Logical.IntRaw left, in Omni.Logical.IntRaw right)
        {
            bool resultNegative = left.IsNegative != right.IsNegative;

            Omni.Logical.IntRaw magnitudeLeft = left.IsNegative ? Omni.Logical.IntRaw.NegateWrapped(left) : left;
            Omni.Logical.IntRaw magnitudeRight = right.IsNegative ? Omni.Logical.IntRaw.NegateWrapped(right) : right;

            Span<ulong> aLimbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            Span<ulong> bLimbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            magnitudeLeft.CopyTo(aLimbs);
            magnitudeRight.CopyTo(bLimbs);

            Span<ulong> accumulator = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
            {
                if (aLimbs[i] == 0UL)
                {
                    continue;
                }

                for (int j = 0; j < Omni.Logical.Precision.LimbCount; j++)
                {
                    if (bLimbs[j] == 0UL)
                    {
                        continue;
                    }

                    Multiply64(aLimbs[i], bLimbs[j], out ulong high, out ulong low);
                    AddAt(accumulator, i + j, low);
                    if (high != 0UL)
                    {
                        AddAt(accumulator, i + j + 1, high);
                    }
                }
            }

            var magnitudeProduct = new Omni.Logical.WideInt(accumulator);
            return resultNegative ? NegateWrapped(magnitudeProduct) : magnitudeProduct;
        }

        /// <summary>
        /// 加算を試みます。
        /// </summary>
        public static bool TryAdd(in Omni.Logical.WideInt left, in Omni.Logical.WideInt right, out Omni.Logical.WideInt result)
        {
            Span<ulong> sum = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            ulong carry = 0UL;
            for (int i = 0; i < Omni.Logical.Precision.WideLimbCount; i++)
            {
                sum[i] = Omni.Logical.IntRaw.AddWithCarry(left.GetLimb(i), right.GetLimb(i), carry, out carry);
            }

            result = new Omni.Logical.WideInt(sum);

            bool leftNegative = left.IsNegative;
            bool overflow = leftNegative == right.IsNegative && result.IsNegative != leftNegative;
            if (overflow)
            {
                result = Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 減算を試みます。
        /// </summary>
        public static bool TrySubtract(in Omni.Logical.WideInt left, in Omni.Logical.WideInt right, out Omni.Logical.WideInt result)
        {
            Omni.Logical.WideInt negatedRight = NegateWrapped(right);

            Span<ulong> sum = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            ulong carry = 0UL;
            for (int i = 0; i < Omni.Logical.Precision.WideLimbCount; i++)
            {
                sum[i] = Omni.Logical.IntRaw.AddWithCarry(left.GetLimb(i), negatedRight.GetLimb(i), carry, out carry);
            }

            result = new Omni.Logical.WideInt(sum);

            bool overflow = left.IsNegative != right.IsNegative && result.IsNegative != left.IsNegative;
            if (overflow)
            {
                result = Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 符号反転を試みます。MinValue（-2^(WideBits-1)）の反転は失敗します。
        /// </summary>
        public static bool TryNegate(in Omni.Logical.WideInt value, out Omni.Logical.WideInt result)
        {
            if (value.Equals(MinValue))
            {
                result = Zero;
                return false;
            }

            result = NegateWrapped(value);
            return true;
        }

        /// <summary>
        /// このWide値を最近接偶数丸めで<paramref name="fractionalBitsToRemove"/>ビット右へ丸め、
        /// <see cref="Omni.Logical.Precision.TotalBits"/>ビット符号付き整数へ収めます。
        /// 丸め対象の絶対値に対して丸めを行い符号を再適用するため、
        /// 2の補数の直接算術シフトによる負方向バイアスを避けます。結果が
        /// TotalBitsビット符号付き範囲を超える場合は失敗します。
        /// </summary>
        /// <param name="value">丸める対象のWide値。</param>
        /// <param name="fractionalBitsToRemove">切り捨てる下位ビット数（0以上）。</param>
        /// <param name="result">丸め結果。失敗時はゼロ。</param>
        /// <returns>TotalBitsビット符号付き範囲に収まる場合はtrue。</returns>
        public static bool TryRoundToScaleInt(
            in Omni.Logical.WideInt value, int fractionalBitsToRemove, out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            if (fractionalBitsToRemove < 0)
            {
                return false;
            }

            bool negative = value.IsNegative;
            Omni.Logical.WideInt magnitude = negative ? NegateWrapped(value) : value;

            if (!TryShiftRightRoundToNearestEven(magnitude, fractionalBitsToRemove, out Omni.Logical.WideInt rounded))
            {
                return false;
            }

            // 下位 LimbCount 本より上に残っているビットは、TotalBits へ落とせない桁。
            for (int i = Omni.Logical.Precision.LimbCount; i < Omni.Logical.Precision.WideLimbCount; i++)
            {
                if (rounded.GetLimb(i) != 0UL)
                {
                    return false;
                }
            }

            Span<ulong> lowLimbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
            {
                lowLimbs[i] = rounded.GetLimb(i);
            }

            var magnitudeAsScaleInt = new Omni.Logical.IntRaw(lowLimbs);

            if (negative)
            {
                if (magnitudeAsScaleInt.Equals(Omni.Logical.IntRaw.MinValue))
                {
                    // 絶対値がちょうど2^(TotalBits-1)（符号ビットのみ）の場合、2の補数の最大負数は
                    // 反転しても自身に戻る性質を利用してLogicalIntRaw.MinValueをそのまま返す。
                    result = Omni.Logical.IntRaw.MinValue;
                    return true;
                }

                if (magnitudeAsScaleInt.IsNegative)
                {
                    return false;
                }

                return Omni.Logical.IntRaw.TryNegate(magnitudeAsScaleInt, out result);
            }

            if (magnitudeAsScaleInt.IsNegative)
            {
                return false;
            }

            result = magnitudeAsScaleInt;
            return true;
        }

        private static bool TryShiftRightRoundToNearestEven(
            in Omni.Logical.WideInt magnitude, int shiftAmount, out Omni.Logical.WideInt result)
        {
            if (shiftAmount <= 0)
            {
                result = magnitude;
                return true;
            }

            if (shiftAmount >= Omni.Logical.Precision.WideBits)
            {
                result = Zero;
                return true;
            }

            Omni.Logical.WideInt truncated = ShiftRight(magnitude, shiftAmount);
            bool roundBitSet = IsBitSet(magnitude, shiftAmount - 1);
            bool stickyBitSet = HasAnySetBitBelow(magnitude, shiftAmount - 1);
            bool truncatedIsOdd = (truncated.GetLimb(0) & 1UL) != 0UL;

            bool roundUp = roundBitSet && (stickyBitSet || truncatedIsOdd);
            if (!roundUp)
            {
                result = truncated;
                return true;
            }

            return TryAddOne(truncated, out result);
        }

        private static bool TryAddOne(in Omni.Logical.WideInt value, out Omni.Logical.WideInt result)
        {
            Span<ulong> sum = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < Omni.Logical.Precision.WideLimbCount; i++)
            {
                sum[i] = Omni.Logical.IntRaw.AddWithCarry(value.GetLimb(i), 0UL, carry, out carry);
            }

            result = new Omni.Logical.WideInt(sum);

            // 最上位limbから溢れたキャリーは倍幅にも収まらなかったということ。
            return carry == 0UL;
        }

        private static Omni.Logical.WideInt ShiftRight(in Omni.Logical.WideInt value, int shiftAmount)
        {
            if (shiftAmount <= 0)
            {
                return value;
            }

            if (shiftAmount >= Omni.Logical.Precision.WideBits)
            {
                return Zero;
            }

            int limbShift = shiftAmount / 64;
            int bitShift = shiftAmount % 64;

            Span<ulong> shifted = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            for (int i = 0; i < Omni.Logical.Precision.WideLimbCount; i++)
            {
                // 論理シフトなので、上位側からはみ出した位置はゼロ
                // （GetLimb が範囲外にゼロを返すのでそのまま使える）。
                ulong low = value.GetLimb(i + limbShift);
                ulong high = value.GetLimb(i + limbShift + 1);
                shifted[i] = bitShift == 0 ? low : (low >> bitShift) | (high << (64 - bitShift));
            }

            return new Omni.Logical.WideInt(shifted);
        }

        private static bool IsBitSet(in Omni.Logical.WideInt value, int bitPosition)
        {
            if (bitPosition < 0 || bitPosition >= Omni.Logical.Precision.WideBits)
            {
                return false;
            }

            ulong limb = value.GetLimb(bitPosition / 64);
            int bitIndex = bitPosition % 64;
            return ((limb >> bitIndex) & 1UL) != 0UL;
        }

        private static bool HasAnySetBitBelow(in Omni.Logical.WideInt value, int bitPosition)
        {
            if (bitPosition <= 0)
            {
                return false;
            }

            if (bitPosition > Omni.Logical.Precision.WideBits)
            {
                bitPosition = Omni.Logical.Precision.WideBits;
            }

            int limbIndex = bitPosition / 64;
            int bitIndex = bitPosition % 64;

            for (int i = 0; i < limbIndex; i++)
            {
                if (value.GetLimb(i) != 0UL)
                {
                    return true;
                }
            }

            if (bitIndex > 0 && limbIndex < Omni.Logical.Precision.WideLimbCount)
            {
                ulong mask = (1UL << bitIndex) - 1UL;
                if ((value.GetLimb(limbIndex) & mask) != 0UL)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 生のビットパターンに対して2の補数の符号反転を
        /// mod 2^<see cref="Omni.Logical.Precision.WideBits"/>で行います。
        /// MinValueに対しては自己反転となります（<see cref="Omni.Logical.IntRaw.NegateWrapped"/>と同じ考え方）。
        /// </summary>
        internal static Omni.Logical.WideInt NegateWrapped(in Omni.Logical.WideInt value)
        {
            Span<ulong> negated = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < Omni.Logical.Precision.WideLimbCount; i++)
            {
                negated[i] = Omni.Logical.IntRaw.AddWithCarry(~value.GetLimb(i), 0UL, carry, out carry);
            }

            return new Omni.Logical.WideInt(negated);
        }

        /// <summary>
        /// 64ビット×64ビットの符号なし乗算を128ビット結果（high, low）として計算します
        /// （Knuthのアルゴリズムに基づく標準的な分割乗算）。
        /// </summary>
        private static void Multiply64(
            ulong a,
            ulong b,
            out ulong high,
            out ulong low)
        {
#if UNITY_6000_0_OR_NEWER
            // Burst maps this to the native x86_64 or AArch64 full-width
            // multiply. Common also supplies the portable managed fallback.
            low = Common.umul128(a, b, out high);
#else
            ulong a0 = (uint)a;
            ulong a1 = a >> 32;
            ulong b0 = (uint)b;
            ulong b1 = b >> 32;

            ulong t = a0 * b0;
            ulong w0 = (uint)t;
            ulong k = t >> 32;

            t = (a1 * b0) + k;
            ulong w1 = (uint)t;
            ulong w2 = t >> 32;

            t = (a0 * b1) + w1;
            k = t >> 32;

            low = (t << 32) | w0;
            high = (a1 * b1) + w2 + k;
#endif
        }

        /// <summary>
        /// アキュムレータの指定位置へ加算し、繰り上がりを上位limbへ伝播します。
        /// </summary>
        private static void AddAt(Span<ulong> accumulator, int index, ulong value)
        {
            while (value != 0UL && index < accumulator.Length)
            {
                ulong sum = accumulator[index] + value;
                bool carry = sum < accumulator[index];
                accumulator[index] = sum;
                value = carry ? 1UL : 0UL;
                index++;
            }
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is Omni.Logical.WideInt other && Equals(other);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.WideInt left, Omni.Logical.WideInt right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.WideInt left, Omni.Logical.WideInt right) => !left.Equals(right);

        private static Omni.Logical.WideInt BuildMinValue()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.WideLimbCount];
            limbs[Omni.Logical.Precision.WideLimbCount - 1] = SignBitMask;
            return new Omni.Logical.WideInt(limbs);
        }
    }
}
