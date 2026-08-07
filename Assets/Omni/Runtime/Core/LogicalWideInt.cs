using System;

namespace Omni.Core
{
    /// <summary>
    /// 符号付き<see cref="LogicalPrecision.WideBits"/>ビット2の補数整数です。
    /// 64ビットlimbを<see cref="LogicalPrecision.WideLimbCount"/>本並べて格納します。
    /// Scale系の乗算・Quaternion合成で使う中間Accumulatorです
    /// （<see cref="LogicalIntRaw"/>同士の積は最大でも 2*TotalBits-1 ビットで厳密に表現できるため、
    /// 倍幅は単一の積に加えて複数項の合成にも十分なheadroomを持ちます）。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// <para>
    /// limbフィールドの宣言・構築・読み出しは <c>LogicalLimbs.Generated.cs</c> にあります。
    /// </para>
    /// </summary>
    public readonly partial struct LogicalWideInt : IEquatable<LogicalWideInt>
    {
        private const ulong SignBitMask = 0x8000000000000000UL;

        /// <summary>ゼロ値です。</summary>
        public static readonly LogicalWideInt Zero = default;

        /// <summary>表現可能な最大値（2^(WideBits-1) - 1）です。</summary>
        public static readonly LogicalWideInt MaxValue = BuildMaxValue();

        /// <summary>表現可能な最小値（-2^(WideBits-1)）です。</summary>
        public static readonly LogicalWideInt MinValue = BuildMinValue();

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => (GetLimb(LogicalPrecision.WideLimbCount - 1) & SignBitMask) != 0UL;

        /// <summary>
        /// 符号付き<see cref="LogicalPrecision.TotalBits"/>ビット同士の積を厳密な倍幅結果として計算します。
        /// TotalBits × TotalBits の符号付き積は必ず倍幅に収まるため、
        /// このメソッドはオーバーフローしません（Try接頭辞なし）。
        /// </summary>
        /// <param name="left">左辺値。</param>
        /// <param name="right">右辺値。</param>
        /// <returns>厳密な積。</returns>
        public static LogicalWideInt FromSignedProduct(in LogicalIntRaw left, in LogicalIntRaw right)
        {
            bool resultNegative = left.IsNegative != right.IsNegative;

            LogicalIntRaw magnitudeLeft = left.IsNegative ? LogicalIntRaw.NegateWrapped(left) : left;
            LogicalIntRaw magnitudeRight = right.IsNegative ? LogicalIntRaw.NegateWrapped(right) : right;

            Span<ulong> aLimbs = stackalloc ulong[LogicalPrecision.LimbCount];
            Span<ulong> bLimbs = stackalloc ulong[LogicalPrecision.LimbCount];
            magnitudeLeft.CopyTo(aLimbs);
            magnitudeRight.CopyTo(bLimbs);

            Span<ulong> accumulator = stackalloc ulong[LogicalPrecision.WideLimbCount];
            for (int i = 0; i < LogicalPrecision.LimbCount; i++)
            {
                if (aLimbs[i] == 0UL)
                {
                    continue;
                }

                for (int j = 0; j < LogicalPrecision.LimbCount; j++)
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

            var magnitudeProduct = new LogicalWideInt(accumulator);
            return resultNegative ? NegateWrapped(magnitudeProduct) : magnitudeProduct;
        }

        /// <summary>
        /// 加算を試みます。
        /// </summary>
        public static bool TryAdd(in LogicalWideInt left, in LogicalWideInt right, out LogicalWideInt result)
        {
            Span<ulong> sum = stackalloc ulong[LogicalPrecision.WideLimbCount];
            ulong carry = 0UL;
            for (int i = 0; i < LogicalPrecision.WideLimbCount; i++)
            {
                sum[i] = LogicalIntRaw.AddWithCarry(left.GetLimb(i), right.GetLimb(i), carry, out carry);
            }

            result = new LogicalWideInt(sum);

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
        public static bool TrySubtract(in LogicalWideInt left, in LogicalWideInt right, out LogicalWideInt result)
        {
            LogicalWideInt negatedRight = NegateWrapped(right);

            Span<ulong> sum = stackalloc ulong[LogicalPrecision.WideLimbCount];
            ulong carry = 0UL;
            for (int i = 0; i < LogicalPrecision.WideLimbCount; i++)
            {
                sum[i] = LogicalIntRaw.AddWithCarry(left.GetLimb(i), negatedRight.GetLimb(i), carry, out carry);
            }

            result = new LogicalWideInt(sum);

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
        public static bool TryNegate(in LogicalWideInt value, out LogicalWideInt result)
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
        /// <see cref="LogicalPrecision.TotalBits"/>ビット符号付き整数へ収めます。
        /// 丸め対象の絶対値に対して丸めを行い符号を再適用するため、
        /// 2の補数の直接算術シフトによる負方向バイアスを避けます。結果が
        /// TotalBitsビット符号付き範囲を超える場合は失敗します。
        /// </summary>
        /// <param name="value">丸める対象のWide値。</param>
        /// <param name="fractionalBitsToRemove">切り捨てる下位ビット数（0以上）。</param>
        /// <param name="result">丸め結果。失敗時はゼロ。</param>
        /// <returns>TotalBitsビット符号付き範囲に収まる場合はtrue。</returns>
        public static bool TryRoundToScaleInt(
            in LogicalWideInt value, int fractionalBitsToRemove, out LogicalIntRaw result)
        {
            result = LogicalIntRaw.Zero;
            if (fractionalBitsToRemove < 0)
            {
                return false;
            }

            bool negative = value.IsNegative;
            LogicalWideInt magnitude = negative ? NegateWrapped(value) : value;

            if (!TryShiftRightRoundToNearestEven(magnitude, fractionalBitsToRemove, out LogicalWideInt rounded))
            {
                return false;
            }

            // 下位 LimbCount 本より上に残っているビットは、TotalBits へ落とせない桁。
            for (int i = LogicalPrecision.LimbCount; i < LogicalPrecision.WideLimbCount; i++)
            {
                if (rounded.GetLimb(i) != 0UL)
                {
                    return false;
                }
            }

            Span<ulong> lowLimbs = stackalloc ulong[LogicalPrecision.LimbCount];
            for (int i = 0; i < LogicalPrecision.LimbCount; i++)
            {
                lowLimbs[i] = rounded.GetLimb(i);
            }

            var magnitudeAsScaleInt = new LogicalIntRaw(lowLimbs);

            if (negative)
            {
                if (magnitudeAsScaleInt.Equals(LogicalIntRaw.MinValue))
                {
                    // 絶対値がちょうど2^(TotalBits-1)（符号ビットのみ）の場合、2の補数の最大負数は
                    // 反転しても自身に戻る性質を利用してLogicalIntRaw.MinValueをそのまま返す。
                    result = LogicalIntRaw.MinValue;
                    return true;
                }

                if (magnitudeAsScaleInt.IsNegative)
                {
                    return false;
                }

                return LogicalIntRaw.TryNegate(magnitudeAsScaleInt, out result);
            }

            if (magnitudeAsScaleInt.IsNegative)
            {
                return false;
            }

            result = magnitudeAsScaleInt;
            return true;
        }

        private static bool TryShiftRightRoundToNearestEven(
            in LogicalWideInt magnitude, int shiftAmount, out LogicalWideInt result)
        {
            if (shiftAmount <= 0)
            {
                result = magnitude;
                return true;
            }

            if (shiftAmount >= LogicalPrecision.WideBits)
            {
                result = Zero;
                return true;
            }

            LogicalWideInt truncated = ShiftRightLogical(magnitude, shiftAmount);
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

        private static bool TryAddOne(in LogicalWideInt value, out LogicalWideInt result)
        {
            Span<ulong> sum = stackalloc ulong[LogicalPrecision.WideLimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < LogicalPrecision.WideLimbCount; i++)
            {
                sum[i] = LogicalIntRaw.AddWithCarry(value.GetLimb(i), 0UL, carry, out carry);
            }

            result = new LogicalWideInt(sum);

            // 最上位limbから溢れたキャリーは倍幅にも収まらなかったということ。
            return carry == 0UL;
        }

        private static LogicalWideInt ShiftRightLogical(in LogicalWideInt value, int shiftAmount)
        {
            if (shiftAmount <= 0)
            {
                return value;
            }

            if (shiftAmount >= LogicalPrecision.WideBits)
            {
                return Zero;
            }

            int limbShift = shiftAmount / 64;
            int bitShift = shiftAmount % 64;

            Span<ulong> shifted = stackalloc ulong[LogicalPrecision.WideLimbCount];
            for (int i = 0; i < LogicalPrecision.WideLimbCount; i++)
            {
                // 論理シフトなので、上位側からはみ出した位置はゼロ
                // （GetLimb が範囲外にゼロを返すのでそのまま使える）。
                ulong low = value.GetLimb(i + limbShift);
                ulong high = value.GetLimb(i + limbShift + 1);
                shifted[i] = bitShift == 0 ? low : (low >> bitShift) | (high << (64 - bitShift));
            }

            return new LogicalWideInt(shifted);
        }

        private static bool IsBitSet(in LogicalWideInt value, int bitPosition)
        {
            if (bitPosition < 0 || bitPosition >= LogicalPrecision.WideBits)
            {
                return false;
            }

            ulong limb = value.GetLimb(bitPosition / 64);
            int bitIndex = bitPosition % 64;
            return ((limb >> bitIndex) & 1UL) != 0UL;
        }

        private static bool HasAnySetBitBelow(in LogicalWideInt value, int bitPosition)
        {
            if (bitPosition <= 0)
            {
                return false;
            }

            if (bitPosition > LogicalPrecision.WideBits)
            {
                bitPosition = LogicalPrecision.WideBits;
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

            if (bitIndex > 0 && limbIndex < LogicalPrecision.WideLimbCount)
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
        /// mod 2^<see cref="LogicalPrecision.WideBits"/>で行います。
        /// MinValueに対しては自己反転となります（<see cref="LogicalIntRaw.NegateWrapped"/>と同じ考え方）。
        /// </summary>
        internal static LogicalWideInt NegateWrapped(in LogicalWideInt value)
        {
            Span<ulong> negated = stackalloc ulong[LogicalPrecision.WideLimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < LogicalPrecision.WideLimbCount; i++)
            {
                negated[i] = LogicalIntRaw.AddWithCarry(~value.GetLimb(i), 0UL, carry, out carry);
            }

            return new LogicalWideInt(negated);
        }

        /// <summary>
        /// 64ビット×64ビットの符号なし乗算を128ビット結果（high, low）として計算します
        /// （Knuthのアルゴリズムに基づく標準的な分割乗算）。
        /// </summary>
        private static void Multiply64(ulong a, ulong b, out ulong high, out ulong low)
        {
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
            return obj is LogicalWideInt other && Equals(other);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalWideInt left, LogicalWideInt right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalWideInt left, LogicalWideInt right) => !left.Equals(right);

        private static LogicalWideInt BuildMaxValue()
        {
            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.WideLimbCount];
            limbs.Fill(ulong.MaxValue);
            limbs[LogicalPrecision.WideLimbCount - 1] = ulong.MaxValue >> 1;
            return new LogicalWideInt(limbs);
        }

        private static LogicalWideInt BuildMinValue()
        {
            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.WideLimbCount];
            limbs[LogicalPrecision.WideLimbCount - 1] = SignBitMask;
            return new LogicalWideInt(limbs);
        }
    }
}
