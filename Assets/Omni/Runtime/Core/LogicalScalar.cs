using System;

namespace Omni.Core
{
    /// <summary>
    /// 位置・スケール用の固定小数点数（符号付き2の補数）です。
    /// 総ビット数は<see cref="LogicalPrecision.TotalBits"/>、小数部は
    /// <see cref="LogicalPrecision.FractionalBits"/>で、数値 = SignedRawInteger / 2^FractionalBits、
    /// 範囲は概ね ±2^<see cref="LogicalPrecision.IntegerBits"/> です。
    /// 構成は Project Settings > Omni で変更できます。Omniの論理Position/Scaleで使う
    /// 共通Scalar型です（Position用途の意味の分離は<see cref="LogicalPosition3"/>で行い、
    /// Scaleはこの型を直接3成分（<see cref="LogicalVector3"/>）で使います）。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly struct LogicalScalar : IEquatable<LogicalScalar>, IComparable<LogicalScalar>
    {
        /// <summary>小数部のビット数です。</summary>
        public const int FractionalBits = LogicalPrecision.FractionalBits;

        // Newton-Raphson逆数の初期近似はべき乗2の粗い推定（誤差最大で係数2）のため、
        // 二次収束下での最悪ケース（|value|がべき乗2境界のちょうど1ULP手前）でも
        // 2^-(2*FractionalBits)精度へ確実に収束させる必要がある。
        // 導出: |e_0|=1-2^-F のとき |e_0|^(2^n) < 2^-2F に必要な n は概ね F + log2(F) + 1
        //（既定の F=128 では 136）。安全マージンを見て F=128 で 160 回になるよう取る。
        private static readonly int ReciprocalIterationCount = IterationCount(160);

        // rsqrtの初期近似（べき乗2、誤差最大で係数sqrt(2)）はTryReciprocalより粗くない
        // 見積もりだが、収束率の丸め誤差蓄積を安全側に見て逆数と同じ規模の反復回数にする。
        private static readonly int ReciprocalSqrtIterationCount = IterationCount(200);

        /// <summary>この値の生の<see cref="LogicalPrecision.TotalBits"/>ビット2の補数表現です。</summary>
        public readonly LogicalIntRaw Raw;

        /// <summary>ゼロ値です。</summary>
        public static readonly LogicalScalar Zero = new LogicalScalar(LogicalIntRaw.Zero);

        /// <summary>1.0を表す値です（Raw = 2^FractionalBits）。</summary>
        public static readonly LogicalScalar One = PowerOfTwoScalar(FractionalBits);

        /// <summary>2.0を表す値です（Raw = 2^(FractionalBits+1)）。</summary>
        private static readonly LogicalScalar Two = PowerOfTwoScalar(FractionalBits + 1);

        /// <summary>0.5を表す値です（Raw = 2^(FractionalBits-1)）。</summary>
        private static readonly LogicalScalar Half = PowerOfTwoScalar(FractionalBits - 1);

        /// <summary>1.5を表す値です（Raw = 2^FractionalBits + 2^(FractionalBits-1)）。</summary>
        private static readonly LogicalScalar OneAndHalf = BuildOneAndHalf();

        /// <summary>
        /// 除算・逆数・逆平方根が使えるかどうかです。
        /// <para>
        /// Newton-Raphson反復は 2.0 と 0.5 と 1.5 を定数として必要とします。
        /// 小数部ビット数を極端に取ると（<c>FractionalBits &gt; TotalBits-3</c> で 2.0 が、
        /// <c>FractionalBits &lt; 1</c> で 0.5 が）これらが表現できず、反復が破綻します。
        /// 黙って誤った値を返さないよう、その場合は除算系のAPIをすべて失敗させます。
        /// Project Settings 側でも同じ条件を事前に警告します。
        /// </para>
        /// </summary>
        public static bool IsDivisionSupported =>
            !Two.Raw.IsZero && !Half.Raw.IsZero && !OneAndHalf.Raw.IsZero;

        /// <summary>表現可能な最大値（2^IntegerBits - 2^-FractionalBits）です。</summary>
        public static readonly LogicalScalar MaxValue = new LogicalScalar(LogicalIntRaw.MaxValue);

        /// <summary>表現可能な最小値（-2^IntegerBits）です。</summary>
        public static readonly LogicalScalar MinValue = new LogicalScalar(LogicalIntRaw.MinValue);

        /// <summary>
        /// 生の<see cref="LogicalPrecision.TotalBits"/>ビット表現から値を構築します。
        /// </summary>
        public LogicalScalar(in LogicalIntRaw raw)
        {
            Raw = raw;
        }

        /// <summary>この値が負であればtrueです。</summary>
        public bool IsNegative => Raw.IsNegative;

        /// <summary>この値がゼロであればtrueです。</summary>
        public bool IsZero => Raw.IsZero;

        /// <summary>
        /// 加算を試みます。結果が表現範囲を超える場合は失敗します。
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
        /// 減算を試みます。結果が表現範囲を超える場合は失敗します。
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
        /// 符号反転を試みます。MinValueの反転は失敗します。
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
        /// 乗算を試みます。LogicalWideIntアキュムレータで厳密な積を計算してから
        /// 最近接偶数丸めで<see cref="FractionalBits"/>ビット右シフトし、表現範囲を超える場合は失敗します。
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
        /// 逆数（1/value）を試みます。Newton-Raphson法（y_(n+1) = y_n*(2 - value*y_n)）で
        /// 除算を使わず反復収束させます。valueがゼロ、または逆数が表現範囲を超える場合は
        /// 失敗します。
        /// </summary>
        /// <param name="value">逆数を求める値。</param>
        /// <param name="result">逆数。失敗時はゼロ。</param>
        /// <returns>valueが非ゼロかつ逆数が表現可能な場合はtrue。</returns>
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
                // |MinValue|=2^IntegerBitsはLogicalScalarの正の値としては表現不可（MaxValueの
                // 1ULP超）。そのビットパターンをそのままLogicalScalarとして扱うと
                //符号が負に再解釈されてしまい、以下のNewton-Raphson反復のx*yの符号が
                // 反転して収束しない（実装時に検出したバグ）。この1点だけは解析的に
                // 既知の厳密解（逆数=-2^-IntegerBits、Raw=-2）を直接返す。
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
            // magnitude値 ≈ 2^(highestBit-F)（Rawの小数点位置がbitFであるため。F=FractionalBits）。
            // 逆数の概算 y0 = 2^(F-highestBit) をRaw表現で構築する:
            //   y0の値 = 2^(F-highestBit) なので y0.Raw = y0の値 * 2^F = 2^(2F-highestBit)。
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
        /// 除算（left / right）を<see cref="TryReciprocal"/>と<see cref="TryMultiply"/>の
        /// 合成として試みます。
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
        /// 逆平方根（1/sqrt(value)）を試みます。Newton-Raphson法
        /// （y_(n+1) = y_n*(1.5 - 0.5*value*y_n^2)）で平方根・除算を使わず反復収束させます。
        /// Quaternion正規化係数の計算に使うため、value（成分二乗和）はLogicalRotationScalarの
        /// 範囲(最大約2)を超え得る値（最大16程度）を受け取れるよう、この十分な整数部を持つ
        /// LogicalScalar側に実装します。valueがゼロまたは負の場合は失敗します。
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
        /// 平方根を試みます。sqrt(x) = x * rsqrt(x) として<see cref="TryReciprocalSqrt"/>の
        /// 結果を使います。valueがゼロまたは負の場合は失敗します（sqrt(0)=0を有効値として
        /// 扱いたい呼び出し元は、この関数を呼ぶ前にIsZeroを検査してください）。
        /// </summary>
        public static bool TrySqrt(in LogicalScalar value, out LogicalScalar result)
        {
            result = Zero;
            if (value.IsZero || value.IsNegative || !IsDivisionSupported)
            {
                return false;
            }

            if (!TryReciprocalSqrt(value, out LogicalScalar rsqrt))
            {
                return false;
            }

            return TryMultiply(value, rsqrt, out result);
        }

        /// <summary>
        /// 2の冪を掛ける（<paramref name="exponent"/>が負なら割る）ことを試みます。
        /// 固定小数点の生表現はRaw（整数）と2^FractionalBitsの積なので、2の冪を掛ける操作は
        /// Rawのビットシフトであり、Math.Powのような超越関数近似を経由しない厳密な操作です
        /// （2進指数分離の実装で使うためのビルディングブロックです）。
        /// exponentが正で表現範囲を超える場合は失敗します。exponentが負で結果が分解能
        /// （2^-FractionalBits）を下回る場合は、非正規化数と同じ方針でゼロへ丸められます。
        /// </summary>
        public static bool TryScaleByPowerOfTwo(in LogicalScalar value, int exponent, out LogicalScalar result)
        {
            result = Zero;
            if (value.IsZero)
            {
                return true;
            }

            // value.Rawをmagnitude+符号へ手動で分解してから掛け合わせると、MinValueが
            // 唯一表現できる自己反転ビットパターン（|Raw|=2^(TotalBits-1)、正のLogicalIntRawとしては
            // 表現不可）を経由する結果（ちょうどMinValueへ戻る場合）でTryRoundToScaleIntの
            // オーバーフロー検査に誤って弾かれる（実装時に検出したバグ）。value.Rawをそのまま
            // FromSignedProductへ渡せば、符号の追跡と難所（MinValueの自己反転）の両方を
            // 既存のFromSignedProduct/TryRoundToScaleInt自身の符号処理へ委ねられる。
            LogicalIntRaw shiftedRaw;
            if (exponent >= 0)
            {
                if (!LogicalBitUtility.TryBuildPositivePowerOfTwoRaw(exponent, out LogicalIntRaw powerRaw))
                {
                    return false;
                }

                LogicalWideInt product = LogicalWideInt.FromSignedProduct(value.Raw, powerRaw);
                if (!LogicalWideInt.TryRoundToScaleInt(product, 0, out shiftedRaw))
                {
                    return false;
                }
            }
            else
            {
                LogicalWideInt wide = LogicalWideInt.FromSignedProduct(value.Raw, LogicalIntRaw.One);
                if (!LogicalWideInt.TryRoundToScaleInt(wide, -exponent, out shiftedRaw))
                {
                    return false;
                }
            }

            result = new LogicalScalar(shiftedRaw);
            return true;
        }

        /// <summary>
        /// 0〜1の補間比率で線形補間を試みます。
        /// <para>
        /// <c>from+(to-from)*t</c> の順で計算します。<c>from*(1-t)+to*t</c> ではありません。
        /// 端点が1e11メートル級で差が1メートルのような場合、後者は巨大な値どうしの
        /// 引き算になって差の精度が丸めに埋もれますが、前者は先に差を取るため
        /// 差分の精度がそのまま残ります。ベイク済みサンプル間の補間は
        /// まさにその形（巨大な絶対座標＋小さな差分）なので、この順序が要件です。
        /// </para>
        /// <para>
        /// <paramref name="t"/> が0または1のときは端点をraw一致でそのまま返します
        /// （サンプル時刻ちょうどで補間誤差を混ぜないためです）。
        /// </para>
        /// </summary>
        /// <param name="from">開始値。</param>
        /// <param name="to">終了値。</param>
        /// <param name="t">補間比率(0〜1)。範囲外は失敗します。</param>
        /// <param name="result">補間結果。失敗時はゼロ。</param>
        public static bool TryLerp(
            in LogicalScalar from,
            in LogicalScalar to,
            in LogicalScalar t,
            out LogicalScalar result)
        {
            result = Zero;
            if (t < Zero || t > One)
            {
                return false;
            }

            if (t.IsZero || from == to)
            {
                result = from;
                return true;
            }

            if (t == One)
            {
                result = to;
                return true;
            }

            if (!TrySubtract(to, from, out LogicalScalar delta) ||
                !TryMultiply(delta, t, out LogicalScalar scaled) ||
                !TryAdd(from, scaled, out result))
            {
                result = Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 0〜1の補間比率で対数2空間の補間を試みます。
        /// 正の端点は拡張精度のraw整数上で幾何補間し、非正の端点を含む場合は
        /// 同じraw整数上の線形補間へフォールバックします。
        /// </summary>
        public static bool TryLerpLog2(
            in LogicalScalar from,
            in LogicalScalar to,
            in LogicalScalar t,
            out LogicalScalar result)
        {
            return Omni.Logic.LogicalFixedUnsigned.TryLerpLog2(
                from,
                to,
                t,
                out result);
        }

        /// <summary>
        /// IEEE 754単精度値からの変換を試みます。
        /// 非有限値、表現範囲外、または現在の分解能で無損失に表せない値は失敗します。
        /// </summary>
        public static bool TryFromFloat(float value, out LogicalScalar result)
        {
            result = Zero;
            if (!LogicalBitUtility.TryFromFloat(value, FractionalBits, out LogicalIntRaw raw))
            {
                return false;
            }

            result = new LogicalScalar(raw);
            return true;
        }

        /// <summary>
        /// 内部の演出計算境界で倍精度値から無損失変換します。
        /// 公開Logical演算の精度契約を変えず、割当なしの一時評価にだけ使用します。
        /// </summary>
        internal static bool TryFromDouble(double value,out LogicalScalar result)
        {
            result=Zero;
            if(!LogicalBitUtility.TryFromDouble(value,FractionalBits,out LogicalIntRaw raw))
            {
                return false;
            }

            result=new LogicalScalar(raw);
            return true;
        }

        /// <summary>
        /// 有限なIEEE 754単精度値への変換を試みます。
        /// 単精度の範囲を超える場合は失敗し、必要な丸めは最近接偶数で行います。
        /// </summary>
        public bool TryToFloat(out float result)
        {
            return LogicalBitUtility.TryToFloat(Raw, FractionalBits, out result);
        }

        /// <summary>内部の演出計算境界で最近接偶数の倍精度値へ変換します。</summary>
        internal bool TryToDouble(out double result)
        {
            return LogicalBitUtility.TryToDouble(Raw,FractionalBits,out result);
        }

        /// <summary>
        /// Raw = 2^<paramref name="rawBitPosition"/> の値を構築します。
        /// 表現できないビット位置（符号ビット以上、または負）ではゼロを返し、
        /// <see cref="IsDivisionSupported"/> がそれを検出します。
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
        /// Newton-Raphson反復の回数を小数部ビット数から決めます。
        /// <para>
        /// <paramref name="countAtDefaultFractionalBits"/> は基準点となる小数部128ビットでの
        /// 実績値で、そこから線形に伸縮させます。加えて理論下限（F + log2(F) + 余裕）を
        /// 必ず上回らせます。この基準点(128)は現在の既定<see cref="FractionalBits"/>（173）とは
        /// 一致しません——反復回数を基準点で変えないのは、収束後の1ULP振動が反復回数の偶奇で
        /// 現れうるためです（基準点(128)そのものでの結果はビット単位で従来と一致させます）。
        /// </para>
        /// </summary>
        private static int IterationCount(int countAtDefaultFractionalBits)
        {
            const int anchorFractionalBits = 128;

            int f = Math.Max(FractionalBits, 1);
            int scaled = (f * countAtDefaultFractionalBits) / anchorFractionalBits;

            int log2F = 0;
            while ((1 << (log2F + 1)) <= f)
            {
                log2F++;
            }

            int theoreticalMinimum = f + log2F + 8;
            return Math.Max(scaled, theoreticalMinimum);
        }

        private static int LowestSetBitPosition(in LogicalIntRaw raw)
        {
            for (int limbIndex = 0;
                 limbIndex < LogicalPrecision.LimbCount;
                 limbIndex++)
            {
                ulong limb = raw.GetLimb(limbIndex);
                if (limb == 0UL)
                {
                    continue;
                }

                int bitIndex = 0;
                while ((limb & 1UL) == 0UL)
                {
                    limb >>= 1;
                    bitIndex++;
                }

                return (limbIndex * 64) + bitIndex;
            }

            return 0;
        }

        private static bool IsRawBitSet(
            in LogicalIntRaw raw, int bitPosition)
        {
            int limbIndex = bitPosition / 64;
            int bitIndex = bitPosition % 64;
            return (raw.GetLimb(limbIndex) & (1UL << bitIndex)) != 0UL;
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
        public override string ToString()
        {
            return FormatInvariant(Raw, FractionalBits);
        }

        /// <summary>
        /// 固定小数点値を、現在のカルチャに依存しない完全な10進表記へ変換します。
        /// 2進小数は有限桁の10進小数になるため、末尾の不要なゼロは出力しません。
        /// </summary>
        internal static string FormatInvariant(
            in LogicalIntRaw raw,
            int fractionalBits)
        {
            return LogicalDecimal.FormatInvariant(raw, fractionalBits);
        }

        /// <summary>
        /// カルチャに依存しない固定小数点表記または科学表記から変換を試みます。
        /// 表現範囲外の値と不正な文字列は失敗し、二進分解能の中間値は最近接偶数へ丸めます。
        /// </summary>
        public static bool TryParse(string text, out LogicalScalar result)
        {
            return LogicalDecimal.TryParse(text, out result);
        }
        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(LogicalScalar left, LogicalScalar right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(LogicalScalar left, LogicalScalar right) => !left.Equals(right);

        /// <summary>左辺が小さい場合はtrueです。</summary>
        public static bool operator <(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) < 0;

        /// <summary>左辺が大きい場合はtrueです。</summary>
        public static bool operator >(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) > 0;

        /// <summary>左辺が同じか小さい場合はtrueです。</summary>
        public static bool operator <=(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) <= 0;

        /// <summary>左辺が同じか大きい場合はtrueです。</summary>
        public static bool operator >=(LogicalScalar left, LogicalScalar right) => left.CompareTo(right) >= 0;
    }
}
