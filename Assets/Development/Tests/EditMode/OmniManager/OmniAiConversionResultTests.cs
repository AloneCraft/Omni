using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI の結果 JSON（<see cref="OmniAiConversionResult"/>）の取り出しと検査を確かめます。
    /// 取り込みを拒否すべきもの（source 不一致、危険なパス、許可範囲外、規則欠け）が拒否されること、
    /// 正しい結果が地の文に囲まれていても取り出せることを見ます。
    /// </summary>
    public sealed class OmniAiConversionResultTests
    {
        private const string Source = "Assets/Example/Foo.shader";

        private static readonly string[] Allowed = { "Assets/Example/Foo.shader", "Assets/Example/Common.hlsl" };

        private static OmniAiConversionResult Valid()
        {
            var result = new OmniAiConversionResult
            {
                schema = OmniAiConversionResult.SchemaId,
                source = Source,
                attempt = 1,
                route = "A",
                routeReason = "ordinary URP HLSL",
                action = "modified",
            };
            result.modifiedFiles.Add(Source);
            for (int id = 1; id <= OmniAiConversionResult.RuleCount; id++)
                result.rules.Add(new OmniAiRuleResult { id = id, result = "PASS", reason = string.Empty });
            return result;
        }

        private static string Validate(OmniAiConversionResult result, int attempt = 0, bool allowRouteI = true)
        {
            bool ok = OmniAiConversionResult.TryValidate(result, Source, Allowed, out string error, attempt, allowRouteI);
            return ok ? null : (error ?? "<no error text>");
        }

        // ── 取り出し ────────────────────────────────────────────────

        [Test]
        public void Extract_RoundTripsPlainJson()
        {
            OmniAiConversionResult original = Valid();
            Assert.IsTrue(OmniAiConversionResult.TryExtract(original.ToJson(), out OmniAiConversionResult parsed, out string error), error);
            Assert.AreEqual(Source, parsed.source);
            Assert.AreEqual(OmniAiConversionResult.RuleCount, parsed.rules.Count);
            Assert.IsNull(Validate(parsed));
        }

        [Test]
        public void Extract_FindsJsonFenceInsideProse()
        {
            string text = "振り分けの結果はAです。\n\n```json\n" + Valid().ToJson() + "\n```\n\n以上です。{ここは地の文}";
            Assert.IsTrue(OmniAiConversionResult.TryExtract(text, out OmniAiConversionResult parsed, out string error), error);
            Assert.AreEqual(Source, parsed.source);
        }

        [Test]
        public void Extract_PrefersTheLastFenceWithTheResultSchema()
        {
            OmniAiConversionResult early = Valid();
            early.routeReason = "early";
            OmniAiConversionResult late = Valid();
            late.routeReason = "late";
            string text = "```json\n" + early.ToJson() + "\n```\n```json\n{ \"unrelated\": 1 }\n```\n```json\n" + late.ToJson() + "\n```";
            Assert.IsTrue(OmniAiConversionResult.TryExtract(text, out OmniAiConversionResult parsed, out _));
            Assert.AreEqual("late", parsed.routeReason);
        }

        [Test]
        public void Extract_FallsBackToOuterBraces()
        {
            string text = "結果:\n" + Valid().ToJson() + "\nありがとうございます。";
            Assert.IsTrue(OmniAiConversionResult.TryExtract(text, out OmniAiConversionResult parsed, out string error), error);
            Assert.AreEqual(Source, parsed.source);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   \n ")]
        [TestCase("結果はありません。")]
        [TestCase("{ broken json")]
        [TestCase("```json\n{ \"schema\": \n```")]
        public void Extract_RejectsTextWithoutUsableJson(string text)
        {
            Assert.IsFalse(OmniAiConversionResult.TryExtract(text, out OmniAiConversionResult parsed, out string error));
            Assert.IsNull(parsed);
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Extract_MissingSchemaIsRejectedByValidation()
        {
            OmniAiConversionResult noSchema = Valid();
            noSchema.schema = null;
            Assert.IsTrue(OmniAiConversionResult.TryExtract(noSchema.ToJson(), out OmniAiConversionResult parsed, out _));
            Assert.IsNotNull(Validate(parsed));
        }

        // ── 検査 ────────────────────────────────────────────────────

        [Test]
        public void Validate_AcceptsValidResult()
        {
            Assert.IsNull(Validate(Valid()));
        }

        [Test]
        public void Validate_RejectsNull()
        {
            Assert.IsFalse(OmniAiConversionResult.TryValidate(null, Source, Allowed, out string error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void Validate_RejectsWrongSchema()
        {
            OmniAiConversionResult result = Valid();
            result.schema = "omni.ai-conversion-result/2";
            Assert.IsNotNull(Validate(result));
        }

        [Test]
        public void Validate_RejectsSourceMismatch()
        {
            OmniAiConversionResult result = Valid();
            result.source = "Assets/Example/Other.shader";
            Assert.IsNotNull(Validate(result));
        }

        [Test]
        public void Validate_SourceComparisonIgnoresSeparatorsAndCase()
        {
            OmniAiConversionResult result = Valid();
            result.source = "assets/example/FOO.shader";
            Assert.IsNull(Validate(result));
        }

        [TestCase("Assets/../Library/x.shader")]
        [TestCase("../Assets/Example/Foo.shader")]
        [TestCase("/etc/passwd")]
        [TestCase("C:/Users/someone/Foo.shader")]
        [TestCase("D:\\Work\\Foo.shader")]
        [TestCase("Assets\\Example\\Foo.shader")]
        [TestCase("\\\\server\\share\\Foo.shader")]
        [TestCase("")]
        public void Validate_RejectsUnsafeModifiedFilePaths(string path)
        {
            OmniAiConversionResult result = Valid();
            result.modifiedFiles[0] = path;
            Assert.IsNotNull(Validate(result), path);
        }

        [Test]
        public void Validate_RejectsUnsafeSourcePath()
        {
            OmniAiConversionResult result = Valid();
            result.source = "../Foo.shader";
            Assert.IsNotNull(Validate(result));
        }

        [Test]
        public void Validate_RejectsModifiedFileOutsideAllowedSet()
        {
            OmniAiConversionResult result = Valid();
            result.modifiedFiles.Add("Assets/Other/Sneaky.hlsl");
            Assert.IsNotNull(Validate(result));
        }

        [Test]
        public void Validate_AcceptsAllowedAndNewFileNextToSource()
        {
            OmniAiConversionResult result = Valid();
            result.modifiedFiles.Add("Assets/Example/Common.hlsl");
            result.modifiedFiles.Add("Assets/Example/NewHelper.hlsl");
            Assert.IsNull(Validate(result));
        }

        [TestCase("Assets/Example/Sub/Deeper.hlsl")]
        [TestCase("Assets/Deeper.hlsl")]
        [TestCase("Assets/Example/Notes.txt")]
        [TestCase("Assets/Example/Foo.shader.meta")]
        [TestCase("Assets/Radial/Generated.shader")]
        public void Validate_RejectsNewFilesThatAreNotNextToTheSourceOrNotAllowedKinds(string path)
        {
            OmniAiConversionResult result = Valid();
            result.modifiedFiles.Add(path);
            Assert.IsNotNull(Validate(result), path);
        }

        [Test]
        public void Validate_NoneRequiresEmptyModifiedFiles()
        {
            OmniAiConversionResult result = Valid();
            result.action = "none";
            Assert.IsNotNull(Validate(result));
            result.modifiedFiles.Clear();
            Assert.IsNull(Validate(result));
        }

        [Test]
        public void Validate_ModifiedRequiresModifiedFiles()
        {
            OmniAiConversionResult result = Valid();
            result.modifiedFiles.Clear();
            Assert.IsNotNull(Validate(result));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("changed")]
        [TestCase("MODIFIED")]
        public void Validate_RejectsInvalidAction(string action)
        {
            OmniAiConversionResult result = Valid();
            result.action = action;
            Assert.IsNotNull(Validate(result), action);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("J")]
        [TestCase("AB")]
        [TestCase("a")]
        public void Validate_RejectsInvalidRoute(string route)
        {
            OmniAiConversionResult result = Valid();
            result.route = route;
            Assert.IsNotNull(Validate(result), route);
        }

        [Test]
        public void Validate_RouteIDependsOnTheExperimentalOption()
        {
            OmniAiConversionResult result = Valid();
            result.route = "I";
            Assert.IsNull(Validate(result, 0, true));
            Assert.IsNotNull(Validate(result, 0, false));
        }

        [Test]
        public void Validate_AttemptMustBePositiveAndMatchTheRequest()
        {
            OmniAiConversionResult result = Valid();
            result.attempt = 0;
            Assert.IsNotNull(Validate(result));
            result.attempt = 2;
            Assert.IsNull(Validate(result));
            Assert.IsNotNull(Validate(result, 3));
            Assert.IsNull(Validate(result, 2));
        }

        [Test]
        public void Validate_RejectsMissingRule()
        {
            OmniAiConversionResult result = Valid();
            result.rules.RemoveAt(6);
            Assert.IsNotNull(Validate(result));
        }

        [Test]
        public void Validate_RejectsDuplicateRule()
        {
            OmniAiConversionResult result = Valid();
            result.rules[3].id = 2;
            Assert.IsNotNull(Validate(result));
        }

        [TestCase(0)]
        [TestCase(15)]
        [TestCase(-1)]
        public void Validate_RejectsRuleIdOutOfRange(int id)
        {
            OmniAiConversionResult result = Valid();
            result.rules[0].id = id;
            Assert.IsNotNull(Validate(result));
        }

        [Test]
        public void Validate_RejectsExtraRuleEntry()
        {
            OmniAiConversionResult result = Valid();
            result.rules.Add(new OmniAiRuleResult { id = 15, result = "PASS", reason = string.Empty });
            Assert.IsNotNull(Validate(result));
        }

        [TestCase("pass")]
        [TestCase("OK")]
        [TestCase("")]
        [TestCase(null)]
        public void Validate_RejectsInvalidRuleResult(string value)
        {
            OmniAiConversionResult result = Valid();
            result.rules[4].result = value;
            Assert.IsNotNull(Validate(result), value);
        }

        [TestCase("FAIL")]
        [TestCase("UNKNOWN")]
        public void Validate_FailAndUnknownNeedAReason(string value)
        {
            OmniAiConversionResult result = Valid();
            result.rules[4].result = value;
            result.rules[4].reason = "  ";
            Assert.IsNotNull(Validate(result));
            result.rules[4].reason = "positionWSをノイズに使っている";
            Assert.IsNull(Validate(result));
        }

        [Test]
        public void Validate_NotApplicableNeedsNoReason()
        {
            OmniAiConversionResult result = Valid();
            result.rules[9].result = "N/A";
            Assert.IsNull(Validate(result));
        }

        [Test]
        public void Validate_GraphModeAndPaths()
        {
            OmniAiConversionResult result = Valid();
            result.graph.mode = "direct";
            result.graph.customFunctionFiles.Add("Assets/Example/Cfn.hlsl");
            Assert.IsNull(Validate(result));

            result.graph.mode = "auto";
            Assert.IsNotNull(Validate(result));

            result.graph.mode = "manual";
            result.graph.customFunctionFiles.Add("../Escape.hlsl");
            Assert.IsNotNull(Validate(result));
        }

        // ── 補助 ────────────────────────────────────────────────────

        [Test]
        public void EffectiveAction_ManualStepsAreNotNotApplicable()
        {
            OmniAiConversionResult result = Valid();
            result.action = "none";
            result.modifiedFiles.Clear();
            Assert.AreEqual("none", result.EffectiveAction);

            result.graph.mode = "manual";
            Assert.AreEqual("none", result.EffectiveAction);

            result.graph.steps.Add("Add a Vector3 input to the Custom Function node.");
            Assert.AreEqual("modified", result.EffectiveAction);
            Assert.IsTrue(result.HasManualSteps);
        }

        [Test]
        public void FirstFailedRule_ReturnsTheFirstFail()
        {
            OmniAiConversionResult result = Valid();
            Assert.IsNull(result.FirstFailedRule());
            result.rules[7].result = "FAIL";
            result.rules[7].reason = "x";
            result.rules[2].result = "FAIL";
            result.rules[2].reason = "y";
            Assert.AreEqual(3, result.FirstFailedRule().id);
        }

        [TestCase("Assets/Example/Foo.shader", true)]
        [TestCase("Packages/com.verasl.water-system/Shaders/Water.shader", true)]
        [TestCase("Assets/A B/Foo.shader", true)]
        [TestCase("./Assets/Foo.shader", true)]
        [TestCase("Assets/../x", false)]
        [TestCase("C:/x", false)]
        [TestCase("/x", false)]
        [TestCase("a\\b", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        [TestCase("Assets/a:b", false)]
        public void PathRules_IsSafeProjectRelative(string path, bool expected)
        {
            Assert.AreEqual(expected, OmniAiPathRules.IsSafeProjectRelative(path, out _), path);
        }

        [Test]
        public void ModifiedFilesList_IsNotNullAfterExtractionOfSparseJson()
        {
            string json = "{ \"schema\": \"" + OmniAiConversionResult.SchemaId + "\", \"source\": \"" + Source + "\" }";
            Assert.IsTrue(OmniAiConversionResult.TryExtract(json, out OmniAiConversionResult parsed, out string error), error);
            Assert.IsNotNull(parsed.modifiedFiles);
            Assert.IsNotNull(parsed.rules);
            Assert.IsNotNull(parsed.graph);
            Assert.IsNotNull(Validate(parsed));
            CollectionAssert.IsEmpty(new List<string>(parsed.modifiedFiles));
        }
    }
}
