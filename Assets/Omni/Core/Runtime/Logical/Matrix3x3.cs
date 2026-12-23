using System;

namespace Omni.Logical
{
    /// <summary>
    /// 9つの<see cref="Omni.Logical.Scalar"/>で構成される高精度3x3行列です。論理親子合成の
    /// World Basisキャッシュ（回転・非一様Scale・Shearを含み得る合成済み行列）として使います。
    /// 行列×ベクトル・行列×行列の各成分は、LogicalWideIntアキュムレータで複数項を合成してから
    /// 一度だけ丸めます（個々の積を先に丸めてから合成する誤差の蓄積を避けるため）。
    /// </summary>
    public readonly struct Matrix3x3 : IEquatable<Omni.Logical.Matrix3x3>
    {
        /// <summary>1行1列目です。</summary>
        public readonly Omni.Logical.Scalar M00;
        /// <summary>1行2列目です。</summary>
        public readonly Omni.Logical.Scalar M01;
        /// <summary>1行3列目です。</summary>
        public readonly Omni.Logical.Scalar M02;
        /// <summary>2行1列目です。</summary>
        public readonly Omni.Logical.Scalar M10;
        /// <summary>2行2列目です。</summary>
        public readonly Omni.Logical.Scalar M11;
        /// <summary>2行3列目です。</summary>
        public readonly Omni.Logical.Scalar M12;
        /// <summary>3行1列目です。</summary>
        public readonly Omni.Logical.Scalar M20;
        /// <summary>3行2列目です。</summary>
        public readonly Omni.Logical.Scalar M21;
        /// <summary>3行3列目です。</summary>
        public readonly Omni.Logical.Scalar M22;

        /// <summary>単位行列です。</summary>
        public static readonly Omni.Logical.Matrix3x3 Identity = new Omni.Logical.Matrix3x3(
            Omni.Logical.Scalar.One, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero,
            Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.One, Omni.Logical.Scalar.Zero,
            Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.One);

        /// <summary>
        /// 9つの成分（行優先）から構築します。
        /// </summary>
        public Matrix3x3(
            in Omni.Logical.Scalar m00, in Omni.Logical.Scalar m01, in Omni.Logical.Scalar m02,
            in Omni.Logical.Scalar m10, in Omni.Logical.Scalar m11, in Omni.Logical.Scalar m12,
            in Omni.Logical.Scalar m20, in Omni.Logical.Scalar m21, in Omni.Logical.Scalar m22)
        {
            M00 = m00; M01 = m01; M02 = m02;
            M10 = m10; M11 = m11; M12 = m12;
            M20 = m20; M21 = m21; M22 = m22;
        }

        /// <summary>行列とベクトルの積（matrix * vector）を試みます。</summary>
        public static bool TryMultiplyVector(in Omni.Logical.Matrix3x3 matrix, in Omni.Logical.Vector3 vector, out Omni.Logical.Vector3 result)
        {
            // 回転も拡縮も無い親が多い。1倍の積は丸めで端数が出ないので、掛け算をせずに同じ値を返せる。
            if (matrix.IsIdentity)
            {
                result = vector;
                return true;
            }

            result = Omni.Logical.Vector3.Zero;

            if (!TrySumOfThreeSignedProducts(matrix.M00, vector.X, false, matrix.M01, vector.Y, false, matrix.M02, vector.Z, false, out Omni.Logical.Scalar x)) return false;
            if (!TrySumOfThreeSignedProducts(matrix.M10, vector.X, false, matrix.M11, vector.Y, false, matrix.M12, vector.Z, false, out Omni.Logical.Scalar y)) return false;
            if (!TrySumOfThreeSignedProducts(matrix.M20, vector.X, false, matrix.M21, vector.Y, false, matrix.M22, vector.Z, false, out Omni.Logical.Scalar z)) return false;

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        /// <summary>行列同士の積（left * right）を試みます。</summary>
        public static bool TryMultiply(in Omni.Logical.Matrix3x3 left, in Omni.Logical.Matrix3x3 right, out Omni.Logical.Matrix3x3 result)
        {
            result = Identity;

            if (!TrySumOfThreeSignedProducts(left.M00, right.M00, false, left.M01, right.M10, false, left.M02, right.M20, false, out Omni.Logical.Scalar m00)) return false;
            if (!TrySumOfThreeSignedProducts(left.M00, right.M01, false, left.M01, right.M11, false, left.M02, right.M21, false, out Omni.Logical.Scalar m01)) return false;
            if (!TrySumOfThreeSignedProducts(left.M00, right.M02, false, left.M01, right.M12, false, left.M02, right.M22, false, out Omni.Logical.Scalar m02)) return false;

            if (!TrySumOfThreeSignedProducts(left.M10, right.M00, false, left.M11, right.M10, false, left.M12, right.M20, false, out Omni.Logical.Scalar m10)) return false;
            if (!TrySumOfThreeSignedProducts(left.M10, right.M01, false, left.M11, right.M11, false, left.M12, right.M21, false, out Omni.Logical.Scalar m11)) return false;
            if (!TrySumOfThreeSignedProducts(left.M10, right.M02, false, left.M11, right.M12, false, left.M12, right.M22, false, out Omni.Logical.Scalar m12)) return false;

            if (!TrySumOfThreeSignedProducts(left.M20, right.M00, false, left.M21, right.M10, false, left.M22, right.M20, false, out Omni.Logical.Scalar m20)) return false;
            if (!TrySumOfThreeSignedProducts(left.M20, right.M01, false, left.M21, right.M11, false, left.M22, right.M21, false, out Omni.Logical.Scalar m21)) return false;
            if (!TrySumOfThreeSignedProducts(left.M20, right.M02, false, left.M21, right.M12, false, left.M22, right.M22, false, out Omni.Logical.Scalar m22)) return false;

            result = new Omni.Logical.Matrix3x3(m00, m01, m02, m10, m11, m12, m20, m21, m22);
            return true;
        }

        /// <summary>
        /// 逆行列をアジュゲート行列(余因子行列の転置)/行列式で試みます。
        /// 行列式がゼロ（特異行列）、または途中のオーバーフロー時は失敗します。
        /// 負のScale（行列式が負）やShear（非対角成分）は一般の余因子展開でそのまま
        /// 正しく扱われ、特別扱いを必要としません。
        /// </summary>
        public bool TryInverse(out Omni.Logical.Matrix3x3 result)
        {
            result = Identity;

            if (!TryCofactor(M11, M12, M21, M22, out Omni.Logical.Scalar c00)) return false;
            if (!TryCofactor(M10, M12, M20, M22, out Omni.Logical.Scalar c01Raw)) return false;
            if (!TryCofactor(M10, M11, M20, M21, out Omni.Logical.Scalar c02)) return false;

            if (!TryCofactor(M01, M02, M21, M22, out Omni.Logical.Scalar c10Raw)) return false;
            if (!TryCofactor(M00, M02, M20, M22, out Omni.Logical.Scalar c11)) return false;
            if (!TryCofactor(M00, M01, M20, M21, out Omni.Logical.Scalar c12Raw)) return false;

            if (!TryCofactor(M01, M02, M11, M12, out Omni.Logical.Scalar c20)) return false;
            if (!TryCofactor(M00, M02, M10, M12, out Omni.Logical.Scalar c21Raw)) return false;
            if (!TryCofactor(M00, M01, M10, M11, out Omni.Logical.Scalar c22)) return false;

            if (!Omni.Logical.Scalar.TryNegate(c01Raw, out Omni.Logical.Scalar c01)) return false;
            if (!Omni.Logical.Scalar.TryNegate(c10Raw, out Omni.Logical.Scalar c10)) return false;
            if (!Omni.Logical.Scalar.TryNegate(c12Raw, out Omni.Logical.Scalar c12)) return false;
            if (!Omni.Logical.Scalar.TryNegate(c21Raw, out Omni.Logical.Scalar c21)) return false;

            // 第1行に沿った余因子展開: det = M00*c00 - M01*c01Raw + M02*c02
            if (!TrySumOfThreeSignedProducts(M00, c00, false, M01, c01Raw, true, M02, c02, false, out Omni.Logical.Scalar det))
            {
                return false;
            }

            // detがゼロ（特異行列）の場合はTryReciprocalが失敗し、そのままTryInverseの失敗となる。
            if (!Omni.Logical.Scalar.TryReciprocal(det, out Omni.Logical.Scalar inverseDet))
            {
                return false;
            }

            // アジュゲート行列(余因子行列の転置)を1/det倍する。
            if (!Omni.Logical.Scalar.TryMultiply(c00, inverseDet, out Omni.Logical.Scalar r00)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(c10, inverseDet, out Omni.Logical.Scalar r01)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(c20, inverseDet, out Omni.Logical.Scalar r02)) return false;

            if (!Omni.Logical.Scalar.TryMultiply(c01, inverseDet, out Omni.Logical.Scalar r10)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(c11, inverseDet, out Omni.Logical.Scalar r11)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(c21, inverseDet, out Omni.Logical.Scalar r12)) return false;

            if (!Omni.Logical.Scalar.TryMultiply(c02, inverseDet, out Omni.Logical.Scalar r20)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(c12, inverseDet, out Omni.Logical.Scalar r21)) return false;
            if (!Omni.Logical.Scalar.TryMultiply(c22, inverseDet, out Omni.Logical.Scalar r22)) return false;

            result = new Omni.Logical.Matrix3x3(r00, r01, r02, r10, r11, r12, r20, r21, r22);
            return true;
        }

        /// <summary>(a*d - b*c)をLogicalWideIntで合成してから一度だけLogicalScalarへ丸めます（2x2小行列式）。</summary>
        private static bool TryCofactor(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar c, in Omni.Logical.Scalar d, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            Omni.Logical.WideInt ad = Omni.Logical.WideInt.FromSignedProduct(a.Raw, d.Raw);
            Omni.Logical.WideInt bc = Omni.Logical.WideInt.FromSignedProduct(b.Raw, c.Raw);
            if (!Omni.Logical.WideInt.TrySubtract(ad, bc, out Omni.Logical.WideInt difference))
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

        private bool IsIdentity =>
            M00.Equals(Omni.Logical.Scalar.One) && M11.Equals(Omni.Logical.Scalar.One) &&
            M22.Equals(Omni.Logical.Scalar.One) &&
            M01.IsZero && M02.IsZero && M10.IsZero && M12.IsZero && M20.IsZero && M21.IsZero;

        private static bool TryAccumulate(
            in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, bool negate,
            ref Omni.Logical.WideInt sum, ref bool any)
        {
            if (a.IsZero || b.IsZero) return true;

            Omni.Logical.WideInt product = Omni.Logical.WideInt.FromSignedProduct(a.Raw, b.Raw);
            if (negate && !Omni.Logical.WideInt.TryNegate(product, out product)) return false;
            if (!any)
            {
                sum = product;
                any = true;
                return true;
            }

            // TryAdd は結果を書いた後に入力の符号を読むので、入力と出力に同じ変数を渡さない。
            if (!Omni.Logical.WideInt.TryAdd(sum, product, out Omni.Logical.WideInt next)) return false;
            sum = next;
            return true;
        }

        /// <summary>
        /// 3項の符号付き積（各項はnegateがtrueなら減算）をLogicalWideIntアキュムレータで
        /// 全て合成してから一度だけLogicalScalarへ丸めます（行列×ベクトル、行列×行列の
        /// 内積、余因子展開の合成に使用）。
        /// </summary>
        private static bool TrySumOfThreeSignedProducts(
            in Omni.Logical.Scalar a1, in Omni.Logical.Scalar b1, bool negate1,
            in Omni.Logical.Scalar a2, in Omni.Logical.Scalar b2, bool negate2,
            in Omni.Logical.Scalar a3, in Omni.Logical.Scalar b3, bool negate3,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;

            // ゼロの項は和も桁あふれも変えないので飛ばす。残る項の順番は変えない。
            Omni.Logical.WideInt sum = default;
            bool any = false;
            if (!TryAccumulate(in a1, in b1, negate1, ref sum, ref any) ||
                !TryAccumulate(in a2, in b2, negate2, ref sum, ref any) ||
                !TryAccumulate(in a3, in b3, negate3, ref sum, ref any)) return false;
            if (!any) return true;

            if (!Omni.Logical.WideInt.TryRoundToScaleInt(sum, Omni.Logical.Scalar.FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <inheritdoc/>
        public bool Equals(Omni.Logical.Matrix3x3 other) =>
            M00.Equals(other.M00) && M01.Equals(other.M01) && M02.Equals(other.M02) &&
            M10.Equals(other.M10) && M11.Equals(other.M11) && M12.Equals(other.M12) &&
            M20.Equals(other.M20) && M21.Equals(other.M21) && M22.Equals(other.M22);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Omni.Logical.Matrix3x3 other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hashCode = default(HashCode);
            hashCode.Add(M00); hashCode.Add(M01); hashCode.Add(M02);
            hashCode.Add(M10); hashCode.Add(M11); hashCode.Add(M12);
            hashCode.Add(M20); hashCode.Add(M21); hashCode.Add(M22);
            return hashCode.ToHashCode();
        }

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.Matrix3x3 left, Omni.Logical.Matrix3x3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.Matrix3x3 left, Omni.Logical.Matrix3x3 right) => !left.Equals(right);
    }
}
