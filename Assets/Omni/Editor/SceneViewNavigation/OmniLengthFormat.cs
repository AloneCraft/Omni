using System;
using System.Globalization;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Navigation Scaleの表示文字列と入力文字列を相互変換します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜ新規に作るのか。</b>このプロジェクトには単位付きの長さフォーマッタが存在せず、
    /// <c>G4</c>／<c>G6</c>／<c>G9</c>／<c>G17</c>のインライン書式が各所に散っているだけです
    /// （<c>LogicalPrecisionValidation.FormatMetres</c>、<c>OmniEditorSpatialBoundary.FormatAxisLabel</c>等）。
    /// それらは「精度を落とさない／落とす」という別の目的を持つので置き換え対象ではありません。
    /// </para>
    /// <para>
    /// <b><c>G3</c>を使わない理由。</b><c>1000.0.ToString("G3")</c>は<c>"1E+03"</c>になり、
    /// 「有効数字3桁の読みやすい表記」という目的を満たしません。桁数を自分で決めて
    /// <c>F{n}</c>を組み立てます。
    /// </para>
    /// <para>
    /// <b>カルチャ。</b>数値の解析と整形では必ず<see cref="CultureInfo.InvariantCulture"/>を
    /// 明示します。日本語ロケールの既定書式では小数点がカンマになる環境があり、
    /// 過去に生成物が<c>0,01</c>になる不具合を踏んでいます。
    /// </para>
    /// </remarks>
    internal static class OmniLengthFormat
    {
        /// <summary>Navigation Scale系の既定の有効数字桁数です。</summary>
        internal const int DefaultSignificantDigits=3;

        /// <summary>値を表示できないときに出す記号です。</summary>
        internal const string UnavailableText="—";

        /// <summary>天文単位の定義値（m）。</summary>
        private const double MetresPerAstronomicalUnit=1.495978707e11;

        /// <summary>光年の定義値（m）。ユリウス年 31 557 600 s × 光速 299 792 458 m/s。</summary>
        private const double MetresPerLightYear=9.4607304725808e15;

        /// <summary>パーセクの定義値（m）。(648000/π) au。</summary>
        private const double MetresPerParsec=3.0856775814913673e16;

        /// <summary>短い順に並べた全単位です。自動単位の選択がこの順序に依存します。</summary>
        private static readonly OmniLengthUnit[] AscendingUnits=
        {
            OmniLengthUnit.Nanometre,
            OmniLengthUnit.Micrometre,
            OmniLengthUnit.Millimetre,
            OmniLengthUnit.Centimetre,
            OmniLengthUnit.Metre,
            OmniLengthUnit.Kilometre,
            OmniLengthUnit.AstronomicalUnit,
            OmniLengthUnit.LightYear,
            OmniLengthUnit.Parsec,
        };

        /// <summary>
        /// 入力で受け付ける接尾辞です。長い順に並べます。
        /// </summary>
        /// <remarks>
        /// 長い順でないと<c>"1km"</c>の<c>"m"</c>が先に一致して<c>1 m</c>と誤読します。
        /// マイクロは記号がU+00B5（MICRO SIGN）とU+03BC（GREEK SMALL LETTER MU）に割れており、
        /// IMEやフォントによってどちらが来るか決まらないため両方と<c>"um"</c>を受け付けます。
        /// </remarks>
        private static readonly (string Suffix,OmniLengthUnit Unit)[] ParseSuffixes=
        {
            ("nm",OmniLengthUnit.Nanometre),
            ("μm",OmniLengthUnit.Micrometre),
            ("µm",OmniLengthUnit.Micrometre),
            ("um",OmniLengthUnit.Micrometre),
            ("mm",OmniLengthUnit.Millimetre),
            ("cm",OmniLengthUnit.Centimetre),
            ("km",OmniLengthUnit.Kilometre),
            ("au",OmniLengthUnit.AstronomicalUnit),
            ("ly",OmniLengthUnit.LightYear),
            ("pc",OmniLengthUnit.Parsec),
            ("m",OmniLengthUnit.Metre),
        };

        /// <summary>1単位あたりのメートル数を返します。</summary>
        internal static double ToMetres(OmniLengthUnit unit)
        {
            switch(unit)
            {
                case OmniLengthUnit.Nanometre:
                    return 1.0e-9;
                case OmniLengthUnit.Micrometre:
                    return 1.0e-6;
                case OmniLengthUnit.Millimetre:
                    return 1.0e-3;
                case OmniLengthUnit.Centimetre:
                    return 1.0e-2;
                case OmniLengthUnit.Kilometre:
                    return 1.0e3;
                case OmniLengthUnit.AstronomicalUnit:
                    return MetresPerAstronomicalUnit;
                case OmniLengthUnit.LightYear:
                    return MetresPerLightYear;
                case OmniLengthUnit.Parsec:
                    return MetresPerParsec;
                default:
                    return 1.0;
            }
        }

        /// <summary>表示に使う単位記号を返します。</summary>
        internal static string GetSuffix(OmniLengthUnit unit)
        {
            switch(unit)
            {
                case OmniLengthUnit.Nanometre:
                    return "nm";
                case OmniLengthUnit.Micrometre:
                    return "μm";
                case OmniLengthUnit.Millimetre:
                    return "mm";
                case OmniLengthUnit.Centimetre:
                    return "cm";
                case OmniLengthUnit.Kilometre:
                    return "km";
                case OmniLengthUnit.AstronomicalUnit:
                    return "au";
                case OmniLengthUnit.LightYear:
                    return "ly";
                case OmniLengthUnit.Parsec:
                    return "pc";
                default:
                    return "m";
            }
        }

        /// <summary>
        /// 値の大きさから読みやすい単位を選びます。
        /// </summary>
        /// <remarks>
        /// 「その単位で表したとき1以上になる最大の単位」を選びます。したがって
        /// 1000 m はちょうど km へ、999 m は m のままになります。ナノメートル未満は
        /// それ以上小さい単位が無いのでナノメートルに留めます。
        /// </remarks>
        internal static OmniLengthUnit ResolveAutoUnit(double metres)
        {
            if(!double.IsFinite(metres))
            {
                return OmniLengthUnit.Metre;
            }

            double magnitude=Math.Abs(metres);
            for(int i=AscendingUnits.Length-1;i>=0;i--)
            {
                if(magnitude>=ToMetres(AscendingUnits[i]))
                {
                    return AscendingUnits[i];
                }
            }

            return OmniLengthUnit.Nanometre;
        }

        /// <summary>自動単位で整形します。</summary>
        /// <param name="metres">論理メートル。</param>
        /// <param name="scientific">科学表記にするか。trueなら単位はメートルへ統一します。</param>
        internal static string Format(double metres,bool scientific)
        {
            if(!double.IsFinite(metres))
            {
                return UnavailableText;
            }

            if(scientific)
            {
                return FormatScientific(metres);
            }

            if(metres==0.0)
            {
                return "0 "+GetSuffix(OmniLengthUnit.Metre);
            }

            OmniLengthUnit unit=ResolveAutoUnit(metres);

            // 丸めで1つ上の単位へ届く値は、そちらへ繰り上げます。999.7 m を丸めずに
            // 整形すると "1000 m"（整数部4桁）になり、有効数字3桁という契約を破ります。
            //
            // 逆に「メートルのまま丸めてから単位を選ぶ」方式は採れません。ちょうど1光年
            // （9.4607304725808e15 m）を先に3桁へ丸めると9.46e15になり、光年の定義値を
            // わずかに下回って天文単位へ落ち、"63236 au" と表示されてしまいます。
            // 単位を先に決め、丸めた結果が次の単位へ届いたときだけ繰り上げる、が正しい順序です。
            double scaled=metres/ToMetres(unit);
            double rounded=RoundToSignificant(scaled,DefaultSignificantDigits);
            if(TryGetLargerUnit(unit,out OmniLengthUnit larger)&&
                Math.Abs(rounded)*ToMetres(unit)>=ToMetres(larger))
            {
                unit=larger;
            }

            return Format(metres,unit,false);
        }

        /// <summary>1つ大きい単位を返します。最大の単位なら失敗します。</summary>
        private static bool TryGetLargerUnit(OmniLengthUnit unit,out OmniLengthUnit larger)
        {
            larger=unit;
            for(int i=0;i<AscendingUnits.Length-1;i++)
            {
                if(AscendingUnits[i]==unit)
                {
                    larger=AscendingUnits[i+1];
                    return true;
                }
            }

            return false;
        }

        /// <summary>単位を指定して整形します。</summary>
        /// <remarks>
        /// <paramref name="scientific"/>がtrueのときは<paramref name="unit"/>を無視して
        /// メートル基準の科学表記にします。仕様上、科学表記は距離の基本単位をメートルへ
        /// 統一するためです。
        /// </remarks>
        internal static string Format(double metres,OmniLengthUnit unit,bool scientific)
        {
            if(!double.IsFinite(metres))
            {
                return UnavailableText;
            }

            if(scientific)
            {
                return FormatScientific(metres);
            }

            if(metres==0.0)
            {
                return "0 "+GetSuffix(unit);
            }

            double scaled=metres/ToMetres(unit);
            if(!double.IsFinite(scaled))
            {
                return UnavailableText;
            }

            return FormatSignificant(scaled,DefaultSignificantDigits)+" "+GetSuffix(unit);
        }

        /// <summary>
        /// 固定小数点表記で有効数字3桁を保てる範囲の下限です。
        /// </summary>
        /// <remarks>
        /// これを下回ると先頭の0が増え続け、<c>F15</c>の頭打ちに当たって
        /// <c>"0.000000000000000"</c>のように値そのものが消えます。
        /// </remarks>
        private const double FixedPointLowerBound=1.0e-3;

        /// <summary>
        /// 固定小数点表記で有効数字3桁を保てる範囲の上限です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// これ以上では整数部が4桁を超え、<c>F0</c>が有効数字を超える桁まで書き出します。
        /// 1e28 m を最大単位のパーセクで表すと 3.24e11 pc になり、そのままでは
        /// <c>"324077928944 pc"</c>（12桁）になります。
        /// </para>
        /// <para>
        /// 単位の一覧には km と au の間に8桁、au と ly の間に約4.8桁の空きがあるため、
        /// 自動単位を選んでもこの範囲へ収まらない値が必ず残ります。そこは単位を保ったまま
        /// 指数表記へ落とします（例: <c>"3.24e11 pc"</c>）。全体を科学表記へ切り替える
        /// 設定とは別で、そちらは単位をメートルへ統一します。
        /// </para>
        /// </remarks>
        private const double FixedPointUpperBound=1.0e3;

        /// <summary>
        /// 入力文字列を論理メートルへ解析します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 単位が書かれていなければ<paramref name="fallbackUnit"/>を引き継ぎます。
        /// 「表示が 1.00 km のときに 100 と入力したら 100 km」という仕様のための引数です。
        /// </para>
        /// <para>
        /// <b>0・負数・非有限・解析不能はすべて拒否します。</b>この解析器の用途は
        /// Navigation Scaleの手入力だけで、Navigation Scaleは正の値でなければ
        /// 移動量が定義できないためです。汎用の数値パーサとして流用しないでください。
        /// </para>
        /// </remarks>
        /// <param name="text">ユーザーが入力した文字列。全角の数字・記号も受け付けます。</param>
        /// <param name="fallbackUnit">単位が書かれていないときに使う単位。</param>
        /// <param name="metres">解析できた論理メートル。</param>
        /// <param name="usedUnit">実際に解釈へ使った単位。次回の引き継ぎ元になります。</param>
        internal static bool TryParse(
            string text,OmniLengthUnit fallbackUnit,out double metres,out OmniLengthUnit usedUnit)
        {
            metres=0.0;
            usedUnit=fallbackUnit;
            if(string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string normalized=NormalizeWideCharacters(text).Trim();
            if(normalized.Length==0)
            {
                return false;
            }

            OmniLengthUnit unit=fallbackUnit;
            string numberPart=normalized;
            for(int i=0;i<ParseSuffixes.Length;i++)
            {
                (string suffix,OmniLengthUnit candidate)=ParseSuffixes[i];
                if(normalized.Length<=suffix.Length||
                    !normalized.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                unit=candidate;
                numberPart=normalized.Substring(0,normalized.Length-suffix.Length);
                break;
            }

            numberPart=numberPart.Trim();
            if(numberPart.Length==0)
            {
                return false;
            }

            if(!double.TryParse(
                    numberPart,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double value))
            {
                return false;
            }

            if(!double.IsFinite(value)||value<=0.0)
            {
                return false;
            }

            double candidateMetres=value*ToMetres(unit);
            if(!double.IsFinite(candidateMetres)||candidateMetres<=0.0)
            {
                return false;
            }

            metres=candidateMetres;
            usedUnit=unit;
            return true;
        }

        /// <summary>メートル基準の科学表記へ整形します。</summary>
        private static string FormatScientific(double metres)
        {
            if(metres==0.0)
            {
                return "0 m";
            }

            string text=FormatMantissaExponent(metres,DefaultSignificantDigits);
            if(text==UnavailableText)
            {
                return UnavailableText;
            }

            return text+" m";
        }

        /// <summary>仮数と指数へ分けて整形します。仮数は常に [1,10) に収めます。</summary>
        private static string FormatMantissaExponent(double value,int significantDigits)
        {
            int exponent=(int)Math.Floor(Math.Log10(Math.Abs(value)));
            double mantissa=value/Math.Pow(10.0,exponent);
            if(!double.IsFinite(mantissa))
            {
                return UnavailableText;
            }

            mantissa=RoundToSignificant(mantissa,significantDigits);

            // 9.999… は丸めで 10.0 になります。仮数を [1,10) に保つため桁を繰り上げます。
            if(Math.Abs(mantissa)>=10.0)
            {
                mantissa/=10.0;
                exponent++;
            }

            string mantissaText=mantissa.ToString(
                "F"+(significantDigits-1).ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture);
            return mantissaText+"e"+exponent.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 指定した有効数字桁数で整形します。固定小数点で表せない大きさは指数表記へ落とします。
        /// </summary>
        /// <remarks>
        /// 小数点以下の桁数は<b>丸めた後の値</b>から決めます。丸める前の値で決めると、
        /// 0.9997 が「指数-1 → 小数3桁」と判定されて<c>"1.000"</c>（有効数字4桁）になります。
        /// </remarks>
        private static string FormatSignificant(double value,int significantDigits)
        {
            if(value==0.0)
            {
                return "0";
            }

            double rounded=RoundToSignificant(value,significantDigits);
            if(!double.IsFinite(rounded)||rounded==0.0)
            {
                return "0";
            }

            double magnitude=Math.Abs(rounded);
            if(magnitude<FixedPointLowerBound||magnitude>=FixedPointUpperBound)
            {
                return FormatMantissaExponent(rounded,significantDigits);
            }

            int decimals=ResolveDecimals(rounded,significantDigits);
            return rounded.ToString(
                "F"+decimals.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture);
        }

        /// <summary>指定した有効数字桁数へ丸めた値を返します。</summary>
        /// <remarks>
        /// 係数は常に「値との積がおよそ10^(桁数-1)」になるよう選ぶので、桁が極端でも
        /// 積そのものは溢れません。ただし係数自体が有限でない領域（非正規化数の近傍）
        /// では丸めを諦めて元の値を返します。
        /// </remarks>
        private static double RoundToSignificant(double value,int significantDigits)
        {
            if(value==0.0||!double.IsFinite(value))
            {
                return value;
            }

            int exponent=(int)Math.Floor(Math.Log10(Math.Abs(value)));
            double factor=Math.Pow(10.0,significantDigits-1-exponent);
            if(!double.IsFinite(factor)||factor==0.0)
            {
                return value;
            }

            double scaled=value*factor;
            if(!double.IsFinite(scaled))
            {
                return value;
            }

            double rounded=Math.Round(scaled,MidpointRounding.AwayFromZero)/factor;
            if(!double.IsFinite(rounded))
            {
                return value;
            }

            return rounded;
        }

        /// <summary>有効数字桁数を満たすために必要な小数点以下の桁数を返します。</summary>
        private static int ResolveDecimals(double value,int significantDigits)
        {
            int exponent=(int)Math.Floor(Math.Log10(Math.Abs(value)));
            int decimals=significantDigits-1-exponent;
            if(decimals<0)
            {
                return 0;
            }

            // "F16"以上は倍精度が保持できる情報を超えるので頭打ちにします。
            if(decimals>15)
            {
                return 15;
            }

            return decimals;
        }

        /// <summary>
        /// 全角の数字・記号・空白を半角へ直します。
        /// </summary>
        /// <remarks>
        /// 日本語IMEがオンのまま入力すると全角で確定されることがあり、そのままでは
        /// <see cref="double.TryParse"/>が失敗します。入力欄で拒否されるより、
        /// 読み替えて受け入れる方が実用的です。
        /// </remarks>
        private static string NormalizeWideCharacters(string text)
        {
            char[] buffer=text.ToCharArray();
            for(int i=0;i<buffer.Length;i++)
            {
                char c=buffer[i];
                if(c>='０'&&c<='９')
                {
                    buffer[i]=(char)(c-'０'+'0');
                }
                else if(c>='Ａ'&&c<='Ｚ')
                {
                    buffer[i]=(char)(c-'Ａ'+'A');
                }
                else if(c>='ａ'&&c<='ｚ')
                {
                    buffer[i]=(char)(c-'ａ'+'a');
                }
                else if(c=='．')
                {
                    buffer[i]='.';
                }
                else if(c=='＋')
                {
                    buffer[i]='+';
                }
                else if(c=='－'||c=='−')
                {
                    buffer[i]='-';
                }
                else if(c=='　')
                {
                    buffer[i]=' ';
                }
            }

            return new string(buffer);
        }
    }
}
