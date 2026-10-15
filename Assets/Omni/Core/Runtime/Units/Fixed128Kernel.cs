using Omni.Logical;

namespace Omni.Units
{
    /// <summary>
    /// 単位型が共有する符号付き固定小数点演算です。生表現は<see cref="Scalar"/>と同じ<see cref="IntRaw"/>（192ビット）で、
    /// 各単位型の小数部ビット数（Q63.64、Q31.96、Q1.126など）は128ビットだったころと同じです（整数部の余裕だけが増えた）。
    /// 公開型を別名にせず、Raw演算だけを一か所へ集約します。
    /// </summary>
    internal static class Fixed128Kernel
    {
        internal static bool TryParse(string text, int fractionalBits, out IntRaw result)
        {
            return Decimal.TryParseRaw(text, fractionalBits, out result);
        }

        internal static bool TryFromDouble(double value, int fractionalBits, out IntRaw result)
        {
            return BitUtility.TryFromDouble(value, fractionalBits, out result);
        }

        internal static bool TryToDouble(in IntRaw value, int fractionalBits, out double result)
        {
            return BitUtility.TryToDouble(value, fractionalBits, out result);
        }

        internal static bool TryToFloat(in IntRaw value, int fractionalBits, out float result)
        {
            return BitUtility.TryToFloat(value, fractionalBits, out result);
        }

        internal static bool TryAdd(in IntRaw left, in IntRaw right, out IntRaw result)
        {
            return IntRaw.TryAdd(left, right, out result);
        }

        internal static bool TrySubtract(in IntRaw left, in IntRaw right, out IntRaw result)
        {
            return IntRaw.TrySubtract(left, right, out result);
        }

        internal static bool TryMultiply(
            in IntRaw left,
            in IntRaw right,
            int fractionalBitsToRemove,
            out IntRaw result)
        {
            WideInt product = WideInt.FromSignedProduct(left, right);
            return WideInt.TryRoundToScaleInt(product, fractionalBitsToRemove, out result);
        }

        internal static bool TryDivide(
            in IntRaw left,
            in IntRaw right,
            int resultFractionalBits,
            out IntRaw result)
        {
            return FixedUnsigned.TryDivideRounded(
                left,
                right,
                resultFractionalBits,
                out result);
        }

        internal static bool TrySqrt(
            in IntRaw value,
            int fractionalBits,
            out IntRaw result)
        {
            return FixedUnsigned.TrySqrt(value, fractionalBits, out result);
        }

        internal static bool TryFromUInt64(
            ulong value,
            int fractionalBits,
            out IntRaw result)
        {
            return BitUtility.TryPlaceLeftShifted(value, fractionalBits, false, out result);
        }

        internal static string Format(in IntRaw value, int fractionalBits)
        {
            return Decimal.FormatInvariant(value, fractionalBits);
        }
    }
}
