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
            StringAssert.Contains("if (OmniRadialUsesAnyTransform()) input.vertex.xyz -= omniBillboardInputCenter;", result.Text);
        }
    }
}
