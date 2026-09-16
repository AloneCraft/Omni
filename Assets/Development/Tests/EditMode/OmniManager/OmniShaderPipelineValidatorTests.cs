using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Radial;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Manager が URP Shader だけを Radial 変換し、BRP 専用 Shader を
    /// 生成開始前に拒否する契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniShaderPipelineValidatorTests
    {
        [Test]
        public void BrpOnlyShader_IsRejected()
        {
            const string path = "Assets/Tests/LegacyTmp.shader";
            const string source = @"Shader ""Legacy/TextMeshPro""
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error));
            StringAssert.Contains("Built-in Render Pipeline", error);
            StringAssert.Contains(path, error);
        }

        [Test]
        public void UrpShader_IsAccepted()
        {
            const string path = "Assets/Tests/TmpUrp.shader";
            const string source = @"Shader ""Tests/TextMeshPro URP""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass
        {
            HLSLPROGRAM
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL
        }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error), error);
        }

        [Test]
        public void UrpShaderWithBrpFallback_IsAccepted()
        {
            const string path = "Assets/Tests/UrpWithFallback.shader";
            const string source = @"Shader ""Tests/UrpWithFallback""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass { HLSLPROGRAM ENDHLSL }
    }
    SubShader
    {
        Pass { CGPROGRAM ENDCG }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error), error);
        }

        [Test]
        public void InlineUrpLitWithoutRadialLightingRewrite_IsRejected()
        {
            const string path = "Assets/Tests/InlineUrpLit.shader";
            const string source = @"Shader ""Tests/InlineUrpLit""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass
        {
            Tags { ""LightMode"" = ""UniversalForward"" }
            HLSLPROGRAM
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl""
            half4 frag(InputData inputData, SurfaceData surfaceData) : SV_Target
            {
                return UniversalFragmentPBR(inputData, surfaceData);
            }
            ENDHLSL
        }
    }
}";

            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                source, path, patched, out string error));
            StringAssert.Contains("Custom inline URP Lit Shader", error);
            StringAssert.Contains(path, error);
        }

        [Test]
        public void BatchContainingBrp_IsRejectedBeforeGeneration()
        {
            var sources = new List<OmniShaderPipelineValidator.SourceText>
            {
                new OmniShaderPipelineValidator.SourceText(
                    "Assets/Tests/Allowed.shader",
                    @"Shader ""Tests/Allowed"" { SubShader { Tags { ""RenderPipeline""=""UniversalPipeline"" } Pass { HLSLPROGRAM ENDHLSL } } }"),
                new OmniShaderPipelineValidator.SourceText(
                    "Assets/Tests/Rejected.shader",
                    @"Shader ""Tests/Rejected"" { SubShader { Pass { CGPROGRAM ENDCG } } }")
            };

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateAllText(
                sources, out string report));
            StringAssert.Contains("Assets/Tests/Rejected.shader", report);
            StringAssert.DoesNotContain("Assets/Tests/Allowed.shader\n", report);
        }

        [TestCase("Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph")]
        [TestCase("Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph")]
        public void OfficialTmpUrpShaderGraph_IsAcceptedAndManagerGeneratesRadialCopy(
            string sourcePath)
        {
            string sourceBefore = File.ReadAllText(Path.GetFullPath(sourcePath));
            Assert.IsTrue(
                OmniShaderPipelineValidator.TryValidatePath(sourcePath, out string error),
                error);

            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Assert.AreEqual(
                Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(sourcePath),
                generatedPath);
            Assert.IsTrue(File.Exists(Path.GetFullPath(generatedPath)), generatedPath);

            string generatedFirst = File.ReadAllText(Path.GetFullPath(generatedPath));
            StringAssert.Contains("RadialKeepObjectPosition", generatedFirst,
                "Radial頂点ノードが注入されていません");
            StringAssert.Contains("_RadialGlobal_UseRadialTransform", generatedFirst,
                "Radial契約プロパティが注入されていません");
            bool isLitGraph = sourcePath.EndsWith("TMP_SDF-URP Lit.shadergraph", System.StringComparison.OrdinalIgnoreCase);
            if (isLitGraph)
            {
                StringAssert.Contains("RadialGetLogicalViewDirection", generatedFirst,
                    "Lit GraphにLogical視線Custom Functionが注入されていません");
                StringAssert.Contains("RadialPreserveEmission", generatedFirst,
                    "Lit GraphにEmission恒等Custom Functionが注入されていません");
                StringAssert.Contains("VertexDescription.OmniLogicalViewDirection#3", generatedFirst,
                    "Lit GraphにLogical視線CustomInterpolator Blockが注入されていません");
                StringAssert.Contains("customBlockNodeName", generatedFirst,
                    "Lit GraphにLogical視線CustomInterpolator Nodeが注入されていません");
            }
            else
            {
                StringAssert.DoesNotContain("RadialGetLogicalViewDirection", generatedFirst,
                    "Unlit Graphへ不要なLogical視線Custom Functionを注入しました");
                StringAssert.DoesNotContain("RadialPreserveEmission", generatedFirst,
                    "Unlit Graphへ不要なEmission Custom Functionを注入しました");
            }
            Assert.AreEqual(sourceBefore, File.ReadAllText(Path.GetFullPath(sourcePath)),
                "Managerが公式TMP ShaderGraph原本を書き換えました");

            AssetDatabase.ImportAsset(
                generatedPath,
                ImportAssetOptions.ForceUpdate |
                ImportAssetOptions.ForceSynchronousImport);
            Shader generatedShader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.IsNotNull(generatedShader, "生成ShaderGraphをShaderとしてロードできません");
            Assert.IsFalse(ShaderUtil.ShaderHasError(generatedShader),
                "生成ShaderGraphにコンパイルエラーがあります");

            Assert.AreEqual(generatedPath, OmniShaderGenerator.Generate(sourcePath));
            Assert.AreEqual(generatedFirst, File.ReadAllText(Path.GetFullPath(generatedPath)),
                "同じShaderGraphの再生成が冪等ではありません");
        }

        [Test]
        public void MigratedTmpMaterial_KeepsGuidAndUsesOfficialUrpLitGraph()
        {
            const string materialPath =
                "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
                "TMP_SDF_URP_Lit_LiberationSans.mat";
            const string expectedGuid = "96c9bcc553a8422bb0fd8c88d05a2684";
            const string shaderPath =
                "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";

            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            Assert.IsNotNull(material, materialPath);
            Assert.AreEqual(expectedGuid, AssetDatabase.AssetPathToGUID(materialPath),
                "Scene/Prefab参照を維持する既存Material GUIDが変化しました。");
            Assert.AreEqual(shaderPath, AssetDatabase.GetAssetPath(material.shader),
                "既存TMP Materialが公式URP Lit ShaderGraphを参照していません。");
        }
    }
}
