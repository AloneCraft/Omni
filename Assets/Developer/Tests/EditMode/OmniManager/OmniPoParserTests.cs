using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Localization;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniPoParser"/>のgettext .poサブセット解釈のテストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniPoParserTests
    {
        [Test]
        public void Parse()
        {
            {
                //単純な1エントリのテスト
                Dictionary<string, string> catalog = OmniPoParser.Parse(
                    "msgid \"Hello\"\nmsgstr \"こんにちは\"\n");

                Assert.That(catalog["Hello"], Is.EqualTo("こんにちは"));
            }
            {
                //複数行の隣接文字列(msgid/msgstr双方)が連結されることのテスト
                string text =
                    "msgid \"\"\n\"line1\\n\"\n\"line2\"\nmsgstr \"\"\n\"行1\\n\"\n\"行2\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(catalog["line1\nline2"], Is.EqualTo("行1\n行2"));
            }
            {
                //エスケープ(\n \t \" \\)が正しく戻ることのテスト
                string text =
                    "msgid \"a\\tb\\nc\\\"d\\\\e\"\nmsgstr \"A\\tB\\nC\\\"D\\\\E\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(catalog["a\tb\nc\"d\\e"], Is.EqualTo("A\tB\nC\"D\\E"));
            }
            {
                //msgctxtがcontext+ContextSeparator+idというキーへ写ることのテスト
                string text =
                    "msgctxt \"menu\"\nmsgid \"Open\"\nmsgstr \"開く\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(
                    catalog["menu" + OmniPoParser.ContextSeparator + "Open"], Is.EqualTo("開く"));
                Assert.That(catalog.ContainsKey("Open"), Is.False);
            }
            {
                //#, fuzzyエントリは訳として採用しないことのテスト
                string text =
                    "#, fuzzy\nmsgid \"Draft\"\nmsgstr \"下書き\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(catalog.ContainsKey("Draft"), Is.False);
            }
            {
                //#~の廃止エントリは読まないことのテスト
                string text =
                    "#~ msgid \"Removed\"\n#~ msgstr \"削除済み\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(catalog.ContainsKey("Removed"), Is.False);
            }
            {
                //msgid ""(ヘッダ)を通常エントリとして拾わないことのテスト
                string text =
                    "msgid \"\"\nmsgstr \"Content-Type: text/plain\\n\"\n\n" +
                    "msgid \"Real\"\nmsgstr \"本物\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(catalog.ContainsKey(string.Empty), Is.False);
                Assert.That(catalog["Real"], Is.EqualTo("本物"));
            }
            {
                //空文字・nullは空の辞書を返すことのテスト
                Assert.That(OmniPoParser.Parse(string.Empty), Is.Empty);
                Assert.That(OmniPoParser.Parse(null), Is.Empty);
            }
        }

        [Test]
        public void ParseEntries()
        {
            {
                //msgctxt/msgid/msgstrを分離したまま列挙することのテスト
                string text =
                    "msgctxt \"menu\"\nmsgid \"Open\"\nmsgstr \"開く\"\n\n" +
                    "msgid \"Close\"\nmsgstr \"閉じる\"\n";
                List<OmniPoParser.Entry> entries = OmniPoParser.ParseEntries(text).ToList();

                Assert.That(entries.Count, Is.EqualTo(2));
                Assert.That(entries[0].Context, Is.EqualTo("menu"));
                Assert.That(entries[0].Id, Is.EqualTo("Open"));
                Assert.That(entries[0].Value, Is.EqualTo("開く"));
                Assert.That(entries[1].Context, Is.Null);
                Assert.That(entries[1].Id, Is.EqualTo("Close"));
            }
        }

        [Test]
        public void Escape()
        {
            {
                //Escape()した結果をParse()に通すと元へ戻ることの往復テスト
                string original = "a\tb\nc\"d\\e";
                string text = $"msgid \"key\"\nmsgstr \"{OmniPoParser.Escape(original)}\"\n";
                Dictionary<string, string> catalog = OmniPoParser.Parse(text);

                Assert.That(catalog["key"], Is.EqualTo(original));
            }
        }
    }
}
