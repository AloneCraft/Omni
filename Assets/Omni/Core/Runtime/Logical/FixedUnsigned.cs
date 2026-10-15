using System;
#if UNITY_6000_0_OR_NEWER
using Unity.Burst;
#endif

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Logic", sourceAssembly: null, sourceClassName: "LogicalFixedUnsigned")]
    /// <summary>
    /// 基数2^32の固定長符号なし演算カーネルです。
    /// Spanはすべて呼出し側のstackalloc領域を参照し、ヒープへ逃がしません。
    /// 公開Math APIの入力と出力はalias可能です。
    /// </summary>
    internal static class FixedUnsigned
    {
        private const int RawWordCount = Omni.Logical.Precision.TotalBits / 32;
        private const int WideWordCount = RawWordCount * 2;
        // Guarded logarithmic interpolation squares values up to four raw widths.
        private const int WorkingWordCount = RawWordCount * 4 + 8;
        private const ulong WordBase = 1UL << 32;

        #if UNITY_6000_0_OR_NEWER
        [BurstCompile(CompileSynchronously = true, OptimizeFor = OptimizeFor.Performance)]
        #endif
        internal static bool TryDivideRounded(
            in Omni.Logical.Scalar numerator,
            in Omni.Logical.Scalar denominator,
            out Omni.Logical.Scalar result)
        {
            // in と out に同じ変数を渡せる契約を維持するため、result を初期化する前に
            // 両入力の Raw を退避する。out への書き込みは呼び出し元の同一変数を上書きする。
            Omni.Logical.IntRaw numeratorRaw = numerator.Raw;
            Omni.Logical.IntRaw denominatorRaw = denominator.Raw;
            result = Omni.Logical.Scalar.Zero;
            if (!TryDivideRounded(
                    numeratorRaw,
                    denominatorRaw,
                    Omni.Logical.Scalar.FractionalBits,
                    out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        internal static bool TryDivideRounded(
            in Omni.Logical.IntRaw numerator,
            in Omni.Logical.IntRaw denominator,
            int fractionalBits,
            out Omni.Logical.IntRaw result)
        {
            Omni.Logical.IntRaw left = numerator;
            Omni.Logical.IntRaw right = denominator;
            result = Omni.Logical.IntRaw.Zero;
            if (fractionalBits < 0 ||
                fractionalBits > Omni.Logical.Precision.TotalBits - 1 ||
                right.IsZero)
            {
                return false;
            }

            Span<uint> numeratorMagnitude = stackalloc uint[RawWordCount];
            Span<uint> denominatorMagnitude = stackalloc uint[RawWordCount];
            int numeratorLength = CopyMagnitude(left, numeratorMagnitude);
            int denominatorLength = CopyMagnitude(right, denominatorMagnitude);
            if (numeratorLength == 0)
            {
                return true;
            }

            Span<uint> scaledNumerator = stackalloc uint[WorkingWordCount];
            int scaledLength = ShiftLeft(
                numeratorMagnitude,
                numeratorLength,
                fractionalBits,
                scaledNumerator);
            if (scaledLength < 0)
            {
                return false;
            }

            Span<uint> quotient = stackalloc uint[WorkingWordCount];
            Span<uint> remainder = stackalloc uint[WorkingWordCount];
            if (!Divide(
                    scaledNumerator,
                    scaledLength,
                    denominatorMagnitude,
                    denominatorLength,
                    quotient,
                    remainder,
                    out int quotientLength,
                    out int remainderLength))
            {
                return false;
            }

            int halfComparison = CompareTwice(
                remainder,
                remainderLength,
                denominatorMagnitude,
                denominatorLength);
            if (halfComparison > 0 ||
                (halfComparison == 0 && quotientLength != 0 && (quotient[0] & 1U) != 0U))
            {
                if (!Increment(quotient, ref quotientLength))
                {
                    return false;
                }
            }

            bool negative = left.IsNegative ^ right.IsNegative;
            return TryCreateRaw(quotient, quotientLength, negative, out result);
        }

        #if UNITY_6000_0_OR_NEWER
        [BurstCompile(CompileSynchronously = true, OptimizeFor = OptimizeFor.Performance)]
        #endif
        internal static bool TrySqrt(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            // value と result が同じ変数でも入力を失わないよう、先に Raw を退避する。
            Omni.Logical.IntRaw valueRaw = value.Raw;
            result = Omni.Logical.Scalar.Zero;
            if (!TrySqrt(
                    valueRaw,
                    Omni.Logical.Scalar.FractionalBits,
                    out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        internal static bool TrySqrt(
            in Omni.Logical.IntRaw value,
            int fractionalBits,
            out Omni.Logical.IntRaw result)
        {
            Omni.Logical.IntRaw input = value;
            result = Omni.Logical.IntRaw.Zero;
            if (fractionalBits < 0 ||
                fractionalBits > Omni.Logical.Precision.TotalBits - 1 ||
                input.IsNegative)
            {
                return false;
            }

            Span<uint> magnitude = stackalloc uint[RawWordCount];
            int magnitudeLength = CopyMagnitude(input, magnitude);
            if (magnitudeLength == 0)
            {
                return true;
            }

            Span<uint> radicand = stackalloc uint[WorkingWordCount];
            int radicandLength = ShiftLeft(
                magnitude,
                magnitudeLength,
                fractionalBits,
                radicand);
            if (radicandLength < 0)
            {
                return false;
            }

            Span<uint> estimate = stackalloc uint[WorkingWordCount];
            if (!TryCreateSqrtUpperEstimate(
                    radicand,
                    radicandLength,
                    estimate,
                    out int estimateLength))
            {
                return false;
            }

            Span<uint> quotient = stackalloc uint[WorkingWordCount];
            Span<uint> remainder = stackalloc uint[WorkingWordCount];
            Span<uint> sum = stackalloc uint[WorkingWordCount];
            Span<uint> next = stackalloc uint[WorkingWordCount];

            int maximumIterations = Omni.Logical.Precision.TotalBits + 8;
            bool converged = false;
            for (int iteration = 0; iteration < maximumIterations; iteration++)
            {
                Clear(quotient);
                Clear(remainder);
                if (!Divide(
                        radicand,
                        radicandLength,
                        estimate,
                        estimateLength,
                        quotient,
                        remainder,
                        out int quotientLength,
                        out _))
                {
                    return false;
                }

                Clear(sum);
                int sumLength = Add(
                    estimate,
                    estimateLength,
                    quotient,
                    quotientLength,
                    sum);
                Clear(next);
                int nextLength = ShiftRightOne(sum, sumLength, next);
                int comparison = Compare(next, nextLength, estimate, estimateLength);
                if (comparison >= 0)
                {
                    converged = true;
                    break;
                }

                Copy(next, nextLength, estimate);
                estimateLength = nextLength;
            }

            if (!converged)
            {
                return false;
            }

            Span<uint> square = stackalloc uint[WorkingWordCount];
            int squareLength = Multiply(
                estimate,
                estimateLength,
                estimate,
                estimateLength,
                square);
            while (Compare(square, squareLength, radicand, radicandLength) > 0)
            {
                if (!Decrement(estimate, ref estimateLength))
                {
                    return false;
                }

                Clear(square);
                squareLength = Multiply(
                    estimate,
                    estimateLength,
                    estimate,
                    estimateLength,
                    square);
            }

            Span<uint> candidate = stackalloc uint[WorkingWordCount];
            Copy(estimate, estimateLength, candidate);
            int candidateLength = estimateLength;
            if (!Increment(candidate, ref candidateLength))
            {
                return false;
            }

            Clear(square);
            squareLength = Multiply(
                candidate,
                candidateLength,
                candidate,
                candidateLength,
                square);
            if (Compare(square, squareLength, radicand, radicandLength) <= 0)
            {
                Copy(candidate, candidateLength, estimate);
                estimateLength = candidateLength;
            }

            Span<uint> fourRadicand = stackalloc uint[WorkingWordCount];
            int fourRadicandLength = ShiftLeft(
                radicand,
                radicandLength,
                2,
                fourRadicand);
            if (fourRadicandLength < 0)
            {
                return false;
            }

            Clear(candidate);
            int midpointLength = ShiftLeft(estimate, estimateLength, 1, candidate);
            if (midpointLength < 0 || !Increment(candidate, ref midpointLength))
            {
                return false;
            }

            Clear(square);
            squareLength = Multiply(
                candidate,
                midpointLength,
                candidate,
                midpointLength,
                square);
            int midpointComparison = Compare(
                fourRadicand,
                fourRadicandLength,
                square,
                squareLength);
            if (midpointComparison > 0 ||
                (midpointComparison == 0 && (estimate[0] & 1U) != 0U))
            {
                if (!Increment(estimate, ref estimateLength))
                {
                    return false;
                }
            }

            return TryCreateRaw(estimate, estimateLength, false, out result);
        }

        internal static bool TryCeilingSquareRoot(
            in Omni.Logical.WideInt value,
            out Omni.Logical.Scalar result)
        {
            Omni.Logical.WideInt input = value;
            result = Omni.Logical.Scalar.Zero;
            if (input.IsNegative)
            {
                return false;
            }

            Span<uint> radicand = stackalloc uint[WorkingWordCount];
            int radicandLength = CopyWideUnsigned(input, radicand);
            if (radicandLength == 0)
            {
                return true;
            }

            Span<uint> root = stackalloc uint[WorkingWordCount];
            if (!TrySquareRootFloor(
                    radicand,
                    radicandLength,
                    root,
                    out int rootLength))
            {
                return false;
            }

            Span<uint> square = stackalloc uint[WorkingWordCount];
            int squareLength = Multiply(root, rootLength, root, rootLength, square);
            if (squareLength < 0)
            {
                return false;
            }

            if (Compare(square, squareLength, radicand, radicandLength) < 0 &&
                !Increment(root, ref rootLength))
            {
                return false;
            }

            return TryCreateScalar(root, rootLength, false, out result);
        }
        internal static bool TryFloor(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            Span<uint> bits = stackalloc uint[RawWordCount];
            CopyRawBits(input, bits);
            ClearFraction(bits);
            result = RawBitsToScalar(bits);
            return true;
        }

        internal static bool TryCeiling(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            Span<uint> bits = stackalloc uint[RawWordCount];
            CopyRawBits(input, bits);
            bool hasFraction = HasFraction(bits);
            ClearFraction(bits);
            if (hasFraction && !AddUnit(bits))
            {
                result = Omni.Logical.Scalar.Zero;
                return false;
            }

            result = RawBitsToScalar(bits);
            if (!input.IsNegative && result.IsNegative)
            {
                result = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        internal static bool TryRound(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            Span<uint> bits = stackalloc uint[RawWordCount];
            CopyRawBits(input, bits);
            int halfComparison = CompareFractionToHalf(bits);
            bool floorIsOdd = IsBitSet(bits, Omni.Logical.Scalar.FractionalBits);
            ClearFraction(bits);
            if ((halfComparison > 0 || (halfComparison == 0 && floorIsOdd)) &&
                !AddUnit(bits))
            {
                result = Omni.Logical.Scalar.Zero;
                return false;
            }

            result = RawBitsToScalar(bits);
            if (!input.IsNegative && result.IsNegative)
            {
                result = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        internal static bool TryLerpLog2(
            in Omni.Logical.Scalar from,
            in Omni.Logical.Scalar to,
            in Omni.Logical.Scalar t,
            out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar leftValue = from;
            Omni.Logical.Scalar rightValue = to;
            Omni.Logical.Scalar ratio = t;
            result = Omni.Logical.Scalar.Zero;
            if (ratio < Omni.Logical.Scalar.Zero || ratio > Omni.Logical.Scalar.One)
            {
                return false;
            }

            if (ratio.IsZero || leftValue == rightValue)
            {
                result = leftValue;
                return true;
            }

            if (ratio == Omni.Logical.Scalar.One)
            {
                result = rightValue;
                return true;
            }

            if (leftValue <= Omni.Logical.Scalar.Zero || rightValue <= Omni.Logical.Scalar.Zero)
            {
                return TryLerpRaw(leftValue, rightValue, ratio, out result);
            }

            const int guardBits = Omni.Logical.Scalar.FractionalBits + 8;
            Span<uint> leftRaw = stackalloc uint[RawWordCount];
            Span<uint> rightRaw = stackalloc uint[RawWordCount];
            int leftRawLength = CopyMagnitude(leftValue, leftRaw);
            int rightRawLength = CopyMagnitude(rightValue, rightRaw);
            Span<uint> left = stackalloc uint[WorkingWordCount];
            Span<uint> right = stackalloc uint[WorkingWordCount];
            int leftLength = ShiftLeft(leftRaw, leftRawLength, guardBits, left);
            int rightLength = ShiftLeft(rightRaw, rightRawLength, guardBits, right);
            if (leftLength < 0 || rightLength < 0)
            {
                return false;
            }

            int lowestSetBit = LowestSetBitPosition(ratio);
            if (lowestSetBit < 0)
            {
                return false;
            }

            int iterationCount = Omni.Logical.Scalar.FractionalBits - lowestSetBit;
            Span<uint> product = stackalloc uint[WorkingWordCount];
            Span<uint> midpoint = stackalloc uint[WorkingWordCount];
            Span<uint> square = stackalloc uint[WorkingWordCount];
            Span<uint> remainder = stackalloc uint[WorkingWordCount];
            for (int i = 1; i <= iterationCount; i++)
            {
                Clear(product);
                int productLength = Multiply(left, leftLength, right, rightLength, product);
                if (productLength < 0)
                {
                    return false;
                }

                Clear(midpoint);
                if (!TrySquareRootFloor(
                        product,
                        productLength,
                        midpoint,
                        out int midpointLength))
                {
                    return false;
                }

                Clear(square);
                int squareLength = Multiply(
                    midpoint,
                    midpointLength,
                    midpoint,
                    midpointLength,
                    square);
                if (squareLength < 0)
                {
                    return false;
                }

                Clear(remainder);
                int remainderLength = Subtract(
                    product,
                    productLength,
                    square,
                    squareLength,
                    remainder);
                if (remainderLength < 0)
                {
                    return false;
                }

                if (Compare(
                        remainder,
                        remainderLength,
                        midpoint,
                        midpointLength) > 0 &&
                    !Increment(midpoint, ref midpointLength))
                {
                    return false;
                }

                int tBitPosition = Omni.Logical.Scalar.FractionalBits - i;
                if (IsRawBitSet(ratio, tBitPosition))
                {
                    Clear(left);
                    Copy(midpoint, midpointLength, left);
                    leftLength = midpointLength;
                }
                else
                {
                    Clear(right);
                    Copy(midpoint, midpointLength, right);
                    rightLength = midpointLength;
                }
            }

            Span<uint> rounded = stackalloc uint[WorkingWordCount];
            if (!TryRoundRightShift(
                    left,
                    leftLength,
                    guardBits,
                    rounded,
                    out int roundedLength))
            {
                return false;
            }

            return TryCreateScalar(rounded, roundedLength, false, out result);
        }

        private static bool TryLerpRaw(
            in Omni.Logical.Scalar from,
            in Omni.Logical.Scalar to,
            in Omni.Logical.Scalar t,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            Span<uint> fromMagnitude = stackalloc uint[RawWordCount];
            Span<uint> toMagnitude = stackalloc uint[RawWordCount];
            Span<uint> tMagnitude = stackalloc uint[RawWordCount];
            int fromLength = CopyMagnitude(from, fromMagnitude);
            int toLength = CopyMagnitude(to, toMagnitude);
            int tLength = CopyMagnitude(t, tMagnitude);

            Span<uint> unit = stackalloc uint[RawWordCount + 1];
            int unitBit = Omni.Logical.Scalar.FractionalBits;
            unit[unitBit / 32] = 1U << (unitBit & 31);
            int unitLength = unitBit / 32 + 1;
            Span<uint> inverseT = stackalloc uint[RawWordCount + 1];
            int inverseTLength = Subtract(
                unit,
                unitLength,
                tMagnitude,
                tLength,
                inverseT);
            if (inverseTLength < 0)
            {
                return false;
            }

            Span<uint> firstProduct = stackalloc uint[WorkingWordCount];
            Span<uint> secondProduct = stackalloc uint[WorkingWordCount];
            int firstLength = Multiply(
                fromMagnitude,
                fromLength,
                inverseT,
                inverseTLength,
                firstProduct);
            int secondLength = Multiply(
                toMagnitude,
                toLength,
                tMagnitude,
                tLength,
                secondProduct);
            if (firstLength < 0 || secondLength < 0)
            {
                return false;
            }

            bool firstNegative = from.IsNegative;
            bool secondNegative = to.IsNegative;
            Span<uint> combined = stackalloc uint[WorkingWordCount];
            int combinedLength;
            bool combinedNegative;
            if (firstNegative == secondNegative)
            {
                combinedLength = Add(
                    firstProduct,
                    firstLength,
                    secondProduct,
                    secondLength,
                    combined);
                combinedNegative = firstNegative;
            }
            else
            {
                int comparison = Compare(
                    firstProduct,
                    firstLength,
                    secondProduct,
                    secondLength);
                if (comparison >= 0)
                {
                    combinedLength = Subtract(
                        firstProduct,
                        firstLength,
                        secondProduct,
                        secondLength,
                        combined);
                    combinedNegative = firstNegative;
                }
                else
                {
                    combinedLength = Subtract(
                        secondProduct,
                        secondLength,
                        firstProduct,
                        firstLength,
                        combined);
                    combinedNegative = secondNegative;
                }
            }

            if (combinedLength < 0)
            {
                return false;
            }

            Span<uint> rounded = stackalloc uint[WorkingWordCount];
            if (!TryRoundRightShift(
                    combined,
                    combinedLength,
                    Omni.Logical.Scalar.FractionalBits,
                    rounded,
                    out int roundedLength))
            {
                return false;
            }

            return TryCreateScalar(
                rounded,
                roundedLength,
                combinedNegative,
                out result);
        }

        private static bool TrySquareRootFloor(
            ReadOnlySpan<uint> radicand,
            int radicandLength,
            Span<uint> root,
            out int rootLength)
        {
            rootLength = 0;
            radicandLength = Trim(radicand, radicandLength);
            if (radicandLength == 0)
            {
                return true;
            }

            if (!TryCreateSqrtUpperEstimate(
                    radicand,
                    radicandLength,
                    root,
                    out rootLength))
            {
                return false;
            }

            Span<uint> quotient = stackalloc uint[WorkingWordCount];
            Span<uint> remainder = stackalloc uint[WorkingWordCount];
            Span<uint> sum = stackalloc uint[WorkingWordCount];
            Span<uint> next = stackalloc uint[WorkingWordCount];
            int maximumIterations = Omni.Logical.Precision.TotalBits * 2 + 8;
            bool converged = false;
            for (int iteration = 0; iteration < maximumIterations; iteration++)
            {
                Clear(quotient);
                Clear(remainder);
                if (!Divide(
                        radicand,
                        radicandLength,
                        root,
                        rootLength,
                        quotient,
                        remainder,
                        out int quotientLength,
                        out _))
                {
                    return false;
                }

                Clear(sum);
                int sumLength = Add(root, rootLength, quotient, quotientLength, sum);
                if (sumLength < 0)
                {
                    return false;
                }

                Clear(next);
                int nextLength = ShiftRightOne(sum, sumLength, next);
                if (Compare(next, nextLength, root, rootLength) >= 0)
                {
                    converged = true;
                    break;
                }

                Clear(root);
                Copy(next, nextLength, root);
                rootLength = nextLength;
            }

            if (!converged)
            {
                return false;
            }

            Span<uint> square = stackalloc uint[WorkingWordCount];
            int squareLength = Multiply(root, rootLength, root, rootLength, square);
            if (squareLength < 0)
            {
                return false;
            }

            while (Compare(square, squareLength, radicand, radicandLength) > 0)
            {
                if (!Decrement(root, ref rootLength))
                {
                    return false;
                }

                Clear(square);
                squareLength = Multiply(root, rootLength, root, rootLength, square);
            }

            Span<uint> candidate = stackalloc uint[WorkingWordCount];
            Copy(root, rootLength, candidate);
            int candidateLength = rootLength;
            if (!Increment(candidate, ref candidateLength))
            {
                return false;
            }

            Clear(square);
            squareLength = Multiply(
                candidate,
                candidateLength,
                candidate,
                candidateLength,
                square);
            if (squareLength < 0)
            {
                return false;
            }

            if (Compare(square, squareLength, radicand, radicandLength) <= 0)
            {
                Clear(root);
                Copy(candidate, candidateLength, root);
                rootLength = candidateLength;
            }

            return true;
        }

        /// <summary>
        /// 上位62bitから平方根の上界を作ります。radicandを偶数bit数だけ縮約して
        /// 切り上げるため、戻り値は常に厳密な平方根以上です。
        /// </summary>
        private static bool TryCreateSqrtUpperEstimate(
            ReadOnlySpan<uint> radicand,
            int radicandLength,
            Span<uint> estimate,
            out int estimateLength)
        {
            estimateLength = 0;
            int bitLength = BitLength(radicand, radicandLength);
            if (bitLength == 0)
            {
                return true;
            }

            int pairShift = bitLength > 62
                ? (bitLength - 62 + 1) / 2
                : 0;
            int bitShift = pairShift * 2;
            ulong reduced = ReadShiftedUInt64(
                radicand,
                radicandLength,
                bitShift);
            if (HasLowerBits(radicand, radicandLength, bitShift))
            {
                reduced++;
            }

            ulong root = IntegerSqrtFloor64(reduced, out ulong remainder);
            if (remainder != 0UL)
            {
                root++;
            }

            Span<uint> rootWords = stackalloc uint[2];
            rootWords[0] = (uint)root;
            rootWords[1] = (uint)(root >> 32);
            int rootLength = rootWords[1] != 0U ? 2 : 1;
            estimateLength = ShiftLeft(
                rootWords,
                rootLength,
                pairShift,
                estimate);
            return estimateLength >= 0;
        }

        private static ulong IntegerSqrtFloor64(
            ulong value,
            out ulong remainder)
        {
            ulong root = 0UL;
            ulong bit = 1UL << 62;
            while (bit > value)
            {
                bit >>= 2;
            }

            while (bit != 0UL)
            {
                ulong candidate = root + bit;
                if (value >= candidate)
                {
                    value -= candidate;
                    root = (root >> 1) + bit;
                }
                else
                {
                    root >>= 1;
                }

                bit >>= 2;
            }

            remainder = value;
            return root;
        }

        private static ulong ReadShiftedUInt64(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitShift)
        {
            int word = bitShift / 32;
            int inner = bitShift & 31;
            uint word0 = word < sourceLength ? source[word] : 0U;
            uint word1 = word + 1 < sourceLength ? source[word + 1] : 0U;
            if (inner == 0)
            {
                return word0 | ((ulong)word1 << 32);
            }

            uint word2 = word + 2 < sourceLength ? source[word + 2] : 0U;
            uint low = (word0 >> inner) | (word1 << (32 - inner));
            uint high = (word1 >> inner) | (word2 << (32 - inner));
            return low | ((ulong)high << 32);
        }

        private static bool HasLowerBits(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount)
        {
            int completeWords = bitCount / 32;
            for (int index = 0;
                 index < completeWords && index < sourceLength;
                 index++)
            {
                if (source[index] != 0U)
                {
                    return true;
                }
            }

            int remainingBits = bitCount & 31;
            if (remainingBits == 0 || completeWords >= sourceLength)
            {
                return false;
            }

            uint mask = (1U << remainingBits) - 1U;
            return (source[completeWords] & mask) != 0U;
        }

        private static bool Divide(
            ReadOnlySpan<uint> dividend,
            int dividendLength,
            ReadOnlySpan<uint> divisor,
            int divisorLength,
            Span<uint> quotient,
            Span<uint> remainder,
            out int quotientLength,
            out int remainderLength)
        {
            quotientLength = 0;
            remainderLength = 0;
            dividendLength = Trim(dividend, dividendLength);
            divisorLength = Trim(divisor, divisorLength);
            if (divisorLength == 0)
            {
                return false;
            }

            if (dividendLength == 0)
            {
                return true;
            }

            int initialComparison = Compare(
                dividend,
                dividendLength,
                divisor,
                divisorLength);
            if (initialComparison < 0)
            {
                Copy(dividend, dividendLength, remainder);
                remainderLength = dividendLength;
                return true;
            }

            if (divisorLength == 1)
            {
                ulong carry = 0UL;
                uint divisorWord = divisor[0];
                for (int i = dividendLength - 1; i >= 0; i--)
                {
                    ulong current = (carry << 32) | dividend[i];
                    quotient[i] = (uint)(current / divisorWord);
                    carry = current % divisorWord;
                }

                quotientLength = Trim(quotient, dividendLength);
                if (carry != 0UL)
                {
                    remainder[0] = (uint)carry;
                    remainderLength = 1;
                }

                return true;
            }

            int shift = LeadingZeroCount(divisor[divisorLength - 1]);
            Span<uint> normalizedDivisor = stackalloc uint[WorkingWordCount];
            Span<uint> normalizedDividend = stackalloc uint[WorkingWordCount];

            uint carryWord = 0U;
            if (shift == 0)
            {
                Copy(divisor, divisorLength, normalizedDivisor);
                Copy(dividend, dividendLength, normalizedDividend);
            }
            else
            {
                for (int i = 0; i < divisorLength; i++)
                {
                    ulong shifted = ((ulong)divisor[i] << shift) | carryWord;
                    normalizedDivisor[i] = (uint)shifted;
                    carryWord = (uint)(shifted >> 32);
                }

                carryWord = 0U;
                for (int i = 0; i < dividendLength; i++)
                {
                    ulong shifted = ((ulong)dividend[i] << shift) | carryWord;
                    normalizedDividend[i] = (uint)shifted;
                    carryWord = (uint)(shifted >> 32);
                }
            }

            normalizedDividend[dividendLength] = carryWord;
            int quotientWordCount = dividendLength - divisorLength + 1;
            uint divisorHigh = normalizedDivisor[divisorLength - 1];
            uint divisorNext = normalizedDivisor[divisorLength - 2];

            for (int j = quotientWordCount - 1; j >= 0; j--)
            {
                ulong highPair =
                    ((ulong)normalizedDividend[j + divisorLength] << 32) |
                    normalizedDividend[j + divisorLength - 1];
                ulong estimate = highPair / divisorHigh;
                ulong estimateRemainder = highPair % divisorHigh;
                if (estimate >= WordBase)
                {
                    estimate = WordBase - 1UL;
                    estimateRemainder = highPair - estimate * divisorHigh;
                }

                // 推定余りが 2^32 以上なら、Knuth の D3 は比較を行わない。クランプ直後は 2^32 以上になり得て、
                // そのまま比較すると (推定余り << 32) が 64 ビットで溢れ、推定商が1つ余計に減る。
                while (estimateRemainder < WordBase &&
                       estimate * divisorNext >
                       (estimateRemainder << 32) +
                       normalizedDividend[j + divisorLength - 2])
                {
                    estimate--;
                    estimateRemainder += divisorHigh;
                    if (estimateRemainder >= WordBase)
                    {
                        break;
                    }
                }

                ulong borrow = 0UL;
                for (int i = 0; i < divisorLength; i++)
                {
                    ulong product = estimate * normalizedDivisor[i];
                    ulong lowWithBorrow = (uint)product + borrow;
                    uint low = (uint)lowWithBorrow;
                    ulong nextBorrow =
                        (product >> 32) +
                        (lowWithBorrow >> 32);
                    uint current = normalizedDividend[j + i];
                    if (current < low)
                    {
                        nextBorrow++;
                    }

                    normalizedDividend[j + i] = current - low;
                    borrow = nextBorrow;
                }

                uint currentHigh = normalizedDividend[j + divisorLength];
                bool overestimated = (ulong)currentHigh < borrow;
                normalizedDividend[j + divisorLength] =
                    (uint)((ulong)currentHigh - borrow);
                if (overestimated)
                {
                    estimate--;
                    ulong addCarry = 0UL;
                    for (int i = 0; i < divisorLength; i++)
                    {
                        ulong sum =
                            (ulong)normalizedDividend[j + i] +
                            normalizedDivisor[i] +
                            addCarry;
                        normalizedDividend[j + i] = (uint)sum;
                        addCarry = sum >> 32;
                    }

                    normalizedDividend[j + divisorLength] =
                        (uint)((ulong)normalizedDividend[j + divisorLength] + addCarry);
                }

                quotient[j] = (uint)estimate;
            }

            quotientLength = Trim(quotient, quotientWordCount);
            if (shift == 0)
            {
                Copy(normalizedDividend, divisorLength, remainder);
            }
            else
            {
                for (int i = 0; i < divisorLength; i++)
                {
                    uint high = normalizedDividend[i + 1];
                    remainder[i] =
                        (normalizedDividend[i] >> shift) |
                        (high << (32 - shift));
                }
            }

            remainderLength = Trim(remainder, divisorLength);
            return true;
        }

        private static int CompareTwice(
            ReadOnlySpan<uint> left,
            int leftLength,
            ReadOnlySpan<uint> right,
            int rightLength)
        {
            Span<uint> doubled = stackalloc uint[WorkingWordCount];
            int doubledLength = ShiftLeft(left, leftLength, 1, doubled);
            return Compare(doubled, doubledLength, right, rightLength);
        }

        private static int Multiply(
            ReadOnlySpan<uint> left,
            int leftLength,
            ReadOnlySpan<uint> right,
            int rightLength,
            Span<uint> result)
        {
            leftLength = Trim(left, leftLength);
            rightLength = Trim(right, rightLength);
            if (leftLength == 0 || rightLength == 0)
            {
                return 0;
            }

            if (leftLength + rightLength > result.Length)
            {
                return -1;
            }

            for (int i = 0; i < leftLength; i++)
            {
                ulong carry = 0UL;
                for (int j = 0; j < rightLength; j++)
                {
                    int target = i + j;
                    ulong accumulated =
                        (ulong)left[i] * right[j] +
                        result[target] +
                        carry;
                    result[target] = (uint)accumulated;
                    carry = accumulated >> 32;
                }

                result[i + rightLength] = (uint)carry;
            }

            return Trim(result, leftLength + rightLength);
        }

        private static int Add(
            ReadOnlySpan<uint> left,
            int leftLength,
            ReadOnlySpan<uint> right,
            int rightLength,
            Span<uint> result)
        {
            int length = System.Math.Max(leftLength, rightLength);
            if (length >= result.Length)
            {
                return -1;
            }

            ulong carry = 0UL;
            for (int i = 0; i < length; i++)
            {
                ulong sum = carry;
                if (i < leftLength)
                {
                    sum += left[i];
                }

                if (i < rightLength)
                {
                    sum += right[i];
                }

                result[i] = (uint)sum;
                carry = sum >> 32;
            }

            if (carry != 0UL)
            {
                result[length++] = (uint)carry;
            }

            return Trim(result, length);
        }

        private static int Subtract(
            ReadOnlySpan<uint> left,
            int leftLength,
            ReadOnlySpan<uint> right,
            int rightLength,
            Span<uint> result)
        {
            leftLength = Trim(left, leftLength);
            rightLength = Trim(right, rightLength);
            if (Compare(left, leftLength, right, rightLength) < 0 ||
                leftLength > result.Length)
            {
                return -1;
            }

            ulong borrow = 0UL;
            for (int i = 0; i < leftLength; i++)
            {
                ulong rightWord = i < rightLength ? right[i] : 0UL;
                ulong subtrahend = rightWord + borrow;
                uint leftWord = left[i];
                result[i] = (uint)((ulong)leftWord - subtrahend);
                borrow = (ulong)leftWord < subtrahend ? 1UL : 0UL;
            }

            return borrow == 0UL ? Trim(result, leftLength) : -1;
        }

        private static int ShiftLeft(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount,
            Span<uint> destination)
        {
            sourceLength = Trim(source, sourceLength);
            if (sourceLength == 0)
            {
                return 0;
            }

            int wordShift = bitCount / 32;
            int innerShift = bitCount & 31;
            int required = sourceLength + wordShift + (innerShift == 0 ? 0 : 1);
            if (required > destination.Length)
            {
                return -1;
            }

            ulong carry = 0UL;
            for (int i = 0; i < sourceLength; i++)
            {
                ulong shifted = ((ulong)source[i] << innerShift) | carry;
                destination[i + wordShift] = (uint)shifted;
                carry = shifted >> 32;
            }

            int length = sourceLength + wordShift;
            if (carry != 0UL)
            {
                destination[length++] = (uint)carry;
            }

            return Trim(destination, length);
        }

        private static int ShiftRightOne(
            ReadOnlySpan<uint> source,
            int sourceLength,
            Span<uint> destination)
        {
            uint carry = 0U;
            for (int i = sourceLength - 1; i >= 0; i--)
            {
                uint current = source[i];
                destination[i] = (current >> 1) | carry;
                carry = current << 31;
            }

            return Trim(destination, sourceLength);
        }
        private static bool TryRoundRightShift(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount,
            Span<uint> destination,
            out int destinationLength)
        {
            destinationLength = ShiftRight(
                source,
                sourceLength,
                bitCount,
                destination);
            if (destinationLength < 0)
            {
                return false;
            }

            if (bitCount <= 0)
            {
                return true;
            }

            int halfBit = bitCount - 1;
            bool halfSet = IsBitSet(source, halfBit);
            bool greaterThanHalf = false;
            if (halfSet)
            {
                int completeWords = halfBit / 32;
                for (int i = 0; i < completeWords; i++)
                {
                    if (i < sourceLength && source[i] != 0U)
                    {
                        greaterThanHalf = true;
                        break;
                    }
                }

                if (!greaterThanHalf)
                {
                    int partialBits = halfBit & 31;
                    if (partialBits != 0 && completeWords < sourceLength)
                    {
                        uint mask = (1U << partialBits) - 1U;
                        greaterThanHalf =
                            (source[completeWords] & mask) != 0U;
                    }
                }
            }

            bool quotientIsOdd = destinationLength != 0 &&
                                 (destination[0] & 1U) != 0U;
            if (greaterThanHalf || (halfSet && quotientIsOdd))
            {
                return Increment(destination, ref destinationLength);
            }

            return true;
        }

        private static int ShiftRight(
            ReadOnlySpan<uint> source,
            int sourceLength,
            int bitCount,
            Span<uint> destination)
        {
            sourceLength = Trim(source, sourceLength);
            if (bitCount < 0)
            {
                return -1;
            }

            if (bitCount == 0)
            {
                if (sourceLength > destination.Length)
                {
                    return -1;
                }

                Copy(source, sourceLength, destination);
                return sourceLength;
            }

            int wordShift = bitCount / 32;
            int innerShift = bitCount & 31;
            if (wordShift >= sourceLength)
            {
                return 0;
            }

            int length = sourceLength - wordShift;
            if (length > destination.Length)
            {
                return -1;
            }

            for (int i = 0; i < length; i++)
            {
                int sourceIndex = i + wordShift;
                ulong value = source[sourceIndex];
                if (innerShift != 0 && sourceIndex + 1 < sourceLength)
                {
                    value |= (ulong)source[sourceIndex + 1] << 32;
                }

                destination[i] = innerShift == 0
                    ? (uint)value
                    : (uint)(value >> innerShift);
            }

            return Trim(destination, length);
        }

        private static int CopyWideUnsigned(
            in Omni.Logical.WideInt value,
            Span<uint> destination)
        {
            for (int limb = 0; limb < Omni.Logical.Precision.WideLimbCount; limb++)
            {
                ulong raw = value.GetLimb(limb);
                destination[limb * 2] = (uint)raw;
                destination[limb * 2 + 1] = (uint)(raw >> 32);
            }

            return Trim(destination, Omni.Logical.Precision.WideLimbCount * 2);
        }
        private static int CopyMagnitude(in Omni.Logical.Scalar value, Span<uint> destination)
        {
            return CopyMagnitude(value.Raw, destination);
        }

        private static int CopyMagnitude(in Omni.Logical.IntRaw value, Span<uint> destination)
        {
            for (int limb = 0; limb < Omni.Logical.Precision.LimbCount; limb++)
            {
                ulong raw = value.GetLimb(limb);
                destination[limb * 2] = (uint)raw;
                destination[limb * 2 + 1] = (uint)(raw >> 32);
            }

            if (!value.IsNegative)
            {
                return Trim(destination, RawWordCount);
            }

            ulong carry = 1UL;
            for (int i = 0; i < RawWordCount; i++)
            {
                ulong converted = (ulong)(~destination[i]) + carry;
                destination[i] = (uint)converted;
                carry = converted >> 32;
            }

            return Trim(destination, RawWordCount);
        }

        private static void CopyRawBits(in Omni.Logical.Scalar value, Span<uint> destination)
        {
            for (int limb = 0; limb < Omni.Logical.Precision.LimbCount; limb++)
            {
                ulong raw = value.Raw.GetLimb(limb);
                destination[limb * 2] = (uint)raw;
                destination[limb * 2 + 1] = (uint)(raw >> 32);
            }
        }

        private static bool TryCreateScalar(
            ReadOnlySpan<uint> magnitude,
            int magnitudeLength,
            bool negative,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            magnitudeLength = Trim(magnitude, magnitudeLength);
            if (magnitudeLength == 0)
            {
                return true;
            }

            if (magnitudeLength > RawWordCount)
            {
                return false;
            }

            uint top = magnitudeLength == RawWordCount
                ? magnitude[RawWordCount - 1]
                : 0U;
            if (!negative)
            {
                if ((top & 0x80000000U) != 0U)
                {
                    return false;
                }
            }
            else if ((top & 0x80000000U) != 0U)
            {
                if (top != 0x80000000U)
                {
                    return false;
                }

                for (int i = 0; i < RawWordCount - 1; i++)
                {
                    if (magnitude[i] != 0U)
                    {
                        return false;
                    }
                }
            }

            Span<uint> bits = stackalloc uint[RawWordCount];
            Copy(magnitude, magnitudeLength, bits);
            if (negative)
            {
                ulong carry = 1UL;
                for (int i = 0; i < RawWordCount; i++)
                {
                    ulong converted = (ulong)(~bits[i]) + carry;
                    bits[i] = (uint)converted;
                    carry = converted >> 32;
                }
            }

            result = RawBitsToScalar(bits);
            return true;
        }

        private static bool TryCreateRaw(
            ReadOnlySpan<uint> magnitude,
            int magnitudeLength,
            bool negative,
            out Omni.Logical.IntRaw result)
        {
            result = Omni.Logical.IntRaw.Zero;
            if (!TryCreateScalar(
                    magnitude,
                    magnitudeLength,
                    negative,
                    out Omni.Logical.Scalar scalar))
            {
                return false;
            }

            result = scalar.Raw;
            return true;
        }

        private static Omni.Logical.Scalar RawBitsToScalar(ReadOnlySpan<uint> bits)
        {
            Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
            for (int i = 0; i < Omni.Logical.Precision.LimbCount; i++)
            {
                limbs[i] = bits[i * 2] | ((ulong)bits[i * 2 + 1] << 32);
            }

            return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
        }

        private static bool IsPowerOfTwoMagnitude(
            in Omni.Logical.Scalar value,
            out int rawBitPosition)
        {
            Span<uint> magnitude = stackalloc uint[RawWordCount];
            int length = CopyMagnitude(value, magnitude);
            rawBitPosition = -1;
            bool found = false;
            for (int i = 0; i < length; i++)
            {
                uint word = magnitude[i];
                if (word == 0U)
                {
                    continue;
                }

                if ((word & (word - 1U)) != 0U || found)
                {
                    return false;
                }

                rawBitPosition = i * 32 + TrailingZeroCount(word);
                found = true;
            }

            return found;
        }

        internal static bool TryPowTwoFast(
            in Omni.Logical.Scalar value,
            long exponent,
            out Omni.Logical.Scalar result,
            out bool handled)
        {
            result = Omni.Logical.Scalar.Zero;
            if (!IsPowerOfTwoMagnitude(value, out int rawBit))
            {
                handled = false;
                return false;
            }

            handled = true;
            if (exponent == 0)
            {
                result = Omni.Logical.Scalar.One;
                return true;
            }

            long valueExponent = rawBit - Omni.Logical.Scalar.FractionalBits;
            bool resultNegative = value.IsNegative && (exponent & 1L) != 0L;
            ulong absoluteExponent = exponent < 0
                ? (ulong)(-(exponent + 1)) + 1UL
                : (ulong)exponent;

            if (valueExponent == 0)
            {
                result = resultNegative
                    ? new Omni.Logical.Scalar(Omni.Logical.IntRaw.NegateWrapped(Omni.Logical.Scalar.One.Raw))
                    : Omni.Logical.Scalar.One;
                return true;
            }

            bool resultingExponentNegative =
                (valueExponent < 0) ^ (exponent < 0);
            ulong absoluteValueExponent = valueExponent < 0
                ? (ulong)(-valueExponent)
                : (ulong)valueExponent;
            if (absoluteExponent > (ulong)int.MaxValue / absoluteValueExponent)
            {
                return resultingExponentNegative;
            }

            int scaledExponent = (int)(absoluteExponent * absoluteValueExponent);
            int resultExponent = resultingExponentNegative
                ? -scaledExponent
                : scaledExponent;

            if (resultExponent < -Omni.Logical.Scalar.FractionalBits)
            {
                result = Omni.Logical.Scalar.Zero;
                return true;
            }

            int maximumExponent = resultNegative
                ? Omni.Logical.Precision.IntegerBits
                : Omni.Logical.Precision.IntegerBits - 1;
            if (resultExponent > maximumExponent)
            {
                return false;
            }

            Span<uint> magnitude = stackalloc uint[RawWordCount];
            int resultRawBit = resultExponent + Omni.Logical.Scalar.FractionalBits;
            magnitude[resultRawBit / 32] = 1U << (resultRawBit & 31);
            return TryCreateScalar(
                magnitude,
                resultRawBit / 32 + 1,
                resultNegative,
                out result);
        }

        private static bool Increment(Span<uint> value, ref int length)
        {
            int index = 0;
            ulong carry = 1UL;
            while (carry != 0UL && index < length)
            {
                ulong sum = (ulong)value[index] + carry;
                value[index] = (uint)sum;
                carry = sum >> 32;
                index++;
            }

            if (carry != 0UL)
            {
                if (length >= value.Length)
                {
                    return false;
                }

                value[length++] = (uint)carry;
            }
            else if (length == 0)
            {
                value[0] = 1U;
                length = 1;
            }

            return true;
        }

        private static bool Decrement(Span<uint> value, ref int length)
        {
            if (length == 0)
            {
                return false;
            }

            int index = 0;
            while (value[index] == 0U)
            {
                value[index] = uint.MaxValue;
                index++;
                if (index >= length)
                {
                    return false;
                }
            }

            value[index]--;
            length = Trim(value, length);
            return true;
        }

        private static int Compare(
            ReadOnlySpan<uint> left,
            int leftLength,
            ReadOnlySpan<uint> right,
            int rightLength)
        {
            leftLength = Trim(left, leftLength);
            rightLength = Trim(right, rightLength);
            if (leftLength != rightLength)
            {
                return leftLength < rightLength ? -1 : 1;
            }

            for (int i = leftLength - 1; i >= 0; i--)
            {
                if (left[i] != right[i])
                {
                    return left[i] < right[i] ? -1 : 1;
                }
            }

            return 0;
        }

        private static int BitLength(ReadOnlySpan<uint> value, int length)
        {
            length = Trim(value, length);
            return length == 0
                ? 0
                : (length - 1) * 32 + 32 - LeadingZeroCount(value[length - 1]);
        }

        private static int LowestSetBitPosition(
            in Omni.Logical.Scalar value)
        {
            for (int limbIndex = 0;
                 limbIndex < Omni.Logical.Precision.LimbCount;
                 limbIndex++)
            {
                ulong limb = value.Raw.GetLimb(limbIndex);
                if (limb != 0UL)
                {
                    uint low = (uint)limb;
                    return limbIndex * 64 + (low != 0U
                        ? TrailingZeroCount(low)
                        : 32 + TrailingZeroCount((uint)(limb >> 32)));
                }
            }

            return -1;
        }

        private static bool IsRawBitSet(
            in Omni.Logical.Scalar value,
            int bitPosition)
        {
            if (bitPosition < 0 ||
                bitPosition >= Omni.Logical.Precision.TotalBits)
            {
                return false;
            }

            ulong limb = value.Raw.GetLimb(bitPosition / 64);
            return (limb & (1UL << (bitPosition & 63))) != 0UL;
        }

        private static int Trim(ReadOnlySpan<uint> value, int length)
        {
            int bounded = System.Math.Min(length, value.Length);
            while (bounded > 0 && value[bounded - 1] == 0U)
            {
                bounded--;
            }

            return bounded;
        }

        private static void Copy(
            ReadOnlySpan<uint> source,
            int sourceLength,
            Span<uint> destination)
        {
            int length = System.Math.Min(sourceLength, destination.Length);
            for (int i = 0; i < length; i++)
            {
                destination[i] = source[i];
            }
        }

        private static void Clear(Span<uint> value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                value[i] = 0U;
            }
        }

        private static int LeadingZeroCount(uint value)
        {
            if (value == 0U)
            {
                return 32;
            }

            int count = 0;
            if ((value & 0xffff0000U) == 0U) { count += 16; value <<= 16; }
            if ((value & 0xff000000U) == 0U) { count += 8; value <<= 8; }
            if ((value & 0xf0000000U) == 0U) { count += 4; value <<= 4; }
            if ((value & 0xc0000000U) == 0U) { count += 2; value <<= 2; }
            if ((value & 0x80000000U) == 0U) { count++; }
            return count;
        }

        private static int TrailingZeroCount(uint value)
        {
            if (value == 0U)
            {
                return 32;
            }

            int count = 0;
            if ((value & 0x0000ffffU) == 0U) { count += 16; value >>= 16; }
            if ((value & 0x000000ffU) == 0U) { count += 8; value >>= 8; }
            if ((value & 0x0000000fU) == 0U) { count += 4; value >>= 4; }
            if ((value & 0x00000003U) == 0U) { count += 2; value >>= 2; }
            if ((value & 0x00000001U) == 0U) { count++; }
            return count;
        }
        private static void ClearFraction(Span<uint> bits)
        {
            int fullWords = Omni.Logical.Scalar.FractionalBits / 32;
            int remainingBits = Omni.Logical.Scalar.FractionalBits & 31;
            for (int i = 0; i < fullWords; i++)
            {
                bits[i] = 0U;
            }

            if (remainingBits != 0)
            {
                bits[fullWords] &= uint.MaxValue << remainingBits;
            }
        }

        private static bool HasFraction(ReadOnlySpan<uint> bits)
        {
            int fullWords = Omni.Logical.Scalar.FractionalBits / 32;
            int remainingBits = Omni.Logical.Scalar.FractionalBits & 31;
            for (int i = 0; i < fullWords; i++)
            {
                if (bits[i] != 0U)
                {
                    return true;
                }
            }

            if (remainingBits == 0)
            {
                return false;
            }

            uint mask = (1U << remainingBits) - 1U;
            return (bits[fullWords] & mask) != 0U;
        }

        private static int CompareFractionToHalf(ReadOnlySpan<uint> bits)
        {
            int halfBit = Omni.Logical.Scalar.FractionalBits - 1;
            int halfWord = halfBit / 32;
            uint halfMask = 1U << (halfBit & 31);
            uint highFractionWord = bits[halfWord] &
                (halfMask | (halfMask - 1U));
            if (highFractionWord > halfMask)
            {
                return 1;
            }

            if (highFractionWord < halfMask)
            {
                return -1;
            }

            for (int i = halfWord - 1; i >= 0; i--)
            {
                if (bits[i] != 0U)
                {
                    return 1;
                }
            }

            return 0;
        }

        private static bool AddUnit(Span<uint> bits)
        {
            int word = Omni.Logical.Scalar.FractionalBits / 32;
            int bit = Omni.Logical.Scalar.FractionalBits & 31;
            ulong carry = 1UL << bit;
            for (int i = word; i < bits.Length && carry != 0UL; i++)
            {
                ulong sum = (ulong)bits[i] + carry;
                bits[i] = (uint)sum;
                carry = sum >> 32;
            }

            return carry == 0UL;
        }

        private static bool IsBitSet(ReadOnlySpan<uint> bits, int bitPosition)
        {
            return (bits[bitPosition / 32] &
                    (1U << (bitPosition & 31))) != 0U;
        }
    }
}
