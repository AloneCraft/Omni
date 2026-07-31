using System;

namespace Omni.Core
{
    /// <summary>
    /// 符号付き<see cref="LogicalPrecision.TotalBits"/>ビット2の補数整数です。
    /// 64ビットlimbを<see cref="LogicalPrecision.LimbCount"/>本並べて格納します。
    /// Limb0が最下位64ビット、最上位limbのbit63が符号ビットです。
    /// Scale系の型（<see cref="LogicalScalar"/>等）の生表現として使う共通の整数演算基盤です。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// <para>
    /// limbフィールドの宣言・構築・読み出しは <c>LogicalLimbs.Generated.cs</c> にあります。
    /// このファイルの演算は本数に依存しないよう <see cref="LogicalPrecision.LimbCount"/> で回します。
    /// </para>
    /// </summary>
    public readonly partial struct LogicalIntRaw : IEquatable<LogicalIntRaw>, IComparable<LogicalIntRaw>
    {
        private const ulong SignBitMask = 0x8000000000000000UL;

        /// <summary>ゼロ値です。</summary>
        public static readonly LogicalIntRaw Zero = default;

        /// <summary>1を表す値です。</summary>
        public static readonly LogicalIntRaw One = BuildOne();

        /// <summary>表現可能な最大値（2^(TotalBits-1) - 1）です。</summary>
        public static readonly LogicalIntRaw MaxValue = BuildMaxValue();

        /// <summary>表現可能な最小値（-2^(TotalBits-1)）です。</summary>
        public static readonly LogicalIntRaw MinValue = BuildMinValue();

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => (GetLimb(LogicalPrecision.LimbCount - 1) & SignBitMask) != 0UL;

        /// <summary>この値がゼロであればtrueです。</summary>
        public bool IsZero
        {
            get
            {
                for (int i = 0; i < LogicalPrecision.LimbCount; i++)
                {
                    if (GetLimb(i) != 0UL)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        /// <summary>
        /// Limb0から順に<see cref="LogicalPrecision.LimbCount"/>要素のulong配列へパックします
        /// （Unity SerializeField用。個別ulongフィールドの代わりに配列でまとめる）。
        /// </summary>
        public ulong[] ToLimbArray()
        {
            var limbs = new ulong[LogicalPrecision.LimbCount];
            for (int i = 0; i < limbs.Length; i++)
            {
                limbs[i] = GetLimb(i);
            }

            return limbs;
        }

        /// <summary>
        /// Limb0順のulong配列から復元します。
        /// nullまたは要素数が<see cref="LogicalPrecision.LimbCount"/>でない場合はゼロを返します
        /// （破損したシリアライズデータに対する安全側フォールバック）。
        /// <para>
        /// 設定変更で幅が変わった配列はここではなく <see cref="LogicalPrecisionMigration"/> が扱います。
        /// ここで黙って詰め直すと、旧フォーマットのビット列を新フォーマットとして
        /// 誤解釈した値が正しい値の顔をして通ってしまいます。
        /// </para>
        /// </summary>
        public static LogicalIntRaw FromLimbArray(ulong[] limbs)
        {
            if (limbs == null || limbs.Length != LogicalPrecision.LimbCount)
            {
                return Zero;
            }

            return new LogicalIntRaw(limbs);
        }

        /// <summary>
        /// 加算を試みます。同符号の加算で結果の符号が反転した場合はオーバーフローです。
        /// </summary>
        /// <param name="left">左辺値。</param>
        /// <param name="right">右辺値。</param>
        /// <param name="result">加算結果。オーバーフロー時はゼロ。</param>
        /// <returns>オーバーフローしなかった場合はtrue。</returns>
        public static bool TryAdd(in LogicalIntRaw left, in LogicalIntRaw right, out LogicalIntRaw result)
        {
            Span<ulong> sum = stackalloc ulong[LogicalPrecision.LimbCount];
            AddInto(left, right, 0UL, sum);
            result = new LogicalIntRaw(sum);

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
        /// 減算を試みます。左辺と右辺の符号が異なり、かつ結果の符号が左辺と異なる場合はオーバーフローです。
        /// </summary>
        /// <param name="left">左辺値。</param>
        /// <param name="right">右辺値。</param>
        /// <param name="result">減算結果。オーバーフロー時はゼロ。</param>
        /// <returns>オーバーフローしなかった場合はtrue。</returns>
        public static bool TrySubtract(in LogicalIntRaw left, in LogicalIntRaw right, out LogicalIntRaw result)
        {
            // NegateWrappedはMinValueに対しても（自己反転のビットパターンとして）
            // mod 2^TotalBitsで正しい結果を返すため、TryNegateのMinValueガードを経由せず
            // 直接使う。オーバーフロー判定は下の符号比較で別途行う。
            LogicalIntRaw negatedRight = NegateWrapped(right);

            Span<ulong> sum = stackalloc ulong[LogicalPrecision.LimbCount];
            AddInto(left, negatedRight, 0UL, sum);
            result = new LogicalIntRaw(sum);

            bool leftNegative = left.IsNegative;
            bool overflow = leftNegative != right.IsNegative && result.IsNegative != leftNegative;
            if (overflow)
            {
                result = Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 符号反転を試みます。MinValue（-2^(TotalBits-1)）の反転は
        /// +2^(TotalBits-1)が表現不可のため失敗します。
        /// </summary>
        /// <param name="value">反転する値。</param>
        /// <param name="result">反転結果。失敗時はゼロ。</param>
        /// <returns>表現可能な場合はtrue。</returns>
        public static bool TryNegate(in LogicalIntRaw value, out LogicalIntRaw result)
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
        /// 算術右シフト（符号保持）を行います。shiftAmountは負値なら無変換、
        /// <see cref="LogicalPrecision.TotalBits"/>以上なら符号で埋め尽くした値
        /// （0または全ビット1）を返します。
        /// </summary>
        /// <param name="value">シフトする値。</param>
        /// <param name="shiftAmount">シフトするビット数。</param>
        /// <returns>シフト後の値。</returns>
        public static LogicalIntRaw ShiftRightArithmetic(in LogicalIntRaw value, int shiftAmount)
        {
            if (shiftAmount <= 0)
            {
                return value;
            }

            ulong fill = value.IsNegative ? ulong.MaxValue : 0UL;
            Span<ulong> shifted = stackalloc ulong[LogicalPrecision.LimbCount];

            if (shiftAmount >= LogicalPrecision.TotalBits)
            {
                shifted.Fill(fill);
                return new LogicalIntRaw(shifted);
            }

            int limbShift = shiftAmount / 64;
            int bitShift = shiftAmount % 64;

            for (int i = 0; i < LogicalPrecision.LimbCount; i++)
            {
                // 上位側からはみ出した位置は符号ビットで埋める（算術シフトの定義）。
                ulong low = LimbOrFill(value, i + limbShift, fill);
                ulong high = LimbOrFill(value, i + limbShift + 1, fill);
                shifted[i] = bitShift == 0 ? low : (low >> bitShift) | (high << (64 - bitShift));
            }

            return new LogicalIntRaw(shifted);
        }

        /// <summary>
        /// 生のビットパターンに対して2の補数の符号反転（全ビット反転+1）を
        /// mod 2^<see cref="LogicalPrecision.TotalBits"/>で行います。
        /// MinValueに対しては自己反転（同じビットパターンに戻る）となり、これは
        /// 符号なし絶対値2^(TotalBits-1)を表す既定の性質として意図的に利用されます
        /// （<see cref="TryNegate"/>のような「単体として表現可能か」の検証はここでは行いません）。
        /// </summary>
        internal static LogicalIntRaw NegateWrapped(in LogicalIntRaw value)
        {
            Span<ulong> negated = stackalloc ulong[LogicalPrecision.LimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < LogicalPrecision.LimbCount; i++)
            {
                negated[i] = AddWithCarry(~value.GetLimb(i), 0UL, carry, out carry);
            }

            return new LogicalIntRaw(negated);
        }

        /// <summary>
        /// 3つのulongを加算し、繰り上がりを検出します（a + b + carryIn、キャリーは常に0か1）。
        /// </summary>
        internal static ulong AddWithCarry(ulong a, ulong b, ulong carryIn, out ulong carryOut)
        {
            ulong sum = a + b;
            ulong carry1 = sum < a ? 1UL : 0UL;
            ulong result = sum + carryIn;
            ulong carry2 = result < sum ? 1UL : 0UL;
            carryOut = carry1 + carry2;
            return result;
        }

        /// <inheritdoc/>
        public int CompareTo(LogicalIntRaw other)
        {
            bool thisNegative = IsNegative;
            bool otherNegative = other.IsNegative;
            if (thisNegative != otherNegative)
            {
                return thisNegative ? -1 : 1;
            }

            // 同符号なら2の補数のビット列をそのまま符号なしとして上位limbから比べれば
            // 大小関係が一致する（負同士でも上位ビットが揃っているため）。
            for (int i = LogicalPrecision.LimbCount - 1; i >= 0; i--)
            {
                int comparison = GetLimb(i).CompareTo(other.GetLimb(i));
                if (comparison != 0)
                {
                    return comparison;
                }
            }

            return 0;
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is LogicalIntRaw other && Equals(other);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalIntRaw left, LogicalIntRaw right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalIntRaw left, LogicalIntRaw right) => !left.Equals(right);

        /// <summary>左辺が小さい場合はtrueです。</summary>
        public static bool operator <(LogicalIntRaw left, LogicalIntRaw right) => left.CompareTo(right) < 0;

        /// <summary>左辺が大きい場合はtrueです。</summary>
        public static bool operator >(LogicalIntRaw left, LogicalIntRaw right) => left.CompareTo(right) > 0;

        /// <summary>左辺が同じか小さい場合はtrueです。</summary>
        public static bool operator <=(LogicalIntRaw left, LogicalIntRaw right) => left.CompareTo(right) <= 0;

        /// <summary>左辺が同じか大きい場合はtrueです。</summary>
        public static bool operator >=(LogicalIntRaw left, LogicalIntRaw right) => left.CompareTo(right) >= 0;

        /// <summary>
        /// left + right + carryIn を destination へ書き込みます（結果は mod 2^TotalBits）。
        /// </summary>
        private static void AddInto(
            in LogicalIntRaw left, in LogicalIntRaw right, ulong carryIn, Span<ulong> destination)
        {
            ulong carry = carryIn;
            for (int i = 0; i < LogicalPrecision.LimbCount; i++)
            {
                destination[i] = AddWithCarry(left.GetLimb(i), right.GetLimb(i), carry, out carry);
            }
        }

        /// <summary>
        /// 範囲内なら該当limb、範囲外なら<paramref name="fill"/>を返します。
        /// 算術シフトで上位側の「無限に続く符号ビット」を表現するために使います。
        /// </summary>
        private static ulong LimbOrFill(in LogicalIntRaw value, int index, ulong fill)
        {
            return index < LogicalPrecision.LimbCount ? value.GetLimb(index) : fill;
        }

        private static LogicalIntRaw BuildOne()
        {
            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
            limbs[0] = 1UL;
            return new LogicalIntRaw(limbs);
        }

        private static LogicalIntRaw BuildMaxValue()
        {
            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
            limbs.Fill(ulong.MaxValue);
            limbs[LogicalPrecision.LimbCount - 1] = ulong.MaxValue >> 1;
            return new LogicalIntRaw(limbs);
        }

        private static LogicalIntRaw BuildMinValue()
        {
            Span<ulong> limbs = stackalloc ulong[LogicalPrecision.LimbCount];
            limbs[LogicalPrecision.LimbCount - 1] = SignBitMask;
            return new LogicalIntRaw(limbs);
        }
    }
}
