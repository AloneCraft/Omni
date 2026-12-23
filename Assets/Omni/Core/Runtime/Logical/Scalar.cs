using System;

namespace Omni.Logical
{
    /// <summary>
    /// 位置・スケール用の固定小数点数（符号付き2の補数）です。
    /// 総ビット数は<see cref="Omni.Logical.Precision.TotalBits"/>、小数部は
    /// <see cref="Omni.Logical.Precision.FractionalBits"/>で、数値 = SignedRawInteger / 2^FractionalBits、
    /// 範囲は概ね ±2^<see cref="Omni.Logical.Precision.IntegerBits"/> です。
    /// 構成はQ95.96（192ビット）へ固定されています。Omniの論理Position/Scaleで使う
    /// 共通Scalar型です（Position用途の意味の分離は<see cref="Omni.Logical.Position3"/>で行い、
    /// Scaleはこの型を直接3成分（<see cref="Omni.Logical.Vector3"/>）で使います）。
    /// Silent Wraparound / Silent Clampは行わず、Overflowが起き得る演算はすべてTry APIです。
    /// </summary>
    public readonly struct Scalar : IEquatable<Omni.Logical.Scalar>, IComparable<Omni.Logical.Scalar>
    {
        /// <summary>小数部のビット数です。</summary>
        public const int FractionalBits = Omni.Logical.Precision.FractionalBits;

        // Newton-Raphson逆数の初期近似はべき乗2の粗い推定（誤差最大で係数2）のため、
        // 二次収束下での最悪ケース（|value|がべき乗2境界のちょうど1ULP手前）でも
        // 2^-(2*FractionalBits)精度へ確実に収束させる必要がある。
        // 導出: |e_0|=1-2^-F のとき |e_0|^(2^n) < 2^-2F に必要な n は概ね F + log2(F) + 1
        //（既定の F=128 では 136）。安全マージンを見て F=128 で 160 回になるよう取る。
        private static readonly int ReciprocalIterationCount = IterationCount(160);

        // rsqrtの初期近似（べき乗2、誤差最大で係数sqrt(2)）はTryReciprocalより粗くない
        // 見積もりだが、収束率の丸め誤差蓄積を安全側に見て逆数と同じ規模の反復回数にする。
        private static readonly int ReciprocalSqrtIterationCount = IterationCount(200);

        /// <summary>この値の生の<see cref="Omni.Logical.Precision.TotalBits"/>ビット2の補数表現です。</summary>
        public readonly Omni.Logical.IntRaw Raw;

        /// <summary>ゼロ値です。</summary>
        public static readonly Omni.Logical.Scalar Zero = new Omni.Logical.Scalar(Omni.Logical.IntRaw.Zero);

        /// <summary>1.0を表す値です（Raw = 2^FractionalBits）。</summary>
        public static readonly Omni.Logical.Scalar One = PowerOfTwoScalar(FractionalBits);

        /// <summary>2.0を表す値です（Raw = 2^(FractionalBits+1)）。</summary>
        private static readonly Omni.Logical.Scalar Two = PowerOfTwoScalar(FractionalBits + 1);

        /// <summary>0.5を表す値です（Raw = 2^(FractionalBits-1)）。</summary>
        private static readonly Omni.Logical.Scalar Half = PowerOfTwoScalar(FractionalBits - 1);

        /// <summary>1.5を表す値です（Raw = 2^FractionalBits + 2^(FractionalBits-1)）。</summary>
        private static readonly Omni.Logical.Scalar OneAndHalf = BuildOneAndHalf();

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
        public static readonly Omni.Logical.Scalar MaxValue = new Omni.Logical.Scalar(Omni.Logical.IntRaw.MaxValue);

        /// <summary>表現可能な最小値（-2^IntegerBits）です。</summary>
        public static readonly Omni.Logical.Scalar MinValue = new Omni.Logical.Scalar(Omni.Logical.IntRaw.MinValue);

        /// <summary>
        /// 生の<see cref="Omni.Logical.Precision.TotalBits"/>ビット表現から値を構築します。
        /// </summary>
        public Scalar(in Omni.Logical.IntRaw raw)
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
        public static bool TryAdd(in Omni.Logical.Scalar left, in Omni.Logical.Scalar right, out Omni.Logical.Scalar result)
        {
            if (!Omni.Logical.IntRaw.TryAdd(left.Raw, right.Raw, out Omni.Logical.IntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        /// <summary>
        /// 減算を試みます。結果が表現範囲を超える場合は失敗します。
        /// </summary>
        public static bool TrySubtract(in Omni.Logical.Scalar left, in Omni.Logical.Scalar right, out Omni.Logical.Scalar result)
        {
            if (!Omni.Logical.IntRaw.TrySubtract(left.Raw, right.Raw, out Omni.Logical.IntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        /// <summary>
        /// 符号反転を試みます。MinValueの反転は失敗します。
        /// </summary>
        public static bool TryNegate(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            if (!Omni.Logical.IntRaw.TryNegate(value.Raw, out Omni.Logical.IntRaw raw))
            {
                result = Zero;
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        /// <summary>
        /// 乗算を試みます。LogicalWideIntアキュムレータで厳密な積を計算してから
        /// 最近接偶数丸めで<see cref="FractionalBits"/>ビット右シフトし、表現範囲を超える場合は失敗します。
        /// </summary>
        public static bool TryMultiply(in Omni.Logical.Scalar left, in Omni.Logical.Scalar right, out Omni.Logical.Scalar result)
        {
            Omni.Logical.WideInt product = Omni.Logical.WideInt.FromSignedProduct(left.Raw, right.Raw);
            if (!Omni.Logical.WideInt.TryRoundToScaleInt(product, FractionalBits, out Omni.Logical.IntRaw rounded))
            {
                result = Zero;
                return false;
            }

            result = new Omni.Logical.Scalar(rounded);
            return true;
        }

        /// <summary>
        /// 逆数（1/value）を固定長整数除算で求め、最後に最近接偶数丸めします。
        /// 最小単位の半分未満の結果はゼロになり、ゼロ除算・表現範囲外では失敗します。
        /// </summary>
        /// <param name="value">逆数を求める値。</param>
        /// <param name="result">逆数。失敗時はゼロ。</param>
        /// <returns>valueが非ゼロかつ逆数が表現可能な場合はtrue。</returns>
        public static bool TryReciprocal(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            return FixedUnsigned.TryDivideRounded(One, value, out result);
        }

        /// <summary>
        /// 除算（left / right）を固定長整数カーネルで求めます。
        /// 逆数を経由せず、商を一度だけ最近接偶数丸めします。
        /// </summary>
        public static bool TryDivide(in Omni.Logical.Scalar left, in Omni.Logical.Scalar right, out Omni.Logical.Scalar result)
        {
            return FixedUnsigned.TryDivideRounded(left, right, out result);
        }

        /// <summary>
        /// 逆平方根（1/sqrt(value)）を試みます。Newton-Raphson法
        /// （y_(n+1) = y_n*(1.5 - 0.5*value*y_n^2)）で平方根・除算を使わず反復収束させます。
        /// Quaternion正規化係数の計算に使うため、value（成分二乗和）はRotationScalarの
        /// 範囲(最大約2)を超え得る値を受け取れるよう、この十分な整数部を持つ
        /// Scalar側に実装します（Quaternion正規化が渡す二乗和は8.0未満です）。
        /// <para>
        /// valueがゼロ、負、またはちょうど1量子（2^-FractionalBits）の場合は失敗します。
        /// 1量子の結果（2^48）は表現できますが、反復の初期値の二乗（2^96）がScalarの範囲（2^95未満）を超えるためです。
        /// それ以外の正の値は、サンプルと特別値（2量子、最大値、2の冪とその前後など）で成功を確かめています。
        /// </para>
        /// <para>
        /// 結果の誤差（厳密な1/sqrt(value)との差、単位は1量子 = 2^-FractionalBits）は、
        /// 4*max(1, 1/sqrt(value)) + 0.5*sqrt(value) 量子以内です。
        /// valueが小さい（結果が大きい）ほど第1項、valueが大きいほど第2項（途中のy^2の分解能が粗くなるため）が効きます。
        /// サンプルでの実測の最大は、この上限のおよそ6割です。valueが2^8を超えると誤差は急に増え、2^94付近では結果の相対誤差が約1割に達します。
        /// 二乗和が8.0未満の範囲では、valueが大きい側でも上限は数量子です。
        /// </para>
        /// </summary>
        public static bool TryReciprocalSqrt(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            result = Zero;
            if (input.IsZero || input.IsNegative || !IsDivisionSupported)
            {
                return false;
            }

            int highestBit = Omni.Logical.BitUtility.HighestSetBitPosition(input.Raw);
            int k = Omni.Logical.BitUtility.FloorDivideByTwo(FractionalBits - highestBit);
            int y0BitPosition = k + FractionalBits;
            if (!Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(y0BitPosition, out Omni.Logical.IntRaw y0Raw))
            {
                return false;
            }

            Omni.Logical.Scalar y = new Omni.Logical.Scalar(y0Raw);
            Omni.Logical.Scalar previousY = y;

            // 結果は固定回数（ReciprocalSqrtIterationCount回）の反復とビット単位で一致させる
            // （保存済みの姿勢を変えないため）。1回の更新 y_(i+1)=f(y_i) はinputとy_iだけで決まり、
            // iには依存しないので、y_(i+1)==y_i なら以後は不変、y_(i+1)==y_(i-1) なら2周期で、
            // 最終値は残り回数の偶奇で決まる。周期に入った後の反復は成功済みの計算の繰り返しなので
            // 失敗もしない。それ以外（収束前・3周期以上）は最後まで回す。
            for (int i = 0; i < ReciprocalSqrtIterationCount; i++)
            {
                if (!TryMultiply(y, y, out Omni.Logical.Scalar ySquared))
                {
                    return false;
                }

                if (!TryMultiply(input, ySquared, out Omni.Logical.Scalar valueYSquared))
                {
                    return false;
                }

                if (!TryMultiply(Half, valueYSquared, out Omni.Logical.Scalar halfValueYSquared))
                {
                    return false;
                }

                if (!TrySubtract(OneAndHalf, halfValueYSquared, out Omni.Logical.Scalar factor))
                {
                    return false;
                }

                if (!TryMultiply(y, factor, out Omni.Logical.Scalar nextY))
                {
                    return false;
                }

                if (nextY == y)
                {
                    result = y;
                    return true;
                }

                if (nextY == previousY)
                {
                    int remainingIterations = ReciprocalSqrtIterationCount - (i + 1);
                    result = (remainingIterations % 2) == 0 ? nextY : y;
                    return true;
                }

                previousY = y;
                y = nextY;
            }

            result = y;
            return true;
        }

        /// <summary>
        /// 平方根を固定長整数カーネルで求めます。valueがゼロまたは負の場合は失敗します（sqrt(0)=0を有効値として
        /// 扱いたい呼び出し元は、この関数を呼ぶ前にIsZeroを検査してください）。
        /// </summary>
        public static bool TrySqrt(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            Omni.Logical.Scalar input = value;
            result = Zero;
            if (input.IsZero || input.IsNegative || !IsDivisionSupported)
            {
                return false;
            }

            return FixedUnsigned.TrySqrt(input, out result);
        }

        /// <summary>
        /// 2の冪を掛ける（<paramref name="exponent"/>が負なら割る）ことを試みます。
        /// 固定小数点の生表現はRaw（整数）と2^FractionalBitsの積なので、2の冪を掛ける操作は
        /// Rawのビットシフトであり、Math.Powのような超越関数近似を経由しません
        /// （2進指数分離の実装で使うためのビルディングブロックです）。
        /// <para>
        /// 結果は厳密値 value*2^exponent の最近接偶数丸めです。exponentが0以上なら桁が増えるだけで丸めは起きません。
        /// exponentが負で分解能（1量子 = 2^-FractionalBits）に満たない端数が出るときは、最近接偶数へ丸めます。
        /// 結果が半量子以下ならゼロ（ちょうど半量子は偶数側のゼロ）、半量子を超えて1.5量子未満なら1量子です。
        /// ゼロへの切り捨てではありません。
        /// </para>
        /// <para>
        /// valueがゼロなら、exponentに関わらず（<see cref="int.MinValue"/> でも）成功してゼロを返します。
        /// それ以外では、次の場合に失敗します（resultはゼロ）。
        /// </para>
        /// <list type="bullet">
        /// <item><description>
        /// exponentが <see cref="int.MinValue"/> のとき。内部で -exponent を int で取るため符号が反転せず、
        /// 結果がゼロになるはずの入力でも失敗します。
        /// </description></item>
        /// <item><description>
        /// exponentが0以上で、結果が表現範囲を超えるとき。
        /// </description></item>
        /// <item><description>
        /// exponentが <c>TotalBits - 1</c>（191）以上のとき。2^exponent を正のRawとして作れないため、結果が表現できても失敗します。
        /// 該当するのは value = -1量子（Raw = -1）かつ exponent = 191 の、結果がちょうど <see cref="MinValue"/> になる1通りだけです。
        /// </description></item>
        /// </list>
        /// <para>
        /// exponentに <see cref="int.MinValue"/> を渡すのは呼び出し側の契約違反です。
        /// <c>UNITY_ASSERTIONS</c> が定義された構成（EditorとDevelopment Build）では、valueがゼロの場合も含めて、
        /// アサーションログ（<c>LogType.Assert</c>）で知らせます。ログを出すだけで、例外は投げず、戻り値も上の規則のまま変わりません。
        /// 定義されない構成（リリース）では、この検査は呼び出しごと除去されます。
        /// </para>
        /// </summary>
        /// <param name="value">掛ける対象です。</param>
        /// <param name="exponent">2の冪の指数です。<see cref="int.MinValue"/> は渡さないでください。</param>
        /// <param name="result">結果。失敗時はゼロ。</param>
        public static bool TryScaleByPowerOfTwo(in Omni.Logical.Scalar value, int exponent, out Omni.Logical.Scalar result)
        {
            // 契約違反を開発中に知らせるための検査です（ログだけで、戻り値は変えません）。UNITY_ASSERTIONSが無い構成（リリース）では、この呼び出しごと除去されます。
            Omni.Logical.LogicalAssert.IsTrue(
                exponent != int.MinValue,
                "Scalar.TryScaleByPowerOfTwo: exponent must not be int.MinValue (-exponent overflows int and the call fails).");

            Omni.Logical.Scalar input = value;
            result = Zero;
            if (input.IsZero)
            {
                return true;
            }

            // value.Rawをmagnitude+符号へ手動で分解してから掛け合わせると、MinValueが
            // 唯一表現できる自己反転ビットパターン（|Raw|=2^(TotalBits-1)、正のLogicalIntRawとしては
            // 表現不可）を経由する結果（ちょうどMinValueへ戻る場合）でTryRoundToScaleIntの
            // オーバーフロー検査に誤って弾かれる（実装時に検出したバグ）。value.Rawをそのまま
            // FromSignedProductへ渡せば、符号の追跡と難所（MinValueの自己反転）の両方を
            // 既存のFromSignedProduct/TryRoundToScaleInt自身の符号処理へ委ねられる。
            Omni.Logical.IntRaw shiftedRaw;
            if (exponent >= 0)
            {
                if (!Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(exponent, out Omni.Logical.IntRaw powerRaw))
                {
                    return false;
                }

                Omni.Logical.WideInt product = Omni.Logical.WideInt.FromSignedProduct(input.Raw, powerRaw);
                if (!Omni.Logical.WideInt.TryRoundToScaleInt(product, 0, out shiftedRaw))
                {
                    return false;
                }
            }
            else
            {
                Omni.Logical.WideInt wide = Omni.Logical.WideInt.FromSignedProduct(input.Raw, Omni.Logical.IntRaw.One);
                if (!Omni.Logical.WideInt.TryRoundToScaleInt(wide, -exponent, out shiftedRaw))
                {
                    return false;
                }
            }

            result = new Omni.Logical.Scalar(shiftedRaw);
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
        /// <para>
        /// 次の場合は失敗します（resultはゼロ）。
        /// </para>
        /// <list type="bullet">
        /// <item><description><paramref name="t"/> が0〜1の範囲外のとき。</description></item>
        /// <item><description>
        /// <paramref name="t"/> が0でも1でもなく、<paramref name="from"/> と <paramref name="to"/> が異なり、
        /// 差 <c>to-from</c> が表現範囲を超えるとき（符号の異なる巨大な端点どうし）。
        /// 補間結果そのものは常に端点の間にあり表現できますが、先に差を取る順序のため失敗します。
        /// </description></item>
        /// </list>
        /// </summary>
        /// <param name="from">開始値。</param>
        /// <param name="to">終了値。</param>
        /// <param name="t">補間比率(0〜1)。範囲外は失敗します。</param>
        /// <param name="result">補間結果。失敗時はゼロ。</param>
        public static bool TryLerp(
            in Omni.Logical.Scalar from,
            in Omni.Logical.Scalar to,
            in Omni.Logical.Scalar t,
            out Omni.Logical.Scalar result)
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

            if (!TrySubtract(to, from, out Omni.Logical.Scalar delta) ||
                !TryMultiply(delta, t, out Omni.Logical.Scalar scaled) ||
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
            in Omni.Logical.Scalar from,
            in Omni.Logical.Scalar to,
            in Omni.Logical.Scalar t,
            out Omni.Logical.Scalar result)
        {
            return Omni.Logical.FixedUnsigned.TryLerpLog2(
                from,
                to,
                t,
                out result);
        }

        /// <summary>
        /// IEEE 754単精度値からの変換を試みます。
        /// 小数部へ最近接偶数で丸めます。非有限値と表現範囲外は失敗します。
        /// </summary>
        public static bool TryFromFloat(float value, out Omni.Logical.Scalar result)
        {
            result = Zero;
            if (!Omni.Logical.BitUtility.TryFromFloat(value, FractionalBits, out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            result = new Omni.Logical.Scalar(raw);
            return true;
        }

        /// <summary>
        /// 倍精度値を最近接偶数で量子化します。非有限値と表現範囲外は失敗します。
        /// 演出計算（倍精度）とLogicalの境界で使います。Logical演算そのものはScalarのまま行います。
        /// </summary>
        public static bool TryFromDouble(double value,out Omni.Logical.Scalar result)
        {
            result=Zero;
            if(!Omni.Logical.BitUtility.TryFromDouble(value,FractionalBits,out Omni.Logical.IntRaw raw))
            {
                return false;
            }

            result=new Omni.Logical.Scalar(raw);
            return true;
        }

        /// <summary>
        /// 有限なIEEE 754単精度値への変換を試みます。
        /// 単精度の範囲を超える場合は失敗し、必要な丸めは最近接偶数で行います。
        /// </summary>
        public bool TryToFloat(out float result)
        {
            return Omni.Logical.BitUtility.TryToFloat(Raw, FractionalBits, out result);
        }

        /// <summary>最近接偶数の倍精度値へ変換します（表現範囲の値は常に有限の倍精度に収まります）。</summary>
        public bool TryToDouble(out double result)
        {
            return Omni.Logical.BitUtility.TryToDouble(Raw,FractionalBits,out result);
        }

        /// <summary>
        /// Raw = 2^<paramref name="rawBitPosition"/> の値を構築します。
        /// 表現できないビット位置（符号ビット以上、または負）ではゼロを返し、
        /// <see cref="IsDivisionSupported"/> がそれを検出します。
        /// </summary>
        private static Omni.Logical.Scalar PowerOfTwoScalar(int rawBitPosition)
        {
            return Omni.Logical.BitUtility.TryBuildPositivePowerOfTwoRaw(rawBitPosition, out Omni.Logical.IntRaw raw)
                ? new Omni.Logical.Scalar(raw)
                : default;
        }

        // 静的な定数の初期化中は、ほかの静的な定数(Zero を含む)を読まない。
        // 読むと初期化が循環し、Burst でコンパイルできない(BC1090)。default は Zero と同じ値。
        private static Omni.Logical.Scalar BuildOneAndHalf()
        {
            Omni.Logical.Scalar one = PowerOfTwoScalar(FractionalBits);
            Omni.Logical.Scalar half = PowerOfTwoScalar(FractionalBits - 1);
            if (one.IsZero || half.IsZero ||
                !Omni.Logical.IntRaw.TryAdd(one.Raw, half.Raw, out Omni.Logical.IntRaw sum))
            {
                return default;
            }

            return new Omni.Logical.Scalar(sum);
        }

        /// <summary>
        /// Newton-Raphson反復の回数を小数部ビット数から決めます。
        /// <para>
        /// <paramref name="countAtDefaultFractionalBits"/> は基準点となる小数部128ビットでの
        /// 実績値で、そこから線形に伸縮させます。加えて理論下限（F + log2(F) + 余裕）を
        /// 必ず上回らせます。この基準点(128)は固定Q95.96の小数部とは
        /// 一致しません——反復回数を基準点で変えないのは、収束後の1ULP振動が反復回数の偶奇で
        /// 現れうるためです（基準点(128)そのものでの結果はビット単位で従来と一致させます）。
        /// </para>
        /// </summary>
        private static int IterationCount(int countAtDefaultFractionalBits)
        {
            const int anchorFractionalBits = 128;

            int f = global::System.Math.Max(FractionalBits, 1);
            int scaled = (f * countAtDefaultFractionalBits) / anchorFractionalBits;

            int log2F = 0;
            while ((1 << (log2F + 1)) <= f)
            {
                log2F++;
            }

            int theoreticalMinimum = f + log2F + 8;
            return global::System.Math.Max(scaled, theoreticalMinimum);
        }

        private static int LowestSetBitPosition(in Omni.Logical.IntRaw raw)
        {
            for (int limbIndex = 0;
                 limbIndex < Omni.Logical.Precision.LimbCount;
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
            in Omni.Logical.IntRaw raw, int bitPosition)
        {
            int limbIndex = bitPosition / 64;
            int bitIndex = bitPosition % 64;
            return (raw.GetLimb(limbIndex) & (1UL << bitIndex)) != 0UL;
        }

        /// <inheritdoc/>
        public int CompareTo(Omni.Logical.Scalar other) => Raw.CompareTo(other.Raw);

        /// <inheritdoc/>
        public bool Equals(Omni.Logical.Scalar other) => Raw.Equals(other.Raw);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Omni.Logical.Scalar other && Equals(other);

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
            in Omni.Logical.IntRaw raw,
            int fractionalBits)
        {
            return Omni.Logical.Decimal.FormatInvariant(raw, fractionalBits);
        }

        /// <summary>
        /// カルチャに依存しない固定小数点表記または科学表記から変換を試みます。
        /// 表現範囲外の値と不正な文字列は失敗し、二進分解能の中間値は最近接偶数へ丸めます。
        /// </summary>
        public static bool TryParse(string text, out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Decimal.TryParse(text, out result);
        }
        /// <summary>2つの値が等しい場合はtrueです。</summary>
        public static bool operator ==(Omni.Logical.Scalar left, Omni.Logical.Scalar right) => left.Equals(right);

        /// <summary>2つの値が異なる場合はtrueです。</summary>
        public static bool operator !=(Omni.Logical.Scalar left, Omni.Logical.Scalar right) => !left.Equals(right);

        /// <summary>左辺が小さい場合はtrueです。</summary>
        public static bool operator <(Omni.Logical.Scalar left, Omni.Logical.Scalar right) => left.CompareTo(right) < 0;

        /// <summary>左辺が大きい場合はtrueです。</summary>
        public static bool operator >(Omni.Logical.Scalar left, Omni.Logical.Scalar right) => left.CompareTo(right) > 0;

        /// <summary>左辺が同じか小さい場合はtrueです。</summary>
        public static bool operator <=(Omni.Logical.Scalar left, Omni.Logical.Scalar right) => left.CompareTo(right) <= 0;

        /// <summary>左辺が同じか大きい場合はtrueです。</summary>
        public static bool operator >=(Omni.Logical.Scalar left, Omni.Logical.Scalar right) => left.CompareTo(right) >= 0;
    }
}
