using System.IO;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>URP Render Objects の override pass と Scene BRG の互換性を検証します。</summary>
    [TestFixture]
    public sealed class OmniRenderObjectsBrgCompatibilityValidatorTests
    {
        private const string StencilShaderPath =
            "Assets/Omni/Verification/Settings/Stencil/StencilOnly.shader";
        private const string StencilPassPath =
            "Assets/Omni/Runtime/Sharders/RadialStencilPass.hlsl";

        [Test]
        public void CustomStencilOnly_DefinesNativeAndDotsRadialPaths()
        {
            string shaderSource = File.ReadAllText(StencilShaderPath);
            string passSource = File.ReadAllText(StencilPassPath);
            string combined = shaderSource + "\n" + passSource;

            StringAssert.Contains("#pragma multi_compile _ DOTS_INSTANCING_ON", shaderSource);
            StringAssert.Contains("#define OMNI_BRG_SIDECAR 1", shaderSource);
            StringAssert.Contains("CBUFFER_START(UnityPerMaterial)", shaderSource);
            StringAssert.DoesNotContain("CBUFFER_START(RadialGlobalPerMaterial)", shaderSource);
            StringAssert.Contains(
                "Assets/Omni/Runtime/Sharders/RadialInject.hlsl",
                shaderSource);
            StringAssert.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", passSource);
            StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input);", passSource);
            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    combined,
                    out string reason),
                Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                reason);

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(StencilShaderPath);
            Assert.That(shader, Is.Not.Null);
            Assert.That(shader.passCount, Is.GreaterThan(0));
            StringAssert.Contains("Name \"StencilOnly\"", shaderSource);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
        }

        [Test]
        public void CustomStencilOnly_PreservesStencilAndColorMaskContract()
        {
            string source = File.ReadAllText(StencilShaderPath);

            StringAssert.Contains("ZWrite Off", source);
            StringAssert.Contains("ColorMask 0", source);
            StringAssert.Contains("Ref 1", source);
            StringAssert.Contains("Comp Always", source);
            StringAssert.Contains("Pass Replace", source);
        }

        [Test]
        public void ValidateSource_MissingDotsVariant_IsIncompatible()
        {
            const string source =
                "#include \"Assets/Omni/Runtime/Sharders/RadialInject.hlsl\"\n" +
                "#define OMNI_BRG_SIDECAR 1\n" +
                "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";

            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    source,
                    out string reason),
                Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
            StringAssert.Contains("DOTS_INSTANCING_ON", reason);
        }

        [Test]
        public void ValidateSource_MissingRadialContract_IsIncompatible()
        {
            const string source =
                "#pragma multi_compile _ DOTS_INSTANCING_ON\n" +
                "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";

            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(
                    source,
                    out string reason),
                Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
            StringAssert.Contains("Radial", reason);
        }

        [Test]
        public void ProductRendererAssets_AllOverridesAreBrgCompatible()
        {
            Assert.That(
                OmniRenderObjectsBrgCompatibilityValidator.TryValidateProductRendererAssets(
                    out string reason),
                Is.True,
                reason);
        }
    }
}
