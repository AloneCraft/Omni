using System;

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
