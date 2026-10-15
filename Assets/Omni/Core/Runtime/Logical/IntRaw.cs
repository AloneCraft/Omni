using System;

namespace Omni.Logical
{
    /// <summary>
    /// 符号付き<see cref="Omni.Logical.Precision.TotalBits"/>ビット2の補数整数です。
    /// 64ビットlimbを<see cref="Omni.Logical.Precision.LimbCount"/>本並べて格納します。
    /// Limb0が最下位64ビット、最上位limbのbit63が符号ビットです。
    /// Scale系の型（<see cref="Omni.Logical.Scalar"/>等）の生表現として使う共通の整数演算基盤です。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly partial struct IntRaw : IEquatable<Omni.Logical.IntRaw>, IComparable<Omni.Logical.IntRaw>
    {
        /// <summary>最下位64ビット（bit0-63）です。</summary>
        public readonly ulong Limb0;

        /// <summary>bit64-127です。</summary>
        public readonly ulong Limb1;

        /// <summary>最上位64ビット（bit128-191、bit63が符号ビット）です。</summary>
        public readonly ulong Limb2;

        /// <summary>
        /// 128ビットの2の補数の値（下位・上位64bit）を、同じ値の<see cref="Omni.Logical.Precision.TotalBits"/>ビット整数へ
        /// 符号拡張して構築します（上位64bitのbit63が符号）。
        /// </summary>
        public IntRaw(ulong low, ulong high)
        {
            Limb0 = low;
            Limb1 = high;
            Limb2 = (high & SignBitMask) != 0UL ? ulong.MaxValue : 0UL;
        }

        /// <summary>3本のlimb（下位から）で構築します。</summary>
        public IntRaw(ulong limb0, ulong limb1, ulong limb2)
        {
            Limb0 = limb0;
            Limb1 = limb1;
            Limb2 = limb2;
        }

        /// <summary>
        /// 下位limbから順に並んだスパンから構築します。
        /// 要素が足りない分はゼロ、余った分は捨てます（呼び出し側の切り詰め忘れで
        /// 例外を投げるより、上位ビットの脱落を明示的に扱う各Try APIへ任せます）。
        /// </summary>
        public IntRaw(ReadOnlySpan<ulong> limbs)
        {
            Limb0 = limbs.Length > 0 ? limbs[0] : 0UL;
            Limb1 = limbs.Length > 1 ? limbs[1] : 0UL;
            Limb2 = limbs.Length > 2 ? limbs[2] : 0UL;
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
                case 2: return Limb2;
                default: return 0UL;
            }
        }


        /// <summary>下位limbから順にスパンへ書き出します。</summary>
        public void CopyTo(Span<ulong> destination)
        {
            destination[0] = Limb0;
            destination[1] = Limb1;
            destination[2] = Limb2;
        }


        /// <inheritdoc/>
        public bool Equals(Omni.Logical.IntRaw other)
        {
            return Limb0 == other.Limb0 &&
                   Limb1 == other.Limb1 &&
                   Limb2 == other.Limb2;
        }


        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hashCode = default(HashCode);
            hashCode.Add(Limb0);
            hashCode.Add(Limb1);
            hashCode.Add(Limb2);
            return hashCode.ToHashCode();
        }

        private const ulong SignBitMask = 0x8000000000000000UL;

        /// <summary>ゼロ値です。</summary>
        public static readonly Omni.Logical.IntRaw Zero = default;

        /// <summary>1を表す値です。</summary>
        public static readonly Omni.Logical.IntRaw One = BuildOne();

        /// <summary>表現可能な最大値（2^(TotalBits-1) - 1）です。</summary>
        public static readonly Omni.Logical.IntRaw MaxValue = BuildMaxValue();

        /// <summary>表現可能な最小値（-2^(TotalBits-1)）です。</summary>
        public static readonly Omni.Logical.IntRaw MinValue = BuildMinValue();

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => (GetLimb(Omni.Logical.Precision.LimbCount - 1) & SignBitMask) != 0UL;

        /// <summary>この値がゼロであればtrueです。</summary>
        public bool IsZero
        {
            get
            {
                for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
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
        /// Limb0から順に<see cref="Omni.Logical.Precision.LimbCount"/>要素のulong配列へパックします
        /// （Unity SerializeField用。個別ulongフィールドの代わりに配列でまとめる）。
        /// </summary>
        public ulong[] ToLimbArray()
        {
            var limbs = new ulong[Omni.Logical.Precision.LimbCount];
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
            if(destination==null||destination.Length!=Omni.Logical.Precision.LimbCount){
                return false;
            }

            for(int i=0;i<destination.Length;i++){
                destination[i]=this.GetLimb(i);
            }

            return true;
        }

        /// <summary>
        /// Limb0順のulong配列から復元します。
        /// nullまたは要素数が<see cref="Omni.Logical.Precision.LimbCount"/>でない場合はゼロを返します
        /// （破損したシリアライズデータに対する安全側フォールバック）。
        /// <para>
        /// 現在の構成と幅が異なる配列は互換変換せずゼロとして扱います。
        /// ここで黙って詰め直すと、異なるrawビット列を現在の構成として
        /// 誤解釈した値が正しい値の顔をして通ってしまいます。
        /// </para>
        /// </summary>
        public static Omni.Logical.IntRaw FromLimbArray(ulong[] limbs)
        {
            if (limbs == null || limbs.Length != Omni.Logical.Precision.LimbCount)
            {
                return Zero;
            }

            return new Omni.Logical.IntRaw(limbs);
        }

        /// <summary>
        /// 保存の旧形式（Logicalが128ビット・小数32ビット、Q95.32だったころ）の、値1つあたりのlimb数です。
        /// </summary>
        public const int LegacyLimbCount = 2;

        /// <summary>
        /// 旧形式の値を現在の形式へ移すとき、下位に足すlimb数です（小数部が32ビットから96ビットへ64ビット増えたため）。
        /// 旧rawに2^64を掛けると同じ数値の現在のrawになり、limb列では [L0, L1] → [0, L0, L1] です。
        /// </summary>
        public const int LegacyLimbShift = (Omni.Logical.Precision.FractionalBits - 32) / 64;

        /// <summary>
        /// Unityの保存値（Limb0順のulong配列）から<see cref="Omni.Logical.Scalar"/>のrawを復元します。
        /// 現在の形式（<see cref="Omni.Logical.Precision.LimbCount"/>本）はそのまま、旧形式（<see cref="LegacyLimbCount"/>本、Q95.32）は
        /// 下位に0のlimbを足して同じ数値の現在の形式（Q95.96）へ移します。それ以外の長さ・nullはゼロです
        /// （配布先の既存資産を読むための互換。書き込みは常に現在の形式）。
        /// </summary>
        public static Omni.Logical.IntRaw FromSerializedLimbs(ulong[] limbs)
        {
            if (limbs == null)
            {
                return Zero;
            }

            if (limbs.Length == Omni.Logical.Precision.LimbCount)
            {
                return new Omni.Logical.IntRaw(limbs);
            }

            if (limbs.Length == LegacyLimbCount)
            {
                return FromLegacyLimbs(limbs, 0);
            }

            return Zero;
        }

        /// <summary>
        /// 旧形式（Q95.32、<see cref="LegacyLimbCount"/>本）のlimbを<paramref name="offset"/>から読み、同じ数値の現在の形式へ移します。
        /// </summary>
        public static Omni.Logical.IntRaw FromLegacyLimbs(ReadOnlySpan<ulong> limbs, int offset)
        {
            Span<ulong> widened = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            for (int i = 0; i < LegacyLimbCount; i++)
            {
                widened[i + LegacyLimbShift] = limbs[offset + i];
            }

            return new Omni.Logical.IntRaw(widened);
        }

        /// <summary>
        /// 値を<paramref name="valueCount"/>個並べた平坦な旧形式の配列（値ごとに<see cref="LegacyLimbCount"/>本）を、現在の形式の配列へ移します。
        /// </summary>
        public static ulong[] WidenLegacyLimbArray(ulong[] legacy, int valueCount)
        {
            var result = new ulong[valueCount * Omni.Logical.Precision.LimbCount];
            for (int value = 0; value < valueCount; value++)
            {
                Omni.Logical.IntRaw raw = FromLegacyLimbs(legacy, value * LegacyLimbCount);
                raw.CopyTo(new Span<ulong>(result, value * Omni.Logical.Precision.LimbCount, Omni.Logical.Precision.LimbCount));
            }

            return result;
        }

        /// <summary>
        /// 加算を試みます。同符号の加算で結果の符号が反転した場合はオーバーフローです。
        /// </summary>
        /// <param name="left">左辺値。</param>
        /// <param name="right">右辺値。</param>
        /// <param name="result">加算結果。オーバーフロー時はゼロ。</param>
        /// <returns>オーバーフローしなかった場合はtrue。</returns>
        public static bool TryAdd(in Omni.Logical.IntRaw left, in Omni.Logical.IntRaw right, out Omni.Logical.IntRaw result)
        {
            Span<ulong> sum = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            AddInto(left, right, 0UL, sum);
            result = new Omni.Logical.IntRaw(sum);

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
        public static bool TrySubtract(in Omni.Logical.IntRaw left, in Omni.Logical.IntRaw right, out Omni.Logical.IntRaw result)
        {
            // NegateWrappedはMinValueに対しても（自己反転のビットパターンとして）
            // mod 2^TotalBitsで正しい結果を返すため、TryNegateのMinValueガードを経由せず
            // 直接使う。オーバーフロー判定は下の符号比較で別途行う。
            Omni.Logical.IntRaw negatedRight = NegateWrapped(right);

            Span<ulong> sum = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            AddInto(left, negatedRight, 0UL, sum);
            result = new Omni.Logical.IntRaw(sum);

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
        public static bool TryNegate(in Omni.Logical.IntRaw value, out Omni.Logical.IntRaw result)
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
        /// mod 2^<see cref="Omni.Logical.Precision.TotalBits"/>で行います。
        /// MinValueに対しては自己反転（同じビットパターンに戻る）となり、これは
        /// 符号なし絶対値2^(TotalBits-1)を表す既定の性質として意図的に利用されます
        /// （<see cref="TryNegate"/>のような「単体として表現可能か」の検証はここでは行いません）。
        /// </summary>
        internal static Omni.Logical.IntRaw NegateWrapped(in Omni.Logical.IntRaw value)
        {
            Span<ulong> negated = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            ulong carry = 1UL;
            for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
            {
                negated[i] = AddWithCarry(~value.GetLimb(i), 0UL, carry, out carry);
            }

            return new Omni.Logical.IntRaw(negated);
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
        public int CompareTo(Omni.Logical.IntRaw other)
        {
            bool thisNegative = IsNegative;
            bool otherNegative = other.IsNegative;
            if (thisNegative != otherNegative)
            {
                return thisNegative ? -1 : 1;
            }

            // 同符号なら2の補数のビット列をそのまま符号なしとして上位limbから比べれば
            // 大小関係が一致する（負同士でも上位ビットが揃っているため）。
            for (int i = Omni.Logical.Precision.LimbCount - 1; i >= 0; i--)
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
            return obj is Omni.Logical.IntRaw other && Equals(other);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.IntRaw left, Omni.Logical.IntRaw right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.IntRaw left, Omni.Logical.IntRaw right) => !left.Equals(right);

        /// <summary>
        /// left + right + carryIn を destination へ書き込みます（結果は mod 2^TotalBits）。
        /// </summary>
        private static void AddInto(
            in Omni.Logical.IntRaw left, in Omni.Logical.IntRaw right, ulong carryIn, Span<ulong> destination)
        {
            ulong carry = carryIn;
            for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
            {
                destination[i] = AddWithCarry(left.GetLimb(i), right.GetLimb(i), carry, out carry);
            }
        }

        private static Omni.Logical.IntRaw BuildOne()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            limbs[0] = 1UL;
            return new Omni.Logical.IntRaw(limbs);
        }

        private static Omni.Logical.IntRaw BuildMaxValue()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            limbs.Fill(ulong.MaxValue);
            limbs[Omni.Logical.Precision.LimbCount - 1] = ulong.MaxValue >> 1;
            return new Omni.Logical.IntRaw(limbs);
        }

        private static Omni.Logical.IntRaw BuildMinValue()
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            limbs[Omni.Logical.Precision.LimbCount - 1] = SignBitMask;
            return new Omni.Logical.IntRaw(limbs);
        }
    }
}
