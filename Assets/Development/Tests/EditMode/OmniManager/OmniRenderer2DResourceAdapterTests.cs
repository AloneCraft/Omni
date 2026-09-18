using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class OmniRenderer2DResourceAdapterTests
    {
        private static readonly string[] MaterialSources =
        {
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Lit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Unlit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Mesh2D-Lit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Mesh2D-Unlit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Mask.shader",
        };

        [Test]
        public void AdapterContract_MatchesPinnedUnityAndUrp()
        {
            Assert.That(
                OmniRenderer2DResourceAdapter.TryValidateContract(out string error),
                Is.True,
                error);
        }

        [Test]
        public void RendererResources_AreConnectedAndRestorable()
        {
            Assert.That(
                OmniRenderer2DResourceAdapter.TryValidateInstalled(out string error),
                Is.True,
                error);
            Assert.That(
                AssetDatabase.LoadMainAssetAtPath(
                    OmniRenderer2DResourceAdapter.LedgerPath),
                Is.Not.Null);
        }

        [Test]
        public void Renderer2DAcceptance_RemainsFailClosedUntilVisualAndPlayerGatePasses()
        {
            Assert.That(
                OmniRenderer2DResourceAdapter.TryValidateAcceptance(out string error),
                Is.False);
            StringAssert.Contains("full Renderer2D acceptance gate", error);
            StringAssert.Contains("Mono/IL2CPP", error);
        }

        [Test]
        public void MaterialCatalog_ContainsFive2DMaterialsButNoInternalResources()
        {
            OmniShaderCatalog catalog =
                AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                    Omni.Converter.OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            Assert.That(catalog, Is.Not.Null);
            var sources = new HashSet<string>(
                catalog.Entries.Select(entry => entry.SourcePath));
            foreach (string source in MaterialSources)
            {
                Assert.That(sources, Does.Contain(source));
            }
            foreach (string source in OmniSrpShaderBatchGenerator.ProductRenderer2DSourcePaths)
            {
                Assert.That(sources, Does.Not.Contain(source));
            }
            Assert.That(catalog.Entries, Has.Count.EqualTo(22));
        }

        [Test]
        public void Product2DShaders_UseCanonicalProductRoots()
        {
            foreach (string source in MaterialSources.Concat(
                         OmniSrpShaderBatchGenerator.ProductRenderer2DSourcePaths))
            {
                string output = OmniShaderGenerator.GetProductStandardOutputPath(source);
                StringAssert.StartsWith(
                    "Assets/Omni/Radial/Universal Render Pipeline/", output);
                Assert.That(AssetDatabase.LoadMainAssetAtPath(output), Is.Not.Null, output);
            }
        }
    }
}
