using NUnit.Framework;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// HUD(EarthToMoonHud)の言語を検証します。言語は実行環境に従い(Editorは Editor の言語、Playerは OS の言語)、Web(WebGPU)は英語のみです。
    /// 英語の文字列はASCIIだけにします(内蔵フォントで欠ける記号を出さない)。
    /// </summary>
    public sealed class EarthToMoonHudTests{
        private const string LocalePreferenceKey="Omni.L10n.Locale";
        private string m_PreviousLocale;

        [SetUp]
        public void SetUp(){m_PreviousLocale=EditorPrefs.GetString(LocalePreferenceKey,string.Empty);}

        [TearDown]
        public void TearDown(){OmniL10n.SetLocale(m_PreviousLocale);}

        [Test]
        public void EnglishTextIsCompleteAndAscii(){
            {
                //英語の章名・字幕は日本語と同じ数だけあり、空でなく、ASCIIだけである
                Assert.That(EarthToMoonRideModel.TitlesEnglish.Length,Is.EqualTo(EarthToMoonRideModel.Titles.Length));
                Assert.That(EarthToMoonRideModel.CaptionsEnglish.Length,Is.EqualTo(EarthToMoonRideModel.Captions.Length));
                Assert.That(EarthToMoonRideModel.Titles.Length,Is.EqualTo(EarthToMoonRideModel.ChapterTimes.Length));
                foreach(string text in EarthToMoonRideModel.TitlesEnglish){AssertAscii(text);}
                foreach(string text in EarthToMoonRideModel.CaptionsEnglish){AssertAscii(text);}
            }
        }

        [Test]
        public void TextFollowsLanguage(){
            {
                //本編・月側確認の両方で、章名と字幕が言語で切り替わる(アセットに焼き込んだ日本語ではなく章番号から引く)
                var main=ScriptableObject.CreateInstance<EarthToMoonDefinition>();
                var preview=ScriptableObject.CreateInstance<EarthToMoonDefinition>();
                try{
                    main.ConfigureJourney(false);preview.ConfigureJourney(true);
                    Assert.That(main.ChapterAt(2),Is.EqualTo(2));
                    Assert.That(preview.ChapterAt(0),Is.EqualTo(EarthToMoonRideModel.PreviewFirstChapter));
                    OmniL10n.SetLocale("en");
                    Assert.That(main.TitleAt(0),Is.EqualTo(EarthToMoonRideModel.TitlesEnglish[0]));
                    Assert.That(preview.CaptionAt(0),Is.EqualTo(EarthToMoonRideModel.CaptionsEnglish[EarthToMoonRideModel.PreviewFirstChapter]));
                    OmniL10n.SetLocale("ja");
                    Assert.That(main.TitleAt(0),Is.EqualTo(EarthToMoonRideModel.Titles[0]));
                    Assert.That(preview.CaptionAt(0),Is.EqualTo(EarthToMoonRideModel.Captions[EarthToMoonRideModel.PreviewFirstChapter]));
                }finally{
                    Object.DestroyImmediate(main);Object.DestroyImmediate(preview);
                }
            }
        }

        [Test]
        public void ResolveLanguage(){
            {
                //引数が最優先、無ければ実行環境。Webは引数に関わらず英語
                Assert.That(EarthToMoonText.Resolve("",true,false),Is.True);
                Assert.That(EarthToMoonText.Resolve("",false,false),Is.False);
                Assert.That(EarthToMoonText.Resolve("en",true,false),Is.False);
                Assert.That(EarthToMoonText.Resolve("EN",true,false),Is.False);
                Assert.That(EarthToMoonText.Resolve("ja",false,false),Is.True);
                Assert.That(EarthToMoonText.Resolve("ja",true,true),Is.False);
                Assert.That(EarthToMoonText.Resolve("",true,true),Is.False);
                Assert.That(EarthToMoonText.Resolve("fr",true,false),Is.True);
            }
        }

        private static void AssertAscii(string text){
            Assert.That(text,Is.Not.Empty);
            foreach(char character in text){Assert.That((int)character,Is.InRange(32,126),"ASCIIでない文字: "+text);}
        }
    }
}
