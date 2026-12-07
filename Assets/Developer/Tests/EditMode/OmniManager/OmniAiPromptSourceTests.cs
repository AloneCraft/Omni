using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// プロンプトの単一の正本（<c>Documentation/CustomShaderAiPrompt.md</c>）から、目印の間の本文と節を取り出せること、
    /// 規則1〜14と振り分けA〜Iが揃っていること、文書の主張が機械判定の定義（規則5と J3）とずれていないことを確かめます。
    /// </summary>
    public sealed class OmniAiPromptSourceTests
    {
        private static OmniAiPromptSource LoadReal()
        {
            Assert.IsTrue(OmniAiPromptSource.TryLoad(out OmniAiPromptSource source, out string error), error);
            return source;
        }

        // ── 実際の文書 ─────────────────────────────────────────────

        [Test]
        public void RealDocument_ResolvesThroughProductPathsAndLoads()
        {
            string path = OmniProductPaths.CombineAbsolute(OmniAiPromptSource.RelativePath);
            Assert.IsTrue(File.Exists(path), path);
            Assert.IsNotNull(LoadReal());
        }

        [Test]
        public void RealDocument_HasAllNamedSections()
        {
            OmniAiPromptSource source = LoadReal();
            foreach (string title in new[]
                     {
                         OmniAiPromptSource.SectionTarget, OmniAiPromptSource.SectionRules, OmniAiPromptSource.SectionRouting,
                         OmniAiPromptSource.SectionForbidden, OmniAiPromptSource.SectionOutput,
                     })
            {
                Assert.IsNotNull(source.Main(title), title);
                Assert.IsNotEmpty(source.Main(title).Body, title);
            }

            foreach (string title in new[]
                     {
                         OmniAiPromptSource.SectionAgentWork, OmniAiPromptSource.SectionChatAnswer, OmniAiPromptSource.SectionResultJson,
                         OmniAiPromptSource.SectionGraphViewFix, OmniAiPromptSource.SectionGraphDirect, OmniAiPromptSource.SectionGraphManual,
                     })
            {
                Assert.IsNotNull(source.Manager(title), title);
                Assert.IsNotEmpty(source.Manager(title).Body, title);
            }

            Assert.IsNotNull(source.Experimental(OmniAiPromptSource.SectionExperimentalRoute));
            Assert.IsNotEmpty(source.Preamble);
        }

        [Test]
        public void RealDocument_BodiesAreTheInsideOfTheFences()
        {
            OmniAiPromptSource source = LoadReal();
            foreach (OmniAiPromptSection section in source.MainSections.Concat(source.ManagerSections).Concat(source.ExperimentalSections))
            {
                StringAssert.DoesNotContain("````", section.Body, section.Title);
                StringAssert.DoesNotContain("omni:ai-prompt", section.Body, section.Title);
            }

            Assert.AreEqual(string.Empty, source.MainSections[0].Title, "前文が先頭の節になる");
            StringAssert.StartsWith("あなたは", source.Preamble);
        }

        [Test]
        public void RealDocument_CoversRules1To14ExactlyOnce()
        {
            string rules = LoadReal().Main(OmniAiPromptSource.SectionRules).Body;
            for (int number = 1; number <= 14; number++)
                Assert.AreEqual(1, Regex.Matches(rules, "(?m)^" + number + "\\. ").Count, "規則" + number);
            Assert.AreEqual(14, Regex.Matches(rules, "(?m)^\\d+\\. ").Count);
        }

        [Test]
        public void RealDocument_CoversRoutesAToH_AndRouteIIsExperimentalOnly()
        {
            OmniAiPromptSource source = LoadReal();
            string routing = source.Main(OmniAiPromptSource.SectionRouting).Body;
            foreach (char route in "ABCDEFGH")
                Assert.AreEqual(1, Regex.Matches(routing, "(?m)^- " + route + "\\. ").Count, "振り分け" + route);
            Assert.AreEqual(0, Regex.Matches(routing, "(?m)^- I\\. ").Count, "Iは本体に無い");

            string experimental = source.Experimental(OmniAiPromptSource.SectionExperimentalRoute).Body;
            Assert.AreEqual(1, Regex.Matches(experimental, "(?m)^- I\\. ").Count);
        }

        [Test]
        public void RealDocument_BuiltInAndHdrpAreReportOnly()
        {
            string routing = LoadReal().Main(OmniAiPromptSource.SectionRouting).Body;
            string routeB = Regex.Match(routing, "(?ms)^- B\\. .*?(?=^- [A-Z]\\. )").Value;
            StringAssert.Contains("サポート外", routeB);
            StringAssert.Contains("書き換えず", routeB);
            StringAssert.DoesNotContain("Radial Shader Substitutes", routing);

            string routeF = Regex.Match(routing, "(?ms)^- F\\. .*?(?=^- [A-Z]\\. )").Value;
            StringAssert.Contains("HDRP", routeF);
            StringAssert.Contains("サポート外", routeF);
        }

        [Test]
        public void RealDocument_Rule5ForbidsTransformWorldToHClipOutsideShadowCasterAndMeta()
        {
            string rules = LoadReal().Main(OmniAiPromptSource.SectionRules).Body;
            string rule5 = Regex.Match(rules, "(?ms)^5\\. .*?(?=^6\\. )").Value;
            Assert.IsNotEmpty(rule5);
            StringAssert.Contains("TransformWorldToHClip", rule5);
            StringAssert.Contains("ShadowCasterとMeta以外", rule5);
        }

        [Test]
        public void RealDocument_Rule5ListsEveryPatternTheMachineJudgeLooksFor()
        {
            // J3 が検出する書き方と、規則5が禁止する書き方がずれない（機械判定の条件の文も同じ一覧を持つ）。
            string rules = LoadReal().Main(OmniAiPromptSource.SectionRules).Body;
            string rule5 = Regex.Match(rules, "(?ms)^5\\. .*?(?=^6\\. )").Value;
            string conditions = OmniAiPromptBuilder.BuildMachineConditions(false);
            foreach (string pattern in new[]
                     {
                         "mul(UNITY_MATRIX_VP", "mul(UNITY_MATRIX_MVP", "UnityObjectToClipPos",
                         "GetParticleVertexPositionInputs", "TransformWorldToHClip",
                     })
            {
                StringAssert.Contains(pattern, rule5, "規則5");
                StringAssert.Contains(pattern, conditions, "機械判定の条件");
            }
        }

        [Test]
        public void RealDocument_InvariantsBulletIsExtracted()
        {
            string bullet = LoadReal().InvariantsBullet();
            StringAssert.StartsWith("- 不変にするもの", bullet);
            StringAssert.Contains("規則14", bullet, "例外の一覧まで含む");
            StringAssert.DoesNotContain("私の目的", bullet);
        }

        [Test]
        public void RealDocument_ResultJsonSpecNamesEveryField()
        {
            string spec = LoadReal().Manager(OmniAiPromptSource.SectionResultJson).Body;
            foreach (string field in new[]
                     {
                         "schema", "source", "attempt", "route", "routeReason", "action", "modifiedFiles", "rules",
                         "humanDecisions", "unverified", "graph", "experimental", OmniAiConversionResult.SchemaId,
                     })
                StringAssert.Contains(field, spec, field);
        }

        [Test]
        public void RealDocument_ResultJsonExampleIsAValidResult()
        {
            // 文書の例のとおりに書けば、取り込み検査を通る（例が検査とずれていない）。
            string spec = LoadReal().Manager(OmniAiPromptSource.SectionResultJson).Body;
            Assert.IsTrue(OmniAiConversionResult.TryExtract(spec, out OmniAiConversionResult example, out string error), error);
            Assert.IsTrue(OmniAiConversionResult.TryValidate(example, example.source, example.modifiedFiles, out error), error);
        }

        // ── 作り物の文書 ───────────────────────────────────────────

        private static string Fake(Func<string, string> edit = null)
        {
            string rules = string.Join("\n", Enumerable.Range(1, 14).Select(n => n + ". rule " + n));
            string routes = string.Join("\n", "ABCDEFGH".Select(c => "- " + c + ". route " + c));
            string text = string.Join("\n",
                "# title",
                "<!-- omni:ai-prompt begin -->",
                "````text",
                "intro line",
                "",
                "# 対象",
                "- 対象のShader: <x>",
                "- 不変にするもの: a",
                "  continued",
                "- 私の目的: <y>",
                "",
                "# 守る規則",
                rules,
                "",
                "# 状況別の振り分け（補足）",
                routes,
                "",
                "# してはいけないこと",
                "- no",
                "",
                "# 出力の形式",
                "1. out",
                "````",
                "<!-- omni:ai-prompt end -->",
                "<!-- omni:ai-prompt-manager begin -->",
                "````text",
                "# エージェントとして作業するとき",
                "a",
                "# チャットで答えるとき",
                "b",
                "# 結果JSONの形式",
                "```json",
                "{ }",
                "```",
                "# Shader Graphの視線の直し方",
                "v",
                "# Shader Graphを直接編集するとき",
                "d",
                "# Shader Graphの手順書",
                "m",
                "````",
                "<!-- omni:ai-prompt-manager end -->",
                "<!-- omni:ai-prompt-experimental begin -->",
                "````text",
                "# 実験的な振り分けI",
                "- I. exp",
                "````",
                "<!-- omni:ai-prompt-experimental end -->");
            return edit == null ? text : edit(text);
        }

        [Test]
        public void Fake_ParsesAndSplitsSections()
        {
            Assert.IsTrue(OmniAiPromptSource.TryParse(Fake(), out OmniAiPromptSource source, out string error), error);
            Assert.AreEqual("intro line", source.Preamble);
            Assert.AreEqual(5, source.MainSections.Count(s => s.Title.Length > 0));
            Assert.AreEqual("状況別の振り分け", source.Main("状況別の振り分け").Name);
            StringAssert.StartsWith("# 状況別の振り分け（補足）\n", source.Main("状況別の振り分け").ToText());
            StringAssert.Contains("```json", source.Manager(OmniAiPromptSource.SectionResultJson).Body);
            Assert.AreEqual("- 不変にするもの: a\n  continued", source.InvariantsBullet());
        }

        [Test]
        public void Fake_ParsesCrLfDocuments()
        {
            Assert.IsTrue(OmniAiPromptSource.TryParse(Fake().Replace("\n", "\r\n"), out OmniAiPromptSource source, out string error), error);
            Assert.AreEqual("intro line", source.Preamble);
        }

        [TestCase("<!-- omni:ai-prompt begin -->")]
        [TestCase("<!-- omni:ai-prompt end -->")]
        [TestCase("<!-- omni:ai-prompt-manager begin -->")]
        [TestCase("<!-- omni:ai-prompt-experimental end -->")]
        public void Fake_MissingMarkerFails(string marker)
        {
            string broken = Fake(t => t.Replace(marker, string.Empty));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out OmniAiPromptSource source, out string error));
            Assert.IsNull(source);
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Fake_MarkerInsideProseLineIsNotAMarker()
        {
            // 説明文に目印の文字列が書いてあっても（行全体が目印でなければ）目印として扱わない。
            string text = "説明: `<!-- omni:ai-prompt begin -->` で始まる。\n" + Fake();
            Assert.IsTrue(OmniAiPromptSource.TryParse(text, out _, out string error), error);
        }

        [TestCase("# 守る規則")]
        [TestCase("# 状況別の振り分け（補足）")]
        [TestCase("# 出力の形式")]
        [TestCase("# してはいけないこと")]
        [TestCase("# 対象")]
        public void Fake_MissingMainSectionFails(string heading)
        {
            string broken = Fake(t => t.Replace(heading + "\n", "## removed\n"));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out _, out string error));
            Assert.IsNotEmpty(error);
        }

        [TestCase("# 結果JSONの形式")]
        [TestCase("# Shader Graphの手順書")]
        [TestCase("# エージェントとして作業するとき")]
        public void Fake_MissingManagerSectionFails(string heading)
        {
            string broken = Fake(t => t.Replace(heading + "\n", "## removed\n"));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out _, out string error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Fake_MissingRuleFails()
        {
            string broken = Fake(t => t.Replace("7. rule 7\n", string.Empty));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out _, out string error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Fake_MissingRouteFails()
        {
            string broken = Fake(t => t.Replace("- E. route E\n", string.Empty));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out _, out string error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Fake_MissingInvariantsBulletFails()
        {
            string broken = Fake(t => t.Replace("- 不変にするもの", "- 別のもの"));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out _, out string error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Fake_MissingIntroductionFails()
        {
            string broken = Fake(t => t.Replace("intro line\n", string.Empty));
            Assert.IsFalse(OmniAiPromptSource.TryParse(broken, out _, out string error));
            Assert.IsNotEmpty(error);
        }

        [TestCase(null)]
        [TestCase("")]
        public void EmptyDocumentFails(string text)
        {
            Assert.IsFalse(OmniAiPromptSource.TryParse(text, out OmniAiPromptSource source, out string error));
            Assert.IsNull(source);
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void TryLoadFile_MissingFileFailsWithoutThrowing()
        {
            string missing = Path.Combine(Path.GetTempPath(), "OmniAiPromptSourceTests-" + Guid.NewGuid().ToString("N") + ".md");
            Assert.IsFalse(OmniAiPromptSource.TryLoadFile(missing, out OmniAiPromptSource source, out string error));
            Assert.IsNull(source);
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void ExtractBullet_StopsAtTheNextTopLevelItem()
        {
            string body = "- a: 1\n  more\n- b: 2\n- c: 3";
            Assert.AreEqual("- b: 2", OmniAiPromptSource.ExtractBullet(body, "- b"));
            Assert.AreEqual("- a: 1\n  more", OmniAiPromptSource.ExtractBullet(body, "- a"));
            Assert.IsNull(OmniAiPromptSource.ExtractBullet(body, "- z"));
        }
    }
}
