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

        /// <summary>
        /// doubleの3成分へ変換します（各成分は53bit仮数へ丸められます）。
        /// Unity境界（Unity.Mathematics API・GUI表示等）へ渡す直前だけで使ってください。
        /// </summary>
        public double3 ToDouble3() => Value.ToDouble3();

        /// <summary>
        /// doubleの3成分から厳密変換を試みます（doubleの53bit仮数の中では無損失）。
        /// </summary>
        public static bool TryFromDouble3(double3 value, out LogicalPosition3 result)
        {
            result = Zero;
            if (!LogicalVector3.TryFromDouble3(value, out LogicalVector3 vector))
            {
                return false;
            }

            result = new LogicalPosition3(vector);
            return true;
        }

        /// <summary>
        /// <see cref="LogicalScalar.ToExactString"/>で任意精度の10進文字列へ変換します。
        /// <see cref="object.ToString"/>はdoubleを経由して丸めるため、フル精度の表示・診断には
        /// こちらを使ってください。
        /// </summary>
        public string ToExactString() => Value.ToExactString();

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
