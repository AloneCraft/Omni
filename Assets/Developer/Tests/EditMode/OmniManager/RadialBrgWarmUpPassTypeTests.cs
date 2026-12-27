using System.Collections.Generic;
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

        /// <summary>
        /// 準備するのは、Material が実際に使う組み合わせです。共通の組み合わせだけでは、キーワードを初めて使う
        /// 1 枚で効果が欠けます。Pass が受け取らないキーワードは混ぜません。
        /// </summary>
        [Test]
        public void MaterialVariants_UseEnabledKeywordsThatThePassDeclares()
        {
            Shader shader = CreateShader("UniversalForward,ShadowCaster",
                "#pragma shader_feature_local _TEST_FEATURE\n#pragma multi_compile _ _TEST_GLOBAL\n");
            var material = new Material(shader);
            var variants = new ShaderVariantCollection();
            var prepared = new HashSet<string>();
            GlobalKeyword[] globals = { GlobalKeyword.Create("_TEST_GLOBAL"), GlobalKeyword.Create("_TEST_UNDECLARED") };
            try
            {
                RadialSceneBatchBackend.AddBrgVariants(material, globals, prepared, variants);
                Assert.That(variants.variantCount, Is.EqualTo(1));
                Assert.That(Contains("DOTS_INSTANCING_ON", "_TEST_GLOBAL"), Is.True);

                material.EnableKeyword("_TEST_FEATURE");
                RadialSceneBatchBackend.AddBrgVariants(material, globals, prepared, variants);
                Assert.That(variants.variantCount, Is.EqualTo(2));
                Assert.That(Contains("DOTS_INSTANCING_ON", "_TEST_GLOBAL", "_TEST_FEATURE"), Is.True);

                // 準備ずみの組み合わせは繰り返しません。
                RadialSceneBatchBackend.AddBrgVariants(material, globals, prepared, variants);
                Assert.That(variants.variantCount, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(variants);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(shader);
            }

            bool Contains(params string[] keywords) => variants.Contains(
                new ShaderVariantCollection.ShaderVariant(shader, PassType.ScriptableRenderPipeline, keywords));
        }

        /// <summary>実行中に元の Material のキーワードが変わったら、描く複製を知らせます。</summary>
        [Test]
        public void SharedMaterialKeywordChange_ReportsTheCopyThatIsDrawn()
        {
            Shader shader = CreateShader("UniversalForward", "#pragma shader_feature_local _TEST_FEATURE\n");
            var source = new Material(shader);
            var sidecar = new Material(shader);
            var reported = new List<Material>();
            var rebind = new HashSet<Material>();
            using var cache = new RadialBrgRuntimeMaterialCache { ValuesCopied = reported.Add };
            try
            {
                Material copy = cache.ResolveShared(source, sidecar);
                cache.SyncSharedProperties(null, rebind);
                Assert.That(reported, Is.Empty);

                source.EnableKeyword("_TEST_FEATURE");
                cache.SyncSharedProperties(null, rebind);
                Assert.That(reported, Is.EqualTo(new[] { copy }));
                Assert.That(copy.IsKeywordEnabled("_TEST_FEATURE"), Is.True);
                Assert.That(rebind, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(sidecar);
                Object.DestroyImmediate(shader);
            }
        }

        private static Shader CreateShader(string lightModes, string pragmas = "")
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
" + pragmas + @"float4 Vert(float4 position : POSITION) : SV_POSITION { return position; }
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
