using System.Globalization;
using System.Threading;
using NUnit.Framework;
using Omni.Core;
using Omni.Editor.Overlay;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniLengthFormat"/>のLogicalScalar表示・入力変換のテストです。
    /// </summary>
    /// <remarks>
    /// 単位換算・閾値比較・有効数字丸めはすべてLogicalScalarで検証します。カルチャのテストは、
    /// GUI入力の文字列が常に不変な10進表記として解釈・出力されることの回帰防止です。
    /// </remarks>
    [TestFixture]
    public class OmniLengthFormatTests
    {
        [Test]
        public void ToMetres_ReturnsUnitConstants()
        {
            Assert.That(
                OmniLengthFormat.ToMetres(OmniLengthUnit.Nanometre),
                Is.EqualTo(Parse("1e-9")));
            Assert.That(
                OmniLengthFormat.ToMetres(OmniLengthUnit.Metre),
                Is.EqualTo(Omni.Logical.Scalar.One));
            Assert.That(
                OmniLengthFormat.ToMetres(OmniLengthUnit.Kilometre),
                Is.EqualTo(Parse("1e3")));
            Assert.That(
                OmniLengthFormat.ToMetres(OmniLengthUnit.AstronomicalUnit),
                Is.EqualTo(Parse("149597870700")));
            Assert.That(
                OmniLengthFormat.ToMetres(OmniLengthUnit.LightYear),
                Is.EqualTo(Parse("9460730472580800")));
            Assert.That(
                OmniLengthFormat.ToMetres(OmniLengthUnit.Parsec),
                Is.EqualTo(Parse("30856775814913673")));
        }

        [Test]
        public void ResolveAutoUnit_UsesThresholdComparisons()
        {
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(OmniLengthFormat.ToMetres(OmniLengthUnit.Nanometre)),
                Is.EqualTo(OmniLengthUnit.Nanometre));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(OmniLengthFormat.ToMetres(OmniLengthUnit.Micrometre)),
                Is.EqualTo(OmniLengthUnit.Micrometre));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Omni.Logical.Scalar.One),
                Is.EqualTo(OmniLengthUnit.Metre));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Parse("1e3")),
                Is.EqualTo(OmniLengthUnit.Kilometre));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Parse("149597870700")),
                Is.EqualTo(OmniLengthUnit.AstronomicalUnit));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Parse("9460730472580800")),
                Is.EqualTo(OmniLengthUnit.LightYear));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Parse("30856775814913673")),
                Is.EqualTo(OmniLengthUnit.Parsec));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Parse("999")),
                Is.EqualTo(OmniLengthUnit.Metre));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Omni.Logical.Precision.CurrentResolution),
                Is.EqualTo(OmniLengthUnit.Nanometre));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Omni.Logical.Scalar.MaxValue),
                Is.EqualTo(OmniLengthUnit.Parsec));
            Assert.That(
                OmniLengthFormat.ResolveAutoUnit(Parse("-1500")),
                Is.EqualTo(OmniLengthUnit.Kilometre));
        }

        [Test]
        public void Format_PreservesAutoUnitAndScientificNotationUx()
        {
            Assert.That(OmniLengthFormat.Format(Parse("1234"),false),Is.EqualTo("1.23 km"));
            Assert.That(OmniLengthFormat.Format(Parse("12.34"),false),Is.EqualTo("12.3 m"));
            Assert.That(OmniLengthFormat.Format(Parse("123.4"),false),Is.EqualTo("123 m"));
            Assert.That(OmniLengthFormat.Format(Parse("999.7"),false),Is.EqualTo("1.00 km"));
            Assert.That(
                OmniLengthFormat.Format(OmniLengthFormat.ToMetres(OmniLengthUnit.Nanometre),false),
                Is.EqualTo("1.00 nm"));
            Assert.That(OmniLengthFormat.Format(Parse("0.5"),false),Is.EqualTo("50.0 cm"));
            Assert.That(OmniLengthFormat.Format(Omni.Logical.Scalar.Zero,false),Is.EqualTo("0 m"));
            Assert.That(
                OmniLengthFormat.Format(Parse("9460730472580800"),false),
                Is.EqualTo("1.00 ly"));
            Assert.That(
                OmniLengthFormat.Format(Parse("1e28"),false),
                Is.EqualTo("3.24e11 pc"));
            Assert.That(
                OmniLengthFormat.Format(Omni.Logical.Precision.CurrentResolution,false),
                Is.EqualTo("12.6 qm"));
            Assert.That(
                Omni.Logical.Scalar.TryNegate(
                    Omni.Logical.Precision.CurrentResolution,
                    out Omni.Logical.Scalar negativeResolution),
                Is.True);
            Assert.That(
                OmniLengthFormat.Format(negativeResolution,false),
                Is.EqualTo("-12.6 qm"));
            Assert.That(
                OmniLengthFormat.Format(Parse("1e10"),false),
                Is.EqualTo("1.00e7 km"));
            Assert.That(
                OmniLengthFormat.Format(Parse("1500"),OmniLengthUnit.Metre,false),
                Is.EqualTo("1.50e3 m"));
            Assert.That(
                OmniLengthFormat.Format(Parse("0.5"),OmniLengthUnit.Metre,false),
                Is.EqualTo("0.500 m"));
            Assert.That(OmniLengthFormat.Format(Parse("1.23e9"),true),Is.EqualTo("1.23e9 m"));
            Assert.That(
                // 1e-29 は最小量子（Q95.96の2^-96 ≈ 1.26e-29）の0.79倍で、1量子へ丸まります。
                OmniLengthFormat.Format(Parse("1e-29"),true),
                Is.EqualTo("1.26e-29 m"),
                "科学表記は入力文字列ではなく、Logicalへ量子化された正本値を表示します。");
            Assert.That(OmniLengthFormat.Format(Omni.Logical.Scalar.Zero,true),Is.EqualTo("0 m"));
            Assert.That(OmniLengthFormat.Format(Parse("9.999e5"),true),Is.EqualTo("1.00e6 m"));
            Assert.That(
                OmniLengthFormat.Format(Parse("1000"),OmniLengthUnit.Kilometre,true),
                Is.EqualTo("1.00e3 m"));
        }

        [Test]
        public void TryParse_UsesScalarForValueAndUnitMultiplication()
        {
            Assert.That(
                OmniLengthFormat.TryParse(
                    "1.5km",OmniLengthUnit.Metre,out Omni.Logical.Scalar metres,out OmniLengthUnit unit),
                Is.True);
            Assert.That(metres,Is.EqualTo(Parse("1500")));
            Assert.That(unit,Is.EqualTo(OmniLengthUnit.Kilometre));

            Assert.That(
                OmniLengthFormat.TryParse(
                    " 1.5 KM ",OmniLengthUnit.Metre,out metres,out OmniLengthUnit _),
                Is.True);
            Assert.That(metres,Is.EqualTo(Parse("1500")));

            Assert.That(
                OmniLengthFormat.TryParse(
                    "1km",OmniLengthUnit.Metre,out metres,out unit),
                Is.True);
            Assert.That(unit,Is.EqualTo(OmniLengthUnit.Kilometre));
            Assert.That(metres,Is.EqualTo(Parse("1000")));

            Assert.That(
                OmniLengthFormat.TryParse(
                    "1 au",OmniLengthUnit.Metre,out Omni.Logical.Scalar au,out OmniLengthUnit _),
                Is.True);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "3 ly",OmniLengthUnit.Metre,out Omni.Logical.Scalar ly,out OmniLengthUnit _),
                Is.True);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "2pc",OmniLengthUnit.Metre,out Omni.Logical.Scalar pc,out OmniLengthUnit _),
                Is.True);
            Assert.That(au,Is.EqualTo(OmniLengthFormat.ToMetres(OmniLengthUnit.AstronomicalUnit)));
            Assert.That(
                ly,
                Is.EqualTo(Multiply(Parse("3"),OmniLengthFormat.ToMetres(OmniLengthUnit.LightYear))));
            Assert.That(
                pc,
                Is.EqualTo(Multiply(Parse("2"),OmniLengthFormat.ToMetres(OmniLengthUnit.Parsec))));

            Assert.That(
                OmniLengthFormat.TryParse(
                    "1μm",OmniLengthUnit.Metre,out Omni.Logical.Scalar greek,out OmniLengthUnit _),
                Is.True);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "1µm",OmniLengthUnit.Metre,out Omni.Logical.Scalar micro,out OmniLengthUnit _),
                Is.True);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "1um",OmniLengthUnit.Metre,out Omni.Logical.Scalar ascii,out OmniLengthUnit _),
                Is.True);
            Omni.Logical.Scalar micrometre=OmniLengthFormat.ToMetres(OmniLengthUnit.Micrometre);
            Assert.That(greek,Is.EqualTo(micrometre));
            Assert.That(micro,Is.EqualTo(micrometre));
            Assert.That(ascii,Is.EqualTo(micrometre));

            Assert.That(
                OmniLengthFormat.TryParse(
                    "100",OmniLengthUnit.Kilometre,out metres,out unit),
                Is.True);
            Assert.That(metres,Is.EqualTo(Parse("1e5")));
            Assert.That(unit,Is.EqualTo(OmniLengthUnit.Kilometre));

            Assert.That(
                OmniLengthFormat.TryParse(
                    "1e-9",OmniLengthUnit.Metre,out Omni.Logical.Scalar bare,out OmniLengthUnit _),
                Is.True);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "1.5e3m",OmniLengthUnit.Kilometre,out Omni.Logical.Scalar suffixed,out OmniLengthUnit _),
                Is.True);
            Assert.That(bare,Is.EqualTo(Parse("1e-9")));
            Assert.That(suffixed,Is.EqualTo(Parse("1500")));

            Assert.That(
                OmniLengthFormat.TryParse(
                    "１．５km",OmniLengthUnit.Metre,out metres,out OmniLengthUnit _),
                Is.True);
            Assert.That(metres,Is.EqualTo(Parse("1500")));
        }

        [Test]
        public void TryParse_RejectsNonPositiveInvalidAndOutOfRangeText()
        {
            Assert.That(
                OmniLengthFormat.TryParse(
                    "0",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "-5m",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "NaN",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "Infinity",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "abc",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    string.Empty,OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    null,OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "km",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);
            Assert.That(
                OmniLengthFormat.TryParse(
                    "m",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                Is.False);

            Assert.That(
                OmniLengthFormat.TryParse(
                    "abc",OmniLengthUnit.LightYear,out Omni.Logical.Scalar metres,out OmniLengthUnit unit),
                Is.False);
            Assert.That(metres,Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(unit,Is.EqualTo(OmniLengthUnit.LightYear));
        }

        [Test]
        public void Culture_StaysInvariantForInputAndDisplay()
        {
            CultureInfo original=Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture=new CultureInfo("ja-JP");
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "0.01",OmniLengthUnit.Metre,out Omni.Logical.Scalar metres,out OmniLengthUnit _),
                    Is.True);
                Assert.That(metres,Is.EqualTo(Parse("0.01")));
                Assert.That(OmniLengthFormat.Format(Parse("1234"),false),Is.EqualTo("1.23 km"));

                Thread.CurrentThread.CurrentCulture=new CultureInfo("de-DE");
                Assert.That(OmniLengthFormat.Format(Parse("1234"),false),Is.EqualTo("1.23 km"));
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "1,5km",OmniLengthUnit.Metre,out Omni.Logical.Scalar _,out OmniLengthUnit _),
                    Is.False);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture=original;
            }
        }

        [Test]
        public void RoundTrip_StaysWithinThreeSignificantDigitTolerance()
        {
            Omni.Logical.Scalar[] samples=
            {
                Parse("1e-9"),
                Parse("2.5e-6"),
                Parse("7e-3"),
                Parse("0.5"),
                Parse("1"),
                Parse("123"),
                Parse("1234"),
                Parse("149597870700"),
                Parse("9460730472580800"),
                Parse("30856775814913673"),
                Parse("1e28"),
            };

            Omni.Logical.Scalar toleranceRatio=Parse("0.005");
            for(int i=0;i<samples.Length;i++)
            {
                Omni.Logical.Scalar source=samples[i];
                string text=OmniLengthFormat.Format(source,false);

                Assert.That(
                    OmniLengthFormat.TryParse(
                        text,OmniLengthUnit.Metre,out Omni.Logical.Scalar parsed,out OmniLengthUnit _),
                    Is.True,
                    $"'{text}' を解析できませんでした（元の値 {source}）。");
                Assert.That(
                    Omni.Logical.Scalar.TrySubtract(parsed,source,out Omni.Logical.Scalar difference),
                    Is.True);
                Assert.That(TryMagnitude(difference,out Omni.Logical.Scalar error),Is.True);
                Assert.That(
                    Omni.Logical.Scalar.TryMultiply(source,toleranceRatio,out Omni.Logical.Scalar tolerance),
                    Is.True);
                Assert.That(
                    error<=tolerance,
                    Is.True,
                    $"'{text}' の往復で誤差が有効数字3桁を超えました（元の値 {source}）。");
            }
        }

        [Test]
        public void OverlayFormat_UsesThreeDigitScientificNotation()
        {
            Assert.That(OmniLengthFormat.FormatOverlay(Parse("1e28")), Is.EqualTo("1.00e28"));
            Assert.That(OmniLengthFormat.FormatOverlay(Parse("-1.234e4")), Is.EqualTo("-1.23e4"));
            Assert.That(OmniLengthFormat.FormatOverlay(Omni.Logical.Scalar.Zero), Is.EqualTo("0"));
            Assert.That(OmniLengthFormat.FormatOverlay(Parse("1e3"), "m/s"), Is.EqualTo("1.00e3"));
        }

        [Test]
        public void OverlayExactFormat_RoundTripsScalarRaw()
        {
            Assert.That(
                Omni.Logical.Scalar.TryNegate(
                    Omni.Logical.Precision.CurrentResolution, out Omni.Logical.Scalar source),
                Is.True);
            string text=OmniLengthFormat.FormatExactOverlay(source);
            Assert.That(OmniLengthFormat.TryParseOverlay(text, true, true, out Omni.Logical.Scalar parsed), Is.True);
            Assert.That(parsed.Raw, Is.EqualTo(source.Raw));
        }

        [Test]
        public void OverlayParser_AcceptsScientificSiAndSpeedSuffixes()
        {
            Assert.That(OmniLengthFormat.TryParseOverlay("1e9", false, false, out Omni.Logical.Scalar science), Is.True);
            Assert.That(OmniLengthFormat.TryParseOverlay("1G", false, false, out Omni.Logical.Scalar prefix), Is.True);
            Assert.That(OmniLengthFormat.TryParseOverlay("1Gm", false, false, out Omni.Logical.Scalar prefixMetre), Is.True);
            Assert.That(science, Is.EqualTo(Parse("1e9")));
            Assert.That(prefix, Is.EqualTo(science));
            Assert.That(prefixMetre, Is.EqualTo(science));
            Assert.That(OmniLengthFormat.TryParseOverlay("1m", false, false, out Omni.Logical.Scalar milli), Is.True);
            Assert.That(milli, Is.EqualTo(Parse("1e-3")));
            Assert.That(OmniLengthFormat.TryParseOverlay("1 m", false, false, out Omni.Logical.Scalar metre), Is.True);
            Assert.That(metre, Is.EqualTo(Omni.Logical.Scalar.One));
            Assert.That(OmniLengthFormat.TryParseOverlay("1Gm/s", false, false, out Omni.Logical.Scalar speed), Is.True);
            Assert.That(speed, Is.EqualTo(science));
            Assert.That(OmniLengthFormat.TryParseOverlay("-2m", true, true, out Omni.Logical.Scalar negative), Is.True);
            Assert.That(negative, Is.EqualTo(Parse("-2e-3")));
            Assert.That(
                OmniLengthFormat.TryParseOverlay(
                    "2e3m", false, false, out Omni.Logical.Scalar scientificMilli),
                Is.True);
            Assert.That(scientificMilli, Is.EqualTo(Parse("2")));
            Assert.That(OmniLengthFormat.TryParseOverlay("0", false, true, out Omni.Logical.Scalar zero), Is.True);
            Assert.That(zero, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(OmniLengthFormat.TryParseOverlay("1g", false, false, out _), Is.False);
            Assert.That(OmniLengthFormat.TryParseOverlay("-1", false, false, out _), Is.False);
            Assert.That(OmniLengthFormat.TryParseOverlay("\uff11\uff0e\uff15\u03bcm", false, false, out Omni.Logical.Scalar micro), Is.True);
            Assert.That(micro, Is.EqualTo(Parse("1.5e-6")));
        }

        private static Omni.Logical.Scalar Parse(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value),Is.True);
            return value;
        }

        private static Omni.Logical.Scalar Multiply(Omni.Logical.Scalar left,Omni.Logical.Scalar right)
        {
            Assert.That(Omni.Logical.Scalar.TryMultiply(left,right,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private static bool TryMagnitude(Omni.Logical.Scalar value,out Omni.Logical.Scalar magnitude)
        {
            if(!value.IsNegative)
            {
                magnitude=value;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(value,out magnitude);
        }
    }
}
