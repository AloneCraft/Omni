using System;
using NUnit.Framework;
using Omni.Editor.BatchRendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Scene BRG用Shaderが、Terminal相当のLit fragmentでも環境SHを初期化する契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class RadialBrgLightingContractTests
    {
        /// <summary>
        /// 色と深度をout引数で返すfragmentでも、GI評価前にDOTS instanceとSHを初期化します。
        /// </summary>
        [Test]
        public void PrepareBrgShader_MultiOutputFragmentInitializesDotsShBeforeGi()
        {
            const string source =
                "HLSLPROGRAM\n" +
                "#pragma vertex LitPassVertex\n" +
                "#pragma fragment LitPassFragment\n" +
                "struct Attributes\n" +
                "{\n" +
                "    float4 positionOS : POSITION;\n" +
                "};\n" +
                "struct Varyings\n" +
                "{\n" +
                "    float4 positionCS : SV_POSITION;\n" +
                "};\n" +
                "Varyings LitPassVertex(Attributes input)\n" +
                "{\n" +
                "    Varyings output = (Varyings)0;\n" +
                "    return output;\n" +
                "}\n" +
                "void LitPassFragment(\n" +
                "    Varyings input,\n" +
                "    out half4 outputColor : SV_Target,\n" +
                "    out float outputDepth : SV_Depth)\n" +
                "{\n" +
                "    half3 bakedGI = SAMPLE_GI(float2(0, 0), half3(0, 0, 0), half3(0, 1, 0));\n" +
                "    outputColor = half4(bakedGI, 1);\n" +
                "    outputDepth = input.positionCS.z;\n" +
                "}\n" +
                "ENDHLSL";

            string result = RadialSceneBrgEditorIntegration
                .PrepareBrgShaderProgramsForTests(source);

            StringAssert.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", result);
            StringAssert.Contains(
                "UNITY_TRANSFER_INSTANCE_ID(input, output);",
                result);
            StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input);", result);
            StringAssert.Contains("UNITY_SETUP_DOTS_SH_COEFFS;", result);

            int shSetup = result.IndexOf(
                "UNITY_SETUP_DOTS_SH_COEFFS;",
                StringComparison.Ordinal);
            int sampleGi = result.IndexOf("SAMPLE_GI(", StringComparison.Ordinal);
            Assert.That(shSetup, Is.GreaterThanOrEqualTo(0));
            Assert.That(sampleGi, Is.GreaterThan(shSetup));
        }
    }
}
