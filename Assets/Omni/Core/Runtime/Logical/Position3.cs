using System;
using Unity.Mathematics;

namespace Omni.Logical
{
    /// <summary>
    /// 論理Position用途の<see cref="Omni.Logical.Vector3"/>ラッパーです。Position専用の意味を持たせ、
    /// 単なる差分・方向ベクトルとしての<see cref="Omni.Logical.Vector3"/>と区別するために
    /// 独立した型として定義します。
    /// </summary>
    public readonly struct Position3 : IEquatable<Omni.Logical.Position3>
    {
        /// <summary>内包するベクトル値です。</summary>
        public readonly Omni.Logical.Vector3 Value;

        /// <summary>論理原点です。</summary>
        public static readonly Omni.Logical.Position3 Zero = new Omni.Logical.Position3(Omni.Logical.Vector3.Zero);

        /// <summary>
        /// ベクトル値から構築します。
        /// </summary>
        public Position3(in Omni.Logical.Vector3 value)
        {
            Value = value;
        }

        /// <summary>Unity描画境界向けの単精度3成分への変換を試みます。</summary>
        public bool TryToFloat3(out float3 result)
        {
            return Value.TryToFloat3(out result);
        }

        /// <summary>IEEE 754単精度3成分からの変換を試みます。</summary>
        public static bool TryFromFloat3(float3 value, out Omni.Logical.Position3 result)
        {
            result = Zero;
            if (!Omni.Logical.Vector3.TryFromFloat3(value, out Omni.Logical.Vector3 vector))
            {
                return false;
            }

            result = new Omni.Logical.Position3(vector);
            return true;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return Value.ToString();
        }

        /// <summary>オフセットを加えた位置を試みます。</summary>
        public static bool TryAdd(in Omni.Logical.Position3 position, in Omni.Logical.Vector3 offset, out Omni.Logical.Position3 result)
        {
            result = Zero;
            if (!Omni.Logical.Vector3.TryAdd(position.Value, offset, out Omni.Logical.Vector3 sum))
            {
                return false;
            }

            result = new Omni.Logical.Position3(sum);
            return true;
        }

        /// <summary>2つの論理Position間の差（left - right、Vector）を試みます。</summary>
        public static bool TryDifference(in Omni.Logical.Position3 left, in Omni.Logical.Position3 right, out Omni.Logical.Vector3 result)
        {
            return Omni.Logical.Vector3.TrySubtract(left.Value, right.Value, out result);
        }

        /// <inheritdoc/>
        public bool Equals(Omni.Logical.Position3 other) => Value.Equals(other.Value);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Omni.Logical.Position3 other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Value.GetHashCode();

        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.Position3 left, Omni.Logical.Position3 right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.Position3 left, Omni.Logical.Position3 right) => !left.Equals(right);
    }
}
