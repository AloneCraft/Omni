using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 影の座標の書き換えの部品（<see cref="HlslRewriteRules"/>）を検証します。
    /// <para>
    /// include の挿入は、URP 17.7 の変換でも使うので、導入済みの LitForwardPass.hlsl で確かめます。
    /// 影の代入の書き換え（<c>ApplyShadow…Rule</c>）は、呼び出し 1 つだけを代入する形のための処理です。
    /// URP 17.7 の Lit は条件つきの式で代入し、<see cref="HlslRewriteRules.Urp177LitEdits"/> の表で変換するので、
    /// ここでは対象の形だけを持つ小さな例文で性質を確かめます。17.7 の結果は <see cref="UpstreamContractTests"/> が守ります。
    /// </para>
    /// </summary>
    [TestFixture]
    public class HlslRewriteRulesTests
    {
        private const string LitForwardPassPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";

        /// <summary>影の代入が、呼び出し 1 つだけでできている Forward pass の例文です。</summary>
        private static readonly string SingleCallForwardPass = string.Join("\n",
            "#ifndef OMNI_TEST_FORWARD_PASS_INCLUDED",
            "#define OMNI_TEST_FORWARD_PASS_INCLUDED",
            "",
            "#include \"Lighting.hlsl\"",
            "#if defined(LOD_FADE_CROSSFADE)",
            "    #include \"LODCrossFade.hlsl\"",
            "#endif",
            "",
            "struct Varyings",
            "{",
            "    float3 positionWS : TEXCOORD1;",
            "#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)",
            "    float4 shadowCoord : TEXCOORD6;",
            "#endif",
            "    float4 positionCS : SV_POSITION;",
            "};",
            "",
            "void InitializeInputData(Varyings input, out InputData inputData)",
            "{",
            "    inputData = (InputData)0;",
            "    inputData.positionWS = input.positionWS;",
            "#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)",
            "    inputData.shadowCoord = input.shadowCoord;",
            "#elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)",
            "    inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
            "#else",
            "    inputData.shadowCoord = float4(0, 0, 0, 0);",
            "#endif",
            "}",
            "",
            "Varyings LitPassVertex(Attributes input)",
            "{",
            "    Varyings output = (Varyings)0;",
            "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);",
            "    output.positionWS = vertexInput.positionWS;",
            "#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)",
            "    output.shadowCoord = GetShadowCoord(vertexInput);",
            "#endif",
            "    output.positionCS = vertexInput.positionCS;",
            "    return output;",
            "}",
            "",
            "#endif",
            "");

        private static string ReadSource(string logicalPath) => Omni.Editor.Manager.Tests.TestSourceText.ReadOrNull(logicalPath);

        /// <summary>
        /// 導入済みの URP では、最初の struct と同じ <c>#if</c> の層で、struct より前へ入ること。
        /// </summary>
        [Test]
        public void InsertShadowSpaceInclude_LandsBeforeTheCode_InTheSameBranch_ForInstalledUrp()
        {
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");
            AssertIncludeIsInTheSameBranchAsTheCode(src);
        }

        /// <summary>入れ子の <c>#if</c> の中にある最後の include の後へは入れないこと。</summary>
        [Test]
        public void InsertShadowSpaceInclude_DoesNotLandInsideNestedIncludeBlock()
        {
            string text = AssertIncludeIsInTheSameBranchAsTheCode(SingleCallForwardPass);
            Assert.Less(
                text.IndexOf("RadialShadowSpace.hlsl", System.StringComparison.Ordinal),
                text.IndexOf("#if defined(LOD_FADE_CROSSFADE)", System.StringComparison.Ordinal),
                "同じ層の最後の include の直後ではなく、入れ子の #if の側へ入っています。");
        }

        private static string AssertIncludeIsInTheSameBranchAsTheCode(string src)
        {
            HlslRewriteRules.RuleResult result = HlslRewriteRules.InsertShadowSpaceInclude(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(1, result.MatchCount);
            Assert.AreEqual(1, TestSourceText.CountOccurrences(result.Text,
                "#include \"Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl\""));

            HlslDocument doc = HlslIslandParser.Parse(result.Text, 0, result.Text.Length);
            Assert.IsFalse(doc.Malformed, "include 挿入後の再解析で Malformed になりました。");
            HlslNode code = doc.Items.Find(item => item is StructDecl or FunctionDecl);
            HlslNode include = doc.Items.Find(item =>
                item is DirectiveSyntaxNode { Kind: HlslDirectiveKind.Include } &&
                item.FullSpan.Of(result.Text).Contains("RadialShadowSpace.hlsl"));
            Assert.IsNotNull(code, "前提: struct か関数が必要です。");
            Assert.IsNotNull(code.Region, "前提: 全体がヘッダガードの中にある必要があります。");
            Assert.IsNotNull(include, "挿入した include が、有効な指令として読めません。");
            Assert.AreSame(code.Region, include.Region,
                "include が、実際のコードと違う #if の層に入っています。");
            Assert.Less(include.FullSpan.Start, code.FullSpan.Start);
            return result.Text;
        }

        [Test]
        public void ApplyShadowVertRule_RewritesOnlyTheVertexSite()
        {
            string src = SingleCallForwardPass;
            HlslRewriteRules.RuleResult result = HlslRewriteRules.ApplyShadowVertRule(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(1, result.MatchCount);

            StringAssert.Contains("output.shadowCoord = OmniGetShadowCoordTrue(vertexInput);", result.Text);
            StringAssert.DoesNotContain("GetShadowCoord(vertexInput)", result.Text,
                "元の GetShadowCoord 呼び出しが残っています。");

            // フラグメント側（カスケード時の再計算）には一切触れていないこと。
            StringAssert.Contains(
                "inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);", result.Text,
                "フラグメント側の代入文まで変更されています。");

            // 書き換え後も再解析でき、かつ元の GetShadowCoord サイトが0件・
            // 新しい OmniGetShadowCoordTrue サイトが1件見つかること。
            HlslDocument doc = HlslIslandParser.Parse(result.Text, 0, result.Text.Length);
            Assert.IsFalse(doc.Malformed);
            Assert.AreEqual(0,
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, result.Text, "GetShadowCoord").Count);
            Assert.AreEqual(1,
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, result.Text, "OmniGetShadowCoordTrue").Count);
        }

        [Test]
        public void ApplyShadowVertRuleWithInclude_ProducesReparsableStructurallyValidText()
        {
            string src = SingleCallForwardPass;
            HlslRewriteRules.RuleResult result = HlslRewriteRules.ApplyShadowVertRuleWithInclude(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(1, result.MatchCount);

            StringAssert.Contains(
                "#include \"Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl\"", result.Text);
            StringAssert.Contains("output.shadowCoord = OmniGetShadowCoordTrue(vertexInput);", result.Text);

            HlslDocument doc = HlslIslandParser.Parse(result.Text, 0, result.Text.Length);
            Assert.IsFalse(doc.Malformed, "適用後のテキストの再解析で Malformed になりました。");
        }

        [Test]
        public void ApplyShadowFragRule_RewritesOnlyTheArgument_SharesTexcoordSlot()
        {
            string src = SingleCallForwardPass;
            // R-SHADOW-FRAG は R-SHADOW-VERT 適用済みであることを前提にする。
            HlslRewriteRules.RuleResult vert = HlslRewriteRules.ApplyShadowVertRule(src);
            Assert.IsFalse(vert.Failed, vert.FailureReason);

            HlslRewriteRules.RuleResult frag = HlslRewriteRules.ApplyShadowFragRule(vert.Text);
            Assert.IsFalse(frag.Failed, frag.FailureReason);
            Assert.AreEqual(1, frag.MatchCount);

            // 関数名は変わらず、引数だけが新メンバへ差し替わっていること。
            StringAssert.Contains(
                "inputData.shadowCoord = TransformWorldToShadowCoord(input.omniShadowPositionWSTrue);",
                frag.Text);
            StringAssert.DoesNotContain(
                "inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);", frag.Text);

            // 新メンバが既存 shadowCoord と同じ TEXCOORD6 を共有していること
            // （両者は同一 #if チェーンの排他な分岐なので安全に共有できる）。
            StringAssert.Contains("float3 omniShadowPositionWSTrue : TEXCOORD6;", frag.Text);

            // 頂点関数側で新メンバへ実座標が書き込まれていること。
            StringAssert.Contains("output.omniShadowPositionWSTrue = _OmniRadialTrueWS;", frag.Text);

            HlslDocument doc = HlslIslandParser.Parse(frag.Text, 0, frag.Text.Length);
            Assert.IsFalse(doc.Malformed, "書き換え後の再解析で Malformed になりました。");
        }

        [Test]
        public void ApplyAllShadowSpaceRules_ProducesStructurallyValidCompleteRewrite()
        {
            string src = SingleCallForwardPass;
            HlslRewriteRules.RuleResult result = HlslRewriteRules.ApplyAllShadowSpaceRules(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            // ApplyShadowVertRuleWithInclude の MatchCount は include挿入を含まず
            // 呼び出し差し替え数（1）のみを返す設計。+ フラグメント側（1）= 2。
            Assert.AreEqual(2, result.MatchCount);

            StringAssert.Contains(
                "#include \"Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl\"", result.Text);
            StringAssert.Contains("output.shadowCoord = OmniGetShadowCoordTrue(vertexInput);", result.Text);
            StringAssert.Contains(
                "inputData.shadowCoord = TransformWorldToShadowCoord(input.omniShadowPositionWSTrue);",
                result.Text);
            StringAssert.DoesNotContain("GetShadowCoord(vertexInput)", result.Text);
            StringAssert.DoesNotContain("TransformWorldToShadowCoord(inputData.positionWS)", result.Text);

            HlslDocument doc = HlslIslandParser.Parse(result.Text, 0, result.Text.Length);
            Assert.IsFalse(doc.Malformed, "全ルール適用後の再解析で Malformed になりました。");
        }

        [Test]
        public void ApplyShadowVertRule_IsIdempotent_WhenNoMatchingSiteRemains()
        {
            string src = SingleCallForwardPass;
            HlslRewriteRules.RuleResult first = HlslRewriteRules.ApplyShadowVertRule(src);
            Assert.IsFalse(first.Failed);
            Assert.AreEqual(1, first.MatchCount);

            HlslRewriteRules.RuleResult second = HlslRewriteRules.ApplyShadowVertRule(first.Text);
            Assert.IsFalse(second.Failed);
            Assert.AreEqual(0, second.MatchCount, "既に書き換え済みのテキストへ再適用すると誤検出します。");
            Assert.AreEqual(first.Text, second.Text);
        }
    }
}
