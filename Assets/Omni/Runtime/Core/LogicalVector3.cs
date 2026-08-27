using System;
using Unity.Mathematics;

namespace Omni.Core
{
    /// <summary>
    /// <see cref="LogicalScalar"/>を3成分持つ共通数学Vectorです。Omniの論理
    /// Position/Scaleの基礎になります（Position用途の意味の分離は<see cref="LogicalPosition3"/>で
    /// 行い、Scaleはこの型を直接使います）。
    /// </summary>
    public readonly struct LogicalVector3 : IEquatable<LogicalVector3>
    {
        /// <summary>X成分です。</summary>
        public readonly LogicalScalar X;
        /// <summary>Y成分です。</summary>
        public readonly LogicalScalar Y;
        /// <summary>Z成分です。</summary>
        public readonly LogicalScalar Z;

        /// <summary>ゼロベクトルです。</summary>
        public static readonly LogicalVector3 Zero =
            new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, LogicalScalar.Zero);

        /// <summary>各成分が1.0のベクトルです。</summary>
        public static readonly LogicalVector3 One =
            new LogicalVector3(LogicalScalar.One, LogicalScalar.One, LogicalScalar.One);

        /// <summary>
        /// 3つの成分から構築します。
        /// </summary>
        public LogicalVector3(in LogicalScalar x, in LogicalScalar y, in LogicalScalar z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>
        /// Unity描画境界向けの単精度3成分への変換を試みます。
        /// いずれかの成分が有限な単精度範囲を超える場合は失敗します。
        /// </summary>
        public bool TryToFloat3(out float3 result)
        {
            result = default;
            if (!X.TryToFloat(out float x) ||
                !Y.TryToFloat(out float y) ||
                !Z.TryToFloat(out float z))
            {
                return false;
            }

            result = new float3(x, y, z);
            return true;
        }

        /// <summary>
        /// IEEE 754単精度3成分からの変換を試みます。
        /// 各成分の有限ビット列を固定小数点へ無損失で変換します。
        /// </summary>
        public static bool TryFromFloat3(float3 value, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryFromFloat(value.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromFloat(value.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromFloat(value.z, out LogicalScalar z))
            {
                return false;
            }

            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>加算を試みます。いずれかの成分がオーバーフローすると失敗します。</summary>
        public static bool TryAdd(in LogicalVector3 left, in LogicalVector3 right, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryAdd(left.X, right.X, out LogicalScalar x)) return false;
            if (!LogicalScalar.TryAdd(left.Y, right.Y, out LogicalScalar y)) return false;
            if (!LogicalScalar.TryAdd(left.Z, right.Z, out LogicalScalar z)) return false;
            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>減算を試みます。いずれかの成分がオーバーフローすると失敗します。</summary>
        public static bool TrySubtract(in LogicalVector3 left, in LogicalVector3 right, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TrySubtract(left.X, right.X, out LogicalScalar x)) return false;
            if (!LogicalScalar.TrySubtract(left.Y, right.Y, out LogicalScalar y)) return false;
            if (!LogicalScalar.TrySubtract(left.Z, right.Z, out LogicalScalar z)) return false;
            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>符号反転を試みます。いずれかの成分がMinValueだと失敗します。</summary>
        public static bool TryNegate(in LogicalVector3 value, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryNegate(value.X, out LogicalScalar x)) return false;
            if (!LogicalScalar.TryNegate(value.Y, out LogicalScalar y)) return false;
            if (!LogicalScalar.TryNegate(value.Z, out LogicalScalar z)) return false;
            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>スカラー倍を試みます。</summary>
        public static bool TryScale(in LogicalVector3 value, in LogicalScalar scalar, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryMultiply(value.X, scalar, out LogicalScalar x)) return false;
            if (!LogicalScalar.TryMultiply(value.Y, scalar, out LogicalScalar y)) return false;
            if (!LogicalScalar.TryMultiply(value.Z, scalar, out LogicalScalar z)) return false;
            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>
        /// 成分ごとの線形補間を試みます。各成分は<see cref="LogicalScalar.TryLerp"/>と
        /// 同じく「先に差を取ってから比率を掛ける」順序で計算するため、巨大な絶対座標どうしの
        /// 補間でも差分の精度が丸めに埋もれません。
        /// </summary>
        /// <param name="from">開始値。</param>
        /// <param name="to">終了値。</param>
        /// <param name="t">補間比率(0〜1)。範囲外は失敗します。</param>
        /// <param name="result">補間結果。失敗時はゼロ。</param>
        public static bool TryLerp(in LogicalVector3 from, in LogicalVector3 to, in LogicalScalar t, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryLerp(from.X, to.X, t, out LogicalScalar x)) return false;
            if (!LogicalScalar.TryLerp(from.Y, to.Y, t, out LogicalScalar y)) return false;
            if (!LogicalScalar.TryLerp(from.Z, to.Z, t, out LogicalScalar z)) return false;
            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>
        /// 内積を試みます。3つの積をLogicalWideIntアキュムレータで合成してから
        /// 一度だけLogicalScalarへ丸めます（個々の積を先に丸めてから合成する誤差の
        /// 蓄積を避けるため。厳密なGram-Schmidt直交化等に使用）。
        /// </summary>
        public static bool TryDot(in LogicalVector3 left, in LogicalVector3 right, out LogicalScalar result)
        {
            return TrySumOfThreeProducts(
                left.X, right.X,
                left.Y, right.Y,
                left.Z, right.Z,
                out result);
        }

        /// <summary>
        /// 外積を試みます。各成分は2項の差（積2つ）で、LogicalWideIntアキュムレータで
        /// 合成してから一度だけLogicalScalarへ丸めます（厳密なGram-Schmidt直交化等に使用）。
        /// </summary>
        public static bool TryCross(in LogicalVector3 left, in LogicalVector3 right, out LogicalVector3 result)
        {
            result = Zero;
            if (!TryDifferenceOfProducts(left.Y, right.Z, left.Z, right.Y, out LogicalScalar x)) return false;
            if (!TryDifferenceOfProducts(left.Z, right.X, left.X, right.Z, out LogicalScalar y)) return false;
            if (!TryDifferenceOfProducts(left.X, right.Y, left.Y, right.X, out LogicalScalar z)) return false;

            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>長さの2乗を試みます（<see cref="TryDot"/>(value, value)と同じです）。</summary>
        public static bool TrySqrLength(in LogicalVector3 value, out LogicalScalar result)
        {
            return TryDot(value, value, out result);
        }

        /// <summary>
        /// 長さを試みます。<see cref="LogicalScalar.TrySqrt"/>を使うため、長さの2乗が
        /// 4の冪でない場合はビット単位の厳密性を保証しません（丸め誤差は量子数個以内）。
        /// </summary>
        public static bool TryLength(in LogicalVector3 value, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            if (!TrySqrLength(value, out LogicalScalar sqrLength))
            {
                return false;
            }

            if (sqrLength.IsZero)
            {
                result = LogicalScalar.Zero;
                return true;
            }

            return LogicalScalar.TrySqrt(sqrLength, out result);
        }

        /// <summary>
        /// 単位長へ正規化を試みます。ゼロベクトルでは失敗します。
        /// </summary>
        public static bool TryNormalize(in LogicalVector3 value, out LogicalVector3 result)
        {
            result = Zero;
            if (!TrySqrLength(value, out LogicalScalar sqrLength) || sqrLength.IsZero)
            {
                return false;
            }

            if (!LogicalScalar.TrySqrt(sqrLength, out LogicalScalar length) ||
                !LogicalScalar.TryReciprocal(length, out LogicalScalar invLength))
            {
                return false;
            }

            return TryScale(value, invLength, out result);
        }

        /// <summary>(a1*b1 + a2*b2 + a3*b3)をLogicalWideIntで合成してから一度だけ丸めます。</summary>
        private static bool TrySumOfThreeProducts(
            in LogicalScalar a1, in LogicalScalar b1,
            in LogicalScalar a2, in LogicalScalar b2,
            in LogicalScalar a3, in LogicalScalar b3,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            LogicalWideInt p1 = LogicalWideInt.FromSignedProduct(a1.Raw, b1.Raw);
            LogicalWideInt p2 = LogicalWideInt.FromSignedProduct(a2.Raw, b2.Raw);
            LogicalWideInt p3 = LogicalWideInt.FromSignedProduct(a3.Raw, b3.Raw);

            if (!LogicalWideInt.TryAdd(p1, p2, out LogicalWideInt sum12)) return false;
            if (!LogicalWideInt.TryAdd(sum12, p3, out LogicalWideInt sum123)) return false;

            if (!LogicalWideInt.TryRoundToScaleInt(sum123, LogicalScalar.FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <summary>(a1*b1 - a2*b2)をLogicalWideIntで合成してから一度だけ丸めます。</summary>
        private static bool TryDifferenceOfProducts(
            in LogicalScalar a1, in LogicalScalar b1, in LogicalScalar a2, in LogicalScalar b2,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            LogicalWideInt p1 = LogicalWideInt.FromSignedProduct(a1.Raw, b1.Raw);
            LogicalWideInt p2 = LogicalWideInt.FromSignedProduct(a2.Raw, b2.Raw);
            if (!LogicalWideInt.TrySubtract(p1, p2, out LogicalWideInt difference))
            {
                return false;
            }

            if (!LogicalWideInt.TryRoundToScaleInt(difference, LogicalScalar.FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"({X}, {Y}, {Z})";
        }

        /// <inheritdoc/>
        public bool Equals(LogicalVector3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalVector3 other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalVector3 left, LogicalVector3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalVector3 left, LogicalVector3 right) => !left.Equals(right);
    }
}
