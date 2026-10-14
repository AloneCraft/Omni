using System;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.RotationScalar"/>を4成分(X,Y,Z,W)持つ高精度Quaternionです。
    /// 乗算は各成分の4項の積を256ビットのアキュムレータで全て合成してから一度だけ丸めます
    /// （個々の積を先に丸めて足す誤差の蓄積を避けるため）。
    /// 正規化・nlerp・ベクトルの回転は複数の段に分かれ、段ごとに丸めます。
    /// 丸めの回数と誤差の上限は各演算の説明にあります（正規化は係数をScalar（2^-96刻み）で持つため、
    /// 成分の精度が約2^-96で頭打ちになり、単位Quaternionによるベクトルの回転は成分あたり最大約1.9量子の誤差です。
    /// 非単位Quaternionでは<see cref="TryRotate"/>の説明のとおり上限が大きくなり、成分が±2に近いと4量子に近づきます）。
    /// 論理Positionの回転でも、途中でUnity Quaternion/Matrix4x4へ変換しません。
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
        /// 符号付き256ビット（小数部252ビット）のアキュムレータで全項を合成してから一度だけ最近接偶数で丸めます。
        /// 結果の成分が表現範囲（-2以上2未満）を超えるときは失敗します。
        /// 途中の和が±8.0に達しても失敗しますが、これは成分が±2に近い極端な非単位Quaternionの場合で、
        /// 単位Quaternion同士では起きません。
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
        /// 正規化を試みます。成分二乗和(X2+Y2+Z2+W2)を256ビットのアキュムレータで合成して、
        /// 一度だけ最近接偶数でScalar（小数部96ビット）へ丸め、その逆平方根
        /// （<see cref="Omni.Logical.Scalar.TryReciprocalSqrt"/>）を係数として各成分に掛けます
        /// （成分ごとに最近接偶数で丸めます）。丸めは、二乗和で1回、成分ごとに1回です。
        /// <para>
        /// 係数がScalar（2^-96刻み）なので、正規化後の精度は回転成分の分解能（2^-126）より粗く、約2^-96で頭打ちになります。
        /// 二乗和Sが0.25〜4（長さが0.5〜2）の範囲では、厳密な q/|q| との成分ごとの絶対誤差は、入力の成分をq_iとして
        /// |q_i|*(0.25*S^-1.5 + 4*max(1, 1/sqrt(S)) + 0.5*sqrt(S))*2^-96 + 2^-127 以内です
        /// （二乗和の丸め（2^-97）が係数へ伝わる分、<see cref="Omni.Logical.Scalar.TryReciprocalSqrt"/>の誤差上限、成分の丸めから導いた上限です）。
        /// 単位Quaternion（S≈1）では、成分あたり約4.75*2^-96（約6×10^-29）以内です。
        /// 二乗和が小さいほど、二乗和を2^-96刻みに丸める相対誤差が大きくなるため、精度は落ちます。
        /// </para>
        /// <para>
        /// 次の場合は失敗します（resultはIdentity）。
        /// </para>
        /// <list type="bullet">
        /// <item><description>二乗和が2^-97以下のとき。Scalarの分解能の半分以下でゼロに丸まるためで、全成分がゼロの場合を含みます（長さにして約2^-48.5以下）。</description></item>
        /// <item><description>二乗和が丸めて、ちょうど1量子（2^-96）になるとき。<see cref="Omni.Logical.Scalar.TryReciprocalSqrt"/>がこの値で失敗するためです。</description></item>
        /// <item><description>二乗和が8.0以上のとき。256ビットのアキュムレータが桁あふれします。単位Quaternionでは起きません。</description></item>
        /// <item><description>結果の成分が表現範囲を超えるとき。</description></item>
        /// </list>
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
        /// <para>
        /// <paramref name="t"/> が0のときは<paramref name="from"/>を、1のときは<paramref name="to"/>を、
        /// 正規化も符号の反転もせずそのまま返します（非単位Quaternionでも成功します）。
        /// 0と1の間では、成分ごとの補間を <c>from + RNE((to-from)*t)</c> の順で積だけ丸め、その結果を
        /// <see cref="TryNormalize"/> で正規化します。積の丸めは成分あたり2^-127以内で、
        /// 正規化の段階の誤差は、補間した値に<see cref="TryNormalize"/>の誤差上限を当てはめたものです。
        /// 単位Quaternion同士では、補間した値の二乗和が0.5〜1になるため、正規化の段階の誤差は成分あたり約4.75*2^-96以内です。
        /// </para>
        /// <para>
        /// 次の場合は失敗します（resultはIdentity）。<paramref name="t"/>の範囲外以外の条件は、
        /// 単位Quaternion同士では起きず、成分が±2に近い極端な非単位Quaternionなどの場合です。
        /// </para>
        /// <list type="bullet">
        /// <item><description><paramref name="t"/> が0〜1の範囲外のとき。</description></item>
        /// <item><description>内積 <c>from・to</c> の4項の和が表現範囲（-2以上2未満）を超えるとき。</description></item>
        /// <item><description>内積が負で、<paramref name="to"/>のいずれかの成分がMinValue（-2）のとき。符号を反転できません。</description></item>
        /// <item><description>反転後の<paramref name="to"/>と<paramref name="from"/>の成分の差が、表現範囲を超えるとき。</description></item>
        /// <item><description>補間した値が<see cref="TryNormalize"/>の失敗条件に当たるとき（二乗和が小さすぎる・大きすぎる場合など）。</description></item>
        /// </list>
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
        /// を使います。途中でUnity Quaternion・Matrix4x4への変換は一切行いません。
        /// <para>
        /// 丸めは3か所です。t、q.w*t、cross(q.xyz, t) を、それぞれScalarへ最近接偶数で丸めます
        /// （tとcrossの各項の積と差は、アキュムレータで厳密に合成してから一度だけ丸めます）。
        /// q.w*t と cross は丸め済みのtから計算するため、tの丸めが伝わります。最後の加算は厳密です。
        /// 厳密な式の値との差は、各成分で 1 + 0.5*(|w| + |qa| + |qb|) 量子（1量子 = 2^-96）以内です。
        /// qa、qbはその成分の外積に現れるQuaternionの2成分です。この上限は単位Quaternionでは最大でも約1.87量子で、
        /// 成分が±2に近い非単位Quaternionでは4量子に近づきます。
        /// </para>
        /// <para>
        /// t、q.w*t、cross(q.xyz, t)、または部分和 v + q.w*t のどれかがScalarの範囲を超えると、
        /// 最終的な結果が表現できる場合でも失敗します。丸めの差が上の上限まで届くため、
        /// 厳密な値がこれらの範囲の端から上限以内にあるときも、範囲を超えて失敗することがあります。
        /// </para>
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
