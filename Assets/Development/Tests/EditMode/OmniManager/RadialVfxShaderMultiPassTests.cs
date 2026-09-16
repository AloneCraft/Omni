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
    }
}
