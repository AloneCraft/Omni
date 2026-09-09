using System;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.RotationScalar"/>を4成分(X,Y,Z,W)持つ高精度Quaternionです。
    /// 乗算・正規化・Position回転はいずれもLogicalWideIntアキュムレータで全項を合成してから
    /// 一度だけ丸め、途中で個々の積を先に丸めて戻すことはしません（複数項の丸め誤差の
    /// 蓄積を避けるため）。論理Positionの回転でも、途中でUnity Quaternion/Matrix4x4へ
    /// 変換しません。
    /// </summary>
    public readonly struct Quaternion : IEquatable<Omni.Logical.Quaternion>
    {
        /// <summary>X成分（ベクトル部）です。</summary>
        public readonly Omni.Logical.RotationScalar X;
        /// <summary>Y成分（ベクトル部）です。</summary>
        public readonly Omni.Logical.RotationScalar Y;
        /// <summary>Z成分（ベクトル部）です。</summary>
        public readonly Omni.Logical.RotationScalar Z;
        /// <summary>W成分（スカラー部）です。</summary>
        public readonly Omni.Logical.RotationScalar W;

        /// <summary>単位Quaternion（無回転）です。</summary>
        public static readonly Omni.Logical.Quaternion Identity = new Omni.Logical.Quaternion(
            Omni.Logical.RotationScalar.Zero, Omni.Logical.RotationScalar.Zero, Omni.Logical.RotationScalar.Zero, Omni.Logical.RotationScalar.One);

        /// <summary>
        /// 4つの成分から構築します。
        /// </summary>
        public Quaternion(in Omni.Logical.RotationScalar x, in Omni.Logical.RotationScalar y, in Omni.Logical.RotationScalar z, in Omni.Logical.RotationScalar w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        /// <summary>
        /// IEEE 754単精度の4成分(X,Y,Z,W)から変換を試みます。正規化はしません
        /// （UnityEngine.Quaternion/Unity.Mathematics.quaternionいずれの成分を渡しても
        /// 使えるよう、この型自体はUnity側の型に依存させていません）。
        /// </summary>
        public static bool TryFromFloat4(
            float x, float y, float z, float w, out Omni.Logical.Quaternion result)
        {
            result = Identity;
            if (!Omni.Logical.RotationScalar.TryFromFloat(x, out Omni.Logical.RotationScalar rx) ||
                !Omni.Logical.RotationScalar.TryFromFloat(y, out Omni.Logical.RotationScalar ry) ||
                !Omni.Logical.RotationScalar.TryFromFloat(z, out Omni.Logical.RotationScalar rz) ||
                !Omni.Logical.RotationScalar.TryFromFloat(w, out Omni.Logical.RotationScalar rw))
            {
                return false;
            }

            result = new Omni.Logical.Quaternion(rx, ry, rz, rw);
            return true;
        }

        /// <summary>
        /// Unity描画境界向けの単精度4成分への変換を試みます。
        /// </summary>
        public bool TryToFloat4(
            out float x, out float y, out float z, out float w)
        {
            x = 0f;
            y = 0f;
            z = 0f;
            w = 1f;
            return X.TryToFloat(out x) &&
                   Y.TryToFloat(out y) &&
                   Z.TryToFloat(out z) &&
                   W.TryToFloat(out w);
        }

        /// <summary>
        /// Hamilton積（result = left * right）を試みます。各成分は4項の和で、
        /// LogicalWideIntアキュムレータで全項を合成してから一度だけ丸めます。
        /// </summary>
        public static bool TryMultiply(in Omni.Logical.Quaternion left, in Omni.Logical.Quaternion right, out Omni.Logical.Quaternion result)
        {
            result = Identity;

            // w = lw*rw - lx*rx - ly*ry - lz*rz
            if (!Omni.Logical.RotationScalar.TrySumOfFourProducts(
                    left.W, right.W, false,
                    left.X, right.X, true,
                    left.Y, right.Y, true,
                    left.Z, right.Z, true,
                    out Omni.Logical.RotationScalar w))
            {
                return false;
            }

            // x = lw*rx + lx*rw + ly*rz - lz*ry
            if (!Omni.Logical.RotationScalar.TrySumOfFourProducts(
                    left.W, right.X, false,
                    left.X, right.W, false,
                    left.Y, right.Z, false,
                    left.Z, right.Y, true,
                    out Omni.Logical.RotationScalar x))
            {
                return false;
            }

            // y = lw*ry - lx*rz + ly*rw + lz*rx
            if (!Omni.Logical.RotationScalar.TrySumOfFourProducts(
                    left.W, right.Y, false,
                    left.X, right.Z, true,
                    left.Y, right.W, false,
                    left.Z, right.X, false,
                    out Omni.Logical.RotationScalar y))
            {
                return false;
            }

            // z = lw*rz + lx*ry - ly*rx + lz*rw
            if (!Omni.Logical.RotationScalar.TrySumOfFourProducts(
                    left.W, right.Z, false,
                    left.X, right.Y, false,
                    left.Y, right.X, true,
                    left.Z, right.W, false,
                    out Omni.Logical.RotationScalar z))
            {
                return false;
            }

            result = new Omni.Logical.Quaternion(x, y, z, w);
            return true;
        }

        /// <summary>
        /// 正規化を試みます。成分二乗和(X2+Y2+Z2+W2)をLogicalWideIntで合成してから
        /// 十分な整数部headroomを持つLogicalScalarへ丸め、その逆平方根
        /// （<see cref="Omni.Logical.Scalar.TryReciprocalSqrt"/>）を各成分へ適用します。
        /// 全成分がゼロ（長さゼロ）の場合は失敗します。
        /// </summary>
        public static bool TryNormalize(in Omni.Logical.Quaternion value, out Omni.Logical.Quaternion result)
        {
            result = Identity;

            if (!Omni.Logical.RotationScalar.TrySumOfSquaresToScalar(value.X, value.Y, value.Z, value.W, out Omni.Logical.Scalar sumOfSquares))
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TryReciprocalSqrt(sumOfSquares, out Omni.Logical.Scalar factor))
            {
                return false;
            }

            if (!Omni.Logical.RotationScalar.TryMultiplyByScalar(value.X, factor, out Omni.Logical.RotationScalar x)) return false;
            if (!Omni.Logical.RotationScalar.TryMultiplyByScalar(value.Y, factor, out Omni.Logical.RotationScalar y)) return false;
            if (!Omni.Logical.RotationScalar.TryMultiplyByScalar(value.Z, factor, out Omni.Logical.RotationScalar z)) return false;
            if (!Omni.Logical.RotationScalar.TryMultiplyByScalar(value.W, factor, out Omni.Logical.RotationScalar w)) return false;

            result = new Omni.Logical.Quaternion(x, y, z, w);
            return true;
        }

        /// <summary>
        /// 2つの回転を成分ごとに線形補間し、正規化して返します（nlerp）。
        /// <para>
        /// slerpではなくnlerpにしているのは、ベイク済みサンプル間の補間が対象で、
        /// 隣接サンプルの角度差が1/60秒ぶんと小さく、この範囲では両者の差が
        /// 角速度のわずかなむらにしかならない一方、slerpは<c>acos</c>と<c>sin</c>を
        /// 固定小数点で評価する必要があり、毎フレームの経路には重すぎるためです。
        /// </para>
        /// <para>
        /// 内積が負の場合は<paramref name="to"/>の符号を反転してから補間します。
        /// Quaternionはqと-qが同じ回転を表すため、これをしないと補間が
        /// 長い方の弧を通り、カメラが1フレームだけ逆回転して見えます。
        /// </para>
        /// </summary>
        /// <param name="from">開始回転。</param>
        /// <param name="to">終了回転。</param>
        /// <param name="t">補間比率(0〜1)。範囲外は失敗します。</param>
        /// <param name="result">補間結果。失敗時はIdentity。</param>
        public static bool TryNlerp(
            in Omni.Logical.Quaternion from, in Omni.Logical.Quaternion to, in Omni.Logical.Scalar t, out Omni.Logical.Quaternion result)
        {
            result = Identity;
            if (t < Omni.Logical.Scalar.Zero || t > Omni.Logical.Scalar.One)
            {
                return false;
            }

            if (t.IsZero)
            {
                result = from;
                return true;
            }

            if (t == Omni.Logical.Scalar.One)
            {
                result = to;
                return true;
            }

            if (!Omni.Logical.RotationScalar.TrySumOfFourProducts(
                    from.X, to.X, false,
                    from.Y, to.Y, false,
                    from.Z, to.Z, false,
                    from.W, to.W, false,
                    out Omni.Logical.RotationScalar dot))
            {
                return false;
            }

            Omni.Logical.Quaternion target = to;
            if (dot.IsNegative)
            {
                if (!Omni.Logical.RotationScalar.TryNegate(to.X, out Omni.Logical.RotationScalar nx) ||
                    !Omni.Logical.RotationScalar.TryNegate(to.Y, out Omni.Logical.RotationScalar ny) ||
                    !Omni.Logical.RotationScalar.TryNegate(to.Z, out Omni.Logical.RotationScalar nz) ||
                    !Omni.Logical.RotationScalar.TryNegate(to.W, out Omni.Logical.RotationScalar nw))
                {
                    return false;
                }

                target = new Omni.Logical.Quaternion(nx, ny, nz, nw);
            }

            if (!Omni.Logical.RotationScalar.TryLerp(from.X, target.X, t, out Omni.Logical.RotationScalar x) ||
                !Omni.Logical.RotationScalar.TryLerp(from.Y, target.Y, t, out Omni.Logical.RotationScalar y) ||
                !Omni.Logical.RotationScalar.TryLerp(from.Z, target.Z, t, out Omni.Logical.RotationScalar z) ||
                !Omni.Logical.RotationScalar.TryLerp(from.W, target.W, t, out Omni.Logical.RotationScalar w))
            {
                return false;
            }

            return TryNormalize(new Omni.Logical.Quaternion(x, y, z, w), out result);
        }

        /// <summary>
        /// 共役（単位Quaternionであれば逆回転）を試みます。X/Y/Zを符号反転し、Wはそのまま返します。
        /// いずれかの成分がMinValue（-2、単位Quaternionでは実質到達しない値）の場合のみ失敗します。
        /// </summary>
        public static bool TryConjugate(in Omni.Logical.Quaternion value, out Omni.Logical.Quaternion result)
        {
            result = Identity;
            if (!Omni.Logical.RotationScalar.TryNegate(value.X, out Omni.Logical.RotationScalar x)) return false;
            if (!Omni.Logical.RotationScalar.TryNegate(value.Y, out Omni.Logical.RotationScalar y)) return false;
            if (!Omni.Logical.RotationScalar.TryNegate(value.Z, out Omni.Logical.RotationScalar z)) return false;

            result = new Omni.Logical.Quaternion(x, y, z, value.W);
            return true;
        }

        /// <summary>
        /// 単位Quaternionによる論理Vectorの回転を試みます（呼び出し側で正規化済みであることが
        /// 前提です。正規化はこのメソッドの責務ではありません）。
        /// 効率化されたQuaternion回転式 t = 2*cross(q.xyz, v)、v' = v + q.w*t + cross(q.xyz, t)
        /// を使い、各項をLogicalWideIntアキュムレータで合成してから一度だけLogicalScalarへ丸めます。
        /// 途中でUnity Quaternion・Matrix4x4への変換は一切行いません。
        /// </summary>
        public static bool TryRotate(in Omni.Logical.Quaternion rotation, in Omni.Logical.Vector3 vector, out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;

            // t = 2 * cross(q.xyz, v)
            if (!Omni.Logical.RotationScalar.TryTwiceDifferenceOfProductsToScalar(rotation.Y, vector.Z, rotation.Z, vector.Y, out Omni.Logical.Scalar tx)) return false;
            if (!Omni.Logical.RotationScalar.TryTwiceDifferenceOfProductsToScalar(rotation.Z, vector.X, rotation.X, vector.Z, out Omni.Logical.Scalar ty)) return false;
            if (!Omni.Logical.RotationScalar.TryTwiceDifferenceOfProductsToScalar(rotation.X, vector.Y, rotation.Y, vector.X, out Omni.Logical.Scalar tz)) return false;

            // cross(q.xyz, t)
            if (!Omni.Logical.RotationScalar.TryDifferenceOfProductsToScalar(rotation.Y, tz, rotation.Z, ty, out Omni.Logical.Scalar cx)) return false;
            if (!Omni.Logical.RotationScalar.TryDifferenceOfProductsToScalar(rotation.Z, tx, rotation.X, tz, out Omni.Logical.Scalar cy)) return false;
            if (!Omni.Logical.RotationScalar.TryDifferenceOfProductsToScalar(rotation.X, ty, rotation.Y, tx, out Omni.Logical.Scalar cz)) return false;

            // q.w * t
            if (!Omni.Logical.RotationScalar.TryMultiplyToScalar(rotation.W, tx, out Omni.Logical.Scalar wtx)) return false;
            if (!Omni.Logical.RotationScalar.TryMultiplyToScalar(rotation.W, ty, out Omni.Logical.Scalar wty)) return false;
            if (!Omni.Logical.RotationScalar.TryMultiplyToScalar(rotation.W, tz, out Omni.Logical.Scalar wtz)) return false;

            // v' = v + q.w*t + cross(q.xyz, t)（加算はLogicalScalarにとって厳密で丸め不要）
            if (!Omni.Logical.Scalar.TryAdd(vector.X, wtx, out Omni.Logical.Scalar sumX)) return false;
            if (!Omni.Logical.Scalar.TryAdd(sumX, cx, out Omni.Logical.Scalar resultX)) return false;

            if (!Omni.Logical.Scalar.TryAdd(vector.Y, wty, out Omni.Logical.Scalar sumY)) return false;
            if (!Omni.Logical.Scalar.TryAdd(sumY, cy, out Omni.Logical.Scalar resultY)) return false;

            if (!Omni.Logical.Scalar.TryAdd(vector.Z, wtz, out Omni.Logical.Scalar sumZ)) return false;
            if (!Omni.Logical.Scalar.TryAdd(sumZ, cz, out Omni.Logical.Scalar resultZ)) return false;

            result = new Omni.Logical.Vector3(resultX, resultY, resultZ);
            return true;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"({X}, {Y}, {Z}, {W})";
        }

        /// <inheritdoc/>
        public bool Equals(Omni.Logical.Quaternion other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Omni.Logical.Quaternion other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.Quaternion left, Omni.Logical.Quaternion right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.Quaternion left, Omni.Logical.Quaternion right) => !left.Equals(right);
    }
}
