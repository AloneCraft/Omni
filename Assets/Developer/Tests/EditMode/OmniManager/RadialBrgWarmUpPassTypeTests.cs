using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 生成した BRG シェーダーの初回の描画の準備が、実際にある Pass の種類を選ぶことを検証します。
    /// 種類を決め打ちすると、LightMode の無いシェーダーが 1 つあるだけで Scene 全体の BRG が止まります。
    /// </summary>
    public sealed class RadialBrgWarmUpPassTypeTests
    {
        [TestCase("", PassType.Normal)]
        [TestCase("Always", PassType.Normal)]
        [TestCase("SRPDefaultUnlit", PassType.ScriptableRenderPipelineDefaultUnlit)]
        [TestCase("UniversalForward", PassType.ScriptableRenderPipeline)]
        [TestCase("DepthOnly", PassType.ScriptableRenderPipeline)]
        [TestCase(",DepthOnly", PassType.ScriptableRenderPipeline)]
        [TestCase("ShadowCaster,", PassType.Normal)]
        public void SelectedPassType_ExistsAndWarmsUp(string lightModes, PassType expected)
        {
            Shader shader = CreateShader(lightModes);
            var variants = new ShaderVariantCollection();
            try
            {
                Assert.That(RadialSceneBatchBackend.TryGetWarmUpPassType(shader, out PassType actual), Is.True);
                Assert.That(actual, Is.EqualTo(expected));

                // 種類が無ければ、ここで Unity が例外を出します。
                variants.Add(new ShaderVariantCollection.ShaderVariant(shader, actual, "DOTS_INSTANCING_ON"));
                variants.WarmUp();
                Assert.That(variants.isWarmedUp, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(variants);
                Object.DestroyImmediate(shader);
            }
        }

        [TestCase("ShadowCaster")]
        [TestCase("Meta,MotionVectors")]
        public void NoDrawPass_HasNothingToWarmUp(string lightModes)
        {
            Shader shader = CreateShader(lightModes);
            try
            {
                Assert.That(RadialSceneBatchBackend.TryGetWarmUpPassType(shader, out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(shader);
            }
        }

        private static Shader CreateShader(string lightModes)
        {
            string passes = string.Empty;
            foreach (string mode in lightModes.Split(','))
            {
                string tags = mode.Length == 0 ? string.Empty : "Tags { \"LightMode\" = \"" + mode + "\" }";
                passes += "Pass { " + tags + @"
HLSLPROGRAM
#pragma target 4.5
#pragma vertex Vert
#pragma fragment Frag
#pragma multi_compile DOTS_INSTANCING_ON
#pragma editor_sync_compilation
float4 Vert(float4 position : POSITION) : SV_POSITION { return position; }
float4 Frag() : SV_Target { return 1; }
ENDHLSL
}
";
            }

            Shader shader = ShaderUtil.CreateShaderAsset(
                "Shader \"Hidden/Omni/Tests/BrgWarmUpPassType\" { SubShader { " + passes + "} }", false);
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            return shader;
        }
    }
}
