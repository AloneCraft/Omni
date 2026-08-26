using System;
using System.Globalization;
using System.Text;
using Omni.Core;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 長さの表示文字列と入力文字列をLogicalScalarで相互変換します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// Scene Viewの巨大座標・速度表示は、位置と距離の正本である<see cref="LogicalScalar"/>を
    /// 単位選択・除算・丸めまで維持します。Unity GUIへ渡すのは最終的な文字列だけです。
    /// </para>
    /// <para>
    /// 数値の解析と整形はカルチャに依存しません。<see cref="LogicalScalar.TryParse"/>は
    /// 固定小数点・科学表記を10進文字列から直接解析し、出力も<see cref="LogicalScalar.ToString"/>
    /// のInvariantな10進表記を基に組み立てます。
    /// </para>
    /// </remarks>
    internal static class OmniLengthFormat
    {
        /// <summary>Navigation Scale系の既定の有効数字桁数です。</summary>
        internal const int DefaultSignificantDigits=3;

        /// <summary>値を表示できないときに出す記号です。</summary>
        internal const string UnavailableText="—";

        private static readonly LogicalScalar MetresPerNanometre=
            CreateLogicalConstant("1e-9");

        private static readonly LogicalScalar MetresPerMicrometre=
            CreateLogicalConstant("1e-6");

        private static readonly LogicalScalar MetresPerMillimetre=
            CreateLogicalConstant("1e-3");

        private static readonly LogicalScalar MetresPerCentimetre=
            CreateLogicalConstant("1e-2");

        private static readonly LogicalScalar MetresPerKilometre=
            CreateLogicalConstant("1e3");
        /// <summary>天文単位の定義値（m）。</summary>
        private static readonly LogicalScalar MetresPerAstronomicalUnit=
            CreateLogicalConstant("149597870700");

        /// <summary>光年の定義値（m）。ユリウス年 31 557 600 s × 光速 299 792 458 m/s。</summary>
        private static readonly LogicalScalar MetresPerLightYear=
            CreateLogicalConstant("9460730472580800");

        /// <summary>パーセクの表示定義値（m）。(648000/π) au の既存表示精度です。</summary>
        private static readonly LogicalScalar MetresPerParsec=
            CreateLogicalConstant("30856775814913673");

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

        /// <summary>丸め済みの有効数字列と10進指数です。</summary>
        private readonly struct SignificantDecimal
        {
            /// <summary>符号です。</summary>
            internal readonly bool IsNegative;

            /// <summary>常に指定した有効数字桁数を持つ、先頭ゼロなしの数字列です。</summary>
            internal readonly string Digits;

            /// <summary>先頭桁の10進指数です。</summary>
            internal readonly int Exponent;

            internal SignificantDecimal(bool isNegative,string digits,int exponent)
            {
                IsNegative=isNegative;
                Digits=digits;
                Exponent=exponent;
            }
        }

        /// <summary>1単位あたりのメートル数をLogicalScalarで返します。</summary>
        internal static LogicalScalar ToMetres(OmniLengthUnit unit)
        {
            switch(unit)
            {
                case OmniLengthUnit.Nanometre:
                    return MetresPerNanometre;
                case OmniLengthUnit.Micrometre:
                    return MetresPerMicrometre;
                case OmniLengthUnit.Millimetre:
                    return MetresPerMillimetre;
                case OmniLengthUnit.Centimetre:
                    return MetresPerCentimetre;
                case OmniLengthUnit.Kilometre:
                    return MetresPerKilometre;
                case OmniLengthUnit.AstronomicalUnit:
                    return MetresPerAstronomicalUnit;
                case OmniLengthUnit.LightYear:
                    return MetresPerLightYear;
                case OmniLengthUnit.Parsec:
                    return MetresPerParsec;
                default:
                    return LogicalScalar.One;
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

        /// <summary>値の大きさから読みやすい単位を選びます。</summary>
        /// <remarks>
        /// 「その単位で表したとき1以上になる最大の単位」を選びます。したがって
        /// 1000 m はちょうど km へ、999 m は m のままになります。ナノメートル未満は
        /// それ以上小さい単位が無いのでナノメートルに留めます。
        /// </remarks>
        internal static OmniLengthUnit ResolveAutoUnit(in LogicalScalar metres)
        {
            if(!TryGetMagnitude(metres,out LogicalScalar magnitude))
            {
                // MinValueだけは正の絶対値を同じ型に保持できません。全単位より大きいので、
                // 自動選択としては最大単位へ倒します。
                return OmniLengthUnit.Parsec;
            }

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
        internal static string Format(in LogicalScalar metres,bool scientific)
        {
            if(scientific)
            {
                return FormatScientific(metres);
            }

            if(metres.IsZero)
            {
                return "0 "+GetSuffix(OmniLengthUnit.Metre);
            }

            OmniLengthUnit unit=ResolveAutoUnit(metres);
            if(!TryScaleToUnit(metres,unit,out LogicalScalar scaled)||
                !TryRoundToSignificant(
                    scaled,DefaultSignificantDigits,out SignificantDecimal _,out LogicalScalar rounded))
            {
                return UnavailableText;
            }

            // 丸めで1つ上の単位へ届く値は、そちらへ繰り上げます。999.7 m を丸めずに
            // 整形すると "1000 m"（整数部4桁）になり、有効数字3桁という契約を破ります。
            if(TryGetLargerUnit(unit,out OmniLengthUnit larger)&&
                TryGetMagnitude(rounded,out LogicalScalar roundedMagnitude)&&
                LogicalScalar.TryMultiply(
                    roundedMagnitude,ToMetres(unit),out LogicalScalar roundedMetres)&&
                roundedMetres>=ToMetres(larger))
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
        internal static string Format(in LogicalScalar metres,OmniLengthUnit unit,bool scientific)
        {
            if(scientific)
            {
                return FormatScientific(metres);
            }

            if(metres.IsZero)
            {
                return "0 "+GetSuffix(unit);
            }

            if(!TryScaleToUnit(metres,unit,out LogicalScalar scaled))
            {
                return UnavailableText;
            }

            string text=FormatSignificant(scaled,DefaultSignificantDigits);
            return text==UnavailableText ? UnavailableText : text+" "+GetSuffix(unit);
        }

        /// <summary>
        /// 入力文字列を論理メートルへ解析します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 単位が書かれていなければ<paramref name="fallbackUnit"/>を引き継ぎます。
        /// 「表示が 1.00 km のときに 100 と入力したら 100 km」という仕様のための引数です。
        /// </para>
        /// <para>
        /// <b>0・負数・解析不能・表現範囲外はすべて拒否します。</b>この解析器の用途は
        /// Navigation Scaleの手入力だけで、Navigation Scaleは正の値でなければ
        /// 移動量が定義できないためです。汎用の数値パーサとして流用しないでください。
        /// </para>
        /// </remarks>
        /// <param name="text">ユーザーが入力した文字列。全角の数字・記号も受け付けます。</param>
        /// <param name="fallbackUnit">単位が書かれていないときに使う単位。</param>
        /// <param name="metres">解析できた論理メートル。</param>
        /// <param name="usedUnit">実際に解釈へ使った単位。次回の引き継ぎ元になります。</param>
        internal static bool TryParse(
            string text,OmniLengthUnit fallbackUnit,out LogicalScalar metres,out OmniLengthUnit usedUnit)
        {
            metres=LogicalScalar.Zero;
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
            if(numberPart.Length==0||
                !LogicalScalar.TryParse(numberPart,out LogicalScalar value)||
                value.IsZero||value.IsNegative||
                !LogicalScalar.TryMultiply(value,ToMetres(unit),out LogicalScalar candidateMetres)||
                candidateMetres.IsZero||candidateMetres.IsNegative)
            {
                return false;
            }

            metres=candidateMetres;
            usedUnit=unit;
            return true;
        }

        /// <summary>メートル基準の科学表記へ整形します。</summary>
        private static string FormatScientific(in LogicalScalar metres)
        {
            if(metres.IsZero)
            {
                return "0 m";
            }

            if(!TryRoundToSignificant(
                    metres,DefaultSignificantDigits,out SignificantDecimal rounded,out LogicalScalar _))
            {
                return UnavailableText;
            }

            return FormatMantissaExponent(rounded)+" m";
        }

        /// <summary>指定した有効数字桁数で整形します。固定小数点で表せない大きさは指数表記へ落とします。</summary>
        private static string FormatSignificant(in LogicalScalar value,int significantDigits)
        {
            if(value.IsZero)
            {
                return "0";
            }

            if(!TryRoundToSignificant(
                    value,significantDigits,out SignificantDecimal rounded,out LogicalScalar _))
            {
                return UnavailableText;
            }

            // 固定小数点は [1e-3, 1e3) だけに限定します。これを外れると有効数字3桁を
            // 保つ小数桁数が読みづらくなるため、単位を保ったまま指数表記へ落とします。
            if(rounded.Exponent<-3||rounded.Exponent>=3)
            {
                return FormatMantissaExponent(rounded);
            }

            return FormatFixed(rounded);
        }

        /// <summary>LogicalScalarの10進文字列を指定有効数字へ、0から離れる方向に丸めます。</summary>
        private static bool TryRoundToSignificant(
            in LogicalScalar value,
            int significantDigits,
            out SignificantDecimal rounded,
            out LogicalScalar roundedValue)
        {
            rounded=default;
            roundedValue=LogicalScalar.Zero;
            if(value.IsZero||significantDigits<=0||
                !TryExtractSignificantDigits(
                    value,out bool isNegative,out string sourceDigits,out int exponent))
            {
                return false;
            }

            string digits=sourceDigits.Length>significantDigits
                ? sourceDigits.Substring(0,significantDigits)
                : sourceDigits.PadRight(significantDigits,'0');
            if(sourceDigits.Length>significantDigits&&sourceDigits[significantDigits]>='5')
            {
                digits=IncrementDecimalDigits(digits);
                if(digits.Length>significantDigits)
                {
                    digits="1"+new string('0',significantDigits-1);
                    exponent++;
                }
            }

            rounded=new SignificantDecimal(isNegative,digits,exponent);
            return LogicalScalar.TryParse(
                FormatMantissaExponent(rounded),out roundedValue);
        }

        /// <summary>全精度のLogicalScalar文字列から先頭有効数字列と10進指数を取り出します。</summary>
        private static bool TryExtractSignificantDigits(
            in LogicalScalar value,out bool isNegative,out string digits,out int exponent)
        {
            isNegative=value.IsNegative;
            digits=string.Empty;
            exponent=0;
            string text=value.ToString();
            int start=isNegative ? 1 : 0;
            if(start>=text.Length)
            {
                return false;
            }

            int decimalPoint=text.IndexOf('.',start);
            int integerDigitCount=(decimalPoint<0 ? text.Length : decimalPoint)-start;
            var allDigits=new StringBuilder(text.Length-start);
            for(int i=start;i<text.Length;i++)
            {
                char character=text[i];
                if(character>='0'&&character<='9')
                {
                    allDigits.Append(character);
                }
                else if(character!='.')
                {
                    return false;
                }
            }

            int firstNonZero=0;
            while(firstNonZero<allDigits.Length&&allDigits[firstNonZero]=='0')
            {
                firstNonZero++;
            }

            if(firstNonZero>=allDigits.Length)
            {
                return false;
            }

            digits=allDigits.ToString(firstNonZero,allDigits.Length-firstNonZero);
            exponent=integerDigitCount-1-firstNonZero;
            return true;
        }

        /// <summary>正の10進数字列へ1を加算します。</summary>
        private static string IncrementDecimalDigits(string digits)
        {
            char[] buffer=digits.ToCharArray();
            for(int i=buffer.Length-1;i>=0;i--)
            {
                if(buffer[i]<'9')
                {
                    buffer[i]++;
                    return new string(buffer);
                }

                buffer[i]='0';
            }

            return "1"+new string('0',digits.Length);
        }

        /// <summary>丸め済みの有効数字を科学表記へ整形します。</summary>
        private static string FormatMantissaExponent(in SignificantDecimal value)
        {
            string sign=value.IsNegative ? "-" : string.Empty;
            return sign+value.Digits[0]+"."+value.Digits.Substring(1)+"e"+
                value.Exponent.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>丸め済みの有効数字を固定小数点表記へ整形します。</summary>
        private static string FormatFixed(in SignificantDecimal value)
        {
            int decimals=value.Digits.Length-1-value.Exponent;
            int integerDigits=value.Digits.Length-decimals;
            string sign=value.IsNegative ? "-" : string.Empty;
            if(integerDigits<=0)
            {
                return sign+"0."+new string('0',-integerDigits)+value.Digits;
            }

            if(integerDigits>=value.Digits.Length)
            {
                return sign+value.Digits+new string('0',integerDigits-value.Digits.Length);
            }

            return sign+value.Digits.Substring(0,integerDigits)+"."+
                value.Digits.Substring(integerDigits);
        }

        /// <summary>単位で除算した論理値を返します。</summary>
        private static bool TryScaleToUnit(
            in LogicalScalar metres,OmniLengthUnit unit,out LogicalScalar scaled)
        {
            return LogicalScalar.TryDivide(metres,ToMetres(unit),out scaled);
        }

        /// <summary>符号を除いた大きさを返します。MinValueの絶対値だけは失敗します。</summary>
        private static bool TryGetMagnitude(in LogicalScalar value,out LogicalScalar magnitude)
        {
            if(!value.IsNegative)
            {
                magnitude=value;
                return true;
            }

            return LogicalScalar.TryNegate(value,out magnitude);
        }

        /// <summary>不変10進文字列から単位定数を構築します。</summary>
        private static LogicalScalar CreateLogicalConstant(string text)
        {
            if(!LogicalScalar.TryParse(text,out LogicalScalar value))
            {
                throw new InvalidOperationException("OmniLengthFormat の単位定数を構築できません: "+text);
            }

            return value;
        }

        /// <summary>全角の数字・記号・空白を半角へ直します。</summary>
        /// <remarks>
        /// 日本語IMEがオンのまま入力すると全角で確定されることがあります。入力欄で拒否せず、
        /// <see cref="LogicalScalar.TryParse"/>へ渡せる不変10進文字列へ読み替えます。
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
