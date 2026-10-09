using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager.Radial;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Manager が URP Shader だけを Radial 変換し、BRP 専用 Shader を
    /// 生成開始前に拒否する契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniShaderPipelineValidatorTests
    {
        // URP 3D Sample の Custom/StencilOnly（Render Objects の上書き Material が使う）と同じ形の、
        // プログラムの無い固定機能の Shader です。
        private const string FixedFunctionStencilSource = @"Shader ""Custom/StencilOnly"" {
    Properties{
        _Color(""Color"", Color) = (1,1,1,1)
    }
        SubShader{
            Tags { ""RenderType"" = ""Opaque"" ""Queue"" = ""Geometry""}
            LOD 200
            ZWrite Off

            Stencil
            {
                Ref 1
                Comp Always
                Pass Replace
            }

            ColorMask 0

            Pass{}
    }
}";

        private const string FixedFunctionTempRoot = "Assets/__OmniFixedFunctionShaderTest";

        [Test]
        public void FixedFunctionStencilShader_IsRejectedAsFixedFunctionWithSubstituteGuidance()
        {
            // 取り込み試験（URPDemo の TerminalScene）で「non-URP render pipeline」と誤って分類された Shader です。
            // 変換しない（Fail Closed）のは正しく、理由は「プログラムが無い」、直し方は代わりの Shader の登録です。
            const string path = "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
            OmniShaderPatcher.PatchResult patched =
                OmniShaderGenerator.PatchText(FixedFunctionStencilSource, path);

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                FixedFunctionStencilSource, path, patched, out string error));
            // 文はEditorの言語で訳されるので、言語に依らない語で確かめます。
            StringAssert.Contains(path, error);
            StringAssert.Contains("Custom/StencilOnly", error);
            StringAssert.Contains("HLSLPROGRAM", error);
            StringAssert.Contains("OmniRadialShaderSubstitutes", error);
            StringAssert.DoesNotContain("non-URP render pipeline", error);
            StringAssert.DoesNotContain("Built-in Render Pipeline", error);
        }

        [Test]
        public void FixedFunctionPassWithUrpTag_IsRejectedBeforeGeneration()
        {
            // RenderPipeline タグが URP でも、プログラムが無ければ写像を足す所が無い。以前は検証を通り、
            // 写像の無い写しを生成してから Material の段で止まっていた。
            const string path = "Assets/Tests/UrpTaggedFixedFunction.shader";
            const string source = @"Shader ""Tests/UrpTaggedFixedFunction""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }
        Pass { ColorMask 0 ZWrite Off }
    }
}";
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, path);

            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(source, path, patched, out string error));
            StringAssert.Contains("OmniRadialShaderSubstitutes", error);
            StringAssert.Contains(path, error);
        }

        [Test]
        public void ProgramlessShaderWithUsePass_IsNotClassifiedAsFixedFunction()
        {
            // UsePass は別の Shader の Pass（プログラムを持ち得る）を使うので、固定機能とは言えない。
            const string path = "Assets/Tests/UsePassOnly.shader";
            const string source = @"Shader ""Tests/UsePassOnly""
{
    SubShader
    {
        UsePass ""Tests/Other/MAIN""
        Pass { ColorMask 0 }
    }
}";
            Assert.IsFalse(OmniShaderPipelineValidator.IsFixedFunctionOnly(Parse(source)));
            Assert.IsTrue(OmniShaderPipelineValidator.IsFixedFunctionOnly(Parse(FixedFunctionStencilSource)));
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, path);
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(source, path, patched, out string error));
            StringAssert.DoesNotContain("OmniRadialShaderSubstitutes", error);
        }

        [Test]
        public void FixedFunctionShaderGeneration_ReportsTheCauseInTheMaterialReason()
        {
            // 生成器の戻り値はパスだけなので、以前は切替の理由が「Radial Shader generation failed: パス」だけで、
            // 原因と直し方は Console にしか出なかった。Material の理由（切替の結果、Omni Manager）にも同じ原因を付ける。
            string shaderPath = FixedFunctionTempRoot + "/FixedFunctionStencil.shader";
            AssetDatabase.DeleteAsset(FixedFunctionTempRoot);
            AssetDatabase.CreateFolder("Assets", FixedFunctionTempRoot.Substring("Assets/".Length));
            try
            {
                // この開発環境には Radial 版に書き換えた同名の Custom/StencilOnly があるので、名前だけ替えて取り込みます。
                File.WriteAllText(Path.GetFullPath(shaderPath), FixedFunctionStencilSource.Replace(
                    "Custom/StencilOnly", "Tests/FixedFunctionStencil"));
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                Assert.IsNotNull(shader, shaderPath);

                LogAssert.Expect(LogType.Error, new Regex(
                    @"^\[OmniShaderGen\] .*" + Regex.Escape(shaderPath)));
                Assert.IsFalse(RadialMaterialPreparationService.TryResolveRadialShader(
                    shader, true, out Shader radial, out _, out string reason));
                Assert.IsNull(radial);
                StringAssert.Contains("Radial Shader generation failed: " + shaderPath, reason);
                StringAssert.Contains("OmniRadialShaderSubstitutes", reason);
                StringAssert.DoesNotContain("\n", reason, "理由は1行に収めます（最初の行だけを出す通知があるため）。");
                Assert.IsFalse(File.Exists(Path.GetFullPath(RadialMaterialConverter.GetOmniOutputPath(shaderPath))),
                    "変換しない Shader の写しを書いてはいけません。");
            }
            finally
            {
                AssetDatabase.DeleteAsset(FixedFunctionTempRoot);
            }
        }

        private static Omni.Editor.Manager.ShaderLab.ShaderLabDocument Parse(string source)
        {
            Assert.IsTrue(Omni.Editor.Manager.ShaderLab.ShaderLabParser.TryParse(
                source, out Omni.Editor.Manager.ShaderLab.ShaderLabDocument document, out string error, out _), error);
            return document;
        }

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
            StringAssert.Contains("URP Lit Shader", error,
                "診断文はEditor言語で翻訳されるため、分類を示す言語共通語で確認します。");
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

        [TestCase("Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph")]
        [TestCase("Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph")]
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

            // Generateは生成内容が変わった時点でImportする。ここで同じGraphを
            // 強制再Importせず、生成器の通常経路でShaderとして読めることを検査する。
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
                "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
                "TMP_SDF_URP_Lit_LiberationSans.mat";
            const string expectedGuid = "96c9bcc553a8422bb0fd8c88d05a2684";
            const string shaderPath =
                "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";

            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            Assert.IsNotNull(material, materialPath);
            Assert.AreEqual(expectedGuid, AssetDatabase.AssetPathToGUID(materialPath),
                "Scene/Prefab参照を維持する既存Material GUIDが変化しました。");
            Assert.AreEqual(shaderPath, AssetDatabase.GetAssetPath(material.shader),
                "既存TMP Materialが公式URP Lit ShaderGraphを参照していません。");
        }
    }
}
