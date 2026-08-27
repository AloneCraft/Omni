using System;

namespace Omni.Core
{
    /// <summary>
    /// 回転成分用の固定小数点数（Q1.(TotalBits-2)、符号付き2の補数）です。
    /// 整数部1ビット・小数部<see cref="LogicalPrecision.RotationFractionalBits"/>ビットで、
    /// 数値 = SignedRawInteger / 2^RotationFractionalBits、範囲は -2〜2 - 2^-RotationFractionalBits です。
    /// <see cref="LogicalQuaternion"/>の各成分として使います。
    /// クォータニオン成分は常に -1〜1 に収まるため、整数部を増やしても無駄になるだけです。
    /// そのため小数点位置はユーザー設定に含めず、常に総ビット数から導出します。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly struct LogicalRotationScalar : IEquatable<LogicalRotationScalar>, IComparable<LogicalRotationScalar>
    {
        /// <summary>小数部のビット数です。</summary>
        public const int FractionalBits = LogicalPrecision.RotationFractionalBits;

        /// <summary>この値の生の<see cref="LogicalPrecision.TotalBits"/>ビット2の補数表現です。</summary>
        public readonly LogicalIntRaw Raw;

        /// <summary>ゼロ値です。</summary>
        public static readonly LogicalRotationScalar Zero = new LogicalRotationScalar(LogicalIntRaw.Zero);

        /// <summary>1.0を表す値です（Raw = 2^FractionalBits）。</summary>
        public static readonly LogicalRotationScalar One = BuildOne();

        /// <summary>
        /// 生の<see cref="LogicalPrecision.TotalBits"/>ビット表現から値を構築します。
        /// </summary>
        public LogicalRotationScalar(in LogicalIntRaw raw)
        {
            Raw = raw;
        }

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => Raw.IsNegative;

        /// <summary>この値がゼロであればtrueです。</summary>
        public bool IsZero => Raw.IsZero;

        /// <summary>符号反転を試みます。表現可能な最小値（-2、Raw=<see cref="LogicalIntRaw.MinValue"/>）の反転は失敗します。</summary>
        public static bool TryNegate(in LogicalRotationScalar value, out LogicalRotationScalar result)
        {
            if (!LogicalIntRaw.TryNegate(value.Raw, out LogicalIntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new LogicalRotationScalar(raw);
            return true;
        }

        /// <summary>
        /// LogicalScalar（位置・スケール用、小数部<see cref="LogicalScalar.FractionalBits"/>ビット）
        /// による倍率を乗じます（Quaternion正規化係数の適用に使用）。
        /// スケールの異なる2つのScale系Raw同士の積をLogicalWideIntで計算してから、
        /// このRotationScalarの小数点位置（<see cref="FractionalBits"/>ビット）へ丸めます。
        /// </summary>
        /// <param name="rotation">倍率を適用する回転成分。</param>
        /// <param name="scalar">乗じる倍率。</param>
        /// <param name="result">結果。失敗時はゼロ。</param>
        /// <returns>結果が表現範囲を超えない場合はtrue。</returns>
        internal static bool TryMultiplyByScalar(in LogicalRotationScalar rotation, in LogicalScalar scalar, out LogicalRotationScalar result)
        {
            // rotation.Rawは真の値*2^FractionalBits、scalar.Rawは真の値*2^LogicalScalar.FractionalBitsなので、
            // 積は真の値*2^(FractionalBits+LogicalScalar.FractionalBits)。RotationScalarの表現
            // (真の値*2^FractionalBits)へ戻すにはLogicalScalar.FractionalBitsビット右シフトする。
            LogicalWideInt product = LogicalWideInt.FromSignedProduct(rotation.Raw, scalar.Raw);
            if (!LogicalWideInt.TryRoundToScaleInt(product, LogicalScalar.FractionalBits, out LogicalIntRaw rounded))
            {
                result = Zero;
                return false;
            }

            result = new LogicalRotationScalar(rounded);
            return true;
        }

        /// <summary>
        /// 0〜1の補間比率で線形補間を試みます（<see cref="LogicalQuaternion.TryNlerp"/>の成分計算）。
        /// <c>from+(to-from)*t</c> の順で計算し、差をraw整数上で先に取ります。
        /// </summary>
        /// <param name="from">開始成分。</param>
        /// <param name="to">終了成分。</param>
        /// <param name="t">補間比率(0〜1)。</param>
        /// <param name="result">補間結果。失敗時はゼロ。</param>
        internal static bool TryLerp(
            in LogicalRotationScalar from,
            in LogicalRotationScalar to,
            in LogicalScalar t,
            out LogicalRotationScalar result)
        {
            result = Zero;
            if (!LogicalIntRaw.TrySubtract(to.Raw, from.Raw, out LogicalIntRaw deltaRaw))
            {
                return false;
            }

            if (!TryMultiplyByScalar(new LogicalRotationScalar(deltaRaw), t, out LogicalRotationScalar scaled))
            {
                return false;
            }

            if (!LogicalIntRaw.TryAdd(from.Raw, scaled.Raw, out LogicalIntRaw sum))
            {
                return false;
            }

            result = new LogicalRotationScalar(sum);
            return true;
        }

        /// <summary>
        /// 4項の符号付き積（各項はnegateがtrueなら減算）をLogicalWideIntアキュムレータで
        /// 全て合成してから一度だけ丸めます。Quaternion Hamilton積の各成分
        /// （4項の和）で、個々の積を先に丸めてから合成する誤差の蓄積を避けるために使います。
        /// </summary>
        internal static bool TrySumOfFourProducts(
            in LogicalRotationScalar a1, in LogicalRotationScalar b1, bool negate1,
            in LogicalRotationScalar a2, in LogicalRotationScalar b2, bool negate2,
            in LogicalRotationScalar a3, in LogicalRotationScalar b3, bool negate3,
            in LogicalRotationScalar a4, in LogicalRotationScalar b4, bool negate4,
            out LogicalRotationScalar result)
        {
            result = Zero;

            LogicalWideInt p1 = LogicalWideInt.FromSignedProduct(a1.Raw, b1.Raw);
            LogicalWideInt p2 = LogicalWideInt.FromSignedProduct(a2.Raw, b2.Raw);
            LogicalWideInt p3 = LogicalWideInt.FromSignedProduct(a3.Raw, b3.Raw);
            LogicalWideInt p4 = LogicalWideInt.FromSignedProduct(a4.Raw, b4.Raw);

            if (negate1 && !LogicalWideInt.TryNegate(p1, out p1)) return false;
            if (negate2 && !LogicalWideInt.TryNegate(p2, out p2)) return false;
            if (negate3 && !LogicalWideInt.TryNegate(p3, out p3)) return false;
            if (negate4 && !LogicalWideInt.TryNegate(p4, out p4)) return false;

            if (!LogicalWideInt.TryAdd(p1, p2, out LogicalWideInt sum12)) return false;
            if (!LogicalWideInt.TryAdd(sum12, p3, out LogicalWideInt sum123)) return false;
            if (!LogicalWideInt.TryAdd(sum123, p4, out LogicalWideInt sum1234)) return false;

            if (!LogicalWideInt.TryRoundToScaleInt(sum1234, FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalRotationScalar(rounded);
            return true;
        }

        /// <summary>
        /// 4つのRotationScalarの二乗和を、LogicalWideIntアキュムレータで合成してから
        /// 一度だけLogicalScalar（位置・スケール用の小数点位置）へ丸めます。二乗和は各成分の
        /// 最大値(2未満)から最大16近くまで達しうるため、RotationScalar自身の範囲
        /// （最大2未満）を超え得る整数部headroomを持つLogicalScalarへ出力します
        /// （Quaternion正規化の分母計算に使用）。
        /// </summary>
        internal static bool TrySumOfSquaresToScalar(
            in LogicalRotationScalar x, in LogicalRotationScalar y,
            in LogicalRotationScalar z, in LogicalRotationScalar w,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;

            LogicalWideInt xx = LogicalWideInt.FromSignedProduct(x.Raw, x.Raw);
            LogicalWideInt yy = LogicalWideInt.FromSignedProduct(y.Raw, y.Raw);
            LogicalWideInt zz = LogicalWideInt.FromSignedProduct(z.Raw, z.Raw);
            LogicalWideInt ww = LogicalWideInt.FromSignedProduct(w.Raw, w.Raw);

            if (!LogicalWideInt.TryAdd(xx, yy, out LogicalWideInt sum12)) return false;
            if (!LogicalWideInt.TryAdd(sum12, zz, out LogicalWideInt sum123)) return false;
            if (!LogicalWideInt.TryAdd(sum123, ww, out LogicalWideInt sum1234)) return false;

            // 各項は FractionalBits*2 スケール。LogicalScalar の FractionalBits スケールへ
            // 戻すには差分だけ右シフトする。
            const int shift = (FractionalBits * 2) - LogicalScalar.FractionalBits;
            if (!LogicalWideInt.TryRoundToScaleInt(sum1234, shift, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <summary>
        /// LogicalScalar（位置・スケール用の小数点位置）へ丸めた単一積を返します
        /// （rotation×scalarの積をLogicalScalarの小数点位置へ丸め、
        /// Quaternionによる回転式のw*t項などに使用）。
        /// </summary>
        internal static bool TryMultiplyToScalar(in LogicalRotationScalar rotation, in LogicalScalar scalar, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            LogicalWideInt product = LogicalWideInt.FromSignedProduct(rotation.Raw, scalar.Raw);
            if (!LogicalWideInt.TryRoundToScaleInt(product, FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <summary>
        /// (a1*b1 - a2*b2)（a1,a2はRotationScalar、b1,b2はLogicalScalar）をLogicalWideIntで
        /// 合成してから一度だけLogicalScalarへ丸めます（外積成分など、複数項を個別丸め
        /// せず合成してから丸める設計に対応、Quaternionによる回転式に使用）。
        /// </summary>
        internal static bool TryDifferenceOfProductsToScalar(
            in LogicalRotationScalar a1, in LogicalScalar b1,
            in LogicalRotationScalar a2, in LogicalScalar b2,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            LogicalWideInt p1 = LogicalWideInt.FromSignedProduct(a1.Raw, b1.Raw);
            LogicalWideInt p2 = LogicalWideInt.FromSignedProduct(a2.Raw, b2.Raw);
            if (!LogicalWideInt.TrySubtract(p1, p2, out LogicalWideInt difference))
            {
                return false;
            }

            if (!LogicalWideInt.TryRoundToScaleInt(difference, FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <summary>
        /// 2*(a1*b1 - a2*b2)をLogicalWideIntで合成してから一度だけLogicalScalarへ丸めます
        /// （Quaternionによる回転式の t = 2*cross(q.xyz, v) 項に使用）。
        /// </summary>
        internal static bool TryTwiceDifferenceOfProductsToScalar(
            in LogicalRotationScalar a1, in LogicalScalar b1,
            in LogicalRotationScalar a2, in LogicalScalar b2,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            LogicalWideInt p1 = LogicalWideInt.FromSignedProduct(a1.Raw, b1.Raw);
            LogicalWideInt p2 = LogicalWideInt.FromSignedProduct(a2.Raw, b2.Raw);
            if (!LogicalWideInt.TrySubtract(p1, p2, out LogicalWideInt difference))
            {
                return false;
            }

            if (!LogicalWideInt.TryAdd(difference, difference, out LogicalWideInt doubled))
            {
                return false;
            }

            if (!LogicalWideInt.TryRoundToScaleInt(doubled, FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <summary>
        /// IEEE 754単精度値からの変換を試みます。
        /// 非有限値、表現範囲外、または現在の分解能で無損失に表せない値は失敗します。
        /// </summary>
        public static bool TryFromFloat(
            float value, out LogicalRotationScalar result)
        {
            result = Zero;
            if (!LogicalBitUtility.TryFromFloat(
                    value, FractionalBits, out LogicalIntRaw raw))
            {
                return false;
            }

            result = new LogicalRotationScalar(raw);
            return true;
        }

        /// <summary>
        /// 有限なIEEE 754単精度値への変換を試みます。
        /// 必要な丸めは最近接偶数で行います。
        /// </summary>
        public bool TryToFloat(out float result)
        {
            return LogicalBitUtility.TryToFloat(Raw, FractionalBits, out result);
        }

        /// <summary>
        /// 1.0（Raw = 2^FractionalBits）を構築します。
        /// FractionalBits は常に TotalBits-2 なので、符号ビットの1つ下に必ず収まります。
        /// </summary>
        private static LogicalRotationScalar BuildOne()
        {
            return LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(FractionalBits, out LogicalIntRaw raw)
                ? new LogicalRotationScalar(raw)
                : Zero;
        }

        /// <inheritdoc/>
        public int CompareTo(LogicalRotationScalar other) => Raw.CompareTo(other.Raw);

        /// <inheritdoc/>
        public bool Equals(LogicalRotationScalar other) => Raw.Equals(other.Raw);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalRotationScalar other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Raw.GetHashCode();

        /// <inheritdoc/>
        public override string ToString()
        {
            return LogicalScalar.FormatInvariant(Raw, FractionalBits);
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalRotationScalar left, LogicalRotationScalar right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalRotationScalar left, LogicalRotationScalar right) => !left.Equals(right);

        /// <summary>左辺が小さい場合はtrueです。</summary>
        public static bool operator <(LogicalRotationScalar left, LogicalRotationScalar right) => left.CompareTo(right) < 0;

        /// <summary>左辺が大きい場合はtrueです。</summary>
        public static bool operator >(LogicalRotationScalar left, LogicalRotationScalar right) => left.CompareTo(right) > 0;

        /// <summary>左辺が同じか小さい場合はtrueです。</summary>
        public static bool operator <=(LogicalRotationScalar left, LogicalRotationScalar right) => left.CompareTo(right) <= 0;

        /// <summary>左辺が同じか大きい場合はtrueです。</summary>
        public static bool operator >=(LogicalRotationScalar left, LogicalRotationScalar right) => left.CompareTo(right) >= 0;
    }
}
