using System;

namespace Omni.Verification.Reference
{
    /// <summary>正解の見本を描くための double の 3 成分ベクトルです。</summary>
    public readonly struct D3
    {
        public readonly double X, Y, Z;

        public D3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly D3 Zero = new D3(0, 0, 0);
        public static D3 operator +(D3 a, D3 b) => new D3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static D3 operator -(D3 a, D3 b) => new D3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static D3 operator -(D3 a) => new D3(-a.X, -a.Y, -a.Z);
        public static D3 operator *(D3 a, double s) => new D3(a.X * s, a.Y * s, a.Z * s);
        public static D3 operator *(double s, D3 a) => new D3(a.X * s, a.Y * s, a.Z * s);
        public static D3 Mul(D3 a, D3 b) => new D3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public static D3 Div(D3 a, D3 b) => new D3(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
        public static double Dot(D3 a, D3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static D3 Cross(D3 a, D3 b) => new D3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Length => Math.Sqrt(Dot(this, this));

        public D3 Normalized()
        {
            double length = Length;
            return length > 0 ? this * (1.0 / length) : this;
        }

        public double this[int axis] => axis == 0 ? X : axis == 1 ? Y : Z;
        public static D3 Min(D3 a, D3 b) => new D3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        public static D3 Max(D3 a, D3 b) => new D3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        public override string ToString() => $"({X:R}, {Y:R}, {Z:R})";
    }

    /// <summary>正解の見本を描くための double の回転(単位四元数)です。</summary>
    public readonly struct DQuat
    {
        public readonly double X, Y, Z, W;

        public DQuat(double x, double y, double z, double w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static readonly DQuat Identity = new DQuat(0, 0, 0, 1);
        public DQuat Conjugate => new DQuat(-X, -Y, -Z, W);

        public static DQuat operator *(DQuat a, DQuat b) => new DQuat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>v を回します(Unity の <c>Quaternion * Vector3</c> と同じ向き)。</summary>
        public D3 Rotate(D3 v)
        {
            var u = new D3(X, Y, Z);
            D3 t = 2.0 * D3.Cross(u, v);
            return v + W * t + D3.Cross(u, t);
        }

        public DQuat Normalized()
        {
            double n = Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
            return n > 0 ? new DQuat(X / n, Y / n, Z / n, W / n) : Identity;
        }
    }

    /// <summary>親から子への 1 段の変換(Unity と同じ T・R・S の順)です。</summary>
    public readonly struct DLevel
    {
        public readonly D3 Translation;
        public readonly DQuat Rotation;
        public readonly D3 Scale;

        public DLevel(D3 translation, DQuat rotation, D3 scale)
        {
            Translation = translation;
            Rotation = rotation;
            Scale = scale;
        }

        /// <summary>子の座標の点を親の座標へ。</summary>
        public D3 PointToParent(D3 p) => Translation + Rotation.Rotate(D3.Mul(Scale, p));

        /// <summary>親の座標の点を子の座標へ(逆変換を直接当てるので、大きな倍率でも桁を失いにくい)。</summary>
        public D3 PointToChild(D3 p) => D3.Div(Rotation.Conjugate.Rotate(p - Translation), Scale);

        /// <summary>親の座標の向き(長さを保たない)を子の座標へ。</summary>
        public D3 VectorToChild(D3 v) => D3.Div(Rotation.Conjugate.Rotate(v), Scale);

        /// <summary>子の座標の法線を親の座標へ(逆転置。長さは保たない)。</summary>
        public D3 NormalToParent(D3 n) => Rotation.Rotate(D3.Div(n, Scale));
    }
}
