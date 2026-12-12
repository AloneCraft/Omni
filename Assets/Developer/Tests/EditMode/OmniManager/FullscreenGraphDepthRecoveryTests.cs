using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Fullscreen Shader Graph（霧など、深度バッファから距離を求める効果）の対数変換を検証します。
    /// 深度バッファにはRadialの写像後の深度が入っているので、変換しないと遠方の霧が標準より薄くなります。
    /// </summary>
    public sealed class FullscreenGraphDepthRecoveryTests
    {
        private const string FullscreenGraphPath = "Assets/Scenes/Oasis/Shaders/HeightFog.shadergraph";
        private const string Root = "Assets/Developer/Tests/Temp/FullscreenGraphDepthRecovery";

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Root);
        }

        [Test]
        public void Injection_AddsPropertiesAndAnIdentityColorNodeAndIsIdempotent()
        {
            byte[] source = File.ReadAllBytes(Path.GetFullPath(FullscreenGraphPath));
            const string destination = "Assets/Radial/User/Tests/FullscreenInjection/HeightFog.shadergraph";

            byte[] injected = OmniShaderGraphInjector.CreateInjectedGraphBytes(source, destination);
            string text = Encoding.UTF8.GetString(injected);

            Assert.That(injected, Is.Not.EqualTo(source));
            StringAssert.Contains("RadialPreserveFullscreenColor", text,
                "RadialWarpNode.hlslを展開させる恒等ノードがありません。");
            StringAssert.Contains("_RadialGlobal_UseRadialTransform", text,
                "Radialのper-object propertyが宣言されていません。");
            StringAssert.Contains("RadialFullscreenWorldPosition", text,
                "背景の位置を元のカメラ遠端で求めるノードがありません。");
            StringAssert.Contains("\"m_OutputChannel\":0", text, "Fullscreen の深度 UV がありません。");
            StringAssert.Contains("\"m_OutputChannel\":1", text, "Fullscreen の視線方向がありません。");
            StringAssert.DoesNotContain("RadialFullscreenLinearSceneDepth", text,
                "Eye モードの深度は物理距離のまま使います。");
            StringAssert.DoesNotContain("RadialKeepObjectPosition", text,
                "Fullscreen Graphの頂点は変換してはいけません。");

            byte[] again = OmniShaderGraphInjector.CreateInjectedGraphBytes(injected, destination);
            Assert.That(again, Is.EqualTo(injected), "現行schemaの再注入は無変更でなければなりません。");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Injection_NormalizesLinearSceneDepthForEffectsWithoutDepthWrites(bool writesDepth)
        {
            string source = File.ReadAllText(Path.GetFullPath(FullscreenGraphPath));
            StringAssert.Contains("\"m_DepthSamplingMode\": 2", source);
            source = source.Replace("\"m_DepthSamplingMode\": 2", "\"m_DepthSamplingMode\": 0");
            if (writesDepth)
                source = source.Replace("\"m_DepthWrite\": false", "\"m_DepthWrite\": true");
            const string destination = "Assets/Radial/User/Tests/FullscreenInjection/LinearDepth.shadergraph";

            byte[] result = RadialMaterialConverter.CreateShaderGraphBytes(Encoding.UTF8.GetBytes(source), destination, null);
            string graph = Encoding.UTF8.GetString(result);
            if (writesDepth)
            {
                StringAssert.DoesNotContain("RadialFullscreenLinearSceneDepth", graph);
                StringAssert.Contains("RadialFullscreenDepth", graph);
            }
            else
            {
                StringAssert.Contains("RadialFullscreenLinearSceneDepth", graph);
                StringAssert.DoesNotContain("\"m_FunctionName\":\"RadialFullscreenDepth\"", graph);
            }
            Assert.That(RadialMaterialConverter.CreateShaderGraphBytes(result, destination, null), Is.EqualTo(result));
        }

        /// <summary>
        /// 埋込みMaterial（type: 3）から管理Material（.mat、type: 2）への置換は、参照の種別も書き換えます。
        /// 種別を元のまま残すと参照が空になり、Fullscreenのパスが何も描きません（Oasisの霧が消えていた）。
        /// </summary>
        [Test]
        public void ReplaceReferenceToken_RewritesTheReferenceKindToTheTargetKind()
        {
            const string from = "fileID: -876546973899608171, guid: d10b4840c0c724395b5579f3b7482024";
            const string to = "fileID: 2100000, guid: fdc177456cc54bd4ebe375e159d744a6";
            string scene = "  _material: {" + from + ", type: 3}" + "\n" + "  other: {fileID: 1, guid: aa, type: 3}" + "\n";

            string forward = OmniMaterialShaderSwitchService.ReplaceReferenceToken(scene, from, to, "2");
            Assert.That(forward, Does.Contain("_material: {" + to + ", type: 2}"));
            Assert.That(forward, Does.Contain("other: {fileID: 1, guid: aa, type: 3}"));

            string back = OmniMaterialShaderSwitchService.ReplaceReferenceToken(forward, to, from, "3");
            Assert.That(back, Is.EqualTo(scene));
        }

        [Test]
        public void EmbeddedFullscreenGraphMaterial_IsRecognizedAndStandaloneMaterialIsNot()
        {
            Material embedded = null;
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(FullscreenGraphPath))
            {
                if (asset is Material material)
                {
                    embedded = material;
                }
            }

            Assert.That(embedded, Is.Not.Null, FullscreenGraphPath);
            Assert.That(OmniMaterialShaderSwitchService.IsEmbeddedFullscreenGraphMaterial(
                embedded, FullscreenGraphPath), Is.True);

            Directory.CreateDirectory(Path.GetFullPath(Root));
            AssetDatabase.Refresh();
            var standalone = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(standalone, Root + "/Standalone.mat");
            Assert.That(OmniMaterialShaderSwitchService.IsEmbeddedFullscreenGraphMaterial(
                standalone, Root + "/Standalone.mat"), Is.False);
        }
    }
}
