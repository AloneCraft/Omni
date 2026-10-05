using System;
namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Core", sourceAssembly: null, sourceClassName: "LogicalPrecision")]
    /// <summary>
    /// 論理座標（<see cref="Omni.Logical.Scalar"/>、Q95.96の192ビット）の固定形式です。実行時・設定による変更はありません。
    /// 回転成分（<see cref="Omni.Logical.RotationScalar"/>）は別の128ビット形式（Q1.126、<see cref="Omni.Logical.IntRaw128"/>）です。
    /// </summary>
    public static class Precision
    {
        public const int TotalBits = 192;
        public const int FractionalBits = 96;
        public const int IntegerBits = 95;
        public const int RotationFractionalBits = 126;
        public const int LimbCount = 3;
        public const int WideBits = 384;
        public const int WideLimbCount = 6;
        /// <summary>論理座標の最小正値（2^-96）です。</summary>
        public static Omni.Logical.Scalar CurrentResolution => new Omni.Logical.Scalar(Omni.Logical.IntRaw.One);

        /// <summary>
        /// 正のLogical値が厳密な2の冪なら、その2進指数を返します。
        /// </summary>
        public static bool TryGetPowerOfTwoExponent(
            in Omni.Logical.Scalar value,
            out int binaryExponent)
        {
            binaryExponent = 0;
            if (value <= Omni.Logical.Scalar.Zero)
            {
                return false;
            }

            ulong[] limbs = value.Raw.ToLimbArray();
            int setBitPosition = -1;
            for (int limbIndex = 0; limbIndex < limbs.Length; limbIndex++)
            {
                ulong limb = limbs[limbIndex];
                if (limb == 0UL)
                {
                    continue;
                }

                if (setBitPosition >= 0 || (limb & (limb - 1UL)) != 0UL)
                {
                    return false;
                }

                int bitInLimb = 0;
                while ((limb & 1UL) == 0UL)
                {
                    limb >>= 1;
                    bitInLimb++;
                }

                setBitPosition = (limbIndex * 64) + bitInLimb;
            }

            if (setBitPosition < 0)
            {
                return false;
            }

            binaryExponent = setBitPosition - Omni.Logical.Scalar.FractionalBits;
            return true;
        }

    }
}
