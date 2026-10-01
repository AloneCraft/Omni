using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniUrpSubshader"/> は、URPがまだ描画していない（Shader.globalRenderPipelineが空の）Editorでも
    /// URP用SubShaderのPassとタグを読みます。Materialから読む方法はこの状態で代替SubShaderを見ます。
    /// </summary>
    public sealed class OmniUrpSubshaderTests
    {
        private const string RadialGlobalLitPath = "Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader";
        private const string ShippedDecalPath = "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Decal.shadergraph";
        private string m_PreviousPipeline;

        [SetUp]
        public void SetUp()
        {
            this.m_PreviousPipeline = Shader.globalRenderPipeline;
            Shader.globalRenderPipeline = string.Empty;
        }

        [TearDown]
        public void TearDown()
        {
            Shader.globalRenderPipeline = this.m_PreviousPipeline;
        }

        [Test]
        public void TryGet()
        {
            {
                //URP用のSubShaderがあるShader
                Assert.That(OmniUrpSubshader.TryGet(Shader.Find("Universal Render Pipeline/Lit"), out _), Is.True);
            }
            {
                //Shaderが無い
                Assert.That(OmniUrpSubshader.TryGet(null, out _), Is.False);
            }
        }

        [Test]
        public void PassNames()
        {
            {
                //URP LitのPassは、描画前でもURP用SubShaderのものが見える
                CollectionAssert.Contains(
                    OmniUrpSubshader.PassNames(Shader.Find("Universal Render Pipeline/Lit")), "DepthOnly");
            }
            {
                //同梱Decal GraphのProjector Pass（クリーンなプロジェクトのbatchmodeで見えなかったもの）
                Shader decal = AssetDatabase.LoadAssetAtPath<Shader>(ShippedDecalPath);
                Assert.That(decal, Is.Not.Null);
                var material = new Material(decal) { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    // 前提: Materialから読むと代替SubShaderのPassしか見えない
                    Assert.That(material.FindPass("DBufferProjector"), Is.EqualTo(-1));
                }
                finally
                {
                    Object.DestroyImmediate(material);
                }
                CollectionAssert.Contains(OmniUrpSubshader.PassNames(decal), "DBufferProjector");
            }
            {
                //Shaderが無ければ空
                CollectionAssert.IsEmpty(OmniUrpSubshader.PassNames(null));
            }
        }

        [Test]
        public void FindPass()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            {
                //あるPass
                Assert.That(OmniUrpSubshader.FindPass(lit, "DepthOnly"), Is.GreaterThanOrEqualTo(0));
            }
            {
                //無いPass
                Assert.That(OmniUrpSubshader.FindPass(lit, "NoSuchPass"), Is.EqualTo(-1));
            }
        }

        [Test]
        public void Tag()
        {
            Shader radialLit = AssetDatabase.LoadAssetAtPath<Shader>(RadialGlobalLitPath);
            Assert.That(radialLit, Is.Not.Null);
            {
                //Omni自身のRadial対応ShaderのOmniRadialタグ（クリーンなプロジェクトで標準と誤判定されたもの）
                Assert.That(OmniUrpSubshader.Tag(radialLit, "OmniRadial", string.Empty), Is.EqualTo("True").IgnoreCase);
                var material = new Material(radialLit) { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    Assert.That(RadialSourceResolver.IsRadialInjected(material), Is.True);
                }
                finally
                {
                    Object.DestroyImmediate(material);
                }
            }
            {
                //タグが無ければ既定値
                Assert.That(OmniUrpSubshader.Tag(
                    Shader.Find("Universal Render Pipeline/Lit"), "OmniRadial", "none"), Is.EqualTo("none"));
            }
        }
    }
}
