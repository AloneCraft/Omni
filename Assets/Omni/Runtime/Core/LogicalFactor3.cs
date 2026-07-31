using System;

namespace Omni.Core
{
    /// <summary>
    /// 論理Scale用途の<see cref="LogicalVector3"/>ラッパーです。ゼロScaleは保存可能ですが、
    /// <see cref="TryInvert"/>による逆変換はゼロ成分があると失敗します。負のScaleも許可します。
    /// </summary>
    public readonly struct LogicalFactor3 : IEquatable<LogicalFactor3>
    {
        /// <summary>内包するベクトル値です。</summary>
        public readonly LogicalVector3 Value;

        /// <summary>ゼロScaleです（保存は可能、逆変換は失敗します）。</summary>
        public static readonly LogicalFactor3 Zero = new LogicalFactor3(LogicalVector3.Zero);

        /// <summary>各軸が等倍(1.0)のScaleです。</summary>
        public static readonly LogicalFactor3 One = new LogicalFactor3(LogicalVector3.One);

        /// <summary>
        /// ベクトル値から構築します。
        /// </summary>
        public LogicalFactor3(in LogicalVector3 value)
        {
            Value = value;
        }

        /// <summary>2つのScaleの成分ごとの合成（乗算）を試みます。</summary>
        public static bool TryMultiply(in LogicalFactor3 left, in LogicalFactor3 right, out LogicalFactor3 result)
        {
            result = Zero;
            if (!LogicalVector3.TryMultiplyComponents(left.Value, right.Value, out LogicalVector3 product))
            {
                return false;
            }

            result = new LogicalFactor3(product);
            return true;
        }

        /// <summary>
        /// 逆Scale（各成分の逆数）を試みます。いずれかの成分がゼロ、または逆数が
        /// 表現範囲を超える場合は失敗します。
        /// </summary>
        public bool TryInvert(out LogicalFactor3 result)
        {
            result = Zero;
            if (!LogicalScalar.TryReciprocal(Value.X, out LogicalScalar x)) return false;
            if (!LogicalScalar.TryReciprocal(Value.Y, out LogicalScalar y)) return false;
            if (!LogicalScalar.TryReciprocal(Value.Z, out LogicalScalar z)) return false;

            result = new LogicalFactor3(new LogicalVector3(x, y, z));
            return true;
        }

        /// <inheritdoc/>
        public bool Equals(LogicalFactor3 other) => Value.Equals(other.Value);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalFactor3 other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Value.GetHashCode();

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalFactor3 left, LogicalFactor3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalFactor3 left, LogicalFactor3 right) => !left.Equals(right);
    }
}
