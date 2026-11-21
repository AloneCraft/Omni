using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
namespace Omni.Editor.Manager.Tests
{
    public sealed class TerrainBillboardGeneratorTests
    {
        [Test]
        public void SpeedTree7Billboard_RewritesNativeCenterForRadialPasses()
        {
            const string source = "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7BillboardPasses.hlsl";
            var result = HlslSidecarMaterializer.MaterializeRadialLighting(source, new UnityShaderFileSystem());
            Assert.That(result.Failed, Is.False, result.FailureReason);
            Assert.That(result.Text.Split(new[] { "float3 omniBillboardInputCenter = input.vertex.xyz;" }, System.StringSplitOptions.None).Length - 1, Is.EqualTo(3));
            StringAssert.Contains("#if !defined(SHADOW_CASTER)", result.Text);
            StringAssert.Contains("float _OmniSpeedTree7NativeBillboardVertices;", result.Text);
            StringAssert.Contains("if (_OmniSpeedTree7NativeBillboardVertices > 0.5 && OmniRadialUsesAnyTransform())\n" +
                "        input.vertex.xyz -= omniBillboardInputCenter;", result.Text);
        }

        [Test]
        public void SpeedTree7Billboard_UsesPhysicalUvForAlphaInAllCameraPasses()
        {
            const string source = "Packages/com.unity.render-pipelines.universal/Shaders/Nature/";
            const string decode = "input.uvHueVariation.xy / max(input.omniDepthPositionOS.w, 1.0e-30f)";
            var files = new UnityShaderFileSystem();
            var billboard = HlslSidecarMaterializer.MaterializeRadialLighting(source + "SpeedTree7BillboardPasses.hlsl", files);
            var common = HlslSidecarMaterializer.MaterializeRadialLighting(source + "SpeedTree7CommonPasses.hlsl", files);

            Assert.That(billboard.Failed, Is.False, billboard.FailureReason);
            Assert.That(common.Failed, Is.False, common.FailureReason);
            StringAssert.Contains("#if !defined(SHADOW_CASTER)\n    output.uvHueVariation.xy *= output.omniDepthPositionOS.w;", billboard.Text);
            StringAssert.Contains(decode, billboard.Text);
            StringAssert.Contains("#if defined(UNIVERSAL_SPEEDTREE7BILLBOARD_PASSES_INCLUDED) && !defined(SHADOW_CASTER)", common.Text);
            Assert.That(common.Text.Split(new[] { decode }, System.StringSplitOptions.None).Length - 1, Is.EqualTo(3));
        }
    }
}
