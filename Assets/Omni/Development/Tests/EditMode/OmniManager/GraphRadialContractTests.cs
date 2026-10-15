using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Shader Graph が Radial（対数）へ変換できる範囲と、できない範囲を固定します（文書: Docs/RadialGenerator.md「Shader Graph の変換できる範囲」）。
    /// 変換できる側は、デモ（CosmicScale）の Unlit Graph と、深度の確認用 Graph を実際に変換して契約を確かめます。
    /// できない側は、URP の SubTarget ごとに、拒否の理由が出ることを確かめます。
    /// </summary>
    [TestFixture]
    public sealed class GraphRadialContractTests
    {
        private const string CosmicGraphs = "Assets/Omni/Demos/CosmicScale/Shaders/Graphs";
        private const string DepthFixtures = "Assets/Omni/Development/Tests/EditMode/OmniManager/ShaderGraphDepth";

        /// <summary>
        /// 変換すると、頂点の位置を Radial へ渡すノードと Radial の契約プロパティが入り、元の Graph は変わらず、
        /// 再変換しても同じで、Shader としてエラーなく読め、Radial 対応（_RadialGlobal_UseRadialTransform を宣言）と判定されます。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicMoon.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph")]
        [TestCase(DepthFixtures + "/OmniGraphDepthFixtureUnlit.shadergraph")]
        [TestCase(DepthFixtures + "/OmniGraphDepthFixtureLit.shadergraph")]
        public void UnlitAndLitGraphs_ConvertToTheRadialContract(string sourcePath)
        {
            Assert.That(File.Exists(Path.GetFullPath(sourcePath)), Is.True, sourcePath);
            string sourceBefore = File.ReadAllText(Path.GetFullPath(sourcePath));
            Assert.That(OmniShaderPipelineValidator.TryValidatePath(sourcePath, out string error), Is.True, error);

            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Assert.That(generatedPath, Is.EqualTo(RadialMaterialConverter.GetOmniOutputPath(sourcePath)));
            string generated = File.ReadAllText(Path.GetFullPath(generatedPath));
            StringAssert.Contains("RadialKeepObjectPosition", generated, "Radial の頂点ノードが入っていません");
            StringAssert.Contains("_RadialGlobal_UseRadialTransform", generated, "Radial の契約プロパティが入っていません");
            Assert.That(File.ReadAllText(Path.GetFullPath(sourcePath)), Is.EqualTo(sourceBefore), "変換が元の Graph を書き換えました");

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, "生成した Graph を Shader として読めません: " + generatedPath);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, "生成した Graph にコンパイルエラーがあります: " + generatedPath);
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(shader), Is.True,
                "Radial 対応（_RadialGlobal_UseRadialTransform の宣言）と判定されません: " + generatedPath);

            Assert.That(OmniShaderGenerator.Generate(sourcePath), Is.EqualTo(generatedPath));
            Assert.That(File.ReadAllText(Path.GetFullPath(generatedPath)), Is.EqualTo(generated), "再変換が冪等ではありません");
        }

        /// <summary>
        /// 変換した Graph は、標準のバリアントと Scene BRG（DOTS_INSTANCING_ON）のバリアントの両方で、描画に使う Pass が D3D でコンパイルできます。
        /// DOTS のバリアントは、変換器の include が OMNI_BRG_SIDECAR を定義して camera packet と object 値を instance data から読むためのものです
        /// （無いと、遠い Logical 物体が BRG で描かれない。契約テスト GraphInclude_DefinesBrgSidecarContractForDotsVariants）。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph", "Unlit")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph", "Unlit")]
        public void ConvertedGraph_CompilesForStandardAndDotsVariants(string sourcePath, string forwardPass)
        {
            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, generatedPath);
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            int compiled = 0;
            for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
            {
                ShaderData.Pass pass = subshader.GetPass(passIndex);
                if (pass.Name != forwardPass && pass.Name != "DepthOnly") continue;
                foreach (string[] keywords in new[] { new string[0], new[] { "DOTS_INSTANCING_ON" } })
                    foreach (UnityEditor.Rendering.ShaderType stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
                    {
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(
                            stage, keywords, UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                        Assert.That(info.Success, Is.True,
                            $"{sourcePath} pass={pass.Name} [{string.Join(",", keywords)}] {stage}: " +
                            string.Join("; ", System.Array.ConvertAll(info.Messages, message => message.message)));
                        compiled++;
                    }
            }
            Assert.That(compiled, Is.EqualTo(8), "Forward(Unlit) と DepthOnly の 2 Pass × 2 バリアント × 2 ステージを確かめます");
        }

        /// <summary>
        /// Emission ブロックが無い Graph（Unlit）には、PBR の照明用の論理視線の注入（Custom Interpolator と Emission の恒等ノード）は入りません。
        /// View Direction ノードの値は、これとは別に、ノードの差し替えで論理視線になります（GraphViewDirectionTests）。
        /// </summary>
        [TestCase(CosmicGraphs + "/CosmicEarth.shadergraph")]
        [TestCase(CosmicGraphs + "/CosmicGasGiant.shadergraph")]
        public void UnlitGraph_GetsNoLogicalViewInjection(string sourcePath)
        {
            string generated = File.ReadAllText(Path.GetFullPath(OmniShaderGenerator.Generate(sourcePath)));
            StringAssert.DoesNotContain("RadialGetLogicalViewDirection", generated);
            StringAssert.DoesNotContain("RadialPreserveEmission", generated);
        }

        /// <summary>
        /// 一般の注入で扱う URP の SubTarget は Lit と Unlit だけです。Canvas・UI・Six-Way・Terrain Lit・2D の Sprite は、
        /// 物理照明の約束を確かめていないため、SubTarget の名前つきの理由で拒否されます。
        /// </summary>
        [TestCase("UniversalCanvasSubTarget")]
        [TestCase("UniversalUISubTarget")]
        [TestCase("UniversalSixWaySubTarget")]
        [TestCase("UniversalTerrainLitSubTarget")]
        [TestCase("UniversalSpriteLitSubTarget")]
        [TestCase("UniversalSpriteUnlitSubTarget")]
        public void UnverifiedUrpSubTargets_AreRejectedWithTheirName(string subTarget)
        {
            string text = "{\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph." + subTarget + "\"}";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(text, out string reason), Is.False);
            StringAssert.Contains(subTarget, reason);
            StringAssert.Contains("not verified", reason);
        }

        /// <summary>URP の SubTarget が 1 つも無い Graph（HDRP・Built-in・VFX だけの Target）は、Radial にできません。</summary>
        [Test]
        public void GraphWithoutUrpSubTarget_IsRejected()
        {
            const string hdrp = "{\"m_Type\": \"UnityEditor.Rendering.HighDefinition.ShaderGraph.HDLitSubTarget\"}";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets(hdrp, out string reason), Is.False);
            StringAssert.Contains("no URP SubTarget", reason);
        }

        /// <summary>Lit と Unlit の組み合わせは通り、Lit と未確認の組み合わせは、未確認の側の名前で拒否されます。</summary>
        [Test]
        public void MixedSubTargets_AreJudgedPerSubTarget()
        {
            const string lit = "\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget\"";
            const string unlit = "\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalUnlitSubTarget\"";
            const string sixWay = "\"m_Type\": \"UnityEditor.Rendering.Universal.ShaderGraph.UniversalSixWaySubTarget\"";
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets("{" + lit + "}{" + unlit + "}", out string reason), Is.True, reason);
            Assert.That(OmniShaderGraphInjector.TryValidateGeneralSubTargets("{" + lit + "}{" + sixWay + "}", out reason), Is.False);
            StringAssert.Contains("UniversalSixWaySubTarget", reason);
            StringAssert.DoesNotContain("UniversalLitSubTarget", reason);
        }

        /// <summary>一般の注入が扱う SubTarget の一覧が、文書（Lit と Unlit）と一致していることを固定します。</summary>
        [Test]
        public void SupportedGeneralSubTargets_AreLitAndUnlitOnly()
        {
            Assert.That(OmniShaderGraphInjector.SupportedGeneralSubTargets, Is.EquivalentTo(new[]
            {
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget",
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalUnlitSubTarget",
            }));
        }
    }
}
