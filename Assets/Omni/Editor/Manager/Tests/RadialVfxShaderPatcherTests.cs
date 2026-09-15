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
            StringAssert.Contains("OmniVfxWorldToCameraRelative(attributes.position)", result.Text);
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
        public void GeneratedShaderFileName_DuplicateSourceNamesRemainUniqueByIndex()
        {
            string first = RadialVfxBackend.GetGeneratedShaderFileName("Output/Strip", 0);
            string second = RadialVfxBackend.GetGeneratedShaderFileName("Output/Strip", 1);

            Assert.AreNotEqual(first, second);
            StringAssert.EndsWith("_0000.vfxshader", first);
            StringAssert.EndsWith("_0001.vfxshader", second);
            StringAssert.DoesNotContain("/", first);
        }
    }
}
