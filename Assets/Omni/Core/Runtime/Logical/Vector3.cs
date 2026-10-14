using System;
using Unity.Mathematics;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.Scalar"/>を3成分持つ共通数学Vectorです。Omniの論理
    /// Position/Scaleの基礎になります（Position用途の意味の分離は<see cref="Omni.Logical.Position3"/>で
    /// 行い、Scaleはこの型を直接使います）。
    /// </summary>
    public readonly struct Vector3 : IEquatable<Omni.Logical.Vector3>
    {
        /// <summary>X成分です。</summary>
        public readonly Omni.Logical.Scalar X;
        /// <summary>Y成分です。</summary>
        public readonly Omni.Logical.Scalar Y;
        /// <summary>Z成分です。</summary>
        public readonly Omni.Logical.Scalar Z;

        /// <summary>ゼロベクトルです。</summary>
        public static readonly Omni.Logical.Vector3 Zero =
            new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);

        /// <summary>各成分が1.0のベクトルです。</summary>
        public static readonly Omni.Logical.Vector3 One =
            new Omni.Logical.Vector3(Omni.Logical.Scalar.One, Omni.Logical.Scalar.One, Omni.Logical.Scalar.One);

        /// <summary>
        /// 3つの成分から構築します。
        /// </summary>
        public Vector3(in Omni.Logical.Scalar x, in Omni.Logical.Scalar y, in Omni.Logical.Scalar z)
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
        public static bool TryFromFloat3(float3 value, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!Omni.Logical.Scalar.TryFromFloat(value.x, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryFromFloat(value.y, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryFromFloat(value.z, out Omni.Logical.Scalar z))
            {
                return false;
            }

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>加算を試みます。いずれかの成分がオーバーフローすると失敗します。</summary>
        public static bool TryAdd(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!Omni.Logical.Scalar.TryAdd(left.X, right.X, out Omni.Logical.Scalar x)) return false;
            if (!Omni.Logical.Scalar.TryAdd(left.Y, right.Y, out Omni.Logical.Scalar y)) return false;
            if (!Omni.Logical.Scalar.TryAdd(left.Z, right.Z, out Omni.Logical.Scalar z)) return false;
            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>減算を試みます。いずれかの成分がオーバーフローすると失敗します。</summary>
        public static bool TrySubtract(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!Omni.Logical.Scalar.TrySubtract(left.X, right.X, out Omni.Logical.Scalar x)) return false;
            if (!Omni.Logical.Scalar.TrySubtract(left.Y, right.Y, out Omni.Logical.Scalar y)) return false;
            if (!Omni.Logical.Scalar.TrySubtract(left.Z, right.Z, out Omni.Logical.Scalar z)) return false;
            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>符号反転を試みます。いずれかの成分がMinValueだと失敗します。</summary>
        public static bool TryNegate(in Omni.Logical.Vector3 value, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!Omni.Logical.Scalar.TryNegate(value.X, out Omni.Logical.Scalar x)) return false;
            if (!Omni.Logical.Scalar.TryNegate(value.Y, out Omni.Logical.Scalar y)) return false;
            if (!Omni.Logical.Scalar.TryNegate(value.Z, out Omni.Logical.Scalar z)) return false;
            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>スカラー倍を試みます。</summary>
        public static bool TryScale(in Omni.Logical.Vector3 value, in Omni.Logical.Scalar scalar, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!Omni.Logical.Scalar.TryMultiply(value.X, scalar, out Omni.Logical.Scalar x)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(value.Y, scalar, out Omni.Logical.Scalar y)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(value.Z, scalar, out Omni.Logical.Scalar z)) return false;
            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>
        /// 成分ごとの線形補間を試みます。各成分は<see cref="Omni.Logical.Scalar.TryLerp"/>と
        /// 同じく「先に差を取ってから比率を掛ける」順序で計算するため、巨大な絶対座標どうしの
        /// 補間でも差分の精度が丸めに埋もれません。
        /// 失敗条件も成分ごとの<see cref="Omni.Logical.Scalar.TryLerp"/>と同じで、<paramref name="t"/> が0〜1の範囲外のときと、
        /// いずれかの成分で差 <c>to-from</c> が表現範囲を超えるとき（<c>t</c> が0でも1でもなく、その成分の端点が異なる場合）に失敗します。
        /// </summary>
        /// <param name="from">開始値。</param>
        /// <param name="to">終了値。</param>
        /// <param name="t">補間比率(0〜1)。範囲外は失敗します。</param>
        /// <param name="result">補間結果。失敗時はゼロ。</param>
        public static bool TryLerp(in Omni.Logical.Vector3 from, in Omni.Logical.Vector3 to, in Omni.Logical.Scalar t, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!Omni.Logical.Scalar.TryLerp(from.X, to.X, t, out Omni.Logical.Scalar x)) return false;
            if (!Omni.Logical.Scalar.TryLerp(from.Y, to.Y, t, out Omni.Logical.Scalar y)) return false;
            if (!Omni.Logical.Scalar.TryLerp(from.Z, to.Z, t, out Omni.Logical.Scalar z)) return false;
            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>
        /// 内積を試みます。3つの積をLogicalWideIntアキュムレータで合成してから
        /// 一度だけLogicalScalarへ丸めます（個々の積を先に丸めてから合成する誤差の
        /// 蓄積を避けるため。厳密なGram-Schmidt直交化等に使用）。
        /// </summary>
        public static bool TryDot(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Scalar result)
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
        public static bool TryCross(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!TryDifferenceOfProducts(left.Y, right.Z, left.Z, right.Y, out Omni.Logical.Scalar x)) return false;
            if (!TryDifferenceOfProducts(left.Z, right.X, left.X, right.Z, out Omni.Logical.Scalar y)) return false;
            if (!TryDifferenceOfProducts(left.X, right.Y, left.Y, right.X, out Omni.Logical.Scalar z)) return false;

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>長さの2乗を試みます（<see cref="TryDot"/>(value, value)と同じです）。</summary>
        public static bool TrySqrLength(in Omni.Logical.Vector3 value, out Omni.Logical.Scalar result)
        {
            return TryDot(value, value, out result);
        }

        /// <summary>
        /// 長さを試みます。最大絶対成分で先に正規化するため、結果が表現可能なら
        /// 各成分の2乗がScalar範囲を越える巨大ベクトルでも計算できます。
        /// 成分がMinValue（-2^95）のときは、長さが2^95以上で表現できないため失敗します。
        /// </summary>
        public static bool TryLength(in Omni.Logical.Vector3 value, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (!TryScaleForLength(value, out Omni.Logical.Vector3 scaled, out Omni.Logical.Scalar scale))
            {
                return false;
            }

            if (scale.IsZero)
            {
                return true;
            }

            return TrySqrLength(scaled, out Omni.Logical.Scalar scaledSqrLength) &&
                Omni.Logical.Scalar.TrySqrt(scaledSqrLength, out Omni.Logical.Scalar scaledLength) &&
                Omni.Logical.Scalar.TryMultiply(scale, scaledLength, out result);
        }

        /// <summary>
        /// 単位長へ正規化を試みます。最大絶対成分で先に縮小してから長さで割るため、巨大な成分でも計算できます。
        /// 次の場合は失敗します（resultはゼロ）。
        /// <list type="bullet">
        /// <item><description>全成分がゼロのとき。</description></item>
        /// <item><description>いずれかの成分がMinValue（-2^95）のとき。絶対値が表現できないため、正規化結果が表現できる場合（例: (MinValue, 0, 0) → (-1, 0, 0)）でも失敗します。</description></item>
        /// </list>
        /// </summary>
        public static bool TryNormalize(in Omni.Logical.Vector3 value, out Omni.Logical.Vector3 result)
        {
            result = Zero;
            if (!TryScaleForLength(value, out Omni.Logical.Vector3 scaled, out Omni.Logical.Scalar scale) ||
                scale.IsZero ||
                !TrySqrLength(scaled, out Omni.Logical.Scalar sqrLength) || sqrLength.IsZero)
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TrySqrt(sqrLength, out Omni.Logical.Scalar length) ||
                !Omni.Logical.Scalar.TryDivide(scaled.X, length, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryDivide(scaled.Y, length, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryDivide(scaled.Z, length, out Omni.Logical.Scalar z))
            {
                return false;
            }

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>長さ計算用に、最大絶対成分が1になるよう各成分を縮小します。</summary>
        private static bool TryScaleForLength(
            in Omni.Logical.Vector3 value,
            out Omni.Logical.Vector3 scaled,
            out Omni.Logical.Scalar scale)
        {
            scaled = Zero;
            scale = Omni.Logical.Scalar.Zero;
            if (!TryAbsolute(value.X, out Omni.Logical.Scalar ax) ||
                !TryAbsolute(value.Y, out Omni.Logical.Scalar ay) ||
                !TryAbsolute(value.Z, out Omni.Logical.Scalar az))
            {
                return false;
            }

            scale = ax >= ay ? ax : ay;
            if (az > scale)
            {
                scale = az;
            }

            if (scale.IsZero)
            {
                return true;
            }

            if (!Omni.Logical.Scalar.TryDivide(value.X, scale, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryDivide(value.Y, scale, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryDivide(value.Z, scale, out Omni.Logical.Scalar z))
            {
                return false;
            }

            scaled = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        private static bool TryAbsolute(
            in Omni.Logical.Scalar value, out Omni.Logical.Scalar absolute)
        {
            if (!value.IsNegative)
            {
                absolute = value;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(value, out absolute);
        }

        /// <summary>(a1*b1 + a2*b2 + a3*b3)をLogicalWideIntで合成してから一度だけ丸めます。</summary>
        private static bool TrySumOfThreeProducts(
            in Omni.Logical.Scalar a1, in Omni.Logical.Scalar b1,
            in Omni.Logical.Scalar a2, in Omni.Logical.Scalar b2,
            in Omni.Logical.Scalar a3, in Omni.Logical.Scalar b3,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            Omni.Logical.WideInt p1 = Omni.Logical.WideInt.FromSignedProduct(a1.Raw, b1.Raw);
            Omni.Logical.WideInt p2 = Omni.Logical.WideInt.FromSignedProduct(a2.Raw, b2.Raw);
            Omni.Logical.WideInt p3 = Omni.Logical.WideInt.FromSignedProduct(a3.Raw, b3.Raw);

            if (!Omni.Logical.WideInt.TryAdd(p1, p2, out Omni.Logical.WideInt sum12)) return false;
            if (!Omni.Logical.WideInt.TryAdd(sum12, p3, out Omni.Logical.WideInt sum123)) return false;

            if (!Omni.Logical.WideInt.TryRoundToScaleInt(sum123, Omni.Logical.Scalar.FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <summary>(a1*b1 - a2*b2)をLogicalWideIntで合成してから一度だけ丸めます。</summary>
        private static bool TryDifferenceOfProducts(
            in Omni.Logical.Scalar a1, in Omni.Logical.Scalar b1, in Omni.Logical.Scalar a2, in Omni.Logical.Scalar b2,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            Omni.Logical.WideInt p1 = Omni.Logical.WideInt.FromSignedProduct(a1.Raw, b1.Raw);
            Omni.Logical.WideInt p2 = Omni.Logical.WideInt.FromSignedProduct(a2.Raw, b2.Raw);
            if (!Omni.Logical.WideInt.TrySubtract(p1, p2, out Omni.Logical.WideInt difference))
            {
                return false;
            }

            if (!Omni.Logical.WideInt.TryRoundToScaleInt(difference, Omni.Logical.Scalar.FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"({X}, {Y}, {Z})";
        }

        /// <inheritdoc/>
        public bool Equals(Omni.Logical.Vector3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Omni.Logical.Vector3 other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.Vector3 left, Omni.Logical.Vector3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.Vector3 left, Omni.Logical.Vector3 right) => !left.Equals(right);
    }
}
