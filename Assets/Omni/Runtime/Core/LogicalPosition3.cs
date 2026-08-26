using System;
using Unity.Mathematics;

namespace Omni.Core
{
    /// <summary>
    /// 論理Position用途の<see cref="LogicalVector3"/>ラッパーです。Position専用の意味を持たせ、
    /// 単なる差分・方向ベクトルとしての<see cref="LogicalVector3"/>と区別するために
    /// 独立した型として定義します。
    /// </summary>
    public readonly struct LogicalPosition3 : IEquatable<LogicalPosition3>
    {
        /// <summary>内包するベクトル値です。</summary>
        public readonly LogicalVector3 Value;

        /// <summary>論理原点です。</summary>
        public static readonly LogicalPosition3 Zero = new LogicalPosition3(LogicalVector3.Zero);

        /// <summary>
        /// ベクトル値から構築します。
        /// </summary>
        public LogicalPosition3(in LogicalVector3 value)
        {
            Value = value;
        }

        /// <summary>Unity描画境界向けの単精度3成分への変換を試みます。</summary>
        public bool TryToFloat3(out float3 result)
        {
            return Value.TryToFloat3(out result);
        }

        /// <summary>IEEE 754単精度3成分からの変換を試みます。</summary>
        public static bool TryFromFloat3(float3 value, out LogicalPosition3 result)
        {
            result = Zero;
            if (!LogicalVector3.TryFromFloat3(value, out LogicalVector3 vector))
            {
                return false;
            }

            result = new LogicalPosition3(vector);
            return true;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return Value.ToString();
        }

        /// <summary>オフセットを加えた位置を試みます。</summary>
        public static bool TryAdd(in LogicalPosition3 position, in LogicalVector3 offset, out LogicalPosition3 result)
        {
            result = Zero;
            if (!LogicalVector3.TryAdd(position.Value, offset, out LogicalVector3 sum))
            {
                return false;
            }

            result = new LogicalPosition3(sum);
            return true;
        }

        /// <summary>2つの論理Position間の差（left - right、Vector）を試みます。</summary>
        public static bool TryDifference(in LogicalPosition3 left, in LogicalPosition3 right, out LogicalVector3 result)
        {
            return LogicalVector3.TrySubtract(left.Value, right.Value, out result);
        }

        /// <inheritdoc/>
        public bool Equals(LogicalPosition3 other) => Value.Equals(other.Value);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalPosition3 other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Value.GetHashCode();

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalPosition3 left, LogicalPosition3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalPosition3 left, LogicalPosition3 right) => !left.Equals(right);
    }
}
