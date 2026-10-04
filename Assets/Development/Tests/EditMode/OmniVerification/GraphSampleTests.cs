using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Shader Graph の見本（Assets/Omni/Verification/Shaders/GraphSamples）の外から見える性質:
    /// Graph がエラー無く取り込まれ、製品の変換器で Radial 版を作れる（Radial の約束を宣言する）こと、
    /// 全画面の Graph が深度を書く設定であること、見本の Scene が4列（全画面は床と柱）を持ち Radial の列を変換の対象にしていること、
    /// コミットした HTML の文書が Markdown の正本から生成したものと一致すること。
    /// </summary>
    public sealed class GraphSampleTests
    {
        private static readonly string[] s_ObjectSamples = { "BlackHole", "Nebula", "Star", "Planet" };
        private static readonly string[] s_AllSamples = s_ObjectSamples.Append("DepthMarch").ToArray();

        [Test]
        public void EverySampleGraphImportsWithoutShaderErrors([ValueSource(nameof(s_AllSamples))] string sample)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(GraphSamplePaths.GraphPath(sample));
            Assert.That(shader, Is.Not.Null, GraphSamplePaths.GraphPath(sample));
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False,
                string.Join(" | ", ShaderUtil.GetShaderMessages(shader).Select(message => message.message)));
            Assert.That(AssetDatabase.LoadAssetAtPath<TextAsset>(GraphSamplePaths.HlslPath(sample)) != null ||
                File.Exists(GraphSamplePaths.HlslPath(sample)), Is.True, "Custom Function の HLSL がありません。");
        }

        /// <summary>製品の変換器（利用者の環境で Radial 版を作る経路）で、全ての見本の Material の Radial 版を作れます。</summary>
        [Test]
        public void ProductConverterPreparesARadialVersionOfEverySample([ValueSource(nameof(s_AllSamples))] string sample)
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(GraphSamplePaths.MaterialFolder + "/" + sample + ".mat");
            Assert.That(source, Is.Not.Null, "見本の Material がありません（Build Shader Graph Sample Scenes を実行）。");
            Assert.That(RadialMaterialPreparationService.TryEnsure(source, false, out Material radial, out _, out string reason), Is.True, reason);
            Assert.That(radial, Is.Not.Null);
            Assert.That(radial, Is.Not.SameAs(source));
            Assert.That(ShaderUtil.ShaderHasError(radial.shader), Is.False,
                string.Join(" | ", ShaderUtil.GetShaderMessages(radial.shader).Select(message => message.message)));
        }

        [Test]
        public void DepthMarchGraphWritesEyeDepth()
        {
            string text = File.ReadAllText(GraphSamplePaths.GraphPath("DepthMarch"));
            StringAssert.Contains("\"m_DepthWrite\": true", text.Replace("\r\n", "\n"));
            StringAssert.Contains("FullscreenEyeDepth", text);
        }

        [Test]
        public void ObjectSampleScenesHaveFourColumnsAndConvertOnlyTheRadialColumns([ValueSource(nameof(s_ObjectSamples))] string sample)
        {
            string path = GraphSamplePaths.ScenePath(sample);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null, path);
            // Scene のファイルは日本語を \uXXXX で保存するので、元の文字へ戻してから比べます。
            string text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path), @"\\u([0-9A-Fa-f]{4})",
                match => ((char)System.Convert.ToInt32(match.Groups[1].Value, 16)).ToString());
            // 列の見出し（既存のシェーダーの Module と同じ3列＋手書き）。
            foreach (string label in new[] { "Shader Graph（URP）", "Radial 恒等", "Radial 対数", "手書き（CosmicScale）" })
                StringAssert.Contains(label, text);
            // Scene は変換前の Material だけを参照します（Assets/Radial の生成物を保存しない）。
            string sourceGuid = AssetDatabase.AssetPathToGUID(GraphSamplePaths.MaterialFolder + "/" + sample + ".mat");
            StringAssert.Contains(sourceGuid, text);
            foreach (string guid in System.Text.RegularExpressions.Regex.Matches(text, "guid: ([0-9a-f]{32})").Cast<System.Text.RegularExpressions.Match>()
                .Select(match => match.Groups[1].Value).Distinct())
            {
                string referenced = AssetDatabase.GUIDToAssetPath(guid);
                Assert.That(referenced.StartsWith("Assets/Radial/"), Is.False, "Scene が Radial の生成物を参照しています: " + referenced);
            }
        }

        [Test]
        public void CommittedHtmlDocumentMatchesTheMarkdown()
        {
            Assert.That(File.Exists(GraphSamplePaths.DocumentHtml), Is.True, GraphSamplePaths.DocumentHtml);
            string committed = File.ReadAllText(GraphSamplePaths.DocumentHtml).Replace("\r\n", "\n");
            Assert.That(committed, Is.EqualTo(GraphSampleDocument.Render()),
                "Markdown を変えたら、見本の Scene の「文書を開く」か自動化コマンド build-shader-graph-samples-document で HTML を作り直してください。");
        }

        [Test]
        public void MarkdownConverterHandlesTheDocumentBlocks()
        {
            string html = OmniMarkdownHtml.Convert(
                "# 題名\n\n本文の **太字** と `a|b` と [リンク](x.md)。\n\n## 節\n\n- 一\n  - 二\n- 三\n\n1. 甲\n2. 乙\n\n" +
                "| 列 | 値 |\n| --- | ---: |\n| `x|y` | 1 |\n\n```hlsl\nfloat a < b;\n```\n\n> 引用\n\n---\n", "fallback");
            StringAssert.Contains("<title>題名</title>", html);
            StringAssert.Contains("<strong>太字</strong>", html);
            StringAssert.Contains("<code>a|b</code>", html);
            StringAssert.Contains("<a href=\"x.md\">リンク</a>", html);
            StringAssert.Contains("<h2 id=\"節\">節</h2>", html);
            StringAssert.Contains("<ul>\n<li>一<ul>\n<li>二</li>\n</ul>\n</li>\n<li>三</li>\n</ul>", html);
            StringAssert.Contains("<ol>\n<li>甲</li>\n<li>乙</li>\n</ol>", html);
            StringAssert.Contains("<td><code>x|y</code></td><td style=\"text-align:right\">1</td>", html);
            StringAssert.Contains("<pre><code class=\"language-hlsl\">float a &lt; b;</code></pre>", html);
            StringAssert.Contains("<blockquote>\n<p>引用</p>\n</blockquote>", html);
            StringAssert.Contains("<hr>", html);
        }
    }
}
