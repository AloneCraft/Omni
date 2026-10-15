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
    /// Scene Viewの巨大座標・速度表示は、位置と距離の正本である<see cref="Omni.Logical.Scalar"/>を
    /// 単位選択・除算・丸めまで維持します。Unity GUIへ渡すのは最終的な文字列だけです。
    /// </para>
    /// <para>
    /// 数値の解析と整形はカルチャに依存しません。<see cref="Omni.Logical.Scalar.TryParse"/>は
    /// 固定小数点・科学表記を10進文字列から直接解析し、出力も<see cref="Omni.Logical.Scalar.ToString"/>
    /// のInvariantな10進表記を基に組み立てます。
    /// </para>
    /// </remarks>
    internal static class OmniLengthFormat
    {
        /// <summary>Navigation Scale系の既定の有効数字桁数です。</summary>
        internal const int DefaultSignificantDigits=3;

        /// <summary>値を表示できないときに出す記号です。</summary>
        internal const string UnavailableText="—";

        private static readonly Omni.Logical.Scalar MetresPerNanometre=
            CreateConstant("1e-9");

        private static readonly Omni.Logical.Scalar MetresPerMicrometre=
            CreateConstant("1e-6");

        private static readonly Omni.Logical.Scalar MetresPerMillimetre=
            CreateConstant("1e-3");

        private static readonly Omni.Logical.Scalar MetresPerCentimetre=
            CreateConstant("1e-2");

        private static readonly Omni.Logical.Scalar MetresPerKilometre=
            CreateConstant("1e3");
        /// <summary>天文単位の定義値（m）。</summary>
        private static readonly Omni.Logical.Scalar MetresPerAstronomicalUnit=
            CreateConstant("149597870700");

        /// <summary>光年の定義値（m）。ユリウス年 31 557 600 s × 光速 299 792 458 m/s。</summary>
        private static readonly Omni.Logical.Scalar MetresPerLightYear=
            CreateConstant("9460730472580800");

        /// <summary>パーセクの表示定義値（m）。(648000/π) au の既存表示精度です。</summary>
        private static readonly Omni.Logical.Scalar MetresPerParsec=
            CreateConstant("30856775814913673");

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

        private static readonly (string Suffix,int Exponent)[] SiPrefixes=
        {
            ("da",1),("q",-30),("r",-27),("y",-24),("z",-21),("a",-18),
            ("f",-15),("p",-12),("n",-9),("\u03bc",-6),("\u00b5",-6),("u",-6),
            ("m",-3),("c",-2),("d",-1),("h",2),("k",3),("M",6),
            ("G",9),("T",12),("P",15),("E",18),("Z",21),("Y",24),
            ("R",27),("Q",30),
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
        internal static Omni.Logical.Scalar ToMetres(OmniLengthUnit unit)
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
                    return Omni.Logical.Scalar.One;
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
        internal static OmniLengthUnit ResolveAutoUnit(in Omni.Logical.Scalar metres)
        {
            if(!TryGetMagnitude(metres,out Omni.Logical.Scalar magnitude))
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
        internal static string Format(in Omni.Logical.Scalar metres,bool scientific)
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
            if(unit==OmniLengthUnit.Nanometre&&
                TryGetMagnitude(metres,out Omni.Logical.Scalar magnitude)&&
                magnitude<MetresPerNanometre)
            {
                return FormatSubNanometre(metres);
            }

            if(!TryScaleToUnit(metres,unit,out Omni.Logical.Scalar scaled)||
                !TryRoundToSignificant(
                    scaled,DefaultSignificantDigits,out SignificantDecimal _,out Omni.Logical.Scalar rounded))
            {
                return UnavailableText;
            }

            // 丸めで1つ上の単位へ届く値は、そちらへ繰り上げます。999.7 m を丸めずに
            // 整形すると "1000 m"（整数部4桁）になり、有効数字3桁という契約を破ります。
            if(TryGetLargerUnit(unit,out OmniLengthUnit larger)&&
                TryGetMagnitude(rounded,out Omni.Logical.Scalar roundedMagnitude)&&
                Omni.Logical.Scalar.TryMultiply(
                    roundedMagnitude,ToMetres(unit),out Omni.Logical.Scalar roundedMetres)&&
                roundedMetres>=ToMetres(larger))
            {
                unit=larger;
            }

            return Format(metres,unit,false);
        }

        /// <summary>
        /// ナノメートル未満を、Logicalの正本値からSI接頭辞付きで整形します。
        /// </summary>
        /// <remarks>
        /// 単位定数をLogicalScalarへ量子化してから除算すると、最小量子のような値は
        /// 0.250 nmへ歪みます。ここでは正本の十進桁を直接スケールし、物理値を保持します。
        /// </remarks>
        private static string FormatSubNanometre(in Omni.Logical.Scalar metres)
        {
            if(!TryRoundToSignificant(
                    metres,DefaultSignificantDigits,out SignificantDecimal rounded,
                    out Omni.Logical.Scalar _))
            {
                return UnavailableText;
            }

            int engineeringExponent=FloorDivideByThree(rounded.Exponent)*3;
            if(!TryGetSubNanometreSuffix(engineeringExponent,out string suffix))
            {
                return FormatMantissaExponent(rounded)+" m";
            }

            var scaled=new SignificantDecimal(
                rounded.IsNegative,rounded.Digits,rounded.Exponent-engineeringExponent);
            return FormatFixed(scaled)+" "+suffix;
        }

        private static int FloorDivideByThree(int value)
        {
            int quotient=value/3;
            return value<0&&value%3!=0 ? quotient-1 : quotient;
        }

        private static bool TryGetSubNanometreSuffix(int exponent,out string suffix)
        {
            switch(exponent)
            {
                case -12: suffix="pm"; return true;
                case -15: suffix="fm"; return true;
                case -18: suffix="am"; return true;
                case -21: suffix="zm"; return true;
                case -24: suffix="ym"; return true;
                case -27: suffix="rm"; return true;
                case -30: suffix="qm"; return true;
                default: suffix=string.Empty; return false;
            }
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
        internal static string Format(in Omni.Logical.Scalar metres,OmniLengthUnit unit,bool scientific)
        {
            if(scientific)
            {
                return FormatScientific(metres);
            }

            if(metres.IsZero)
            {
                return "0 "+GetSuffix(unit);
            }

            if(!TryScaleToUnit(metres,unit,out Omni.Logical.Scalar scaled))
            {
                return UnavailableText;
            }

            string text=FormatSignificant(scaled,DefaultSignificantDigits);
            return text==UnavailableText ? UnavailableText : text+" "+GetSuffix(unit);
        }

        internal static string FormatOverlay(in Omni.Logical.Scalar metres,string unitSuffix="m")
        {
            string text=FormatScientific(metres);
            if(text==UnavailableText) return text;
            return text.EndsWith(" m",StringComparison.Ordinal)
                ? text.Substring(0,text.Length-2) : text;
        }

        /// <summary>オーバーレイ書式の数値に単位を付けます（<see cref="FormatOverlay(in Omni.Logical.Scalar,string)"/>は数値だけを返すため、ラベルを持たない表示（HUDの式など）で使います）。</summary>
        internal static string FormatWithUnit(in Omni.Logical.Scalar value,string unit)
        {
            string text=FormatOverlay(value);
            return text==UnavailableText ? text : text+" "+unit;
        }

        internal static string FormatExactOverlay(in Omni.Logical.Scalar metres,string unitSuffix="m")
            => FormatExactScientificNumber(metres.ToString());

        internal static string FormatOverlay(float metres,string unitSuffix="m")
            => float.IsFinite(metres)&&Omni.Logical.Scalar.TryFromFloat(metres,out Omni.Logical.Scalar value)
                ? FormatOverlay(value,unitSuffix) : UnavailableText;

        internal static string FormatExactOverlay(float metres,string unitSuffix="m")
            => float.IsFinite(metres)
                ? NormalizeScientificNumber(metres.ToString("R",CultureInfo.InvariantCulture))
                : UnavailableText;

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
            string text,OmniLengthUnit fallbackUnit,out Omni.Logical.Scalar metres,out OmniLengthUnit usedUnit)
        {
            metres=Omni.Logical.Scalar.Zero;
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
                !Omni.Logical.Scalar.TryParse(numberPart,out Omni.Logical.Scalar value)||
                value.IsZero||value.IsNegative||
                !Omni.Logical.Scalar.TryMultiply(value,ToMetres(unit),out Omni.Logical.Scalar candidateMetres)||
                candidateMetres.IsZero||candidateMetres.IsNegative)
            {
                return false;
            }

            metres=candidateMetres;
            usedUnit=unit;
            return true;
        }

        /// <summary>オーバーレイ向けの高精度測定値入力を解析します。</summary>
        /// <remarks>
        /// 科学表記（<c>1e9</c>）とSI接頭辞（<c>1G</c>、<c>1Gm</c>）を受け付けます。
        /// 空白付きの<c>1 m</c>だけは基準メートル、空白なしの<c>1m</c>はミリとして解釈します。
        /// </remarks>
        internal static bool TryParseOverlay(
            string text,bool allowNegative,bool allowZero,out Omni.Logical.Scalar metres)
        {
            metres=Omni.Logical.Scalar.Zero;
            if(string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string normalized=NormalizeWideCharacters(text).Trim();
            if(normalized.EndsWith("/s",StringComparison.OrdinalIgnoreCase))
            {
                normalized=normalized.Substring(0,normalized.Length-2).TrimEnd();
            }

            string numberPart=normalized;
            string suffix=string.Empty;
            bool separated=false;
            int separatorIndex=FindUnitSeparator(normalized);
            if(separatorIndex>=0)
            {
                numberPart=normalized.Substring(0,separatorIndex).TrimEnd();
                suffix=normalized.Substring(separatorIndex).Trim();
                separated=true;
            }
            else if(TrySplitCompactSuffix(normalized,out string compactNumber,out string compactSuffix))
            {
                numberPart=compactNumber;
                suffix=compactSuffix;
            }

            if(numberPart.Length==0||!Omni.Logical.Scalar.TryParse(numberPart,out Omni.Logical.Scalar value))
            {
                return false;
            }

            if((value.IsNegative&&!allowNegative)||(!allowZero&&value.IsZero))
            {
                return false;
            }

            if(!TryGetSuffixScale(
                    suffix,separated,out Omni.Logical.Scalar scale,
                    out int decimalExponent,out bool isDecimalPower))
            {
                return false;
            }

            Omni.Logical.Scalar scaled;
            if(isDecimalPower)
            {
                // SI接頭辞を一度LogicalScalarへ量子化してから乗算すると、-2mのような
                // 入力が直接の-2e-3と別rawになる（二重丸め）。元の10進表記へ指数を
                // 合成し、LogicalScalar化を一度だけ行います。
                if(!TryParseWithDecimalExponent(numberPart,decimalExponent,out scaled))
                {
                    return false;
                }
            }
            else if(!Omni.Logical.Scalar.TryMultiply(value,scale,out scaled))
            {
                return false;
            }

            if((scaled.IsNegative&&!allowNegative)||(!allowZero&&scaled.IsZero))
            {
                return false;
            }

            metres=scaled;
            return true;
        }

        /// <summary>単位区切りの空白位置を返します。</summary>
        private static int FindUnitSeparator(string normalized)
        {
            for(int i=0;i<normalized.Length;i++)
            {
                if(char.IsWhiteSpace(normalized[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>空白なし入力から単位接尾辞を切り出します。</summary>
        private static bool TrySplitCompactSuffix(
            string normalized,out string numberPart,out string suffix)
        {
            numberPart=normalized;
            suffix=string.Empty;
            string[] namedUnits={"pc","ly","au"};
            for(int i=0;i<namedUnits.Length;i++)
            {
                if(normalized.Length>namedUnits[i].Length&&
                    normalized.EndsWith(namedUnits[i],StringComparison.OrdinalIgnoreCase))
                {
                    numberPart=normalized.Substring(0,normalized.Length-namedUnits[i].Length);
                    suffix=namedUnits[i];
                    return true;
                }
            }

            if(normalized.EndsWith("m",StringComparison.Ordinal)&&normalized.Length>1)
            {
                for(int i=0;i<SiPrefixes.Length;i++)
                {
                    string candidate=SiPrefixes[i].Suffix+"m";
                    if(normalized.Length>candidate.Length&&
                        normalized.EndsWith(candidate,StringComparison.Ordinal))
                    {
                        numberPart=normalized.Substring(0,normalized.Length-candidate.Length);
                        suffix=candidate;
                        return true;
                    }
                }

                // 空白のない単独mはミリを表します（「1 m」は上の分岐で基準単位）。
                numberPart=normalized.Substring(0,normalized.Length-1);
                suffix="m";
                return true;
            }

            for(int i=0;i<SiPrefixes.Length;i++)
            {
                string candidate=SiPrefixes[i].Suffix;
                if(normalized.Length>candidate.Length&&
                    normalized.EndsWith(candidate,StringComparison.Ordinal))
                {
                    numberPart=normalized.Substring(0,normalized.Length-candidate.Length);
                    suffix=candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>切り出した単位をLogicalScalarの倍率へ変換します。</summary>
        private static bool TryGetSuffixScale(
            string suffix,
            bool separated,
            out Omni.Logical.Scalar scale,
            out int decimalExponent,
            out bool isDecimalPower)
        {
            scale=Omni.Logical.Scalar.One;
            decimalExponent=0;
            isDecimalPower=true;
            if(string.IsNullOrEmpty(suffix))
            {
                return true;
            }

            if(suffix=="m"&&separated)
            {
                return true;
            }

            if(suffix=="au"||suffix=="ly"||suffix=="pc")
            {
                OmniLengthUnit unit=suffix=="au"
                    ? OmniLengthUnit.AstronomicalUnit
                    : suffix=="ly" ? OmniLengthUnit.LightYear : OmniLengthUnit.Parsec;
                scale=ToMetres(unit);
                isDecimalPower=false;
                return true;
            }

            string prefix=suffix;
            if(suffix.EndsWith("m",StringComparison.Ordinal)&&suffix.Length>1)
            {
                prefix=suffix.Substring(0,suffix.Length-1);
            }

            for(int i=0;i<SiPrefixes.Length;i++)
            {
                if(SiPrefixes[i].Suffix!=prefix)
                {
                    continue;
                }

                decimalExponent=SiPrefixes[i].Exponent;
                return true;
            }

            return false;
        }

        /// <summary>10進入力へSI指数を合成し、一度の量子化でLogicalScalarへ変換します。</summary>
        private static bool TryParseWithDecimalExponent(
            string numberPart,int decimalExponent,out Omni.Logical.Scalar result)
        {
            result=Omni.Logical.Scalar.Zero;
            int exponentMarker=numberPart.IndexOf('e');
            if(exponentMarker<0)
            {
                exponentMarker=numberPart.IndexOf('E');
            }

            string significand=numberPart;
            int sourceExponent=0;
            if(exponentMarker>=0)
            {
                significand=numberPart.Substring(0,exponentMarker);
                string exponentText=numberPart.Substring(exponentMarker+1);
                if(significand.Length==0||
                    !int.TryParse(
                        exponentText,NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture,out sourceExponent))
                {
                    return false;
                }
            }

            long combinedExponent=(long)sourceExponent+decimalExponent;
            if(combinedExponent<int.MinValue||combinedExponent>int.MaxValue)
            {
                return false;
            }

            string combined=combinedExponent==0
                ? significand
                : significand+"e"+combinedExponent.ToString(CultureInfo.InvariantCulture);
            return Omni.Logical.Scalar.TryParse(combined,out result);
        }

        /// <summary>メートル基準の科学表記へ整形します。</summary>
        private static string FormatScientific(in Omni.Logical.Scalar metres)
        {
            if(metres.IsZero)
            {
                return "0 m";
            }

            if(!TryRoundToSignificant(
                    metres,DefaultSignificantDigits,out SignificantDecimal rounded,out Omni.Logical.Scalar _))
            {
                return UnavailableText;
            }

            return FormatMantissaExponent(rounded)+" m";
        }

        /// <summary>指定した有効数字桁数で整形します。固定小数点で表せない大きさは指数表記へ落とします。</summary>
        private static string FormatSignificant(in Omni.Logical.Scalar value,int significantDigits)
        {
            if(value.IsZero)
            {
                return "0";
            }

            if(!TryRoundToSignificant(
                    value,significantDigits,out SignificantDecimal rounded,out Omni.Logical.Scalar _))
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
            in Omni.Logical.Scalar value,
            int significantDigits,
            out SignificantDecimal rounded,
            out Omni.Logical.Scalar roundedValue)
        {
            rounded=default;
            roundedValue=Omni.Logical.Scalar.Zero;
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
            return Omni.Logical.Scalar.TryParse(
                FormatMantissaExponent(rounded),out roundedValue);
        }

        /// <summary>全精度のLogicalScalar文字列から先頭有効数字列と10進指数を取り出します。</summary>
        private static bool TryExtractSignificantDigits(
            in Omni.Logical.Scalar value,out bool isNegative,out string digits,out int exponent)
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

        /// <summary>完全な固定小数点文字列を、値を変えずに科学表記へ変換します。</summary>
        private static string FormatExactScientificNumber(string fixedText)
        {
            if(string.IsNullOrEmpty(fixedText))
            {
                return "0";
            }

            bool negative=fixedText[0]=='-';
            int start=negative||fixedText[0]=='+' ? 1 : 0;
            int decimalPoint=fixedText.IndexOf('.',start);
            int integerDigits=decimalPoint<0 ? fixedText.Length-start : decimalPoint-start;
            var digitsBuilder=new StringBuilder(fixedText.Length-start);
            for(int i=start;i<fixedText.Length;i++)
            {
                char c=fixedText[i];
                if(c>='0'&&c<='9')
                {
                    digitsBuilder.Append(c);
                }
            }

            string digits=digitsBuilder.ToString();
            int firstNonZero=0;
            while(firstNonZero<digits.Length&&digits[firstNonZero]=='0')
            {
                firstNonZero++;
            }

            if(firstNonZero>=digits.Length)
            {
                return "0";
            }

            int exponent=integerDigits-1-firstNonZero;
            string significant=digits.Substring(firstNonZero).TrimEnd('0');
            if(significant.Length==0)
            {
                significant="0";
            }

            string mantissa=significant.Length==1
                ? significant
                : significant[0]+"."+significant.Substring(1);
            return (negative ? "-" : string.Empty)+mantissa+"e"+
                exponent.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>R書式のfloat文字列をOmniの小文字e表記へ正規化します。</summary>
        private static string NormalizeScientificNumber(string text)
        {
            int exponentIndex=text.IndexOf('E');
            if(exponentIndex<0)
            {
                exponentIndex=text.IndexOf('e');
            }

            if(exponentIndex<0)
            {
                return FormatExactScientificNumber(text);
            }

            string mantissa=text.Substring(0,exponentIndex);
            string exponent=text.Substring(exponentIndex+1);
            if(exponent.StartsWith("+",StringComparison.Ordinal))
            {
                exponent=exponent.Substring(1);
            }

            string normalizedMantissa=FormatExactScientificNumber(mantissa);
            int normalizedExponentIndex=normalizedMantissa.IndexOf('e');
            string baseMantissa=normalizedMantissa.Substring(0,normalizedExponentIndex);
            int baseExponent=int.Parse(
                normalizedMantissa.Substring(normalizedExponentIndex+1),
                CultureInfo.InvariantCulture);
            int sourceExponent=int.Parse(exponent,CultureInfo.InvariantCulture);
            return baseMantissa+"e"+(baseExponent+sourceExponent).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>単位で除算した論理値を返します。</summary>
        private static bool TryScaleToUnit(
            in Omni.Logical.Scalar metres,OmniLengthUnit unit,out Omni.Logical.Scalar scaled)
        {
            return Omni.Logical.Scalar.TryDivide(metres,ToMetres(unit),out scaled);
        }

        /// <summary>符号を除いた大きさを返します。MinValueの絶対値だけは失敗します。</summary>
        private static bool TryGetMagnitude(in Omni.Logical.Scalar value,out Omni.Logical.Scalar magnitude)
        {
            if(!value.IsNegative)
            {
                magnitude=value;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(value,out magnitude);
        }

        /// <summary>不変10進文字列から単位定数を構築します。</summary>
        private static Omni.Logical.Scalar CreateConstant(string text)
        {
            if(!Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value))
            {
                throw new InvalidOperationException("OmniLengthFormat の単位定数を構築できません: "+text);
            }

            return value;
        }

        /// <summary>全角の数字・記号・空白を半角へ直します。</summary>
        /// <remarks>
        /// 日本語IMEがオンのまま入力すると全角で確定されることがあります。入力欄で拒否せず、
        /// <see cref="Omni.Logical.Scalar.TryParse"/>へ渡せる不変10進文字列へ読み替えます。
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
