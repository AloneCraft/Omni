using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Phase 4（R-SHADOW-VERT）の書き換えルールを検証します。
    /// <para>
    /// この段階で直るのはカスケードシャドウが無効な構成
    /// （<c>REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR</c> が立つ場合）だけです。
    /// カスケード有効時のフラグメント側再計算は Phase 5 の対象で、ここではまだ触れません
    /// （<see cref="HlslRewriteRuleTests"/> が確認した通り、その代入文には触れていないことを
    /// 本テストでも別途確認します）。
    /// </para>
    /// </summary>
    [TestFixture]
    public class HlslRewriteRulesTests
    {
        private const string LitForwardPassPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";

        private static string ReadSource(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

        [Test]
        public void InsertShadowSpaceInclude_LandsInsideHeaderGuard_NotInsideLodFadeBlock()
        {
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslRewriteRules.RuleResult result = HlslRewriteRules.InsertShadowSpaceInclude(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(1, result.MatchCount);

            StringAssert.Contains(
                "#include \"Assets/Omni/Runtime/Sharders/RadialShadowSpace.hlsl\"", result.Text);

            // ヘッダガードの外（#ifndef より前、#endif より後）に漏れていないこと。
            int includeIdx = result.Text.IndexOf("RadialShadowSpace.hlsl", System.StringComparison.Ordinal);
            int guardOpenIdx = result.Text.IndexOf("UNIVERSAL_FORWARD_LIT_PASS_INCLUDED", System.StringComparison.Ordinal);
            int lastEndifIdx = result.Text.LastIndexOf("#endif", System.StringComparison.Ordinal);
            Assert.Greater(includeIdx, guardOpenIdx, "ヘッダガードより前に挿入されています。");
            Assert.Less(includeIdx, lastEndifIdx, "ファイル末尾のヘッダガード #endif より後に挿入されています。");

            // #if LOD_FADE_CROSSFADE ブロックの中に挿入されていないこと
            // （そのブロックの #endif より前に挿入されていたら誤り）。
            int lodBlockIdx = result.Text.IndexOf("LOD_FADE_CROSSFADE", System.StringComparison.Ordinal);
            int lodEndifIdx = result.Text.IndexOf("#endif", lodBlockIdx, System.StringComparison.Ordinal);
            Assert.IsTrue(includeIdx < lodBlockIdx || includeIdx > lodEndifIdx,
                "LOD_FADE_CROSSFADE ブロックの中に挿入されています。");

            // 挿入後も引き続き構造的に解析可能（Malformedにならない）こと。
            HlslDocument reparsed = HlslIslandParser.Parse(result.Text, 0, result.Text.Length);
            Assert.IsFalse(reparsed.Malformed, "include 挿入後の再解析で Malformed になりました。");
        }

        [Test]
        public void ApplyShadowVertRule_RewritesOnlyTheVertexSite()
        {
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslRewriteRules.RuleResult result = HlslRewriteRules.ApplyShadowVertRule(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(1, result.MatchCount);

            StringAssert.Contains("output.shadowCoord = OmniGetShadowCoordTrue(vertexInput);", result.Text);
            StringAssert.DoesNotContain("GetShadowCoord(vertexInput)", result.Text,
                "元の GetShadowCoord 呼び出しが残っています。");

            // フラグメント側（カスケード時の再計算）には一切触れていないこと。
            StringAssert.Contains(
                "inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);", result.Text,
                "Phase 5 の対象であるフラグメント側の代入文まで変更されています。");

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
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslRewriteRules.RuleResult result = HlslRewriteRules.ApplyShadowVertRuleWithInclude(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(1, result.MatchCount);

            StringAssert.Contains(
                "#include \"Assets/Omni/Runtime/Sharders/RadialShadowSpace.hlsl\"", result.Text);
            StringAssert.Contains("output.shadowCoord = OmniGetShadowCoordTrue(vertexInput);", result.Text);

            HlslDocument doc = HlslIslandParser.Parse(result.Text, 0, result.Text.Length);
            Assert.IsFalse(doc.Malformed, "適用後のテキストの再解析で Malformed になりました。");
        }

        [Test]
        public void ApplyShadowFragRule_RewritesOnlyTheArgument_SharesTexcoordSlot()
        {
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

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
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslRewriteRules.RuleResult result = HlslRewriteRules.ApplyAllShadowSpaceRules(src);
            Assert.IsFalse(result.Failed, result.FailureReason);
            // ApplyShadowVertRuleWithInclude の MatchCount は include挿入を含まず
            // 呼び出し差し替え数（1）のみを返す設計。+ フラグメント側（1）= 2。
            Assert.AreEqual(2, result.MatchCount);

            StringAssert.Contains(
                "#include \"Assets/Omni/Runtime/Sharders/RadialShadowSpace.hlsl\"", result.Text);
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
            string src = ReadSource(LitForwardPassPath);
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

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
