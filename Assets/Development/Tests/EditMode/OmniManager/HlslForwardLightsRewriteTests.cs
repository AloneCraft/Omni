using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Forward の追加ライトを全可視ライトで評価するヘッダー（RadialForwardLights.hlsl）を、Lighting.hlsl の直前へ
    /// 注入する変換規則の契約です。Forward の物体ごとのライト一覧は、Radial の写像で物理位置のライトと合わず空になります。
    /// </summary>
    public sealed class HlslForwardLightsRewriteTests
    {
        private const string Lighting =
            "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"";

        private static readonly string[] PassesWithLighting =
        {
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8Passes.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl",
        };

        [Test]
        public void Apply_InsertsTheHeaderImmediatelyBeforeTheLightingInclude()
        {
            string source = "#ifndef X\n#define X\n#include \"A.hlsl\"\n    " + Lighting + "\n#include \"B.hlsl\"\n#endif\n";

            HlslRewriteRules.RuleResult result = HlslForwardLightsRewrite.Apply(source);

            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.AreEqual(
                "#ifndef X\n#define X\n#include \"A.hlsl\"\n    " + HlslForwardLightsRewrite.IncludeLine + "\n    " +
                Lighting + "\n#include \"B.hlsl\"\n#endif\n",
                result.Text);
        }

        [Test]
        public void Apply_IsIdempotentAndLeavesFilesWithoutLightingAlone()
        {
            string withLighting = Lighting + "\n";
            string once = HlslForwardLightsRewrite.Apply(withLighting).Text;
            Assert.AreEqual(once, HlslForwardLightsRewrite.Apply(once).Text);

            const string withoutLighting = "#include \"Core.hlsl\"\nfloat4 Frag() { return 0; }\n";
            Assert.AreEqual(withoutLighting, HlslForwardLightsRewrite.Apply(withoutLighting).Text);
        }

        [Test]
        public void Apply_FailsClosedWhenTheLightingIncludeIsNotAtTheStartOfItsLine()
        {
            HlslRewriteRules.RuleResult result =
                HlslForwardLightsRewrite.Apply("#define A 1 " + Lighting + "\n");

            Assert.IsTrue(result.Failed);
        }

        [Test]
        public void MaterializedRadialPasses_IncludeTheHeaderBeforeLighting()
        {
            var fs = new UnityShaderFileSystem();
            foreach (string pass in PassesWithLighting)
            {
                HlslSidecarMaterializer.MaterializeResult result =
                    HlslSidecarMaterializer.MaterializeRadialLighting(pass, fs);

                Assert.IsFalse(result.Failed, pass + ": " + result.FailureReason);
                int header = result.Text.IndexOf("RadialForwardLights.hlsl", System.StringComparison.Ordinal);
                int lighting = result.Text.IndexOf(Lighting, System.StringComparison.Ordinal);
                Assert.GreaterOrEqual(lighting, 0, pass + " no longer includes Lighting.hlsl");
                Assert.GreaterOrEqual(header, 0, pass + " has no RadialForwardLights include");
                Assert.Less(header, lighting, pass + ": the header must come before Lighting.hlsl");
            }
        }
    }
}
