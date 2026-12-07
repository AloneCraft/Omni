using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
        public void IsJapaneseEnvironment()
        {
            //Editorではデモ起動言語がEditor(Omni表示言語)に追従し、日本語だけが真になることのテスト
            OmniL10n.SetLocale("ja");
            Assert.That(OmniL10n.IsJapaneseEnvironment(), Is.True);
            OmniL10n.SetLocale("en");
            Assert.That(OmniL10n.IsJapaneseEnvironment(), Is.False);
            OmniL10n.SetLocale("fr");
            Assert.That(OmniL10n.IsJapaneseEnvironment(), Is.False);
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
        public void Tr_SourceLiteralsHaveJapaneseCatalogEntries()
        {
            //UB-045／UB-046。コードのTr原文リテラルがja.poのmsgidにあることのテスト。
            //一度も訳していない原文は許可リストで明示し、原文を変えてja.poが追随しない漏れと、新しい未翻訳を検出します
            string omniRoot = Path.Combine(Application.dataPath, "Omni", "Core");
            HashSet<string> msgids = ReadRawMsgids(Path.Combine(omniRoot, "Localization~", "ja.po"));
            HashSet<string> allowed = new HashSet<string>(
                File.ReadAllLines(
                        Path.Combine(Application.dataPath, "Omni", "Development", "Tests", "EditMode", "OmniManager",
                            "OmniL10nUntranslatedSourceLiterals.txt"),
                        Encoding.UTF8)
                    .Where(line => line.Length > 0),
                StringComparer.Ordinal);
            List<string> missing = new List<string>();
            foreach (string path in new[] { omniRoot, Path.Combine(Application.dataPath, "Omni", "Demos") }
                         .SelectMany(root => Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)))
            {
                if (Path.GetDirectoryName(path).Replace('\\', '/').Contains("/Tests"))
                {
                    continue;
                }

                string source = File.ReadAllText(path, Encoding.UTF8);
                foreach (Match call in s_TrCall.Matches(source))
                {
                    string literal = JoinLiterals(call.Groups["text"].Value);
                    if (!msgids.Contains(literal) && !allowed.Contains(literal))
                    {
                        missing.Add($"{Path.GetFileName(path)}: {literal}");
                    }
                }
            }

            Assert.That(
                missing,
                Is.Empty,
                "ja.poに無いTr原文（原文を変えたらja.poのmsgidも直す。訳さない原文は許可リストへ）:\n" +
                string.Join("\n", missing));
        }

        private const string LiteralPattern = @"""(?:[^""\\\n]|\\.)*""";

        private static readonly Regex s_TrCall = new Regex(
            @"OmniL10n\.(?:Tr|TrContent)\s*\(\s*(?<text>(?:" + LiteralPattern + @"\s*\+\s*)*" + LiteralPattern + @")" +
            @"|OmniL10n\.TrCtx\s*\(\s*" + LiteralPattern + @"\s*,\s*(?<text>(?:" + LiteralPattern + @"\s*\+\s*)*" +
            LiteralPattern + @")");

        private static readonly Regex s_Literal = new Regex(LiteralPattern);

        private static readonly Regex s_PoKeyword = new Regex(@"^(?<key>msgctxt|msgid|msgstr)\s+""(?<value>.*)""\s*$");

        private static readonly Regex s_PoContinuation = new Regex(@"^""(?<value>.*)""\s*$");

        private static string JoinLiterals(string text)
        {
            StringBuilder joined = new StringBuilder();
            foreach (Match literal in s_Literal.Matches(text))
            {
                joined.Append(literal.Value, 1, literal.Value.Length - 2);
            }

            return joined.ToString();
        }

        // .poの行をエスケープしたまま連結し、コードのリテラルと同じ表記で比べます。
        private static HashSet<string> ReadRawMsgids(string path)
        {
            HashSet<string> msgids = new HashSet<string>(StringComparer.Ordinal);
            string current = null;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                Match keyword = s_PoKeyword.Match(line);
                if (keyword.Success)
                {
                    string key = keyword.Groups["key"].Value;
                    if (key == "msgid")
                    {
                        current = keyword.Groups["value"].Value;
                    }
                    else
                    {
                        if (key == "msgstr" && current != null)
                        {
                            msgids.Add(current);
                        }

                        current = null;
                    }

                    continue;
                }

                Match continuation = s_PoContinuation.Match(line);
                if (continuation.Success && current != null)
                {
                    current += continuation.Groups["value"].Value;
                }
            }

            return msgids;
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
