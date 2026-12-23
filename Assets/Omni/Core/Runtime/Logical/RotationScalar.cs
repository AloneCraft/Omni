using System;

namespace Omni.Logical
{
    /// <summary>
    /// 回転成分用の固定小数点数（Q1.126、128ビット符号付き2の補数）です。
    /// 整数部1ビット・小数部<see cref="Omni.Logical.Precision.RotationFractionalBits"/>ビットで、
    /// 数値 = SignedRawInteger / 2^RotationFractionalBits、範囲は -2〜2 - 2^-RotationFractionalBits です。
    /// <see cref="Omni.Logical.Quaternion"/>の各成分として使います。
    /// クォータニオン成分は常に -1〜1 に収まるため、整数部を増やしても無駄になるだけです。
    /// 生表現は<see cref="Omni.Logical.Scalar"/>（位置・長さ）と別の128ビット型（<see cref="Omni.Logical.IntRaw128"/>）で、
    /// 位置を192ビットへ広げても回転は128ビットのままにします（2026-10-05 のユーザーの判断: 保存した回転成分の量子化が位置に
    /// 与える誤差は距離 × 約2×10^-38 で、速さと保存値を優先する）。回転同士の演算は128ビット、位置との積は192ビットへ広げて計算します。
    /// ただし正規化と補間（nlerp）は係数をScalar（2^-96刻み）で持つため、それを経た成分の誤差は、単位Quaternionでは導出した上限で
    /// 約4.75×2^-96（約6×10^-29）以内で（上限の式は<see cref="Omni.Logical.Quaternion.TryNormalize"/>にあります）、
    /// その回転が位置に与える誤差は距離 × 10^-28 の桁以下になります。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly struct RotationScalar : IEquatable<Omni.Logical.RotationScalar>, IComparable<Omni.Logical.RotationScalar>
    {
        /// <summary>小数部のビット数です。</summary>
        public const int FractionalBits = Omni.Logical.Precision.RotationFractionalBits;

        /// <summary>この値の生の128ビット2の補数表現です。</summary>
        public readonly Omni.Logical.IntRaw128 Raw;

        /// <summary>ゼロ値です。</summary>
        public static readonly Omni.Logical.RotationScalar Zero = new Omni.Logical.RotationScalar(Omni.Logical.IntRaw128.Zero);

        /// <summary>1.0を表す値です（Raw = 2^FractionalBits）。</summary>
        public static readonly Omni.Logical.RotationScalar One = BuildOne();

        /// <summary>
        /// 生の128ビット表現から値を構築します。
        /// </summary>
        public RotationScalar(in Omni.Logical.IntRaw128 raw)
        {
            Raw = raw;
        }

        /// <summary>
        /// <see cref="Omni.Logical.IntRaw"/>（位置側の整数型）で表した生表現が128ビットに収まれば、値を構築します。
        /// </summary>
        internal static bool TryFromWideRaw(in Omni.Logical.IntRaw raw, out Omni.Logical.RotationScalar result)
        {
            if (!Omni.Logical.IntRaw128.TryNarrow(raw, out Omni.Logical.IntRaw128 narrow))
            {
                result = Zero;
                return false;
            }

            result = new Omni.Logical.RotationScalar(narrow);
            return true;
        }

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => Raw.IsNegative;

        /// <summary>この値がゼロであればtrueです。</summary>
        public bool IsZero => Raw.IsZero;

        /// <summary>符号反転を試みます。表現可能な最小値（-2、Raw=<see cref="Omni.Logical.IntRaw128.MinValue"/>）の反転は失敗します。</summary>
        public static bool TryNegate(in Omni.Logical.RotationScalar value, out Omni.Logical.RotationScalar result)
        {
            if (!Omni.Logical.IntRaw128.TryNegate(value.Raw, out Omni.Logical.IntRaw128 raw))
            {
                result = Zero;
                return false;
            }

            result = new Omni.Logical.RotationScalar(raw);
            return true;
        }

        /// <summary>
        /// LogicalScalar（位置・スケール用、小数部<see cref="Omni.Logical.Scalar.FractionalBits"/>ビット）
        /// による倍率を乗じます（Quaternion正規化係数の適用に使用）。
        /// スケールの異なる2つのScale系Raw同士の積をLogicalWideIntで計算してから、
        /// このRotationScalarの小数点位置（<see cref="FractionalBits"/>ビット）へ丸めます。
        /// </summary>
        /// <param name="rotation">倍率を適用する回転成分。</param>
        /// <param name="scalar">乗じる倍率。</param>
        /// <param name="result">結果。失敗時はゼロ。</param>
        /// <returns>結果が表現範囲を超えない場合はtrue。</returns>
        internal static bool TryMultiplyByScalar(in Omni.Logical.RotationScalar rotation, in Omni.Logical.Scalar scalar, out Omni.Logical.RotationScalar result)
        {
            // rotation.Rawは真の値*2^FractionalBits、scalar.Rawは真の値*2^LogicalScalar.FractionalBitsなので、
            // 積は真の値*2^(FractionalBits+LogicalScalar.FractionalBits)。RotationScalarの表現
            // (真の値*2^FractionalBits)へ戻すにはLogicalScalar.FractionalBitsビット右シフトする。
            Omni.Logical.WideInt product = Omni.Logical.WideInt.FromSignedProduct(rotation.Raw.Widen(), scalar.Raw);
            if (!Omni.Logical.WideInt.TryRoundToScaleInt(product, Omni.Logical.Scalar.FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                result = Zero;
                return false;
            }

            return TryFromWideRaw(rounded, out result);
        }

        /// <summary>
        /// 0〜1の補間比率で線形補間を試みます（<see cref="Omni.Logical.Quaternion.TryNlerp"/>の成分計算）。
        /// <c>from+(to-from)*t</c> の順で計算し、差をraw整数上で先に取ります。
        /// </summary>
        /// <param name="from">開始成分。</param>
        /// <param name="to">終了成分。</param>
        /// <param name="t">補間比率(0〜1)。</param>
        /// <param name="result">補間結果。失敗時はゼロ。</param>
        internal static bool TryLerp(
            in Omni.Logical.RotationScalar from,
            in Omni.Logical.RotationScalar to,
            in Omni.Logical.Scalar t,
            out Omni.Logical.RotationScalar result)
        {
            result = Zero;
            if (!Omni.Logical.IntRaw128.TrySubtract(to.Raw, from.Raw, out Omni.Logical.IntRaw128 deltaRaw))
            {
                return false;
            }

            if (!TryMultiplyByScalar(new Omni.Logical.RotationScalar(deltaRaw), t, out Omni.Logical.RotationScalar scaled))
            {
                return false;
            }

            if (!Omni.Logical.IntRaw128.TryAdd(from.Raw, scaled.Raw, out Omni.Logical.IntRaw128 sum))
            {
                return false;
            }

            result = new Omni.Logical.RotationScalar(sum);
            return true;
        }

        /// <summary>
        /// 4項の符号付き積（各項はnegateがtrueなら減算）をLogicalWideIntアキュムレータで
        /// 全て合成してから一度だけ丸めます。Quaternion Hamilton積の各成分
        /// （4項の和）で、個々の積を先に丸めてから合成する誤差の蓄積を避けるために使います。
        /// </summary>
        internal static bool TrySumOfFourProducts(
            in Omni.Logical.RotationScalar a1, in Omni.Logical.RotationScalar b1, bool negate1,
            in Omni.Logical.RotationScalar a2, in Omni.Logical.RotationScalar b2, bool negate2,
            in Omni.Logical.RotationScalar a3, in Omni.Logical.RotationScalar b3, bool negate3,
            in Omni.Logical.RotationScalar a4, in Omni.Logical.RotationScalar b4, bool negate4,
            out Omni.Logical.RotationScalar result)
        {
            result = Zero;

            Omni.Logical.WideInt256 p1 = Omni.Logical.WideInt256.FromSignedProduct(a1.Raw, b1.Raw);
            Omni.Logical.WideInt256 p2 = Omni.Logical.WideInt256.FromSignedProduct(a2.Raw, b2.Raw);
            Omni.Logical.WideInt256 p3 = Omni.Logical.WideInt256.FromSignedProduct(a3.Raw, b3.Raw);
            Omni.Logical.WideInt256 p4 = Omni.Logical.WideInt256.FromSignedProduct(a4.Raw, b4.Raw);

            if (negate1 && !Omni.Logical.WideInt256.TryNegate(p1, out p1)) return false;
            if (negate2 && !Omni.Logical.WideInt256.TryNegate(p2, out p2)) return false;
            if (negate3 && !Omni.Logical.WideInt256.TryNegate(p3, out p3)) return false;
            if (negate4 && !Omni.Logical.WideInt256.TryNegate(p4, out p4)) return false;

            if (!Omni.Logical.WideInt256.TryAdd(p1, p2, out Omni.Logical.WideInt256 sum12)) return false;
            if (!Omni.Logical.WideInt256.TryAdd(sum12, p3, out Omni.Logical.WideInt256 sum123)) return false;
            if (!Omni.Logical.WideInt256.TryAdd(sum123, p4, out Omni.Logical.WideInt256 sum1234)) return false;

            if (!Omni.Logical.WideInt256.TryRoundToScaleInt(sum1234, FractionalBits, out Omni.Logical.IntRaw128 rounded))
            {
                return false;
            }

            result = new Omni.Logical.RotationScalar(rounded);
            return true;
        }

        /// <summary>
        /// 4つのRotationScalarの二乗和を、256ビットのアキュムレータで合成してから
        /// 一度だけ最近接偶数でLogicalScalar（位置・スケール用の小数点位置）へ丸めます。二乗和は
        /// RotationScalar自身の範囲（最大2未満）を超え得るため、整数部に余裕のあるLogicalScalarへ出力します
        /// （Quaternion正規化の分母計算に使用）。
        /// アキュムレータは符号付き256ビット（小数部252ビット）なので、二乗和が8.0以上になると桁あふれして失敗します
        /// （各成分の二乗は最大4なので、四つの成分が全て±2に近い場合に限ります。単位Quaternionの二乗和は1付近で、起きません）。
        /// </summary>
        internal static bool TrySumOfSquaresToScalar(
            in Omni.Logical.RotationScalar x, in Omni.Logical.RotationScalar y,
            in Omni.Logical.RotationScalar z, in Omni.Logical.RotationScalar w,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;

            Omni.Logical.WideInt256 xx = Omni.Logical.WideInt256.FromSignedProduct(x.Raw, x.Raw);
            Omni.Logical.WideInt256 yy = Omni.Logical.WideInt256.FromSignedProduct(y.Raw, y.Raw);
            Omni.Logical.WideInt256 zz = Omni.Logical.WideInt256.FromSignedProduct(z.Raw, z.Raw);
            Omni.Logical.WideInt256 ww = Omni.Logical.WideInt256.FromSignedProduct(w.Raw, w.Raw);

            if (!Omni.Logical.WideInt256.TryAdd(xx, yy, out Omni.Logical.WideInt256 sum12)) return false;
            if (!Omni.Logical.WideInt256.TryAdd(sum12, zz, out Omni.Logical.WideInt256 sum123)) return false;
            if (!Omni.Logical.WideInt256.TryAdd(sum123, ww, out Omni.Logical.WideInt256 sum1234)) return false;

            // 各項は FractionalBits*2 スケール。LogicalScalar の FractionalBits スケールへ
            // 戻すには差分だけ右シフトする（二乗和は8.0未満なので128ビットに収まり、位置側の型へ広げる）。
            const int shift = (FractionalBits * 2) - Omni.Logical.Scalar.FractionalBits;
            if (!Omni.Logical.WideInt256.TryRoundToScaleInt(sum1234, shift, out Omni.Logical.IntRaw128 rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded.Widen());
            return true;
        }

        /// <summary>
        /// LogicalScalar（位置・スケール用の小数点位置）へ丸めた単一積を返します
        /// （rotation×scalarの積をLogicalScalarの小数点位置へ丸め、
        /// Quaternionによる回転式のw*t項などに使用）。
        /// </summary>
        internal static bool TryMultiplyToScalar(in Omni.Logical.RotationScalar rotation, in Omni.Logical.Scalar scalar, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (rotation.Raw.IsZero || scalar.Raw.IsZero)
            {
                return true;
            }

            Omni.Logical.WideInt product = Omni.Logical.WideInt.FromSignedProduct(rotation.Raw.Widen(), scalar.Raw);
            if (!Omni.Logical.WideInt.TryRoundToScaleInt(product, FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <summary>
        /// (a1*b1 - a2*b2)（a1,a2はRotationScalar、b1,b2はLogicalScalar）をLogicalWideIntで
        /// 合成してから一度だけLogicalScalarへ丸めます（外積成分など、複数項を個別丸め
        /// せず合成してから丸める設計に対応、Quaternionによる回転式に使用）。
        /// </summary>
        internal static bool TryDifferenceOfProductsToScalar(
            in Omni.Logical.RotationScalar a1, in Omni.Logical.Scalar b1,
            in Omni.Logical.RotationScalar a2, in Omni.Logical.Scalar b2,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            bool firstIsZero = a1.Raw.IsZero || b1.Raw.IsZero, secondIsZero = a2.Raw.IsZero || b2.Raw.IsZero;
            if (firstIsZero && secondIsZero)
            {
                return true;
            }

            // 0の積は計算しない。差と丸めは共通なので、結果は全項を計算した場合と同じになる。
            Omni.Logical.WideInt p1 = firstIsZero ? default : Omni.Logical.WideInt.FromSignedProduct(a1.Raw.Widen(), b1.Raw);
            Omni.Logical.WideInt p2 = secondIsZero ? default : Omni.Logical.WideInt.FromSignedProduct(a2.Raw.Widen(), b2.Raw);
            if (!Omni.Logical.WideInt.TrySubtract(p1, p2, out Omni.Logical.WideInt difference))
            {
                return false;
            }

            if (!Omni.Logical.WideInt.TryRoundToScaleInt(difference, FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <summary>
        /// 2*(a1*b1 - a2*b2)をLogicalWideIntで合成してから一度だけLogicalScalarへ丸めます
        /// （Quaternionによる回転式の t = 2*cross(q.xyz, v) 項に使用）。
        /// </summary>
        internal static bool TryTwiceDifferenceOfProductsToScalar(
            in Omni.Logical.RotationScalar a1, in Omni.Logical.Scalar b1,
            in Omni.Logical.RotationScalar a2, in Omni.Logical.Scalar b2,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            bool firstIsZero = a1.Raw.IsZero || b1.Raw.IsZero, secondIsZero = a2.Raw.IsZero || b2.Raw.IsZero;
            if (firstIsZero && secondIsZero)
            {
                return true;
            }

            // 0の積は計算しない。差と丸めは共通なので、結果は全項を計算した場合と同じになる。
            Omni.Logical.WideInt p1 = firstIsZero ? default : Omni.Logical.WideInt.FromSignedProduct(a1.Raw.Widen(), b1.Raw);
            Omni.Logical.WideInt p2 = secondIsZero ? default : Omni.Logical.WideInt.FromSignedProduct(a2.Raw.Widen(), b2.Raw);
            if (!Omni.Logical.WideInt.TrySubtract(p1, p2, out Omni.Logical.WideInt difference))
            {
                return false;
            }

            if (!Omni.Logical.WideInt.TryAdd(difference, difference, out Omni.Logical.WideInt doubled))
            {
                return false;
            }

            if (!Omni.Logical.WideInt.TryRoundToScaleInt(doubled, FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <summary>
        /// IEEE 754単精度値からの変換を試みます。
        /// 非有限値と表現範囲外（-2以上2未満の外）は失敗します。
        /// 分解能（2^-126）より細かい端数を持つ値（絶対値が約2^-103より小さいfloat）は、最近接偶数で丸めて成功します
        /// （無損失ではありません）。
        /// </summary>
        public static bool TryFromFloat(
            float value, out Omni.Logical.RotationScalar result)
        {
            result = Zero;
            if (!Omni.Logical.BitUtility.TryFromFloat(
                    value, FractionalBits, out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            return TryFromWideRaw(raw, out result);
        }

        /// <summary>
        /// 倍精度値（|value| &lt; 2）を最近接偶数で回転成分へ量子化します。非有限値と表現範囲外は失敗します。
        /// </summary>
        public static bool TryFromDouble(double value, out Omni.Logical.RotationScalar result)
        {
            result = Zero;
            if (!Omni.Logical.BitUtility.TryFromDouble(value, FractionalBits, out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            return TryFromWideRaw(raw, out result);
        }

        /// <summary>
        /// 有限なIEEE 754単精度値への変換を試みます。
        /// 必要な丸めは最近接偶数で行います。
        /// </summary>
        public bool TryToFloat(out float result)
        {
            return Omni.Logical.BitUtility.TryToFloat(Raw.Widen(), FractionalBits, out result);
        }

        /// <summary>
        /// 最近接偶数の倍精度値への変換を試みます(回転の成分は |value| &lt; 2 なので常に成功します)。
        /// </summary>
        public bool TryToDouble(out double result)
        {
            return Omni.Logical.BitUtility.TryToDouble(Raw.Widen(), FractionalBits, out result);
        }

        /// <summary>
        /// 1.0（Raw = 2^FractionalBits）を構築します。
        /// FractionalBits は 128-2 なので、符号ビットの1つ下に必ず収まります。
        /// </summary>
        private static Omni.Logical.RotationScalar BuildOne()
        {
            return Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(FractionalBits, out Omni.Logical.IntRaw raw) &&
                TryFromWideRaw(raw, out Omni.Logical.RotationScalar one)
                ? one
                : Zero;
        }

        /// <inheritdoc/>
        public int CompareTo(Omni.Logical.RotationScalar other) => Raw.CompareTo(other.Raw);

        /// <inheritdoc/>
        public bool Equals(Omni.Logical.RotationScalar other) => Raw.Equals(other.Raw);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Omni.Logical.RotationScalar other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Raw.GetHashCode();

        /// <inheritdoc/>
        public override string ToString()
        {
            return Omni.Logical.Scalar.FormatInvariant(Raw.Widen(), FractionalBits);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right) => !left.Equals(right);

        /// <summary>左辺が小さい場合はtrueです。</summary>
        public static bool operator <(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right) => left.CompareTo(right) < 0;

        /// <summary>左辺が大きい場合はtrueです。</summary>
        public static bool operator >(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right) => left.CompareTo(right) > 0;

        /// <summary>左辺が同じか小さい場合はtrueです。</summary>
        public static bool operator <=(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right) => left.CompareTo(right) <= 0;

        /// <summary>左辺が同じか大きい場合はtrueです。</summary>
        public static bool operator >=(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right) => left.CompareTo(right) >= 0;
    }
}
