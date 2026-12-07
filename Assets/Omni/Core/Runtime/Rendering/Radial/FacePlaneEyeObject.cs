using System;
using UnityEngine;

namespace Omni.Rendering.Radial
{
    /// <summary>
    /// 交点方式(面と視線の交点)が面までの距離を物体座標で測るための、「描画の中心を物体座標で表した値」を作ります。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md
    /// </summary>
    /// <remarks>
    /// GPU で「Camera に最も近い頂点の相対位置」から面までの距離を測ると、x・y・z が共有する指数が長さ方向で決まり、
    /// 横方向も丸まります(10⁹ m の柱で約 15 m)。物体座標なら柱は ±0.5 の箱のままなので、中心の物体座標を
    /// 高い精度で渡せば、面までの距離は Mesh のデータの精度で求まります。
    /// <para>
    /// 基底をそのまま double で逆に解くと、傾いた長い物で向きの 10⁻¹⁶ の誤差が長さ倍に広がります。
    /// そこで列ごとに 2 の累乗で大きさを揃えてから Logical(固定小数点)で逆に解き、最後に double へ直して、
    /// 上位と下位の float 2 つ(合わせて約 48 ビット)に分けます。
    /// </para>
    /// </remarks>
    internal static class FacePlaneEyeObject
    {
        /// <summary>
        /// 中心の物体座標 c_os = B⁻¹(中心 − 物の位置) を、上位(hi)と下位(lo)の float に分けて返します。
        /// </summary>
        /// <param name="basis">物体座標から Logical の向き・倍率への基底(行優先、matrix * vector)。</param>
        /// <param name="objectMinusCenter">物の位置 − 描画の中心(Logical で引いた値)。</param>
        /// <param name="high">上位(xyz)と、使える印(w = 1)。</param>
        /// <param name="low">下位(xyz)。w は 0。</param>
        /// <returns>基底が逆に解けて、値が float で表せる場合は true。false のときは両方 0(GPU は最も近い頂点から測る交点方式へ戻る)。</returns>
        internal static bool TryEncode(
            in Omni.Logical.Matrix3x3 basis,
            in Omni.Logical.Vector3 objectMinusCenter,
            out Vector4 high,
            out Vector4 low)
        {
            PreparedBasis prepared = Prepare(basis);
            return TryEncode(in prepared, in objectMinusCenter, out high, out low);
        }

        /// <summary>
        /// 基底だけで決まる部分(列ごとの 2 の指数と、大きさを揃えた基底の逆行列)。
        /// 逆行列は固定小数点の掛け算と割り算を多く使って重いので、基底が変わらない間は使い回します
        /// (BRG はカメラが動くたびに全部の物の値を作り直すので、森の 2,000 本ほどで 1 フレーム約 29 ms かかっていた。2026-11-21)。
        /// </summary>
        internal readonly struct PreparedBasis
        {
            internal readonly bool HasValue;
            internal readonly bool Valid;
            internal readonly Omni.Logical.Matrix3x3 Basis;
            internal readonly Omni.Logical.Matrix3x3 Inverse;
            internal readonly int K0, K1, K2;

            internal PreparedBasis(in Omni.Logical.Matrix3x3 basis, bool valid,
                in Omni.Logical.Matrix3x3 inverse, int k0, int k1, int k2)
            {
                HasValue = true;
                Valid = valid;
                Basis = basis;
                Inverse = inverse;
                K0 = k0;
                K1 = k1;
                K2 = k2;
            }

            /// <summary>この準備が、指定の基底から作ったものか。</summary>
            internal bool Matches(in Omni.Logical.Matrix3x3 basis) => HasValue && Basis.Equals(basis);
        }

        /// <summary>基底から <see cref="PreparedBasis"/> を作ります。逆に解けない基底は Valid = false。</summary>
        internal static PreparedBasis Prepare(in Omni.Logical.Matrix3x3 basis)
        {
            if (!TryColumnExponent(basis.M00, basis.M10, basis.M20, out int k0) ||
                !TryColumnExponent(basis.M01, basis.M11, basis.M21, out int k1) ||
                !TryColumnExponent(basis.M02, basis.M12, basis.M22, out int k2))
            {
                return new PreparedBasis(basis, false, Omni.Logical.Matrix3x3.Identity, 0, 0, 0);
            }

            // B' = B · diag(2^k)。2 の累乗を掛けるだけなので、向きの情報は落ちない。
            if (!Scale(basis.M00, k0, out var m00) || !Scale(basis.M01, k1, out var m01) || !Scale(basis.M02, k2, out var m02) ||
                !Scale(basis.M10, k0, out var m10) || !Scale(basis.M11, k1, out var m11) || !Scale(basis.M12, k2, out var m12) ||
                !Scale(basis.M20, k0, out var m20) || !Scale(basis.M21, k1, out var m21) || !Scale(basis.M22, k2, out var m22))
            {
                return new PreparedBasis(basis, false, Omni.Logical.Matrix3x3.Identity, 0, 0, 0);
            }

            var normalized = new Omni.Logical.Matrix3x3(m00, m01, m02, m10, m11, m12, m20, m21, m22);
            // B⁻¹ = diag(2^k) · B'⁻¹
            if (!normalized.TryInverse(out Omni.Logical.Matrix3x3 inverse))
            {
                return new PreparedBasis(basis, false, Omni.Logical.Matrix3x3.Identity, 0, 0, 0);
            }

            return new PreparedBasis(basis, true, inverse, k0, k1, k2);
        }

        /// <summary><see cref="TryEncode(in Omni.Logical.Matrix3x3, in Omni.Logical.Vector3, out Vector4, out Vector4)"/> と同じ値を、準備済みの基底から作ります。</summary>
        internal static bool TryEncode(
            in PreparedBasis prepared,
            in Omni.Logical.Vector3 objectMinusCenter,
            out Vector4 high,
            out Vector4 low)
        {
            high = Vector4.zero;
            low = Vector4.zero;
            if (!prepared.Valid ||
                !Omni.Logical.Vector3.TryNegate(objectMinusCenter, out Omni.Logical.Vector3 centerMinusObject) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(prepared.Inverse, centerMinusObject, out Omni.Logical.Vector3 scaled) ||
                !TrySplit(scaled.X, prepared.K0, out float hx, out float lx) ||
                !TrySplit(scaled.Y, prepared.K1, out float hy, out float ly) ||
                !TrySplit(scaled.Z, prepared.K2, out float hz, out float lz))
            {
                return false;
            }

            high = new Vector4(hx, hy, hz, 1f);
            low = new Vector4(lx, ly, lz, 0f);
            return true;
        }

        /// <summary>
        /// <see cref="TryEncode"/> と同じ値を、double 2 つ(上位 + 下位。約 106 ビット)で返します。
        /// CPU で長い三角形を切り出す時(<c>OmniNearPatch</c>)に使います。float 2 つでは、10¹⁸ m を超える物で長さの方向の位置が
        /// 箱(既定 100 km)より大きくずれ、視点の近くではない所を切り出すため。
        /// </summary>
        internal static bool TryEncodeDouble(
            in Omni.Logical.Matrix3x3 basis,
            in Omni.Logical.Vector3 objectMinusCenter,
            out double[] high,
            out double[] low)
        {
            high = new double[3];
            low = new double[3];
            if (!TryColumnExponent(basis.M00, basis.M10, basis.M20, out int k0) ||
                !TryColumnExponent(basis.M01, basis.M11, basis.M21, out int k1) ||
                !TryColumnExponent(basis.M02, basis.M12, basis.M22, out int k2) ||
                !Scale(basis.M00, k0, out var m00) || !Scale(basis.M01, k1, out var m01) || !Scale(basis.M02, k2, out var m02) ||
                !Scale(basis.M10, k0, out var m10) || !Scale(basis.M11, k1, out var m11) || !Scale(basis.M12, k2, out var m12) ||
                !Scale(basis.M20, k0, out var m20) || !Scale(basis.M21, k1, out var m21) || !Scale(basis.M22, k2, out var m22))
            {
                return false;
            }

            var normalized = new Omni.Logical.Matrix3x3(m00, m01, m02, m10, m11, m12, m20, m21, m22);
            if (!normalized.TryInverse(out Omni.Logical.Matrix3x3 inverse) ||
                !Omni.Logical.Vector3.TryNegate(objectMinusCenter, out Omni.Logical.Vector3 centerMinusObject) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(inverse, centerMinusObject, out Omni.Logical.Vector3 scaled))
            {
                return false;
            }

            return TrySplitDouble(scaled.X, k0, out high[0], out low[0]) &&
                   TrySplitDouble(scaled.Y, k1, out high[1], out low[1]) &&
                   TrySplitDouble(scaled.Z, k2, out high[2], out low[2]);
        }

        private static bool TrySplitDouble(in Omni.Logical.Scalar value, int exponent, out double high, out double low)
        {
            high = 0.0;
            low = 0.0;
            if (!Scale(value, exponent, out Omni.Logical.Scalar full) || !full.TryToDouble(out high) ||
                !Omni.Logical.Scalar.TryFromDouble(high, out Omni.Logical.Scalar highScalar) ||
                !Omni.Logical.Scalar.TrySubtract(full, highScalar, out Omni.Logical.Scalar rest) ||
                !rest.TryToDouble(out low))
            {
                return false;
            }

            return !double.IsNaN(high) && !double.IsInfinity(high) && !double.IsNaN(low) && !double.IsInfinity(low);
        }

        /// <summary>列の長さがおよそ 1 になる 2 の指数 k(列 × 2^k)を返します。</summary>
        private static bool TryColumnExponent(
            in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar c, out int exponent)
        {
            exponent = 0;
            if (!a.TryToDouble(out double x) || !b.TryToDouble(out double y) || !c.TryToDouble(out double z))
            {
                return false;
            }

            double length = Math.Sqrt(x * x + y * y + z * z);
            if (!(length > 0.0) || double.IsInfinity(length))
            {
                return false;
            }

            exponent = -(int)Math.Floor(Math.Log(length, 2.0));
            return true;
        }

        private static bool Scale(in Omni.Logical.Scalar value, int exponent, out Omni.Logical.Scalar result) =>
            Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, exponent, out result);

        /// <summary>value × 2^exponent を double にして、float の上位と下位に分けます。</summary>
        private static bool TrySplit(in Omni.Logical.Scalar value, int exponent, out float high, out float low)
        {
            high = 0f;
            low = 0f;
            if (!value.TryToDouble(out double scaled))
            {
                return false;
            }

            double full = scaled * Math.Pow(2.0, exponent);
            high = (float)full;
            low = (float)(full - high);
            return float.IsFinite(high) && float.IsFinite(low);
        }
    }
}
