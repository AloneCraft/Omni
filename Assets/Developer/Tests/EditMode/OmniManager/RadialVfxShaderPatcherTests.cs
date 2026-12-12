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
        public void Patch_CutoutQuad_UpgradesAllCameraDepthWritersOnce()
        {
            string camera = CutoutPass("DepthOnly") + CutoutPass("DepthNormalsOnly") +
                CutoutPass("UniversalForwardOnly");
            string shadow = CutoutPass("ShadowCaster");
            string original = CutoutShader(camera + shadow);
            var first = RadialVfxShaderPatcher.Patch(original, true);
            Assert.That(first.Supported, Is.True, first.Error);
            Assert.That(first.Text.Split(new[] { " : SV_Depth" }, System.StringSplitOptions.None).Length - 1, Is.EqualTo(3));
            Assert.That(first.Text, Does.Contain("outDepthColor = omniDepth;"));
            Assert.That(first.Text, Does.Contain("dummy = float4(omniDepth,"));
            string unchangedShadow = shadow.Replace("VFXCommon.hlsl\"\n",
                "VFXCommon.hlsl\"\n" + RadialVfxShaderPatcher.InjectInclude + "\n");
            StringAssert.Contains(unchangedShadow, first.Text);
            var repeat = RadialVfxShaderPatcher.Patch(first.Text, true);
            Assert.IsFalse(repeat.Changed);
            Assert.AreEqual(first.Text, repeat.Text);

            string previous = original.Replace("VFXCommon.hlsl\"\n",
                "VFXCommon.hlsl\"\n" + RadialVfxShaderPatcher.InjectInclude + "\n");
            previous = previous.Insert(previous.IndexOf(RadialVfxShaderPatcher.InjectInclude, System.StringComparison.Ordinal),
                "// OMNI_RADIAL_VFX_PATCH_SCHEMA 8\n");
            Assert.AreEqual(first.Text, RadialVfxShaderPatcher.Patch(previous, true).Text);
        }

        [Test]
        public void Patch_CutoutQuad_PreservesOtherPathsAndRejectsPartialDepthWrites()
        {
            string shader = CutoutShader(CutoutPass("DepthOnly") + CutoutPass("DepthNormalsOnly") +
                CutoutPass("UniversalForwardOnly"));
            Assert.That(RadialVfxShaderPatcher.Patch(shader).Text, Does.Not.Contain("SV_Depth"));
            foreach (string other in new[] { shader.Replace("ZWrite On", "ZWrite Off"),
                shader.Replace("USE_ALPHA_TEST 1", "USE_ALPHA_TEST 0"),
                shader.Replace("USE_FLIPBOOK 1", "USE_FLIPBOOK 1\n#define USE_FLIPBOOK_INTERPOLATION 1") })
            {
                var result = RadialVfxShaderPatcher.Patch(other, true);
                Assert.IsTrue(result.Supported, result.Error);
                Assert.That(result.Text, Does.Not.Contain("SV_Depth"));
            }
            string conflict = shader.Replace("void frag(", "float4 payload : TEXCOORD15;\nvoid frag(");
            var failed = RadialVfxShaderPatcher.Patch(conflict, true);
            Assert.IsFalse(failed.Supported);
            Assert.AreEqual(conflict, failed.Text);
        }

        [Test]
        public void Patch_LayeredCutoutGraph_UsesPhysicalWOnlyForCameraPass()
        {
            string Pass(string mode) => "Pass\n{\nZWrite On\nZTest LEqual\nHLSLPROGRAM\n" +
                "#define HAVE_VFX_MODIFICATION\n#define _ALPHATEST_ON 1\n#define VARYINGS_NEED_TEXCOORD0\n" +
                "#define SHADERPASS SHADERPASS_" + mode + "\n" +
                "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
                "#include \"Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl\"\nENDHLSL\n}\n";
            string shader = "Shader \"Hidden/VFX/Graph\"\n{\nTags { \"RenderType\"=\"Opaque\" }\n" +
                Pass("UNLIT") + Pass("SHADOWCASTER") + "}\n";
            Assert.That(RadialVfxShaderPatcher.Patch(shader).Text, Does.Not.Contain("OmniVfxGraphCutoutToClip"));
            var result = RadialVfxShaderPatcher.Patch(shader, true);
            Assert.IsTrue(result.Supported, result.Error);
            string[] sections = result.Text.Split(new[] { "SHADERPASS_SHADOWCASTER" }, System.StringSplitOptions.None);
            StringAssert.Contains("OmniVfxGraphCutoutToClip", sections[0]);
            StringAssert.Contains("OmniVfxGraphWorldToClip", sections[1]);
            Assert.That(result.Text, Does.Not.Contain("SV_Depth"));
        }

        private static string CutoutShader(string passes) =>
            "Shader \"Hidden/VFX/Cutout\"\n{\nSubShader {\nTags { \"RenderType\"=\"Opaque\" }\nZWrite On\nZTest LEqual\n" +
            "HLSLINCLUDE\n#define VFX_PRIMITIVE_QUAD 1\n#define USE_ALPHA_TEST 1\n#define USE_FLIPBOOK 1\nENDHLSL\n" +
            passes + "}\n}\n";

        private static string CutoutPass(string mode) =>
            "Pass\n{\nTags { \"LightMode\"=\"" + mode + "\" }\nHLSLPROGRAM\n" +
            "#include \"Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"\n" +
            "struct ps_input { float4 pos : SV_POSITION;\n};\n" +
            "void vert() { o.VFX_VARYING_POSCS = TransformPositionVFXToClip(vPos); }\n" +
            "void frag(ps_input i, out float4 dummy : SV_Target0) {\nUNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);\n" +
            "outDepthColor = i.VFX_VARYING_POSCS.z;\ndummy = float4(i.VFX_VARYING_POSCS.z, 0,0,0);\n}\nENDHLSL\n}\n";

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
