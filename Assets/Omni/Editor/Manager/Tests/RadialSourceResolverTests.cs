using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 生成物パスから元アセットパスへの型に依存しない逆引き
    /// （<see cref="RadialSourceResolver.ResolveGeneratedAssetSourcePath"/>）を検証します。
    /// </summary>
    [TestFixture]
    public class RadialSourceResolverTests
    {
        [Test]
        public void ResolveGeneratedAssetSourcePath()
        {
            {
                //Generated/User配下の生成シェーダーがPackages側の元シェーダーへ解決されるテスト
                //（Generated.manifest.jsonは.shaderエントリを持たないため、パス規則が唯一の経路）
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader");
                Assert.That(source, Is.EqualTo(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"));
            }
            {
                //実在しない生成物はnullを返すテスト
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Assets/Omni/Generated/User/NoSuchPackage/NoSuchShader.shader");
                Assert.That(source, Is.Null);
            }
            {
                //生成物ではないパスはnullを返すテスト
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
                Assert.That(source, Is.Null);
            }
        }
    }
}
