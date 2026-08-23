using NUnit.Framework;
using Omni.Localization;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniL10n"/>のロケール解決・翻訳APIのテストです。
    /// </summary>
    /// <remarks>
    /// ロケールは静的状態なので、他のテストへ持ち越さないよう
    /// <see cref="SetUp"/>の最初で退避し<see cref="TearDown"/>で必ず復元します。
    /// </remarks>
    [TestFixture]
    public sealed class OmniL10nTests
    {
        private string m_PreviousLocale;

        [SetUp]
        public void SetUp()
        {
            m_PreviousLocale = OmniL10n.CurrentLocale;
        }

        [TearDown]
        public void TearDown()
        {
            OmniL10n.SetLocale(m_PreviousLocale);
        }

        [Test]
        public void Changed()
        {
            //SetLocaleでの変更が必ず1回以上通知されることのテスト
            int callCount = 0;
            void Handler() => callCount++;

            OmniL10n.Changed += Handler;
            try
            {
                OmniL10n.SetLocale("en");
                OmniL10n.SetLocale("ja");
                Assert.That(callCount, Is.GreaterThanOrEqualTo(1));
            }
            finally
            {
                OmniL10n.Changed -= Handler;
            }
        }

        [Test]
        public void CurrentLocale()
        {
            //SetLocaleで明示指定した値がそのまま反映されることのテスト
            OmniL10n.SetLocale("fr");
            Assert.That(OmniL10n.CurrentLocale, Is.EqualTo("fr"));
        }

        [Test]
        public void AvailableLocales()
        {
            {
                //"en"は常に含まれることのテスト(msgidの言語なのでカタログ不要)
                Assert.That(OmniL10n.AvailableLocales, Does.Contain("en"));
            }
            {
                //ja.poが実在する場合は"ja"も含まれることのテスト
                Assert.That(OmniL10n.AvailableLocales, Does.Contain("ja"));
            }
        }

        [Test]
        public void SetLocale()
        {
            {
                //空文字(自動)にしても例外を投げず、何らかのロケールへ解決されることのテスト
                OmniL10n.SetLocale(string.Empty);
                Assert.That(OmniL10n.CurrentLocale, Is.Not.Null);
            }
            {
                //明示指定したロケールがCurrentLocaleへ反映されることのテスト
                OmniL10n.SetLocale("en");
                Assert.That(OmniL10n.CurrentLocale, Is.EqualTo("en"));
            }
        }

        [Test]
        public void Reload()
        {
            //Reloadしても明示指定したロケールは変わらないことのテスト
            OmniL10n.SetLocale("ja");
            OmniL10n.Reload();
            Assert.That(OmniL10n.CurrentLocale, Is.EqualTo("ja"));
        }

        [Test]
        public void Tr_SingleArgument()
        {
            {
                //"en"はカタログを持たないため、常にmsgidをそのまま返すことのテスト
                OmniL10n.SetLocale("en");
                Assert.That(OmniL10n.Tr("Language"), Is.EqualTo("Language"));
            }
            {
                //ja.poに実在する対訳が返ることのテスト
                OmniL10n.SetLocale("ja");
                Assert.That(OmniL10n.Tr("Language"), Is.EqualTo("言語"));
            }
            {
                //未知のロケール(該当.po無し)ではmsgidへフォールバックすることのテスト
                OmniL10n.SetLocale("xx-unknown");
                Assert.That(OmniL10n.Tr("Language"), Is.EqualTo("Language"));
            }
            {
                //null/空文字はそのまま返すことのテスト
                Assert.That(OmniL10n.Tr((string)null), Is.Null);
                Assert.That(OmniL10n.Tr(string.Empty), Is.EqualTo(string.Empty));
            }
        }

        [Test]
        public void Tr_WithFormatArgs()
        {
            {
                //msgidを書式文字列としてargsを埋め込むことのテスト
                OmniL10n.SetLocale("en");
                Assert.That(OmniL10n.Tr("{0} of {1}", 1, 3), Is.EqualTo("1 of 3"));
            }
            {
                //訳文の{0}位置にもargsが正しく埋め込まれることのテスト
                OmniL10n.SetLocale("ja");
                Assert.That(
                    OmniL10n.Tr("Skipped because path={0}", "Native"),
                    Is.EqualTo("経路=Nativeのためスキップ"));
            }
        }

        [Test]
        public void TrCtx()
        {
            {
                //未登録の(context,id)組はidそのままへフォールバックすることのテスト
                OmniL10n.SetLocale("ja");
                Assert.That(
                    OmniL10n.TrCtx("nonexistent-context", "Language"), Is.EqualTo("Language"));
            }
            {
                //null/空文字はそのまま返すことのテスト
                Assert.That(OmniL10n.TrCtx("ctx", string.Empty), Is.EqualTo(string.Empty));
            }
        }

        [Test]
        public void TrContent()
        {
            {
                //ラベル・ツールチップ両方が翻訳されることのテスト
                OmniL10n.SetLocale("ja");
                GUIContent content = OmniL10n.TrContent(
                    "Language",
                    "The display language for Omni's own UI. " +
                    "\"Auto\" follows the Unity Editor language setting.");

                Assert.That(content.text, Is.EqualTo("言語"));
                Assert.That(
                    content.tooltip,
                    Is.EqualTo("Omni独自UIの表示言語です。「自動」はUnity Editorの言語設定に追従します。"));
            }
            {
                //tooltipを省略したときは空文字になることのテスト
                GUIContent content = OmniL10n.TrContent("Language");
                Assert.That(content.tooltip, Is.EqualTo(string.Empty));
            }
        }

        [Test]
        public void NativeLanguageName()
        {
            {
                //既知のロケールコードは自言語表記を返すことのテスト
                Assert.That(OmniL10n.NativeLanguageName("ja"), Is.EqualTo("日本語"));
                Assert.That(OmniL10n.NativeLanguageName("en"), Is.EqualTo("English"));
            }
            {
                //未知のロケールコードはそのまま返すことのテスト
                Assert.That(OmniL10n.NativeLanguageName("xx"), Is.EqualTo("xx"));
            }
        }
    }
}
