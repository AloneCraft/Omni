using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class RadialVfxShaderPatcherTests
    {
        private const string RenderSource =
            "Shader \"Hidden/VFX/Test\"\n" +
            "{\n" +
            "HLSLINCLUDE\n" +
            "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
            "float3 Test(float3 p) { return GetCameraRelativePositionWS(attributes.position); }\n" +
            "ENDHLSL\n" +
            "}\n";

        [Test]
        public void Patch_RenderShader_AddsRadialContractAndSortMapping()
        {
            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(RenderSource);
            Assert.IsTrue(result.Supported, result.Error);
            Assert.IsTrue(result.Changed);
            StringAssert.Contains(RadialVfxShaderPatcher.SchemaMarker, result.Text);
            StringAssert.Contains(RadialVfxShaderPatcher.InjectInclude, result.Text);
            StringAssert.Contains(RadialVfxShaderPatcher.SentinelProperty, result.Text);
            StringAssert.Contains("_RadialGlobal_PreviousRadialTransformRelative", result.Text);
            StringAssert.Contains("OmniVfxSortPositionRWS(attributes.position)", result.Text);
        }

        /// <summary>
        /// VFX Graph 17.6 の生成ソースは、URP の VFXCommon.hlsl の後にパッケージの VFXCommon.hlsl を include します。
        /// 注入はパッケージの後ろにだけ入ります（URP の後ろに入ると、まだ定義されていない TransformPositionVFXToWorld を参照してコンパイルできない）。
        /// </summary>
        [Test]
        public void Patch_InjectsOnlyAfterPackageVfxCommon()
        {
            const string urpInclude = "#include \"Packages/com.unity.render-pipelines.universal/Runtime/VFXGraph/Shaders/VFXCommon.hlsl\"";
            const string packageInclude = "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"";
            string source =
                "Shader \"Hidden/VFX/Test\"\n{\nSubShader\n{\nPass\n{\nHLSLPROGRAM\n" +
                urpInclude + "\n" + packageInclude + "\nfloat4 a;\nENDHLSL\n}\nPass\n{\nHLSLPROGRAM\n" +
                urpInclude + "\n" + packageInclude + "\nfloat4 b;\nENDHLSL\n}\n}\n}\n";
            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(source);
            Assert.IsTrue(result.Supported, result.Error);
            string text = result.Text;
            int urp = text.IndexOf(urpInclude, System.StringComparison.Ordinal);
            int package = text.IndexOf(packageInclude, System.StringComparison.Ordinal);
            int inject = text.IndexOf(RadialVfxShaderPatcher.InjectInclude, System.StringComparison.Ordinal);
            Assert.That(inject, Is.GreaterThan(package), "最初の注入はパッケージの VFXCommon の後ろ");
            Assert.That(text.Substring(urp, package - urp), Does.Not.Contain(RadialVfxShaderPatcher.InjectInclude), "URP の VFXCommon の後ろには入れない");
            Assert.That(System.Text.RegularExpressions.Regex.Matches(text, System.Text.RegularExpressions.Regex.Escape(RadialVfxShaderPatcher.InjectInclude)).Count, Is.EqualTo(2), "パスごとに1回");
        }

        /// <summary>URP の VFX Lit を使うパスには、照明に物理位置を渡す注入が入ります。</summary>
        [Test]
        public void Patch_LitPass_ReceivesPhysicalLightingInjection()
        {
            const string source =
                "Shader \"Hidden/VFX/Lit\"\n{\nSubShader\n{\nPass\n{\nHLSLPROGRAM\n" +
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
                "#include \"Packages/com.unity.render-pipelines.universal/Runtime/VFXGraph/Shaders/VFXLitPixelOutput.hlsl\"\n" +
                "ENDHLSL\n}\n}\n}\n";
            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(source);
            Assert.IsTrue(result.Supported, result.Error);
            Assert.IsTrue(RadialVfxShaderPatcher.TryFindLitPassWithoutInjection(result.Text, out string error), error);
        }

        /// <summary>Lit を使うのに注入できないパス（VFXCommon の include が無い）があれば、パッチを当てずに対応外にします（Fail Closed）。</summary>
        [Test]
        public void Patch_LitPassWithoutInjection_IsUnsupported()
        {
            const string source =
                "Shader \"Hidden/VFX/Lit\"\n{\nSubShader\n{\nPass\n{\nHLSLPROGRAM\n" +
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\nfloat4 a;\nENDHLSL\n}\n" +
                "Pass\n{\nHLSLPROGRAM\n" +
                "#include \"Packages/com.unity.render-pipelines.universal/Runtime/VFXGraph/Shaders/VFXLitPixelOutput.hlsl\"\n" +
                "ENDHLSL\n}\n}\n}\n";
            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(source);
            Assert.IsFalse(result.Supported);
            StringAssert.Contains("physical-lighting", result.Error);
        }

        [Test]
        public void Patch_SecondPass_IsIdempotent()
        {
            string once = RadialVfxShaderPatcher.Patch(RenderSource).Text;
            RadialVfxShaderPatcher.PatchResult twice = RadialVfxShaderPatcher.Patch(once);
            Assert.IsTrue(twice.Supported, twice.Error);
            Assert.IsFalse(twice.Changed);
            Assert.AreEqual(once, twice.Text);
        }

        [Test]
        public void Patch_SimulationCompute_IsNotModified()
        {
            const string simulation =
                "#pragma kernel CSMain\n" +
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
                "void CSMain(uint3 id : SV_DispatchThreadID) { }\n";
            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(simulation);
            Assert.IsFalse(result.Supported);
            Assert.IsFalse(result.Changed);
            Assert.AreEqual(simulation, result.Text);
        }

        [Test]
        public void Patch_PresentationWithoutVfxCommon_FailsClosed()
        {
            const string invalid =
                "Shader \"Hidden/VFX/Test\" { float4 VFXTransformPositionWorldToClip(float3 p); }";
            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(invalid);
            Assert.IsFalse(result.Supported);
            Assert.IsFalse(result.Changed);
            StringAssert.Contains("VFXCommon.hlsl", result.Error);
        }

        [Test]
        public void Patch_DecalOutput_MarksEveryPresentationSectionAndKeepsPropertiesAtShaderScope()
        {
            const string decalSource =
                "Shader \"Hidden/VFX/Decal\"\n{\n" +
                "SubShader\n{\nPass\n{\nHLSLPROGRAM\n" +
                "float4 materialProperties;\n" +
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
                "#define SHADERPASS SHADERPASS_DBUFFER_PROJECTOR\n" +
                "ENDHLSL\n}\n}\n}\n";

            RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(decalSource);

            Assert.IsTrue(result.Supported, result.Error);
            StringAssert.Contains(RadialVfxShaderPatcher.DecalOutputMarker, result.Text);
            int properties = result.Text.IndexOf("Properties", System.StringComparison.Ordinal);
            int subShader = result.Text.IndexOf("SubShader", System.StringComparison.Ordinal);
            Assert.That(properties, Is.GreaterThanOrEqualTo(0));
            Assert.That(properties, Is.LessThan(subShader));
            StringAssert.Contains("float4 materialProperties;", result.Text);
        }
    }
}
