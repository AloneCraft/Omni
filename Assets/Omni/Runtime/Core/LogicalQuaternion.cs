using System;

namespace Omni.Core
{
    /// <summary>
    /// <see cref="LogicalRotationScalar"/>を4成分(X,Y,Z,W)持つ高精度Quaternionです。
    /// 乗算・正規化・Position回転はいずれもLogicalWideIntアキュムレータで全項を合成してから
    /// 一度だけ丸め、途中で個々の積を先に丸めて戻すことはしません（複数項の丸め誤差の
    /// 蓄積を避けるため）。論理Positionの回転でも、途中でUnity Quaternion/Matrix4x4へ
    /// 変換しません。
    /// </summary>
    public readonly struct LogicalQuaternion : IEquatable<LogicalQuaternion>
    {
        /// <summary>X成分（ベクトル部）です。</summary>
        public readonly LogicalRotationScalar X;
        /// <summary>Y成分（ベクトル部）です。</summary>
        public readonly LogicalRotationScalar Y;
        /// <summary>Z成分（ベクトル部）です。</summary>
        public readonly LogicalRotationScalar Z;
        /// <summary>W成分（スカラー部）です。</summary>
        public readonly LogicalRotationScalar W;

        /// <summary>単位Quaternion（無回転）です。</summary>
        public static readonly LogicalQuaternion Identity = new LogicalQuaternion(
            LogicalRotationScalar.Zero, LogicalRotationScalar.Zero, LogicalRotationScalar.Zero, LogicalRotationScalar.One);

        /// <summary>
        /// 4つの成分から構築します。
        /// </summary>
        public LogicalQuaternion(in LogicalRotationScalar x, in LogicalRotationScalar y, in LogicalRotationScalar z, in LogicalRotationScalar w)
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
            float x, float y, float z, float w, out LogicalQuaternion result)
        {
            result = Identity;
            if (!LogicalRotationScalar.TryFromFloat(x, out LogicalRotationScalar rx) ||
                !LogicalRotationScalar.TryFromFloat(y, out LogicalRotationScalar ry) ||
                !LogicalRotationScalar.TryFromFloat(z, out LogicalRotationScalar rz) ||
                !LogicalRotationScalar.TryFromFloat(w, out LogicalRotationScalar rw))
            {
                return false;
            }

            result = new LogicalQuaternion(rx, ry, rz, rw);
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
        public static bool TryMultiply(in LogicalQuaternion left, in LogicalQuaternion right, out LogicalQuaternion result)
        {
            result = Identity;

            // w = lw*rw - lx*rx - ly*ry - lz*rz
            if (!LogicalRotationScalar.TrySumOfFourProducts(
                    left.W, right.W, false,
                    left.X, right.X, true,
                    left.Y, right.Y, true,
                    left.Z, right.Z, true,
                    out LogicalRotationScalar w))
            {
                return false;
            }

            // x = lw*rx + lx*rw + ly*rz - lz*ry
            if (!LogicalRotationScalar.TrySumOfFourProducts(
                    left.W, right.X, false,
                    left.X, right.W, false,
                    left.Y, right.Z, false,
                    left.Z, right.Y, true,
                    out LogicalRotationScalar x))
            {
                return false;
            }

            // y = lw*ry - lx*rz + ly*rw + lz*rx
            if (!LogicalRotationScalar.TrySumOfFourProducts(
                    left.W, right.Y, false,
                    left.X, right.Z, true,
                    left.Y, right.W, false,
                    left.Z, right.X, false,
                    out LogicalRotationScalar y))
            {
                return false;
            }

            // z = lw*rz + lx*ry - ly*rx + lz*rw
            if (!LogicalRotationScalar.TrySumOfFourProducts(
                    left.W, right.Z, false,
                    left.X, right.Y, false,
                    left.Y, right.X, true,
                    left.Z, right.W, false,
                    out LogicalRotationScalar z))
            {
                return false;
            }

            result = new LogicalQuaternion(x, y, z, w);
            return true;
        }

        /// <summary>
        /// 正規化を試みます。成分二乗和(X2+Y2+Z2+W2)をLogicalWideIntで合成してから
        /// 十分な整数部headroomを持つLogicalScalarへ丸め、その逆平方根
        /// （<see cref="LogicalScalar.TryReciprocalSqrt"/>）を各成分へ適用します。
        /// 全成分がゼロ（長さゼロ）の場合は失敗します。
        /// </summary>
        public static bool TryNormalize(in LogicalQuaternion value, out LogicalQuaternion result)
        {
            result = Identity;

            if (!LogicalRotationScalar.TrySumOfSquaresToScalar(value.X, value.Y, value.Z, value.W, out LogicalScalar sumOfSquares))
            {
                return false;
            }

            if (!LogicalScalar.TryReciprocalSqrt(sumOfSquares, out LogicalScalar factor))
            {
                return false;
            }

            if (!LogicalRotationScalar.TryMultiplyByScalar(value.X, factor, out LogicalRotationScalar x)) return false;
            if (!LogicalRotationScalar.TryMultiplyByScalar(value.Y, factor, out LogicalRotationScalar y)) return false;
            if (!LogicalRotationScalar.TryMultiplyByScalar(value.Z, factor, out LogicalRotationScalar z)) return false;
            if (!LogicalRotationScalar.TryMultiplyByScalar(value.W, factor, out LogicalRotationScalar w)) return false;

            result = new LogicalQuaternion(x, y, z, w);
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
            in LogicalQuaternion from, in LogicalQuaternion to, in LogicalScalar t, out LogicalQuaternion result)
        {
            result = Identity;
            if (t < LogicalScalar.Zero || t > LogicalScalar.One)
            {
                return false;
            }

            if (t.IsZero)
            {
                result = from;
                return true;
            }

            if (t == LogicalScalar.One)
            {
                result = to;
                return true;
            }

            if (!LogicalRotationScalar.TrySumOfFourProducts(
                    from.X, to.X, false,
                    from.Y, to.Y, false,
                    from.Z, to.Z, false,
                    from.W, to.W, false,
                    out LogicalRotationScalar dot))
            {
                return false;
            }

            LogicalQuaternion target = to;
            if (dot.IsNegative)
            {
                if (!LogicalRotationScalar.TryNegate(to.X, out LogicalRotationScalar nx) ||
                    !LogicalRotationScalar.TryNegate(to.Y, out LogicalRotationScalar ny) ||
                    !LogicalRotationScalar.TryNegate(to.Z, out LogicalRotationScalar nz) ||
                    !LogicalRotationScalar.TryNegate(to.W, out LogicalRotationScalar nw))
                {
                    return false;
                }

                target = new LogicalQuaternion(nx, ny, nz, nw);
            }

            if (!LogicalRotationScalar.TryLerp(from.X, target.X, t, out LogicalRotationScalar x) ||
                !LogicalRotationScalar.TryLerp(from.Y, target.Y, t, out LogicalRotationScalar y) ||
                !LogicalRotationScalar.TryLerp(from.Z, target.Z, t, out LogicalRotationScalar z) ||
                !LogicalRotationScalar.TryLerp(from.W, target.W, t, out LogicalRotationScalar w))
            {
                return false;
            }

            return TryNormalize(new LogicalQuaternion(x, y, z, w), out result);
        }

        /// <summary>
        /// 共役（単位Quaternionであれば逆回転）を試みます。X/Y/Zを符号反転し、Wはそのまま返します。
        /// いずれかの成分がMinValue（-2、単位Quaternionでは実質到達しない値）の場合のみ失敗します。
        /// </summary>
        public static bool TryConjugate(in LogicalQuaternion value, out LogicalQuaternion result)
        {
            result = Identity;
            if (!LogicalRotationScalar.TryNegate(value.X, out LogicalRotationScalar x)) return false;
            if (!LogicalRotationScalar.TryNegate(value.Y, out LogicalRotationScalar y)) return false;
            if (!LogicalRotationScalar.TryNegate(value.Z, out LogicalRotationScalar z)) return false;

            result = new LogicalQuaternion(x, y, z, value.W);
            return true;
        }

        /// <summary>
        /// 単位Quaternionによる論理Vectorの回転を試みます（呼び出し側で正規化済みであることが
        /// 前提です。正規化はこのメソッドの責務ではありません）。
        /// 効率化されたQuaternion回転式 t = 2*cross(q.xyz, v)、v' = v + q.w*t + cross(q.xyz, t)
        /// を使い、各項をLogicalWideIntアキュムレータで合成してから一度だけLogicalScalarへ丸めます。
        /// 途中でUnity Quaternion・Matrix4x4への変換は一切行いません。
        /// </summary>
        public static bool TryRotate(in LogicalQuaternion rotation, in LogicalVector3 vector, out LogicalVector3 result)
        {
            result = LogicalVector3.Zero;

            // t = 2 * cross(q.xyz, v)
            if (!LogicalRotationScalar.TryTwiceDifferenceOfProductsToScalar(rotation.Y, vector.Z, rotation.Z, vector.Y, out LogicalScalar tx)) return false;
            if (!LogicalRotationScalar.TryTwiceDifferenceOfProductsToScalar(rotation.Z, vector.X, rotation.X, vector.Z, out LogicalScalar ty)) return false;
            if (!LogicalRotationScalar.TryTwiceDifferenceOfProductsToScalar(rotation.X, vector.Y, rotation.Y, vector.X, out LogicalScalar tz)) return false;

            // cross(q.xyz, t)
            if (!LogicalRotationScalar.TryDifferenceOfProductsToScalar(rotation.Y, tz, rotation.Z, ty, out LogicalScalar cx)) return false;
            if (!LogicalRotationScalar.TryDifferenceOfProductsToScalar(rotation.Z, tx, rotation.X, tz, out LogicalScalar cy)) return false;
            if (!LogicalRotationScalar.TryDifferenceOfProductsToScalar(rotation.X, ty, rotation.Y, tx, out LogicalScalar cz)) return false;

            // q.w * t
            if (!LogicalRotationScalar.TryMultiplyToScalar(rotation.W, tx, out LogicalScalar wtx)) return false;
            if (!LogicalRotationScalar.TryMultiplyToScalar(rotation.W, ty, out LogicalScalar wty)) return false;
            if (!LogicalRotationScalar.TryMultiplyToScalar(rotation.W, tz, out LogicalScalar wtz)) return false;

            // v' = v + q.w*t + cross(q.xyz, t)（加算はLogicalScalarにとって厳密で丸め不要）
            if (!LogicalScalar.TryAdd(vector.X, wtx, out LogicalScalar sumX)) return false;
            if (!LogicalScalar.TryAdd(sumX, cx, out LogicalScalar resultX)) return false;

            if (!LogicalScalar.TryAdd(vector.Y, wty, out LogicalScalar sumY)) return false;
            if (!LogicalScalar.TryAdd(sumY, cy, out LogicalScalar resultY)) return false;

            if (!LogicalScalar.TryAdd(vector.Z, wtz, out LogicalScalar sumZ)) return false;
            if (!LogicalScalar.TryAdd(sumZ, cz, out LogicalScalar resultZ)) return false;

            result = new LogicalVector3(resultX, resultY, resultZ);
            return true;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"({X}, {Y}, {Z}, {W})";
        }

        /// <inheritdoc/>
        public bool Equals(LogicalQuaternion other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalQuaternion other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalQuaternion left, LogicalQuaternion right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalQuaternion left, LogicalQuaternion right) => !left.Equals(right);
    }
}
