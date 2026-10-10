using Omni.Core;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Scene ViewのOrthographic編集用、View Plane（X/Y）とDepth（Z）に対する
    /// 有界対数投影の純粋関数群です。空間値はLogicalで保持し、描画境界だけをfloatにします。
    /// </summary>
    internal static class OrthoProjectionMath
    {
        private const float NaturalLogOfTwo = 0.6931471805599453f;
        private const float InverseNaturalLogOfTwo = 1.4426950408889634f;
        private const int SignificandBitCount = 24;
        private const float InverseSignificandUnit = 1f / (1 << (SignificandBitCount - 1));

        /// <summary>
        /// X/Y独立の有界対数写像を試みます。相対位置と恒等領域の寸法はLogicalで比較・演算し、
        /// 投影済みの描画位置だけをfloatで返します。
        /// </summary>
        public static bool TryMapRectangleHybridLinearLog(
            in Omni.Logical.Scalar relativeX,
            in Omni.Logical.Scalar relativeY,
            in Omni.Logical.Scalar linearHalfWidth,
            in Omni.Logical.Scalar linearHalfHeight,
            float smaxX,
            float smaxY,
            out Vector2 mappedXY)
        {
            mappedXY = Vector2.zero;
            if (!TryMapAxisBounded(relativeX, linearHalfWidth, smaxX, out float mappedX) ||
                !TryMapAxisBounded(relativeY, linearHalfHeight, smaxY, out float mappedY))
            {
                return false;
            }

            mappedXY = new Vector2(mappedX, mappedY);
            return true;
        }

        /// <summary>
        /// <see cref="TryMapRectangleHybridLinearLog"/>の逆写像です。入力は描画境界のfloat、
        /// 復元する空間値はLogicalです。
        /// </summary>
        public static bool TryUnmapRectangleHybridLinearLog(
            Vector2 mappedXY,
            in Omni.Logical.Scalar linearHalfWidth,
            in Omni.Logical.Scalar linearHalfHeight,
            float smaxX,
            float smaxY,
            out Omni.Logical.Scalar relativeX,
            out Omni.Logical.Scalar relativeY)
        {
            relativeX = Omni.Logical.Scalar.Zero;
            relativeY = Omni.Logical.Scalar.Zero;
            if (!TryUnmapAxisBounded(mappedXY.x, linearHalfWidth, smaxX, out relativeX) ||
                !TryUnmapAxisBounded(mappedXY.y, linearHalfHeight, smaxY, out relativeY))
            {
                relativeX = Omni.Logical.Scalar.Zero;
                relativeY = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>Depth（Z）の符号付き有界対数写像です。</summary>
        public static bool TryMapDepthBounded(
            in Omni.Logical.Scalar relativeZ,
            in Omni.Logical.Scalar halfDepth,
            float smax,
            out float mappedZ)
        {
            return TryMapAxisBounded(relativeZ, halfDepth, smax, out mappedZ);
        }

        /// <summary><see cref="TryMapDepthBounded"/>の逆写像です。</summary>
        public static bool TryUnmapDepthBounded(
            float mappedZ,
            in Omni.Logical.Scalar halfDepth,
            float smax,
            out Omni.Logical.Scalar relativeZ)
        {
            return TryUnmapAxisBounded(mappedZ, halfDepth, smax, out relativeZ);
        }

        /// <summary>比較検証用のX/Y共通Smaxによる符号別対数写像です。</summary>
        public static bool TryMapRectangleSignLog(
            in Omni.Logical.Scalar relativeX,
            in Omni.Logical.Scalar relativeY,
            in Omni.Logical.Scalar linearHalfWidth,
            in Omni.Logical.Scalar linearHalfHeight,
            float smax,
            out Vector2 mappedXY)
        {
            return TryMapRectangleHybridLinearLog(
                relativeX,
                relativeY,
                linearHalfWidth,
                linearHalfHeight,
                smax,
                smax,
                out mappedXY);
        }

        /// <summary>
        /// 有限qMaxで画面上のSmaxへ到達するよう、内部曲線のSmaxを求めます。
        /// qMaxの対数はLogical raw値から直接求め、空間値をfloatへ狭小化しません。
        /// </summary>
        public static float ResolveSmaxCurve(float smaxVisual, in Omni.Logical.Scalar qMax)
        {
            if (!IsValidSmax(smaxVisual) || qMax <= Omni.Logical.Scalar.One ||
                !TryGetLog2Magnitude(qMax, out float log2QMax))
            {
                return OrthographicViewSettings.DefaultSmax;
            }

            float naturalLogQMax = log2QMax * NaturalLogOfTwo;
            float denominator = naturalLogQMax - smaxVisual + 1f;
            if (!float.IsFinite(naturalLogQMax) || denominator <= 0f)
            {
                return OrthographicViewSettings.DefaultSmax;
            }

            float candidate =
                ((naturalLogQMax * smaxVisual) - smaxVisual + 1f) / denominator;
            return IsValidSmax(candidate) ? candidate : OrthographicViewSettings.DefaultSmax;
        }

        private static bool TryMapAxisBounded(
            in Omni.Logical.Scalar relative,
            in Omni.Logical.Scalar halfExtent,
            float smax,
            out float mapped)
        {
            mapped = 0f;
            if (halfExtent <= Omni.Logical.Scalar.Zero || !IsValidSmax(smax) ||
                !halfExtent.TryToFloat(out float renderHalfExtent))
            {
                return false;
            }

            bool negative = relative.IsNegative;
            Omni.Logical.Scalar magnitude = relative;
            if (negative && !Omni.Logical.Scalar.TryNegate(relative, out magnitude))
            {
                // MinValueは正のLogical値として表せないため、raw magnitudeだけを使う。
                return TryMapMinValueAxis(halfExtent, smax, renderHalfExtent, out mapped);
            }

            if (magnitude <= halfExtent)
            {
                if (!magnitude.TryToFloat(out float linearMagnitude))
                {
                    return false;
                }

                mapped = negative ? -linearMagnitude : linearMagnitude;
                return float.IsFinite(mapped);
            }

            if (!TryGetLog2Magnitude(magnitude, out float log2Magnitude) ||
                !TryGetLog2Magnitude(halfExtent, out float log2HalfExtent))
            {
                return false;
            }

            float log2Q = log2Magnitude - log2HalfExtent;
            if (!TryBoundedFromLog2(log2Q, smax, out float mappedNormalized))
            {
                return false;
            }

            float candidate = mappedNormalized * renderHalfExtent;
            if (!float.IsFinite(candidate))
            {
                return false;
            }

            mapped = negative ? -candidate : candidate;
            return true;
        }

        private static bool TryMapMinValueAxis(
            in Omni.Logical.Scalar halfExtent,
            float smax,
            float renderHalfExtent,
            out float mapped)
        {
            mapped = 0f;
            if (!TryGetLog2Magnitude(Omni.Logical.Scalar.MinValue, out float log2Magnitude) ||
                !TryGetLog2Magnitude(halfExtent, out float log2HalfExtent) ||
                !TryBoundedFromLog2(log2Magnitude - log2HalfExtent, smax, out float normalized))
            {
                return false;
            }

            float candidate = normalized * renderHalfExtent;
            if (!float.IsFinite(candidate))
            {
                return false;
            }

            mapped = -candidate;
            return true;
        }

        private static bool TryUnmapAxisBounded(
            float mapped,
            in Omni.Logical.Scalar halfExtent,
            float smax,
            out Omni.Logical.Scalar relative)
        {
            relative = Omni.Logical.Scalar.Zero;
            if (!float.IsFinite(mapped) || halfExtent <= Omni.Logical.Scalar.Zero ||
                !IsValidSmax(smax) || !halfExtent.TryToFloat(out float renderHalfExtent))
            {
                return false;
            }

            float normalized = Mathf.Abs(mapped) / renderHalfExtent;
            if (!float.IsFinite(normalized) ||
                !TryUnmapNormalized(normalized, smax, out Omni.Logical.Scalar q))
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TryMultiply(q, halfExtent, out Omni.Logical.Scalar magnitude))
            {
                return false;
            }

            if (mapped < 0f && !Omni.Logical.Scalar.TryNegate(magnitude, out magnitude))
            {
                return false;
            }

            relative = magnitude;
            return true;
        }

        private static bool TryBoundedFromLog2(float log2Q, float smax, out float mapped)
        {
            mapped = 0f;
            if (!float.IsFinite(log2Q) || !IsValidSmax(smax))
            {
                return false;
            }

            if (log2Q <= 0f)
            {
                float q = Mathf.Pow(2f, log2Q);
                if (!float.IsFinite(q))
                {
                    return false;
                }

                mapped = q;
                return true;
            }

            float k = NaturalLogOfTwo / (smax - 1f);
            float denominator = 1f + (k * log2Q);
            if (!float.IsFinite(denominator) || denominator <= 0f)
            {
                return false;
            }

            float candidate = smax - ((smax - 1f) / denominator);
            if (!float.IsFinite(candidate))
            {
                return false;
            }

            mapped = candidate;
            return true;
        }

        private static bool TryUnmapNormalized(float mapped, float smax, out Omni.Logical.Scalar q)
        {
            q = Omni.Logical.Scalar.Zero;
            if (!float.IsFinite(mapped) || mapped < 0f || !IsValidSmax(smax))
            {
                return false;
            }

            if (mapped <= 1f)
            {
                return Omni.Logical.Scalar.TryFromFloat(mapped, out q);
            }

            float u = (mapped - 1f) / (smax - 1f);
            if (!float.IsFinite(u) || u >= 1f)
            {
                return false;
            }

            float k = NaturalLogOfTwo / (smax - 1f);
            float log2Q = u / (k * (1f - u));
            if (!float.IsFinite(log2Q) || log2Q < 0f)
            {
                return false;
            }

            int exponent = Mathf.FloorToInt(log2Q);
            float significand = Mathf.Pow(2f, log2Q - exponent);
            if (!float.IsFinite(significand) ||
                !Omni.Logical.Scalar.TryFromFloat(significand, out Omni.Logical.Scalar baseQ))
            {
                return false;
            }

            return Omni.Logical.Scalar.TryScaleByPowerOfTwo(baseQ, exponent, out q);
        }

        private static bool TryGetLog2Magnitude(in Omni.Logical.Scalar value, out float log2Magnitude)
        {
            log2Magnitude = 0f;
            if (value.IsZero)
            {
                return false;
            }

            ulong[] limbs = value.Raw.ToLimbArray();
            if (value.IsNegative)
            {
                ulong carry = 1UL;
                for (int limbIndex = 0; limbIndex < limbs.Length; limbIndex++)
                {
                    ulong inverted = ~limbs[limbIndex];
                    ulong sum = inverted + carry;
                    carry = carry != 0UL && sum == 0UL ? 1UL : 0UL;
                    limbs[limbIndex] = sum;
                }
            }

            int highestSetBit = FindHighestSetBit(limbs);
            if (highestSetBit < 0)
            {
                return false;
            }

            uint significand = 0U;
            for (int bitOffset = 0; bitOffset < SignificandBitCount; bitOffset++)
            {
                int bitPosition = highestSetBit - bitOffset;
                if (bitPosition < 0)
                {
                    break;
                }

                int limbIndex = bitPosition / 64;
                int bitIndex = bitPosition % 64;
                if ((limbs[limbIndex] & (1UL << bitIndex)) != 0UL)
                {
                    significand |= 1U << ((SignificandBitCount - 1) - bitOffset);
                }
            }

            float normalized = significand * InverseSignificandUnit;
            log2Magnitude =
                (highestSetBit - Omni.Logical.Scalar.FractionalBits) +
                (Mathf.Log(normalized) * InverseNaturalLogOfTwo);
            return float.IsFinite(log2Magnitude);
        }

        private static int FindHighestSetBit(ulong[] limbs)
        {
            for (int limbIndex = limbs.Length - 1; limbIndex >= 0; limbIndex--)
            {
                ulong limb = limbs[limbIndex];
                if (limb == 0UL)
                {
                    continue;
                }

                int bitIndex = 63;
                while ((limb & (1UL << bitIndex)) == 0UL)
                {
                    bitIndex--;
                }

                return (limbIndex * 64) + bitIndex;
            }

            return -1;
        }

        private static bool IsValidSmax(float value)
        {
            return float.IsFinite(value) && value > 1f;
        }
    }
}