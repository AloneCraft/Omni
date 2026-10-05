using System;

namespace Omni.Logical
{
    /// <summary>
    /// 符号付き128ビット2の補数整数です（回転成分<see cref="Omni.Logical.RotationScalar"/>の生表現）。
    /// 64ビットlimbを<see cref="Omni.Logical.IntRaw128.LimbCount"/>本並べて格納します。
    /// Limb0が最下位64ビット、最上位limbのbit63が符号ビットです。
    /// 演算は<see cref="Omni.Logical.IntRaw"/>（<see cref="Omni.Logical.Scalar"/>の生表現）を128ビットへ写したもので、
    /// 片方を直したらもう片方も直します。除算・平方根・浮動小数点や10進との変換は持たず、
    /// <see cref="Widen"/>で<see cref="Omni.Logical.IntRaw"/>へ広げてそちらの演算を使い、<see cref="TryNarrow"/>で戻します。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly struct IntRaw128 : IEquatable<Omni.Logical.IntRaw128>, IComparable<Omni.Logical.IntRaw128>
    {
        /// <summary>総ビット数です。</summary>
        public const int TotalBits = 128;
        /// <summary>64ビットlimbの本数です。</summary>
        public const int LimbCount = 2;
        /// <summary>積の中間値（<see cref="Omni.Logical.WideInt256"/>）のビット数です。</summary>
        public const int WideBits = 256;
        /// <summary>積の中間値のlimbの本数です。</summary>
        public const int WideLimbCount = 4;

        /// <summary>最下位64ビット（bit0-63）です。</summary>
        public readonly ulong Limb0;

        /// <summary>最上位64ビット（bit64-127、bit63が符号ビット）です。</summary>
        public readonly ulong Limb1;

        /// <summary>固定された下位・上位64bitから128bit整数を構築します。</summary>
        public IntRaw128(ulong low, ulong high)
        {
            Limb0 = low;
            Limb1 = high;
        }

        /// <summary>
        /// 下位limbから順に並んだスパンから構築します。
        /// 要素が足りない分はゼロ、余った分は捨てます（呼び出し側の切り詰め忘れで
        /// 例外を投げるより、上位ビットの脱落を明示的に扱う各Try APIへ任せます）。
        /// </summary>
        public IntRaw128(ReadOnlySpan<ulong> limbs)
        {
            Limb0 = limbs.Length > 0 ? limbs[0] : 0UL;
            Limb1 = limbs.Length > 1 ? limbs[1] : 0UL;
        }


        /// <summary>
        /// 指定したlimbを返します。範囲外のインデックスはゼロを返します
        /// （シフト演算が範囲外を素の値として読むため）。
        /// </summary>
        public ulong GetLimb(int index)
        {
            switch (index)
            {
                case 0: return Limb0;
                case 1: return Limb1;
                default: return 0UL;
            }
        }


        /// <summary>下位limbから順にスパンへ書き出します。</summary>
        public void CopyTo(Span<ulong> destination)
        {
            destination[0] = Limb0;
            destination[1] = Limb1;
        }


        /// <inheritdoc/>
        public bool Equals(Omni.Logical.IntRaw128 other)
        {
            return Limb0 == other.Limb0 &&
                   Limb1 == other.Limb1;
        }


        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hashCode = default(HashCode);
            hashCode.Add(Limb0);
            hashCode.Add(Limb1);
            return hashCode.ToHashCode();
        }

        private const ulong SignBitMask = 0x8000000000000000UL;

        /// <summary>ゼロ値です。</summary>
        public static readonly Omni.Logical.IntRaw128 Zero = default;

        /// <summary>1を表す値です。</summary>
        public static readonly Omni.Logical.IntRaw128 One = BuildOne();

        /// <summary>表現可能な最大値（2^(TotalBits-1) - 1）です。</summary>
        public static readonly Omni.Logical.IntRaw128 MaxValue = BuildMaxValue();

        /// <summary>表現可能な最小値（-2^(TotalBits-1)）です。</summary>
        public static readonly Omni.Logical.IntRaw128 MinValue = BuildMinValue();

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => (GetLimb(Omni.Logical.IntRaw128.LimbCount - 1) & SignBitMask) != 0UL;

        /// <summary>この値がゼロであればtrueです。</summary>
        public bool IsZero
        {
            get
            {
                for (int i = 0; i < Omni.Logical.IntRaw128.LimbCount; i++)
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
        /// Limb0から順に<see cref="Omni.Logical.IntRaw128.LimbCount"/>要素のulong配列へパックします
        /// （Unity SerializeField用。個別ulongフィールドの代わりに配列でまとめる）。
        /// </summary>
        public ulong[] ToLimbArray()
        {
            var limbs = new ulong[Omni.Logical.IntRaw128.LimbCount];
            for (int i = 0; i < limbs.Length; i++)
            {
                limbs[i] = GetLimb(i);
            }

            return limbs;
        }

        /// <summary>
        /// 既存のUnityシリアライズ用limb配列へ、このrawビット列を割り当てなしで書き込みます。
        /// 配列がnullまたは現行の固定小数点幅と異なる場合は、破損データを部分的に
        /// 書き換えないようfalseを返します。
        /// </summary>
        /// <param name="destination">
        /// 書き込み先のLimb0順配列。nullや要素数不一致は受け付けません。
        /// LogicalTransformが実行中に同じ配列を再利用してraw値を保存する用途です。
        /// </param>
        /// <returns>全limbを書き込めた場合はtrue。</returns>
        public bool TryCopyTo(ulong[] destination){
            if(destination==null||destination.Length!=Omni.Logical.IntRaw128.LimbCount){
                return false;
            }

            for(int i=0;i<destination.Length;i++){
                destination[i]=this.GetLimb(i);
            }

            return true;
        }

        /// <summary>
        /// Limb0順のulong配列から復元します。
        /// nullまたは要素数が<see cref="Omni.Logical.IntRaw128.LimbCount"/>でない場合はゼロを返します
        /// （破損したシリアライズデータに対する安全側フォールバック）。
        /// <para>
        /// 現在の構成と幅が異なる配列は互換変換せずゼロとして扱います。
        /// ここで黙って詰め直すと、異なるrawビット列を現在の構成として
        /// 誤解釈した値が正しい値の顔をして通ってしまいます。
        /// </para>
        /// </summary>
        public static Omni.Logical.IntRaw128 FromLimbArray(ulong[] limbs)
        {
            if (limbs == null || limbs.Length != Omni.Logical.IntRaw128.LimbCount)
            {
                return Zero;
            }

            return new Omni.Logical.IntRaw128(limbs);
        }

        /// <summary>
        /// 加算を試みます。同符号の加算で結果の符号が反転した場合はオーバーフローです。
        /// </summary>
        /// <param name="left">左辺値。</param>
        /// <param name="right">右辺値。</param>
        /// <param name="result">加算結果。オーバーフロー時はゼロ。</param>
        /// <returns>オーバーフローしなかった場合はtrue。</returns>
        public static bool TryAdd(in Omni.Logical.IntRaw128 left, in Omni.Logical.IntRaw128 right, out Omni.Logical.IntRaw128 result)
        {
            Span<ulong> sum = stackalloc ulong[Omni.Logical.IntRaw128.LimbCount];
            AddInto(left, right, 0UL, sum);
            result = new Omni.Logical.IntRaw128(sum);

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
        public static bool TrySubtract(in Omni.Logical.IntRaw128 left, in Omni.Logical.IntRaw128 right, out Omni.Logical.IntRaw128 result)
        {
            // NegateWrappedはMinValueに対しても（自己反転のビットパターンとして）
            // mod 2^TotalBitsで正しい結果を返すため、TryNegateのMinValueガードを経由せず
            // 直接使う。オーバーフロー判定は下の符号比較で別途行う。
            Omni.Logical.IntRaw128 negatedRight = NegateWrapped(right);

            Span<ulong> sum = stackalloc ulong[Omni.Logical.IntRaw128.LimbCount];
            AddInto(left, negatedRight, 0UL, sum);
            result = new Omni.Logical.IntRaw128(sum);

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
        public static bool TryNegate(in Omni.Logical.IntRaw128 value, out Omni.Logical.IntRaw128 result)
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
        /// 生のビットパターンに対して2の補数の符号反転（全ビット反転+1）を
        /// mod 2^<see cref="Omni.Logical.IntRaw128.TotalBits"/>で行います。
        /// MinValueに対しては自己反転（同じビットパターンに戻る）となり、これは
        /// 符号なし絶対値2^(TotalBits-1)を表す既定の性質として意図的に利用されます
        /// （<see cref="TryNegate"/>のような「単体として表現可能か」の検証はここでは行いません）。
        /// </summary>
        internal static Omni.Logical.IntRaw128 NegateWrapped(in Omni.Logical.IntRaw128 value)
        {
            Span<ulong> negated = stackalloc ulong[Omni.Logical.IntRaw128.LimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < Omni.Logical.IntRaw128.LimbCount; i++)
            {
                negated[i] = Omni.Logical.IntRaw.AddWithCarry(~value.GetLimb(i), 0UL, carry, out carry);
            }

            return new Omni.Logical.IntRaw128(negated);
        }

        /// <inheritdoc/>
        public int CompareTo(Omni.Logical.IntRaw128 other)
        {
            bool thisNegative = IsNegative;
            bool otherNegative = other.IsNegative;
            if (thisNegative != otherNegative)
            {
                return thisNegative ? -1 : 1;
            }

            // 同符号なら2の補数のビット列をそのまま符号なしとして上位limbから比べれば
            // 大小関係が一致する（負同士でも上位ビットが揃っているため）。
            for (int i = Omni.Logical.IntRaw128.LimbCount - 1; i >= 0; i--)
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
            return obj is Omni.Logical.IntRaw128 other && Equals(other);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.IntRaw128 left, Omni.Logical.IntRaw128 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.IntRaw128 left, Omni.Logical.IntRaw128 right) => !left.Equals(right);

        /// <summary>
        /// left + right + carryIn を destination へ書き込みます（結果は mod 2^TotalBits）。
        /// </summary>
        private static void AddInto(
            in Omni.Logical.IntRaw128 left, in Omni.Logical.IntRaw128 right, ulong carryIn, Span<ulong> destination)
        {
            ulong carry = carryIn;
            for (int i = 0; i < Omni.Logical.IntRaw128.LimbCount; i++)
            {
                destination[i] = Omni.Logical.IntRaw.AddWithCarry(left.GetLimb(i), right.GetLimb(i), carry, out carry);
            }
        }

        /// <summary>
        /// 同じ値の<see cref="Omni.Logical.IntRaw"/>（<see cref="Omni.Logical.Scalar"/>の整数型）へ符号拡張します。
        /// </summary>
        public Omni.Logical.IntRaw Widen()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            ulong fill = IsNegative ? ulong.MaxValue : 0UL;
            for (int i = 0; i < limbs.Length; i++)
            {
                limbs[i] = i < LimbCount ? GetLimb(i) : fill;
            }

            return new Omni.Logical.IntRaw(limbs);
        }

        /// <summary>
        /// <see cref="Omni.Logical.IntRaw"/>の値が128ビットの符号付き範囲に収まれば変換します
        /// （上位のlimbがbit127の符号拡張であること）。収まらなければfalseでゼロを返します。
        /// </summary>
        public static bool TryNarrow(in Omni.Logical.IntRaw value, out Omni.Logical.IntRaw128 result)
        {
            result = Zero;
            Span<ulong> limbs = stackalloc ulong[LimbCount];
            for (int i = 0; i < LimbCount; i++)
            {
                limbs[i] = value.GetLimb(i);
            }

            ulong fill = (limbs[LimbCount - 1] & SignBitMask) != 0UL ? ulong.MaxValue : 0UL;
            for (int i = LimbCount; i < Omni.Logical.Precision.LimbCount; i++)
            {
                if (value.GetLimb(i) != fill)
                {
                    return false;
                }
            }

            result = new Omni.Logical.IntRaw128(limbs);
            return true;
        }

        private static Omni.Logical.IntRaw128 BuildOne()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.IntRaw128.LimbCount];
            limbs[0] = 1UL;
            return new Omni.Logical.IntRaw128(limbs);
        }

        private static Omni.Logical.IntRaw128 BuildMaxValue()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.IntRaw128.LimbCount];
            limbs.Fill(ulong.MaxValue);
            limbs[Omni.Logical.IntRaw128.LimbCount - 1] = ulong.MaxValue >> 1;
            return new Omni.Logical.IntRaw128(limbs);
        }

        private static Omni.Logical.IntRaw128 BuildMinValue()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.IntRaw128.LimbCount];
            limbs[Omni.Logical.IntRaw128.LimbCount - 1] = SignBitMask;
            return new Omni.Logical.IntRaw128(limbs);
        }
    }
}
