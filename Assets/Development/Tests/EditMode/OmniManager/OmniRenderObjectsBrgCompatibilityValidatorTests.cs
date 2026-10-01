using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.BatchRendering;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>URP Render Objects の override pass と Scene BRG の互換性を検証します。</summary>
    [TestFixture]
    public sealed class OmniRenderObjectsBrgCompatibilityValidatorTests
    {
        private const string StencilShaderPath =
            "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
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
        public void ValidateShaderGraph()
        {
            const string sourceGraphPath =
                "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/RendererFeatures/OcclusionEffect/Dither_Graph.shadergraph";
            const string tempRoot = "Assets/OmniTestTemp_RenderObjectsShaderGraph";
            {
                //Radial へ変換していない Shader Graph は、Unknown ではなく非互換として理由を返す
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(sourceGraphPath);
                Assert.That(source, Is.Not.Null, sourceGraphPath);
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateShaderGraph(source, 0, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
                StringAssert.Contains("not converted to Radial", reason);
            }
            {
                //Radial 化した Shader Graph は、sidecar と同じく互換（Pass 0 の vertex に DOTS_INSTANCING_ON がある）
                string destination = tempRoot + "/Dither_Graph.shadergraph";
                AssetDatabase.DeleteAsset(tempRoot);
                AssetDatabase.CreateFolder("Assets", tempRoot.Substring("Assets/".Length));
                try
                {
                    byte[] injected = Omni.Converter.OmniShaderGraphInjector.CreateInjectedGraphBytes(
                        File.ReadAllBytes(sourceGraphPath), destination);
                    File.WriteAllBytes(destination, injected);
                    AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                    Shader radial = AssetDatabase.LoadAssetAtPath<Shader>(destination);
                    Assert.That(radial, Is.Not.Null, destination);
                    Assert.That(Omni.RadialMaterialContract.DeclaresRadialTransform(radial), Is.True);
                    Assert.That(
                        OmniRenderObjectsBrgCompatibilityValidator.ValidateShaderGraph(radial, 0, out string reason),
                        Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                        reason);
                }
                finally
                {
                    AssetDatabase.DeleteAsset(tempRoot);
                }
            }
        }

        [Test]
        public void ValidateWithoutRadialProjection()
        {
            {
                //RadialCamera が無い Scene 向けの基準では、Radial 契約が無くても DOTS instancing があれば互換
                const string source =
                    "#pragma multi_compile _ DOTS_INSTANCING_ON\n" +
                    "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(source, false, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                    reason);
            }
            {
                //同じ基準でも DOTS instancing が無ければ非互換
                const string source = "UNITY_VERTEX_INPUT_INSTANCE_ID\nUNITY_SETUP_INSTANCE_ID(input);";
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateSourceForTests(source, false, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Incompatible));
                StringAssert.Contains("DOTS_INSTANCING_ON", reason);
            }
            {
                //Radial へ変換していない Shader Graph も、その基準では互換（Graph の importer が DOTS の variant を作る）
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(
                    "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/RendererFeatures/OcclusionEffect/Dither_Graph.shadergraph");
                Assert.That(source, Is.Not.Null);
                Assert.That(
                    OmniRenderObjectsBrgCompatibilityValidator.ValidateShaderGraph(source, 0, false, out string reason),
                    Is.EqualTo(OmniBrgOverrideCompatibility.Compatible),
                    reason);
            }
        }

        [Test]
        public void LoadedScenesContainEnabledRadialCamera()
        {
            var cameraObject = new GameObject("RadialCameraPresenceTest", typeof(Camera));
            try
            {
                {
                    //RadialCamera の無い Camera だけなら false
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.False);
                }
                var radial = cameraObject.AddComponent<RadialCamera>();
                {
                    //無効な RadialCamera は数えない（有効になったときに検査し直す）
                    radial.enabled = false;
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.False);
                }
                {
                    //有効な RadialCamera があれば true
                    radial.enabled = true;
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.True);
                }
                {
                    //GameObject が無効なら数えない
                    cameraObject.SetActive(false);
                    Assert.That(RadialSceneBrgEditorIntegration.LoadedScenesContainEnabledRadialCamera(), Is.False);
                }
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void OnRadialCameraEnabled()
        {
            RenderPipelineAsset previous = QualitySettings.renderPipeline;
            try
            {
                {
                    //Radial 投影まで要求する基準で検査済みなら何もしない
                    RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = false;
                    RadialSceneBrgEditorIntegration.OnRadialCameraEnabled();
                    Assert.That(RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests, Is.False);
                }
                {
                    //製品の上書き（StencilOnly）は Radial 契約を持つので、RadialCamera が有効になっても止めない
                    RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = true;
                    RadialSceneBrgEditorIntegration.OnRadialCameraEnabled();
                    Assert.That(RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests, Is.False);
                    Assert.That(RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests, Is.False);
                }
                {
                    //Radial 化していない上書きを持つ URP 資産では、RadialCamera が有効になった時点で止める
                    QualitySettings.renderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                        "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Settings/PackageSamplesURPAsset.asset");
                    Assert.That(QualitySettings.renderPipeline, Is.Not.Null);
                    RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = true;
                    LogAssert.Expect(LogType.Error, new Regex("once a RadialCamera is enabled"));
                    RadialSceneBrgEditorIntegration.OnRadialCameraEnabled();
                    Assert.That(RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests, Is.True);
                }
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
                RadialSceneBrgEditorIntegration.RenderObjectsValidatedWithoutRadialForTests = false;
                RadialSceneBrgEditorIntegration.BlockedUntilRadialRevalidationForTests = false;
                RadialSceneBrgEditorIntegration.QueueRefresh();
            }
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
