using System;
using Unity.Mathematics;

namespace Omni.Core
{
    /// <summary>
    /// LogicalTransformのTRSと、Shearを保持できる3x3アフィン基底の相互変換を提供します。
    /// </summary>
    internal static class LogicalAffineMath
    {
        private const double Epsilon = 1.0e-30;

        /// <summary>回転と符号付きXYZ Scaleから論理基底を構築します。</summary>
        internal static bool TryCreateBasis(
            in LogicalQuaternion rotation,
            in LogicalVector3 scale,
            out LogicalMatrix3x3 basis)
        {
            basis = LogicalMatrix3x3.Identity;

            var xAxis = new LogicalVector3(scale.X, LogicalScalar.Zero, LogicalScalar.Zero);
            var yAxis = new LogicalVector3(LogicalScalar.Zero, scale.Y, LogicalScalar.Zero);
            var zAxis = new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, scale.Z);

            if (!LogicalQuaternion.TryRotate(rotation, xAxis, out LogicalVector3 x) ||
                !LogicalQuaternion.TryRotate(rotation, yAxis, out LogicalVector3 y) ||
                !LogicalQuaternion.TryRotate(rotation, zAxis, out LogicalVector3 z))
            {
                return false;
            }

            basis = new LogicalMatrix3x3(
                x.X, y.X, z.X,
                x.Y, y.Y, z.Y,
                x.Z, y.Z, z.Z);
            return true;
        }

        /// <summary>
        /// 合成済み基底をUnity互換のRotationと符号付きScaleへ近似分解します。
        /// Shearはこの境界でGram-Schmidt直交化により近似されます。
        /// </summary>
        internal static bool TryDecomposeBasis(
            in LogicalMatrix3x3 basis,
            in LogicalQuaternion fallbackRotation,
            out LogicalQuaternion rotation,
            out LogicalVector3 scale)
        {
            rotation = fallbackRotation;
            scale = LogicalVector3.Zero;

            double3 c0 = Column0(basis);
            double3 c1 = Column1(basis);
            double3 c2 = Column2(basis);
            if (!math.all(math.isfinite(c0)) || !math.all(math.isfinite(c1)) ||
                !math.all(math.isfinite(c2)))
            {
                return false;
            }

            double sx = math.length(c0);
            double syLength = math.length(c1);
            double szLength = math.length(c2);
            double determinant = math.dot(c0, math.cross(c1, c2));

            // 特異基底では一意な回転を復元できません。Scaleは保持し、回転は呼び出し側が
            // 与えた論理回転を使います。ゼロScaleを有効値として扱うための意図的な分岐です。
            if (sx <= Epsilon || syLength <= Epsilon || szLength <= Epsilon)
            {
                double signedZ = determinant < 0.0 ? -szLength : szLength;
                return TryCreateScale(sx, syLength, signedZ, out scale);
            }

            double3 x = c0 / sx;
            double3 yUnnormalized = c1 - (x * math.dot(x, c1));
            double sy = math.length(yUnnormalized);
            if (sy <= Epsilon)
            {
                return false;
            }

            double3 y = yUnnormalized / sy;
            double3 z = math.normalize(math.cross(x, y));
            double sz = math.dot(c2, z);

            var rotationMatrix = new float3x3((float3)x, (float3)y, (float3)z);
            quaternion unityRotation = math.normalize(new quaternion(rotationMatrix));
            if (!TryCreateQuaternion(unityRotation, out rotation) ||
                !TryCreateScale(sx, sy, sz, out scale))
            {
                return false;
            }

            return true;
        }

        /// <summary>LogicalQuaternionをUnity.Mathematicsのquaternionへ変換します。</summary>
        internal static quaternion ToQuaternion(in LogicalQuaternion value)
        {
            return new quaternion(
                (float)value.X.ToDouble(),
                (float)value.Y.ToDouble(),
                (float)value.Z.ToDouble(),
                (float)value.W.ToDouble());
        }

        /// <summary>正規化可能なquaternionをLogicalQuaternionへ変換します。</summary>
        internal static bool TryCreateQuaternion(quaternion value, out LogicalQuaternion result)
        {
            result = LogicalQuaternion.Identity;
            if (!math.all(math.isfinite(value.value)))
            {
                return false;
            }

            value = math.normalize(value);
            if (!LogicalRotationScalar.TryFromDouble(value.value.x, out LogicalRotationScalar x) ||
                !LogicalRotationScalar.TryFromDouble(value.value.y, out LogicalRotationScalar y) ||
                !LogicalRotationScalar.TryFromDouble(value.value.z, out LogicalRotationScalar z) ||
                !LogicalRotationScalar.TryFromDouble(value.value.w, out LogicalRotationScalar w))
            {
                return false;
            }

            return LogicalQuaternion.TryNormalize(new LogicalQuaternion(x, y, z, w), out result);
        }

        private static bool TryCreateScale(double x, double y, double z, out LogicalVector3 scale)
        {
            scale = LogicalVector3.Zero;
            if (!LogicalScalar.TryFromDouble(x, out LogicalScalar sx) ||
                !LogicalScalar.TryFromDouble(y, out LogicalScalar sy) ||
                !LogicalScalar.TryFromDouble(z, out LogicalScalar sz))
            {
                return false;
            }

            scale = new LogicalVector3(sx, sy, sz);
            return true;
        }

        private static double3 Column0(in LogicalMatrix3x3 value) =>
            new(value.M00.ToDouble(), value.M10.ToDouble(), value.M20.ToDouble());

        private static double3 Column1(in LogicalMatrix3x3 value) =>
            new(value.M01.ToDouble(), value.M11.ToDouble(), value.M21.ToDouble());

        private static double3 Column2(in LogicalMatrix3x3 value) =>
            new(value.M02.ToDouble(), value.M12.ToDouble(), value.M22.ToDouble());
    }
}
