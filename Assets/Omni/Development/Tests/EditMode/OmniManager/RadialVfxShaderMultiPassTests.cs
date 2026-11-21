using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class RadialVfxShaderMultiPassTests
    {
        [Test]
        public void Patch_MultiPassShader_InjectsEveryVfxCommonSection()
        {
            const string common =
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n";
            string source =
                "Shader \"Hidden/VFX/Multi\"\n{\n" +
                "HLSLINCLUDE\n" + common + "ENDHLSL\n" +
                "HLSLPROGRAM\n" + common + "ENDHLSL\n}\n";

            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(source);
            Assert.IsTrue(result.Supported, result.Error);
            int includes = result.Text.Split(
                new[] { RadialVfxShaderPatcher.InjectInclude },
                System.StringSplitOptions.None).Length - 1;
            Assert.AreEqual(2, includes);
        }

        [Test]
        public void Patch_ShaderGraphSeparatesRasterClipFromPhysicalEyeDepth()
        {
            const string varyings =
                "#include \"Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl\"";
            const string physicalPosition = "float physicalW = TransformWorldToHClip(input.positionWS).w;";
            const string eyeDepth =
                "void Unity_SceneDepth_Eye_float(float4 UV, out float Out)\n" +
                "{\n    if (unity_OrthoParams.w == 1.0)\n" +
                "    { Out = LinearEyeDepth(ComputeWorldSpacePosition(UV.xy, SHADERGRAPH_SAMPLE_SCENE_DEPTH(UV.xy), UNITY_MATRIX_I_VP), UNITY_MATRIX_V); }\n" +
                "    else { Out = LinearEyeDepth(SHADERGRAPH_SAMPLE_SCENE_DEPTH(UV.xy), _ZBufferParams); }\n}\n";
            string source = "Shader \"Hidden/VFX/Graph\"\n{\nHLSLPROGRAM\n#define HAVE_VFX_MODIFICATION\n" +
                eyeDepth + "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
                physicalPosition + "\n" + varyings + "\nENDHLSL\n}\n";

            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(source);

            Assert.That(result.Supported, Is.True, result.Error);
            StringAssert.Contains("Out = OmniVfxGraphSceneEyeDepth(UV.xy);", result.Text);
            StringAssert.Contains("Out = LinearEyeDepth(ComputeWorldSpacePosition(", result.Text);
            StringAssert.Contains(physicalPosition + "\n#if defined(HAVE_VFX_MODIFICATION)\n" +
                "#define TransformWorldToHClip(positionWS) OmniVfxGraphWorldToClip(positionWS)\n#endif\n" +
                varyings + "\n#if defined(HAVE_VFX_MODIFICATION)\n#undef TransformWorldToHClip", result.Text);
            Assert.That(RadialVfxShaderPatcher.Patch(result.Text).Text, Is.EqualTo(result.Text));
        }
    }
}
