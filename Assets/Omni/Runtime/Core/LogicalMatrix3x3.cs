using System;

namespace Omni.Core
{
    /// <summary>
    /// 9つの<see cref="LogicalScalar"/>で構成される高精度3x3行列です。論理親子合成の
    /// World Basisキャッシュ（回転・非一様Scale・Shearを含み得る合成済み行列）として使います。
    /// 行列×ベクトル・行列×行列の各成分は、LogicalWideIntアキュムレータで複数項を合成してから
    /// 一度だけ丸めます（個々の積を先に丸めてから合成する誤差の蓄積を避けるため）。
    /// </summary>
    public readonly struct LogicalMatrix3x3 : IEquatable<LogicalMatrix3x3>
    {
        /// <summary>1行1列目です。</summary>
        public readonly LogicalScalar M00;
        /// <summary>1行2列目です。</summary>
        public readonly LogicalScalar M01;
        /// <summary>1行3列目です。</summary>
        public readonly LogicalScalar M02;
        /// <summary>2行1列目です。</summary>
        public readonly LogicalScalar M10;
        /// <summary>2行2列目です。</summary>
        public readonly LogicalScalar M11;
        /// <summary>2行3列目です。</summary>
        public readonly LogicalScalar M12;
        /// <summary>3行1列目です。</summary>
        public readonly LogicalScalar M20;
        /// <summary>3行2列目です。</summary>
        public readonly LogicalScalar M21;
        /// <summary>3行3列目です。</summary>
        public readonly LogicalScalar M22;

        /// <summary>単位行列です。</summary>
        public static readonly LogicalMatrix3x3 Identity = new LogicalMatrix3x3(
            LogicalScalar.One, LogicalScalar.Zero, LogicalScalar.Zero,
            LogicalScalar.Zero, LogicalScalar.One, LogicalScalar.Zero,
            LogicalScalar.Zero, LogicalScalar.Zero, LogicalScalar.One);

        /// <summary>全成分がゼロの行列（特異）です。</summary>
        public static readonly LogicalMatrix3x3 Zero = new LogicalMatrix3x3(
            LogicalScalar.Zero, LogicalScalar.Zero, LogicalScalar.Zero,
            LogicalScalar.Zero, LogicalScalar.Zero, LogicalScalar.Zero,
            LogicalScalar.Zero, LogicalScalar.Zero, LogicalScalar.Zero);

        /// <summary>
        /// 9つの成分（行優先）から構築します。
        /// </summary>
        public LogicalMatrix3x3(
            in LogicalScalar m00, in LogicalScalar m01, in LogicalScalar m02,
            in LogicalScalar m10, in LogicalScalar m11, in LogicalScalar m12,
            in LogicalScalar m20, in LogicalScalar m21, in LogicalScalar m22)
        {
            M00 = m00; M01 = m01; M02 = m02;
            M10 = m10; M11 = m11; M12 = m12;
            M20 = m20; M21 = m21; M22 = m22;
        }

        /// <summary>行列とベクトルの積（matrix * vector）を試みます。</summary>
        public static bool TryMultiplyVector(in LogicalMatrix3x3 matrix, in LogicalVector3 vector, out LogicalVector3 result)
        {
            result = LogicalVector3.Zero;

            if (!TrySumOfThreeSignedProducts(matrix.M00, vector.X, false, matrix.M01, vector.Y, false, matrix.M02, vector.Z, false, out LogicalScalar x)) return false;
            if (!TrySumOfThreeSignedProducts(matrix.M10, vector.X, false, matrix.M11, vector.Y, false, matrix.M12, vector.Z, false, out LogicalScalar y)) return false;
            if (!TrySumOfThreeSignedProducts(matrix.M20, vector.X, false, matrix.M21, vector.Y, false, matrix.M22, vector.Z, false, out LogicalScalar z)) return false;

            result = new LogicalVector3(x, y, z);
            return true;
        }

        /// <summary>行列同士の積（left * right）を試みます。</summary>
        public static bool TryMultiply(in LogicalMatrix3x3 left, in LogicalMatrix3x3 right, out LogicalMatrix3x3 result)
        {
            result = Identity;

            if (!TrySumOfThreeSignedProducts(left.M00, right.M00, false, left.M01, right.M10, false, left.M02, right.M20, false, out LogicalScalar m00)) return false;
            if (!TrySumOfThreeSignedProducts(left.M00, right.M01, false, left.M01, right.M11, false, left.M02, right.M21, false, out LogicalScalar m01)) return false;
            if (!TrySumOfThreeSignedProducts(left.M00, right.M02, false, left.M01, right.M12, false, left.M02, right.M22, false, out LogicalScalar m02)) return false;

            if (!TrySumOfThreeSignedProducts(left.M10, right.M00, false, left.M11, right.M10, false, left.M12, right.M20, false, out LogicalScalar m10)) return false;
            if (!TrySumOfThreeSignedProducts(left.M10, right.M01, false, left.M11, right.M11, false, left.M12, right.M21, false, out LogicalScalar m11)) return false;
            if (!TrySumOfThreeSignedProducts(left.M10, right.M02, false, left.M11, right.M12, false, left.M12, right.M22, false, out LogicalScalar m12)) return false;

            if (!TrySumOfThreeSignedProducts(left.M20, right.M00, false, left.M21, right.M10, false, left.M22, right.M20, false, out LogicalScalar m20)) return false;
            if (!TrySumOfThreeSignedProducts(left.M20, right.M01, false, left.M21, right.M11, false, left.M22, right.M21, false, out LogicalScalar m21)) return false;
            if (!TrySumOfThreeSignedProducts(left.M20, right.M02, false, left.M21, right.M12, false, left.M22, right.M22, false, out LogicalScalar m22)) return false;

            result = new LogicalMatrix3x3(m00, m01, m02, m10, m11, m12, m20, m21, m22);
            return true;
        }

        /// <summary>
        /// 逆行列をアジュゲート行列(余因子行列の転置)/行列式で試みます。
        /// 行列式がゼロ（特異行列）、または途中のオーバーフロー時は失敗します。
        /// 負のScale（行列式が負）やShear（非対角成分）は一般の余因子展開でそのまま
        /// 正しく扱われ、特別扱いを必要としません。
        /// </summary>
        public bool TryInverse(out LogicalMatrix3x3 result)
        {
            result = Identity;

            if (!TryCofactor(M11, M12, M21, M22, out LogicalScalar c00)) return false;
            if (!TryCofactor(M10, M12, M20, M22, out LogicalScalar c01Raw)) return false;
            if (!TryCofactor(M10, M11, M20, M21, out LogicalScalar c02)) return false;

            if (!TryCofactor(M01, M02, M21, M22, out LogicalScalar c10Raw)) return false;
            if (!TryCofactor(M00, M02, M20, M22, out LogicalScalar c11)) return false;
            if (!TryCofactor(M00, M01, M20, M21, out LogicalScalar c12Raw)) return false;

            if (!TryCofactor(M01, M02, M11, M12, out LogicalScalar c20)) return false;
            if (!TryCofactor(M00, M02, M10, M12, out LogicalScalar c21Raw)) return false;
            if (!TryCofactor(M00, M01, M10, M11, out LogicalScalar c22)) return false;

            if (!LogicalScalar.TryNegate(c01Raw, out LogicalScalar c01)) return false;
            if (!LogicalScalar.TryNegate(c10Raw, out LogicalScalar c10)) return false;
            if (!LogicalScalar.TryNegate(c12Raw, out LogicalScalar c12)) return false;
            if (!LogicalScalar.TryNegate(c21Raw, out LogicalScalar c21)) return false;

            // 第1行に沿った余因子展開: det = M00*c00 - M01*c01Raw + M02*c02
            if (!TrySumOfThreeSignedProducts(M00, c00, false, M01, c01Raw, true, M02, c02, false, out LogicalScalar det))
            {
                return false;
            }

            // detがゼロ（特異行列）の場合はTryReciprocalが失敗し、そのままTryInverseの失敗となる。
            if (!LogicalScalar.TryReciprocal(det, out LogicalScalar inverseDet))
            {
                return false;
            }

            // アジュゲート行列(余因子行列の転置)を1/det倍する。
            if (!LogicalScalar.TryMultiply(c00, inverseDet, out LogicalScalar r00)) return false;
            if (!LogicalScalar.TryMultiply(c10, inverseDet, out LogicalScalar r01)) return false;
            if (!LogicalScalar.TryMultiply(c20, inverseDet, out LogicalScalar r02)) return false;

            if (!LogicalScalar.TryMultiply(c01, inverseDet, out LogicalScalar r10)) return false;
            if (!LogicalScalar.TryMultiply(c11, inverseDet, out LogicalScalar r11)) return false;
            if (!LogicalScalar.TryMultiply(c21, inverseDet, out LogicalScalar r12)) return false;

            if (!LogicalScalar.TryMultiply(c02, inverseDet, out LogicalScalar r20)) return false;
            if (!LogicalScalar.TryMultiply(c12, inverseDet, out LogicalScalar r21)) return false;
            if (!LogicalScalar.TryMultiply(c22, inverseDet, out LogicalScalar r22)) return false;

            result = new LogicalMatrix3x3(r00, r01, r02, r10, r11, r12, r20, r21, r22);
            return true;
        }

        /// <summary>(a*d - b*c)をLogicalWideIntで合成してから一度だけLogicalScalarへ丸めます（2x2小行列式）。</summary>
        private static bool TryCofactor(in LogicalScalar a, in LogicalScalar b, in LogicalScalar c, in LogicalScalar d, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            LogicalWideInt ad = LogicalWideInt.FromSignedProduct(a.Raw, d.Raw);
            LogicalWideInt bc = LogicalWideInt.FromSignedProduct(b.Raw, c.Raw);
            if (!LogicalWideInt.TrySubtract(ad, bc, out LogicalWideInt difference))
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

        /// <summary>
        /// 3項の符号付き積（各項はnegateがtrueなら減算）をLogicalWideIntアキュムレータで
        /// 全て合成してから一度だけLogicalScalarへ丸めます（行列×ベクトル、行列×行列の
        /// 内積、余因子展開の合成に使用）。
        /// </summary>
        private static bool TrySumOfThreeSignedProducts(
            in LogicalScalar a1, in LogicalScalar b1, bool negate1,
            in LogicalScalar a2, in LogicalScalar b2, bool negate2,
            in LogicalScalar a3, in LogicalScalar b3, bool negate3,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;

            LogicalWideInt p1 = LogicalWideInt.FromSignedProduct(a1.Raw, b1.Raw);
            LogicalWideInt p2 = LogicalWideInt.FromSignedProduct(a2.Raw, b2.Raw);
            LogicalWideInt p3 = LogicalWideInt.FromSignedProduct(a3.Raw, b3.Raw);

            if (negate1 && !LogicalWideInt.TryNegate(p1, out p1)) return false;
            if (negate2 && !LogicalWideInt.TryNegate(p2, out p2)) return false;
            if (negate3 && !LogicalWideInt.TryNegate(p3, out p3)) return false;

            if (!LogicalWideInt.TryAdd(p1, p2, out LogicalWideInt sum12)) return false;
            if (!LogicalWideInt.TryAdd(sum12, p3, out LogicalWideInt sum123)) return false;

            if (!LogicalWideInt.TryRoundToScaleInt(sum123, LogicalScalar.FractionalBits, out LogicalIntRaw rounded))
            {
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <inheritdoc/>
        public bool Equals(LogicalMatrix3x3 other) =>
            M00.Equals(other.M00) && M01.Equals(other.M01) && M02.Equals(other.M02) &&
            M10.Equals(other.M10) && M11.Equals(other.M11) && M12.Equals(other.M12) &&
            M20.Equals(other.M20) && M21.Equals(other.M21) && M22.Equals(other.M22);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalMatrix3x3 other && Equals(other);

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
        public static bool operator ==(LogicalMatrix3x3 left, LogicalMatrix3x3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalMatrix3x3 left, LogicalMatrix3x3 right) => !left.Equals(right);
    }
}
