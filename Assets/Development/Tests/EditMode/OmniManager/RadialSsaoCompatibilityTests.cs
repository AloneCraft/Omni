using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.Build;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Standard/Radialが同じURP SSAO resourceを安全に共有する契約です。</summary>
    [TestFixture]
    public sealed class RadialSsaoCompatibilityTests
    {
        private const string RadialRendererPath =
            "Assets/Omni/Verification/Settings/PC_High_Renderer.asset";
        private const string ScreenRendererPath =
            "Assets/Settings/PC/PC_High_ScreenRenderer.asset";

        [Test]
        public void RadialRendererの実行中Ssaoは共有Resourceと同じShaderを使う()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            ScriptableRendererFeature feature = FindSsao(renderer);
            FieldInfo field = feature.GetType().GetField("m_RasterizationShader",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            if (field.GetValue(feature) == null) feature.Create();
            Assert.That(AssetDatabase.GetAssetPath(field.GetValue(feature) as Shader),
                Is.EqualTo(OmniSsaoResourceAdapter.ProductShaderPath),
                "共有resourceだけを更新しても、URP SSAO内部の旧shader cacheは更新されません。");
        }

        [Test]
        public void 古いSsaoCache再接続は設定と無効状態を保持する()
        {
            var source = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            var feature = Object.Instantiate((ScreenSpaceAmbientOcclusion)FindSsao(source));
            try
            {
                feature.SetActive(false);
                feature.Dispose();
                FieldInfo shaderField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_RasterizationShader",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                shaderField.SetValue(feature, AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.SourceShaderPath));
                feature.Create();
                string before = EditorJsonUtility.ToJson(feature);
                Shader product = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.ProductShaderPath);
                Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(feature, product, out string error), Is.True, error);
                Assert.That(EditorJsonUtility.ToJson(feature), Is.EqualTo(before));
                Assert.That(feature.isActive, Is.False);
                Assert.That(shaderField.GetValue(feature), Is.SameAs(product));
                // 二度目の同期でMaterialを再生成しないことも確認する。
                FieldInfo passField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_AAOPass",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                object pass = passField.GetValue(feature);
                Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(feature, product, out error), Is.True, error);
                Assert.That(passField.GetValue(feature), Is.SameAs(pass));
            }
            finally
            {
                feature.Dispose();
                Object.DestroyImmediate(feature);
            }
        }

        [Test]
        public void 別所有者のSsaoShaderCacheを上書きしない()
        {
            var feature = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            try
            {
                feature.Dispose();
                Shader custom = Shader.Find("Hidden/InternalErrorShader");
                Assert.That(custom, Is.Not.Null);
                FieldInfo field = typeof(ScreenSpaceAmbientOcclusion).GetField("m_RasterizationShader",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                field.SetValue(feature, custom);
                Shader product = AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.ProductShaderPath);
                Assert.That(OmniSsaoResourceAdapter.TrySynchronizeFeature(feature, product, out string error), Is.False);
                Assert.That(error, Does.Contain("another owner"));
                Assert.That(field.GetValue(feature), Is.SameAs(custom));
            }
            finally
            {
                feature.Dispose();
                Object.DestroyImmediate(feature);
            }
        }

        [Test]
        public void ProductRadialRenderer_SsaoはFailClosedする()
        {
            UniversalRendererData renderer =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RadialRendererPath);
            Assert.That(renderer, Is.Not.Null, RadialRendererPath);
            ScriptableRendererFeature ssao = renderer.rendererFeatures.Single(
                feature => feature != null &&
                    feature.GetType().Name == "ScreenSpaceAmbientOcclusion");

            Assert.That(
                ssao.isActive,
                Is.False,
                "通常URP SSAOはpost-warp depthを物理depthとして扱い、" +
                "octaveStepが小さいRadial Cameraを過剰遮蔽するためです。");
        }

        [Test]
        public void ScreenCameraRenderer_Ssaoを維持する()
        {
            UniversalRendererData renderer =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(ScreenRendererPath);
            Assert.That(renderer, Is.Not.Null, ScreenRendererPath);
            Assert.That(FindSsao(renderer).isActive, Is.True);
        }

        [Test]
        public void Urp176ResourceContractと生成Shader接続を維持する()
        {
            Assert.That(
                OmniSsaoResourceAdapter.TryValidateContract(out string contractError),
                Is.True,
                contractError);
            Assert.That(
                OmniSsaoResourceAdapter.TryValidateInstalled(out string installError),
                Is.True,
                installError);

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniShaderGenerator.ProductSsaoShaderOutputPath);
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
        }

        [Test]
        public void 生成SsaoShaderはFullscreen専用Sidecarだけを参照する()
        {
            string shaderPath = OmniShaderGenerator.ProductSsaoShaderOutputPath;
            string hlslPath = OmniShaderGenerator.ProductSsaoHlslOutputPath;
            Assert.That(File.Exists(shaderPath), Is.True, shaderPath);
            Assert.That(File.Exists(hlslPath), Is.True, hlslPath);

            string shader = File.ReadAllText(shaderPath);
            Assert.That(
                Count(shader, "#include \"" + hlslPath + "\""),
                Is.EqualTo(11));
            Assert.That(shader, Does.Contain(OmniShaderGenerator.ProductSsaoShaderName));
            Assert.That(shader, Does.Not.Contain("ScenePickingPass"));
            Assert.That(shader, Does.Not.Contain("RadialVertexInject"));

            string hlsl = File.ReadAllText(hlslPath);
            Assert.That(hlsl, Does.Contain("RadialScreenSpace.hlsl"));
            Assert.That(hlsl, Does.Contain("OmniRadialScreenPhysicalLinearEyeDepth"));
            Assert.That(hlsl, Does.Contain("OmniRadialScreenToMappedCameraRelative"));
            Assert.That(hlsl, Does.Contain("OmniRadialScreenPositionVS"));
        }

        private static ScriptableRendererFeature FindSsao(
            UniversalRendererData renderer) =>
            renderer.rendererFeatures.Single(
                feature => feature != null &&
                    feature.GetType().Name == "ScreenSpaceAmbientOcclusion");

        private static int Count(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }
    }
}

