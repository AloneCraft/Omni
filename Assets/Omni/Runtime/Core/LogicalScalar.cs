using System;

namespace Omni.Core
{
    /// <summary>
    /// �ʒu�E�X�P�[���p�̌Œ菬���_���i�����t��2�̕␔�j�ł��B
    /// ���r�b�g����<see cref="LogicalPrecision.TotalBits"/>�A��������
    /// <see cref="LogicalPrecision.FractionalBits"/>�ŁA���l = SignedRawInteger / 2^FractionalBits�A
    /// �͈͂͊T�� �}2^<see cref="LogicalPrecision.IntegerBits"/> �ł�
    /// �i����� 256 �r�b�g�� Q127.128 �ŁA�͈� �}1.7e38�E����\ 2^-128�j�B
    /// �\���� Project Settings > ScaleSpace �ŕύX�ł��܂��BScaleSpace�̘_��Position/Scale�Ŏg��
    /// ����Scalar�^�ł��iPosition��Scale�̈Ӗ����̂�<see cref="LogicalPosition3"/>��
    /// <see cref="LogicalFactor3"/>�ŕ������܂��j�B
    /// Silent Wraparound / Silent Clamp�͍s�킸�AOverflow���N�����鉉�Z�͂��ׂ�Try API�ł��B
    /// </summary>
    public readonly struct LogicalScalar : IEquatable<LogicalScalar>, IComparable<LogicalScalar>
    {
        /// <summary>�������̃r�b�g���ł��B</summary>
        public const int FractionalBits = LogicalPrecision.FractionalBits;

        /// <summary>2^FractionalBits�BRaw �Ǝ����l�̊��Z�W���ł��B</summary>
        private static readonly double TwoPowFractionalBits = LogicalBitUtility.PowerOfTwo(FractionalBits);

        // Newton-Raphson�t���̏����ߎ��ׂ͂���2�̑e������i�덷�ő�ŌW��2�j�̂��߁A
        // �񎟎������ł̍ň��P�[�X�i|value|���ׂ���2���E�̂��傤��1ULP��O�j�ł�
        // 2^-(2*FractionalBits)���x�֊m���Ɏ���������K�v������B
        // ���o: |e_0|=1-2^-F �̂Ƃ� |e_0|^(2^n) < 2^-2F �ɕK�v�� n �͊T�� F + log2(F) + 1
        //�i����� F=128 �ł� 136�j�B���S�}�[�W�������� F=128 �� 160 ��ɂȂ�悤���B
        private static readonly int ReciprocalIterationCount = IterationCount(160);

        // rsqrt�̏����ߎ��i�ׂ���2�A�덷�ő�ŌW��sqrt(2)�j��TryReciprocal���e���Ȃ�
        // ���ς��肾���A�������̊ۂߌ덷�~�ς����S���Ɍ��ċt���Ɠ����K�͂̔����񐔂ɂ���B
        private static readonly int ReciprocalSqrtIterationCount = IterationCount(200);

        /// <summary>���̒l�̐���<see cref="LogicalPrecision.TotalBits"/>�r�b�g2�̕␔�\���ł��B</summary>
        public readonly LogicalIntRaw Raw;

        /// <summary>�[���l�ł��B</summary>
        public static readonly LogicalScalar Zero = new LogicalScalar(LogicalIntRaw.Zero);

        /// <summary>1.0��\���l�ł��iRaw = 2^FractionalBits�j�B</summary>
        public static readonly LogicalScalar One = PowerOfTwoScalar(FractionalBits);

        /// <summary>2.0��\���l�ł��iRaw = 2^(FractionalBits+1)�j�B</summary>
        private static readonly LogicalScalar Two = PowerOfTwoScalar(FractionalBits + 1);

        /// <summary>0.5��\���l�ł��iRaw = 2^(FractionalBits-1)�j�B</summary>
        private static readonly LogicalScalar Half = PowerOfTwoScalar(FractionalBits - 1);

        /// <summary>1.5��\���l�ł��iRaw = 2^FractionalBits + 2^(FractionalBits-1)�j�B</summary>
        private static readonly LogicalScalar OneAndHalf = BuildOneAndHalf();

        /// <summary>
        /// ���Z�E�t���E�t���������g���邩�ǂ����ł��B
        /// <para>
        /// Newton-Raphson������ 2.0 �� 0.5 �� 1.5 ��萔�Ƃ��ĕK�v�Ƃ��܂��B
        /// �������r�b�g�����ɒ[�Ɏ��Ɓi<c>FractionalBits &gt; TotalBits-3</c> �� 2.0 ���A
        /// <c>FractionalBits &lt; 1</c> �� 0.5 ���j����炪�\���ł����A�������j�]���܂��B
        /// �ق��Č�����l��Ԃ��Ȃ��悤�A���̏ꍇ�͏��Z�n��API�����ׂĎ��s�����܂��B
        /// Project Settings ���ł��������������O�Ɍx�����܂��B
        /// </para>
        /// </summary>
        public static bool IsDivisionSupported =>
            !Two.Raw.IsZero && !Half.Raw.IsZero && !OneAndHalf.Raw.IsZero;

        /// <summary>�\���\�ȍő�l�i2^IntegerBits - 2^-FractionalBits�j�ł��B</summary>
        public static readonly LogicalScalar MaxValue = new LogicalScalar(LogicalIntRaw.MaxValue);

        /// <summary>�\���\�ȍŏ��l�i-2^IntegerBits�j�ł��B</summary>
        public static readonly LogicalScalar MinValue = new LogicalScalar(LogicalIntRaw.MinValue);

        /// <summary>
        /// ����<see cref="LogicalPrecision.TotalBits"/>�r�b�g�\������l���\�z���܂��B
        /// </summary>
        public LogicalScalar(in LogicalIntRaw raw)
        {
            Raw = raw;
        }

        /// <summary>���̒l�����ł����true�ł��B</summary>
        public bool IsNegative => Raw.IsNegative;

        /// <summary>���̒l���[���ł����true�ł��B</summary>
        public bool IsZero => Raw.IsZero;

        /// <summary>
        /// ���Z�����݂܂��B���ʂ��\���͈͂𒴂���ꍇ�͎��s���܂��B
        /// </summary>
        public static bool TryAdd(in LogicalScalar left, in LogicalScalar right, out LogicalScalar result)
        {
            if (!LogicalIntRaw.TryAdd(left.Raw, right.Raw, out LogicalIntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new LogicalScalar(raw);
            return true;
        }

        /// <summary>
        /// ���Z�����݂܂��B���ʂ��\���͈͂𒴂���ꍇ�͎��s���܂��B
        /// </summary>
        public static bool TrySubtract(in LogicalScalar left, in LogicalScalar right, out LogicalScalar result)
        {
            if (!LogicalIntRaw.TrySubtract(left.Raw, right.Raw, out LogicalIntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new LogicalScalar(raw);
            return true;
        }

        /// <summary>
        /// �������]�����݂܂��BMinValue�̔��]�͎��s���܂��B
        /// </summary>
        public static bool TryNegate(in LogicalScalar value, out LogicalScalar result)
        {
            if (!LogicalIntRaw.TryNegate(value.Raw, out LogicalIntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new LogicalScalar(raw);
            return true;
        }

        /// <summary>
        /// ��Z�����݂܂��BLogicalWideInt�A�L�������[�^�Ō����Ȑς��v�Z���Ă���
        /// �ŋߐڋ����ۂ߂�128�r�b�g�E�V�t�g���A�\���͈͂𒴂���ꍇ�͎��s���܂��B
        /// </summary>
        public static bool TryMultiply(in LogicalScalar left, in LogicalScalar right, out LogicalScalar result)
        {
            LogicalWideInt product = LogicalWideInt.FromSignedProduct(left.Raw, right.Raw);
            if (!LogicalWideInt.TryRoundToScaleInt(product, FractionalBits, out LogicalIntRaw rounded))
            {
                result = Zero;
                return false;
            }

            result = new LogicalScalar(rounded);
            return true;
        }

        /// <summary>
        /// �t���i1/value�j�����݂܂��BNewton-Raphson�@�iy_(n+1) = y_n*(2 - value*y_n)�j��
        /// ���Z���g�킸�������������܂��Bvalue���[���A�܂��͋t�����\���͈͂𒴂���ꍇ��
        /// ���s���܂��B
        /// </summary>
        /// <param name="value">�t�������߂�l�B</param>
        /// <param name="result">�t���B���s���̓[���B</param>
        /// <returns>value����[�����t�����\���\�ȏꍇ��true�B</returns>
        public static bool TryReciprocal(in LogicalScalar value, out LogicalScalar result)
        {
            result = Zero;
            if (value.IsZero || !IsDivisionSupported)
            {
                return false;
            }

            bool negative = value.IsNegative;
            if (value.Raw.Equals(LogicalIntRaw.MinValue))
            {
                // |MinValue|=2^IntegerBits��LogicalScalar�̐��̒l�Ƃ��Ă͕\���s�iMaxValue��
                // 1ULP���j�B���̃r�b�g�p�^�[�������̂܂�LogicalScalar�Ƃ��Ĉ�����
                //���������ɍĉ��߂���Ă��܂��A�ȉ���Newton-Raphson������x*y�̕�����
                // ���]���Ď������Ȃ��i�������Ɍ��o�����o�O�j�B����1�_�����͉�͓I��
                // ���m�̌������i�t��=-2^-IntegerBits�ARaw=-2�j�𒼐ڕԂ��B
                if (!LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(1, out LogicalIntRaw rawTwo) ||
                    !LogicalIntRaw.TryNegate(rawTwo, out LogicalIntRaw minValueReciprocalRaw))
                {
                    return false;
                }

                result = new LogicalScalar(minValueReciprocalRaw);
                return true;
            }

            LogicalIntRaw magnitudeRaw;
            if (negative)
            {
                LogicalIntRaw.TryNegate(value.Raw, out magnitudeRaw);
            }
            else
            {
                magnitudeRaw = value.Raw;
            }

            int highestBit = LogicalBitUtility.HighestSetBitPosition(magnitudeRaw);
            // magnitude�l ? 2^(highestBit-F)�iRaw�̏����_�ʒu��bitF�ł��邽�߁BF=FractionalBits�j�B
            // �t���̊T�Z y0 = 2^(F-highestBit) ��Raw�\���ō\�z����:
            //   y0�̒l = 2^(F-highestBit) �Ȃ̂� y0.Raw = y0�̒l * 2^F = 2^(2F-highestBit)�B
            int y0BitPosition = (2 * FractionalBits) - highestBit;
            if (!LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(y0BitPosition, out LogicalIntRaw y0Raw))
            {
                return false;
            }

            LogicalScalar magnitudeScalar = new LogicalScalar(magnitudeRaw);
            LogicalScalar y = new LogicalScalar(y0Raw);

            for (int i = 0; i < ReciprocalIterationCount; i++)
            {
                if (!TryMultiply(magnitudeScalar, y, out LogicalScalar xy))
                {
                    return false;
                }

                if (!TrySubtract(Two, xy, out LogicalScalar twoMinusXy))
                {
                    return false;
                }

                if (!TryMultiply(y, twoMinusXy, out LogicalScalar nextY))
                {
                    return false;
                }

                y = nextY;
            }

            if (negative)
            {
                return TryNegate(y, out result);
            }

            result = y;
            return true;
        }

        /// <summary>
        /// ���Z�ileft / right�j��<see cref="TryReciprocal"/>��<see cref="TryMultiply"/>��
        /// �����Ƃ��Ď��݂܂��B
        /// </summary>
        public static bool TryDivide(in LogicalScalar left, in LogicalScalar right, out LogicalScalar result)
        {
            result = Zero;
            if (!TryReciprocal(right, out LogicalScalar reciprocal))
            {
                return false;
            }

            return TryMultiply(left, reciprocal, out result);
        }

        /// <summary>
        /// �t�������i1/sqrt(value)�j�����݂܂��BNewton-Raphson�@
        /// �iy_(n+1) = y_n*(1.5 - 0.5*value*y_n^2)�j�ŕ������E���Z���g�킸�������������܂��B
        /// Quaternion���K���W���̌v�Z�Ɏg�����߁Avalue�i�������a�j��LogicalRotationScalar��
        /// �͈�(�ő��2)�𒴂�����l�i�ő�16���x�j���󂯎���悤�A���̏\���Ȑ�����������
        /// LogicalScalar���Ɏ������܂��Bvalue���[���܂��͕��̏ꍇ�͎��s���܂��B
        /// </summary>
        public static bool TryReciprocalSqrt(in LogicalScalar value, out LogicalScalar result)
        {
            result = Zero;
            if (value.IsZero || value.IsNegative || !IsDivisionSupported)
            {
                return false;
            }

            int highestBit = LogicalBitUtility.HighestSetBitPosition(value.Raw);
            int k = LogicalBitUtility.FloorDivideByTwo(FractionalBits - highestBit);
            int y0BitPosition = k + FractionalBits;
            if (!LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(y0BitPosition, out LogicalIntRaw y0Raw))
            {
                return false;
            }

            LogicalScalar y = new LogicalScalar(y0Raw);

            for (int i = 0; i < ReciprocalSqrtIterationCount; i++)
            {
                if (!TryMultiply(y, y, out LogicalScalar ySquared))
                {
                    return false;
                }

                if (!TryMultiply(value, ySquared, out LogicalScalar valueYSquared))
                {
                    return false;
                }

                if (!TryMultiply(Half, valueYSquared, out LogicalScalar halfValueYSquared))
                {
                    return false;
                }

                if (!TrySubtract(OneAndHalf, halfValueYSquared, out LogicalScalar factor))
                {
                    return false;
                }

                if (!TryMultiply(y, factor, out LogicalScalar nextY))
                {
                    return false;
                }

                y = nextY;
            }

            result = y;
            return true;
        }

        /// <summary>
        /// double����̕ϊ������݂܂��BNaN/Infinity�A�܂��͕\���͈͊O�̒l�͎��s���܂��B
        /// �񐳋K�����i|value| &lt; 2^-1074�j��LogicalScalar�̕���\(2^-128)���
        /// �͂邩�ɏ��������߃[���֊ۂ߂��܂��B
        /// </summary>
        public static bool TryFromDouble(double value, out LogicalScalar result)
        {
            result = Zero;
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return false;
            }

            if (value == 0.0)
            {
                return true;
            }

            bool negative = value < 0.0;
            double magnitude = Math.Abs(value);

            long bits = BitConverter.DoubleToInt64Bits(magnitude);
            int biasedExponent = (int)((bits >> 52) & 0x7FFL);
            long mantissaBits = bits & 0xFFFFFFFFFFFFFL;

            if (biasedExponent == 0)
            {
                // �񐳋K������LogicalScalar�̕���\���y���ɏ��������߃[���֊ۂ߂�B
                result = Zero;
                return true;
            }

            ulong significand = 0x10000000000000UL | (ulong)mantissaBits; // 53�r�b�g�i�Öق̐擪1���݁j
            int unbiasedExponent = biasedExponent - 1023;

            // value = significand * 2^(unbiasedExponent-52)
            // raw   = value * 2^128 = significand * 2^(unbiasedExponent-52+128)
            int shift = unbiasedExponent - 52 + FractionalBits;

            if (!TryShiftSignificandToRaw(significand, shift, out LogicalIntRaw magnitudeRaw))
            {
                return false;
            }

            if (negative)
            {
                if (magnitudeRaw.Equals(LogicalIntRaw.MinValue))
                {
                    result = new LogicalScalar(LogicalIntRaw.MinValue);
                    return true;
                }

                if (!LogicalIntRaw.TryNegate(magnitudeRaw, out LogicalIntRaw negatedRaw))
                {
                    return false;
                }

                result = new LogicalScalar(negatedRaw);
            }
            else
            {
                if (magnitudeRaw.IsNegative)
                {
                    return false;
                }

                result = new LogicalScalar(magnitudeRaw);
            }

            return true;
        }

        /// <summary>
        /// double�֕ϊ����܂��B����l�ł͉��ʌ����ۂ߂��܂��B32�r�b�g����������
        /// �������邱�ƂŁAulong����double�ւ̒��ڃL���X�g�ɂ�鐸�x����������܂�
        /// �iulong��64�r�b�g�S���double��53�r�b�g�����ֈ�x�ɍڂ����Ȃ����߁j�B
        /// </summary>
        public double ToDouble()
        {
            bool negative = Raw.IsNegative;
            LogicalIntRaw magnitude;
            if (Raw.Equals(LogicalIntRaw.MinValue))
            {
                magnitude = LogicalIntRaw.MinValue; // ���Ȕ��]�̐����ɂ���Βl2^255�����̃r�b�g�p�^�[�����̂���
            }
            else if (negative)
            {
                LogicalIntRaw.TryNegate(Raw, out magnitude);
            }
            else
            {
                magnitude = Raw;
            }

            double magnitudeAsDouble = LogicalBitUtility.MagnitudeToDouble(magnitude);

            double scaled = magnitudeAsDouble / TwoPowFractionalBits;
            return negative ? -scaled : scaled;
        }

        /// <summary>
        /// Raw = 2^<paramref name="rawBitPosition"/> �̒l���\�z���܂��B
        /// �\���ł��Ȃ��r�b�g�ʒu�i�����r�b�g�ȏ�A�܂��͕��j�ł̓[����Ԃ��A
        /// <see cref="IsDivisionSupported"/> ����������o���܂��B
        /// </summary>
        private static LogicalScalar PowerOfTwoScalar(int rawBitPosition)
        {
            return LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(rawBitPosition, out LogicalIntRaw raw)
                ? new LogicalScalar(raw)
                : Zero;
        }

        private static LogicalScalar BuildOneAndHalf()
        {
            LogicalScalar one = PowerOfTwoScalar(FractionalBits);
            LogicalScalar half = PowerOfTwoScalar(FractionalBits - 1);
            if (one.IsZero || half.IsZero || !TryAdd(one, half, out LogicalScalar sum))
            {
                return Zero;
            }

            return sum;
        }

        /// <summary>
        /// Newton-Raphson�����̉񐔂��������r�b�g�����猈�߂܂��B
        /// <para>
        /// <paramref name="countAtDefaultFractionalBits"/> �͊���̏�����128�r�b�g�ł̎��ђl�ŁA
        /// ����������`�ɐL�k�����܂��B�����ė��_�����iF + log2(F) + �]�T�j��K�����点�܂��B
        /// �����񐔂�����ݒ�ŕς��Ȃ��̂́A�������1ULP�U���������񐔂̋���
        /// ���ꂤ�邽�߂ł��i����ݒ�ł̌��ʂ̓r�b�g�P�ʂŏ]���ƈ�v�����܂��j�B
        /// </para>
        /// </summary>
        private static int IterationCount(int countAtDefaultFractionalBits)
        {
            const int defaultFractionalBits = 128;

            int f = Math.Max(FractionalBits, 1);
            int scaled = (f * countAtDefaultFractionalBits) / defaultFractionalBits;

            int log2F = 0;
            while ((1 << (log2F + 1)) <= f)
            {
                log2F++;
            }

            int theoreticalMinimum = f + log2F + 8;
            return Math.Max(scaled, theoreticalMinimum);
        }

        private static bool TryShiftSignificandToRaw(ulong significand, int shift, out LogicalIntRaw result)
        {
            if (shift >= 0)
            {
                return LogicalBitUtility.TryPlaceLeftShifted(significand, shift, out result);
            }

            return LogicalBitUtility.TryShiftRightRoundToNearestEven(significand, -shift, out result);
        }

        /// <inheritdoc/>
        public int CompareTo(LogicalScalar other) => Raw.CompareTo(other.Raw);

        /// <inheritdoc/>
        public bool Equals(LogicalScalar other) => Raw.Equals(other.Raw);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogicalScalar other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => Raw.GetHashCode();

        /// <inheritdoc/>
        public override string ToString() => ToDouble().ToString("G17");

        /// <summary>
        /// 任意精度の10進文字列へ厳密に変換します（doubleを経由しません）。
        /// 2進小数は必ず有限桁の10進小数になるため、最大でも<see cref="FractionalBits"/>桁で
        /// 完全に表現できます（それ以上の桁は末尾ゼロなので出力しません）。
        /// Inspector等でこのプロジェクト設定のフル精度を編集・確認するために使います。
        /// </summary>
        public string ToExactString()
        {
            bool negative = Raw.IsNegative;
            System.Numerics.BigInteger magnitude = System.Numerics.BigInteger.Abs(RawToBigInteger(Raw));

            System.Numerics.BigInteger scale = System.Numerics.BigInteger.One << FractionalBits;
            System.Numerics.BigInteger integerPart = magnitude / scale;
            System.Numerics.BigInteger remainder = magnitude - (integerPart * scale);

            var fractionalDigits = new System.Text.StringBuilder();
            while (remainder != System.Numerics.BigInteger.Zero)
            {
                remainder *= 10;
                System.Numerics.BigInteger digit = remainder / scale;
                fractionalDigits.Append((char)('0' + (int)digit));
                remainder -= digit * scale;
            }

            string sign = negative && (integerPart != System.Numerics.BigInteger.Zero || fractionalDigits.Length > 0)
                ? "-"
                : string.Empty;

            return fractionalDigits.Length > 0
                ? $"{sign}{integerPart}.{fractionalDigits}"
                : $"{sign}{integerPart}";
        }

        /// <summary>
        /// 任意精度の10進文字列から厳密に変換を試みます（doubleを経由しません）。
        /// 整数部・小数部を合わせた桁数がこのプロジェクト設定の表現範囲・分解能を
        /// 超える場合は失敗し、直前の値を保持します（このAPI全体の失敗方針に合わせています）。
        /// </summary>
        /// <param name="text">"-123.456" のような10進文字列。</param>
        /// <param name="result">変換結果。失敗時はZero。</param>
        /// <returns>変換に成功した場合はtrue。</returns>
        public static bool TryParseExact(string text, out LogicalScalar result)
        {
            result = Zero;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            text = text.Trim();

            bool negative = false;
            int start = 0;
            if (text[0] == '+' || text[0] == '-')
            {
                negative = text[0] == '-';
                start = 1;
            }

            int dot = text.IndexOf('.', start);
            string integerDigits = dot >= 0 ? text[start..dot] : text[start..];
            string fractionalDigits = dot >= 0 ? text[(dot + 1)..] : string.Empty;

            if (integerDigits.Length == 0 && fractionalDigits.Length == 0)
            {
                return false;
            }

            if (!IsAllDigits(integerDigits) || !IsAllDigits(fractionalDigits))
            {
                return false;
            }

            string combinedDigits = (integerDigits.Length > 0 ? integerDigits : "0") + fractionalDigits;
            if (!System.Numerics.BigInteger.TryParse(
                    combinedDigits,
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out System.Numerics.BigInteger combinedValue))
            {
                return false;
            }

            System.Numerics.BigInteger numerator = combinedValue << FractionalBits;
            System.Numerics.BigInteger denominator = System.Numerics.BigInteger.Pow(10, fractionalDigits.Length);

            System.Numerics.BigInteger quotient = System.Numerics.BigInteger.DivRem(
                numerator, denominator, out System.Numerics.BigInteger twiceRemainder);
            twiceRemainder *= 2;
            if (twiceRemainder >= denominator)
            {
                quotient += 1;
            }

            if (negative)
            {
                quotient = -quotient;
            }

            if (!TryBigIntegerToRaw(quotient, out LogicalIntRaw raw))
            {
                return false;
            }

            result = new LogicalScalar(raw);
            return true;
        }

        private static bool IsAllDigits(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// <see cref="LogicalIntRaw"/>（<see cref="LogicalPrecision.LimbCount"/>個のulong limb、
        /// リトルエンディアン・2の補数）を、同じビットパターンの<see cref="System.Numerics.BigInteger"/>へ
        /// 変換します。
        /// </summary>
        private static System.Numerics.BigInteger RawToBigInteger(in LogicalIntRaw raw)
        {
            ulong[] limbs = raw.ToLimbArray();
            var bytes = new byte[limbs.Length * 8];
            for (int i = 0; i < limbs.Length; i++)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(
                    bytes.AsSpan(i * 8, 8), limbs[i]);
            }

            return new System.Numerics.BigInteger(bytes, isUnsigned: false, isBigEndian: false);
        }

        /// <summary>
        /// <see cref="System.Numerics.BigInteger"/>を<see cref="LogicalIntRaw"/>のビット幅
        /// （<see cref="LogicalPrecision.TotalBits"/>）へ収めます。収まらない場合は失敗します。
        /// </summary>
        private static bool TryBigIntegerToRaw(System.Numerics.BigInteger value, out LogicalIntRaw raw)
        {
            raw = LogicalIntRaw.Zero;

            int limbCount = LogicalPrecision.LimbCount;
            int byteCount = limbCount * 8;

            byte[] source = value.ToByteArray(); // 可変長・リトルエンディアン・2の補数
            if (source.Length > byteCount)
            {
                // 上位バイトがすべて符号拡張分（0x00 または 0xFF）だけなら実質収まっている。
                byte signFill = (byte)(value.Sign < 0 ? 0xFF : 0x00);
                for (int i = byteCount; i < source.Length; i++)
                {
                    if (source[i] != signFill)
                    {
                        return false;
                    }
                }
            }

            var bytes = new byte[byteCount];
            byte fill = (byte)(value.Sign < 0 ? 0xFF : 0x00);
            for (int i = 0; i < byteCount; i++)
            {
                bytes[i] = i < source.Length ? source[i] : fill;
            }

            var limbs = new ulong[limbCount];
            for (int i = 0; i < limbCount; i++)
            {
                limbs[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(
                    bytes.AsSpan(i * 8, 8));
            }

            raw = LogicalIntRaw.FromLimbArray(limbs);
            return true;
        }

        /// <summary>2�̒l���������ꍇ��true�ł��B</summary>
        public static bool operator ==(LogicalScalar left, LogicalScalar right) => left.Equals(right);

        /// <summary>2�̒l���قȂ�ꍇ��true�ł��B</summary>
        public static bool operator !=(LogicalScalar left, LogicalScalar right) => !left.Equals(right);

        /// <summary>���ӂ��������ꍇ��true�ł��B</summary>
        public static bool operator <(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) < 0;

        /// <summary>���ӂ��傫���ꍇ��true�ł��B</summary>
        public static bool operator >(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) > 0;

        /// <summary>���ӂ��������������ꍇ��true�ł��B</summary>
        public static bool operator <=(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) <= 0;

        /// <summary>���ӂ��������傫���ꍇ��true�ł��B</summary>
        public static bool operator >=(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) >= 0;
    }
}
