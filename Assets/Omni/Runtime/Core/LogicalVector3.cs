using System;

namespace Omni.Core
{
    /// <summary>
    /// <see cref="LogicalScalar"/>を3成分持つ共通数学Vectorです。ScaleSpaceの論理
    /// Position/Scaleの基礎になります（用途の意味自体は<see cref="LogicalPosition3"/>と
    /// <see cref="LogicalFactor3"/>で分離します）。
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

        /// <summary>成分ごとの積（Scale合成などに使用）を試みます。</summary>
        public static bool TryMultiplyComponents(in LogicalVector3 left, in LogicalVector3 right, out LogicalVector3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryMultiply(left.X, right.X, out LogicalScalar x)) return false;
            if (!LogicalScalar.TryMultiply(left.Y, right.Y, out LogicalScalar y)) return false;
            if (!LogicalScalar.TryMultiply(left.Z, right.Z, out LogicalScalar z)) return false;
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
