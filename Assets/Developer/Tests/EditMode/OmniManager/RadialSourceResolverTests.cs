using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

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
                //Radial/Packages配下の生成シェーダーがPackages側の元シェーダーへ解決されるテスト
                //（Generated.manifest.jsonは.shaderエントリを持たないため、パス規則が唯一の経路）
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
                Assert.That(source, Is.EqualTo(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"));
            }
            {
                //旧配置（User/<パッケージ名>）の生成シェーダーも、移行が済むまでは元へ解決されるテスト
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Assets/Radial/User/com.unity.render-pipelines.universal/Shaders/Lit.shader");
                Assert.That(source, Is.EqualTo(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"));
            }
            {
                //実在しない生成物はnullを返すテスト
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Assets/Radial/User/NoSuchPackage/NoSuchShader.shader");
                Assert.That(source, Is.Null);
            }
            {
                //生成物ではないパスはnullを返すテスト
                string source = RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
                Assert.That(source, Is.Null);
            }
        }

        [Test]
        public void IsRadialInjected_RecognizesCompleteHandWrittenContractOnly()
        {
            Shader radialShader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Shaders/RadialStencilOnly.shader");
            // SharedAssets/Shaders/HLSL/StencilOnly.shader はRenderObjectsのoverride用に
            // 対数契約を直接実装しているので、通常のURP Shaderの例にはURP Litを使います。
            Shader sourceShader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(radialShader, Is.Not.Null);
            Assert.That(sourceShader, Is.Not.Null);

            var radial = new Material(radialShader);
            var source = new Material(sourceShader);
            try
            {
                Assert.That(RadialSourceResolver.IsRadialInjected(radial), Is.True,
                    "手書きの完全なRadial Shaderを未ワープ扱いしてはいけません。");
                Assert.That(RadialSourceResolver.IsRadialInjected(source), Is.False,
                    "通常URP Shaderを生成済みRadialと誤判定してはいけません。");
            }
            finally
            {
                Object.DestroyImmediate(radial);
                Object.DestroyImmediate(source);
            }
        }
    }
}
