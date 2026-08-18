using System.Globalization;
using System.Threading;
using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniLengthFormat"/>の表示・入力変換のテストです。
    /// </summary>
    /// <remarks>
    /// このプロジェクトは日本語ロケールで動くため、カルチャ依存の書式が混入すると
    /// 小数点がカンマになって静かに壊れます（過去に生成物が<c>0,01</c>になる不具合を
    /// 踏んでいます）。<see cref="Culture"/>のテストはその回帰防止です。
    /// </remarks>
    [TestFixture]
    public class OmniLengthFormatTests
    {
        [Test]
        public void ToMetres()
        {
            {
                //十進接頭辞は定義どおり
                Assert.That(
                    OmniLengthFormat.ToMetres(OmniLengthUnit.Nanometre),
                    Is.EqualTo(1.0e-9).Within(1e-24));
                Assert.That(
                    OmniLengthFormat.ToMetres(OmniLengthUnit.Metre),Is.EqualTo(1.0));
                Assert.That(
                    OmniLengthFormat.ToMetres(OmniLengthUnit.Kilometre),Is.EqualTo(1.0e3));
            }
            {
                //天文単位系は定義値。光年はユリウス年基準
                Assert.That(
                    OmniLengthFormat.ToMetres(OmniLengthUnit.AstronomicalUnit),
                    Is.EqualTo(1.495978707e11));
                Assert.That(
                    OmniLengthFormat.ToMetres(OmniLengthUnit.LightYear),
                    Is.EqualTo(9.4607304725808e15));
            }
            {
                //1パーセクは(648000/π)天文単位
                double expected=648000.0/System.Math.PI*1.495978707e11;
                Assert.That(
                    OmniLengthFormat.ToMetres(OmniLengthUnit.Parsec),
                    Is.EqualTo(expected).Within(expected*1e-12));
            }
        }

        [Test]
        public void ResolveAutoUnit()
        {
            {
                //各単位のちょうどの値は、その単位を選ぶ
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.0e-9),
                    Is.EqualTo(OmniLengthUnit.Nanometre));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.0e-6),
                    Is.EqualTo(OmniLengthUnit.Micrometre));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.0),Is.EqualTo(OmniLengthUnit.Metre));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.0e3),
                    Is.EqualTo(OmniLengthUnit.Kilometre));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.495978707e11),
                    Is.EqualTo(OmniLengthUnit.AstronomicalUnit));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(9.4607304725808e15),
                    Is.EqualTo(OmniLengthUnit.LightYear));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(3.0856775814913673e16),
                    Is.EqualTo(OmniLengthUnit.Parsec));
            }
            {
                //境界の直前は1つ下の単位に留まる
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(999.0),Is.EqualTo(OmniLengthUnit.Metre));
            }
            {
                //表現範囲の外側は端の単位で頭打ちにする
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.0e-40),
                    Is.EqualTo(OmniLengthUnit.Nanometre));
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(1.0e30),Is.EqualTo(OmniLengthUnit.Parsec));
            }
            {
                //符号は単位選択に影響しない
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(-1500.0),
                    Is.EqualTo(OmniLengthUnit.Kilometre));
            }
            {
                //非有限はメートルへ落とす
                Assert.That(
                    OmniLengthFormat.ResolveAutoUnit(double.NaN),
                    Is.EqualTo(OmniLengthUnit.Metre));
            }
        }

        [Test]
        public void Format()
        {
            {
                //有効数字3桁。桁が変わっても情報量が一定になる
                Assert.That(OmniLengthFormat.Format(1234.0,false),Is.EqualTo("1.23 km"));
                Assert.That(OmniLengthFormat.Format(12.34,false),Is.EqualTo("12.3 m"));
                Assert.That(OmniLengthFormat.Format(123.4,false),Is.EqualTo("123 m"));
            }
            {
                //丸めで桁が繰り上がる値でも4桁にならない。
                //単位を選ぶ前にメートルのまま丸めることでこれが成立する
                Assert.That(OmniLengthFormat.Format(999.7,false),Is.EqualTo("1.00 km"));
            }
            {
                //微小側も同じ規則
                Assert.That(OmniLengthFormat.Format(1.0e-9,false),Is.EqualTo("1.00 nm"));
                Assert.That(OmniLengthFormat.Format(0.5,false),Is.EqualTo("50.0 cm"));
            }
            {
                //0は単位付きでそのまま出す
                Assert.That(OmniLengthFormat.Format(0.0,false),Is.EqualTo("0 m"));
            }
            {
                //非有限は表示できない印にする
                Assert.That(
                    OmniLengthFormat.Format(double.NaN,false),
                    Is.EqualTo(OmniLengthFormat.UnavailableText));
                Assert.That(
                    OmniLengthFormat.Format(double.PositiveInfinity,false),
                    Is.EqualTo(OmniLengthFormat.UnavailableText));
            }
            {
                //単位の定義値ちょうどはその単位で表す。
                //「メートルのまま丸めてから単位を選ぶ」実装では9.46e15へ丸まって
                //光年の定義値をわずかに下回り、"63236 au"になってしまう
                Assert.That(
                    OmniLengthFormat.Format(9.4607304725808e15,false),Is.EqualTo("1.00 ly"));
            }
            {
                //単位の一覧で表しきれない大きさは、単位を保ったまま指数表記へ落とす。
                //固定小数点のままだと1e28が"324077928944 pc"（12桁）になり、
                //1e-40は小数桁の頭打ちで"0.000000000000000"と値が消える
                Assert.That(
                    OmniLengthFormat.Format(1.0e28,false),Is.EqualTo("3.24e11 pc"));
                Assert.That(
                    OmniLengthFormat.Format(1.0e-40,false),Is.EqualTo("1.00e-31 nm"));
            }
            {
                //kmとauの間は8桁空いているので、自動単位でも指数表記になる区間が残る
                Assert.That(
                    OmniLengthFormat.Format(1.0e10,false),Is.EqualTo("1.00e7 km"));
            }
            {
                //単位を指定すると自動選択より優先される。
                //指定単位でも有効数字3桁の規則は同じなので、整数部が4桁になる値は指数表記
                Assert.That(
                    OmniLengthFormat.Format(1500.0,OmniLengthUnit.Metre,false),
                    Is.EqualTo("1.50e3 m"));
                Assert.That(
                    OmniLengthFormat.Format(0.5,OmniLengthUnit.Metre,false),
                    Is.EqualTo("0.500 m"));
            }
            {
                //科学表記では単位をメートルへ統一する
                Assert.That(OmniLengthFormat.Format(1.23e9,true),Is.EqualTo("1.23e9 m"));
                Assert.That(OmniLengthFormat.Format(1.0e-9,true),Is.EqualTo("1.00e-9 m"));
                Assert.That(OmniLengthFormat.Format(0.0,true),Is.EqualTo("0 m"));
            }
            {
                //仮数の丸めで10になる値は指数を1つ繰り上げる
                Assert.That(OmniLengthFormat.Format(9.999e5,true),Is.EqualTo("1.00e6 m"));
            }
            {
                //科学表記は指定単位を無視する
                Assert.That(
                    OmniLengthFormat.Format(1000.0,OmniLengthUnit.Kilometre,true),
                    Is.EqualTo("1.00e3 m"));
            }
        }

        [Test]
        public void TryParse()
        {
            {
                //単位付きの入力
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "1.5km",OmniLengthUnit.Metre,out double metres,out OmniLengthUnit unit),
                    Is.True);
                Assert.That(metres,Is.EqualTo(1500.0).Within(1e-9));
                Assert.That(unit,Is.EqualTo(OmniLengthUnit.Kilometre));
            }
            {
                //単位の前後の空白と大文字小文字を許す
                Assert.That(
                    OmniLengthFormat.TryParse(
                        " 1.5 KM ",OmniLengthUnit.Metre,out double metres,out OmniLengthUnit _),
                    Is.True);
                Assert.That(metres,Is.EqualTo(1500.0).Within(1e-9));
            }
            {
                //長い接尾辞が先に一致する。kmのmだけを拾ってはいけない
                OmniLengthFormat.TryParse(
                    "1km",OmniLengthUnit.Metre,out double metres,out OmniLengthUnit unit);

                Assert.That(unit,Is.EqualTo(OmniLengthUnit.Kilometre));
                Assert.That(metres,Is.EqualTo(1000.0).Within(1e-9));
            }
            {
                //天文単位系
                OmniLengthFormat.TryParse(
                    "1 au",OmniLengthUnit.Metre,out double au,out OmniLengthUnit _);
                OmniLengthFormat.TryParse(
                    "3 ly",OmniLengthUnit.Metre,out double ly,out OmniLengthUnit _);
                OmniLengthFormat.TryParse(
                    "2pc",OmniLengthUnit.Metre,out double pc,out OmniLengthUnit _);

                Assert.That(au,Is.EqualTo(1.495978707e11).Within(1.0));
                Assert.That(ly,Is.EqualTo(3.0*9.4607304725808e15).Within(1.0e6));
                Assert.That(pc,Is.EqualTo(2.0*3.0856775814913673e16).Within(1.0e6));
            }
            {
                //マイクロはU+00B5・U+03BC・umのどれでも受け付ける
                OmniLengthFormat.TryParse(
                    "1μm",OmniLengthUnit.Metre,out double greek,out OmniLengthUnit _);
                OmniLengthFormat.TryParse(
                    "1µm",OmniLengthUnit.Metre,out double micro,out OmniLengthUnit _);
                OmniLengthFormat.TryParse(
                    "1um",OmniLengthUnit.Metre,out double ascii,out OmniLengthUnit _);

                Assert.That(greek,Is.EqualTo(1.0e-6).Within(1e-18));
                Assert.That(micro,Is.EqualTo(1.0e-6).Within(1e-18));
                Assert.That(ascii,Is.EqualTo(1.0e-6).Within(1e-18));
            }
            {
                //単位なしは直前の入力単位を引き継ぐ。表示が1.00 kmのとき100と打てば100 km
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "100",OmniLengthUnit.Kilometre,
                        out double metres,out OmniLengthUnit unit),
                    Is.True);
                Assert.That(metres,Is.EqualTo(1.0e5).Within(1e-6));
                Assert.That(unit,Is.EqualTo(OmniLengthUnit.Kilometre));
            }
            {
                //指数表記は単位の有無どちらでも通る
                OmniLengthFormat.TryParse(
                    "1e-9",OmniLengthUnit.Metre,out double bare,out OmniLengthUnit _);
                OmniLengthFormat.TryParse(
                    "1.5e3m",OmniLengthUnit.Kilometre,out double suffixed,out OmniLengthUnit _);

                Assert.That(bare,Is.EqualTo(1.0e-9).Within(1e-21));
                Assert.That(suffixed,Is.EqualTo(1500.0).Within(1e-9));
            }
            {
                //全角で確定された入力も読み替える
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "１．５km",OmniLengthUnit.Metre,
                        out double metres,out OmniLengthUnit _),
                    Is.True);
                Assert.That(metres,Is.EqualTo(1500.0).Within(1e-9));
            }
            {
                //0・負数・解析不能・空文字は拒否し、出力を書き換えない
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "0",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "-5m",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "abc",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
                Assert.That(
                    OmniLengthFormat.TryParse(
                        null,OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
            }
            {
                //単位だけの入力は数値が無いので拒否する
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "km",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
                Assert.That(
                    OmniLengthFormat.TryParse(
                        "m",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                    Is.False);
            }
            {
                //拒否したときは引き継ぎ単位を保ったまま返す
                OmniLengthFormat.TryParse(
                    "abc",OmniLengthUnit.LightYear,out double metres,out OmniLengthUnit unit);

                Assert.That(metres,Is.EqualTo(0.0));
                Assert.That(unit,Is.EqualTo(OmniLengthUnit.LightYear));
            }
        }

        [Test]
        public void Culture()
        {
            //日本語ロケールでも小数点はピリオドとして解釈・出力する。
            //カルチャ依存の書式が混入すると、0.01が0,01になって静かに壊れる。
            CultureInfo original=Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture=new CultureInfo("ja-JP");
                {
                    Assert.That(
                        OmniLengthFormat.TryParse(
                            "0.01",OmniLengthUnit.Metre,
                            out double metres,out OmniLengthUnit _),
                        Is.True);
                    Assert.That(metres,Is.EqualTo(0.01).Within(1e-12));
                }
                {
                    Assert.That(OmniLengthFormat.Format(1234.0,false),Is.EqualTo("1.23 km"));
                }

                //小数点にカンマを使うロケールでも同じ結果になる
                Thread.CurrentThread.CurrentCulture=new CultureInfo("de-DE");
                {
                    Assert.That(OmniLengthFormat.Format(1234.0,false),Is.EqualTo("1.23 km"));
                    Assert.That(
                        OmniLengthFormat.TryParse(
                            "1,5km",OmniLengthUnit.Metre,out double _,out OmniLengthUnit _),
                        Is.False);
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture=original;
            }
        }

        [Test]
        public void RoundTrip()
        {
            //表示した文字列をそのまま入力へ戻せる。有効数字3桁ぶんの誤差は許容する。
            double[] samples=
            {
                1.0e-9,2.5e-6,7.0e-3,0.5,1.0,123.0,1234.0,
                1.495978707e11,9.4607304725808e15,3.0856775814913673e16,1.0e28,
            };

            for(int i=0;i<samples.Length;i++)
            {
                double source=samples[i];
                string text=OmniLengthFormat.Format(source,false);

                Assert.That(
                    OmniLengthFormat.TryParse(
                        text,OmniLengthUnit.Metre,out double parsed,out OmniLengthUnit _),
                    Is.True,
                    $"'{text}' を解析できませんでした（元の値 {source}）。");
                Assert.That(
                    parsed,Is.EqualTo(source).Within(System.Math.Abs(source)*5.0e-3),
                    $"'{text}' の往復で誤差が有効数字3桁を超えました（元の値 {source}）。");
            }
        }
    }
}
