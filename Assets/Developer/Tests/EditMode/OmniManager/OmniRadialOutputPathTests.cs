using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial の出力先規則（元の根を写す）と、旧配置 <c>User/&lt;パッケージ名&gt;</c> から新配置への移行の写像を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniRadialOutputPathTests
    {
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader",
            "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader")]
        [TestCase("Packages/com.unity.render-pipelines.universal/ShaderGraph/Decal.shadergraph",
            "Assets/Radial/Packages/com.unity.render-pipelines.universal/ShaderGraph/Decal.shadergraph")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Materials/Probe.mat",
            "Assets/Radial/Packages/com.unity.render-pipelines.universal/Materials/Probe.mat")]
        [TestCase("Assets/Omni/Core/Shaders/GraphSamples/OmniGraphPlanet.shadergraph",
            "Assets/Radial/User/Omni/Core/Shaders/GraphSamples/OmniGraphPlanet.shadergraph")]
        [TestCase("Assets/Game/Water.shader", "Assets/Radial/User/Game/Water.shader")]
        [TestCase("Assets/Game/Water.mat", "Assets/Radial/Project/Game/Water.mat")]
        public void OutputPath_MirrorsTheSourceRoot(string source, string expected)
        {
            Assert.That(RadialMaterialConverter.GetOmniOutputPath(source), Is.EqualTo(expected));
        }

        [Test]
        public void PackageShaderAndAssetShader_NeverShareAnOutputFolder()
        {
            // Packages 由来が User/ へ入ると、元が Assets か Packages かをパス名から推測するしかなくなる。
            string fromPackage = RadialMaterialConverter.GetOmniOutputPath("Packages/com.x/Shaders/A.shader");
            string fromAssets = RadialMaterialConverter.GetOmniOutputPath("Assets/com.x/Shaders/A.shader");
            Assert.That(fromPackage, Does.StartWith(OmniGeneratedAssetPaths.PackagesRoot + "/"));
            Assert.That(fromAssets, Does.StartWith(OmniGeneratedAssetPaths.UserShaderRoot + "/"));
            Assert.That(fromPackage, Is.Not.EqualTo(fromAssets));
        }

        [Test]
        public void LegacyUserPackagePath_MapsToThePackagesRoot()
        {
            bool mapped = OmniRadialOutputMigration.TryMapLegacyPath(
                "Assets/Radial/User/com.unity.render-pipelines.universal/Shaders/Lit.shader",
                name => name == "com.unity.render-pipelines.universal", _ => false, out string newPath);

            Assert.That(mapped, Is.True);
            Assert.That(newPath, Is.EqualTo(
                "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"));
        }

        [Test]
        public void AssetsFolderWithAPackageLikeName_IsNotMigrated()
        {
            // 同名の Assets/ フォルダがあるものは Assets 由来の出力（User/）で、動かさない。
            bool mapped = OmniRadialOutputMigration.TryMapLegacyPath(
                "Assets/Radial/User/com.vendor.tool/Shaders/A.shader",
                _ => true, name => name == "com.vendor.tool", out _);

            Assert.That(mapped, Is.False);
        }

        [TestCase("Assets/Radial/User/Game/Water.shader")]
        [TestCase("Assets/Radial/User/Water.shader")]
        [TestCase("Assets/Radial/Packages/com.unity.x/Shaders/Lit.shader")]
        [TestCase("Assets/Radial/Project/Game/Water.mat")]
        [TestCase("")]
        [TestCase(null)]
        public void NonLegacyPaths_AreNotMapped(string path)
        {
            bool mapped = OmniRadialOutputMigration.TryMapLegacyPath(
                path, _ => false, _ => false, out string newPath);

            Assert.That(mapped, Is.False);
            Assert.That(newPath, Is.Null);
        }
    }
}
