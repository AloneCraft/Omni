using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialMaterialContract"/> が、保存に残った値ではなくShaderの宣言でRadial対応を判定することを確かめます。
    /// </summary>
    [TestFixture]
    public sealed class RadialMaterialContractTests
    {
        private readonly List<Object> m_Objects = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                if (m_Objects[i] != null)
                {
                    Object.DestroyImmediate(m_Objects[i]);
                }
            }
            m_Objects.Clear();
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void DeclaresRadialTransform()
        {
            {
                //nullは対象外
                Assert.That(RadialMaterialContract.DeclaresRadialTransform((Material)null), Is.False);
                Assert.That(RadialMaterialContract.DeclaresRadialTransform((Shader)null), Is.False);
            }
            {
                //契約を宣言するRadial Shaderは対象
                Material radial = CreateMaterial("Omni/RadialGlobalLit");
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(radial), Is.True);
            }
            {
                //過去の切替の値が保存に残ったURP Materialは、HasPropertyがtrueでも対象外
                Material leftover = CreateMaterial("Universal Render Pipeline/Lit");
                leftover.SetFloat(RadialMaterialContract.UseRadialTransformProperty, -1f);
                Assert.That(leftover.HasProperty(RadialMaterialContract.UseRadialTransformProperty), Is.True);
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(leftover), Is.False);

                //そのMaterialのRendererはRadialの描画対象にならない（URPのまま描かれる）
                var owner = new GameObject("Leftover Radial Property");
                m_Objects.Add(owner);
                owner.AddComponent<MeshFilter>();
                MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = leftover;
                Assert.That(RadialGlobalRenderSystem.UsesRadialShader(renderer), Is.False);
            }
        }

        [Test]
        public void BillboardUsesTheAssetMaterialForRadialClassification()
        {
            Material radial = CreateMaterial("Omni/RadialGlobalLit");
            Material standard = CreateMaterial("Universal Render Pipeline/Lit");
            var asset = new BillboardAsset();
            var owner = new GameObject("Native Billboard");
            m_Objects.Add(asset);
            m_Objects.Add(owner);
            var renderer = owner.AddComponent<BillboardRenderer>();

            Assert.That(RadialGlobalRenderSystem.UsesRadialShader(renderer), Is.False);
            renderer.billboard = asset;
            asset.material = standard;
            Assert.That(RadialGlobalRenderSystem.UsesRadialShader(renderer), Is.False);

            asset.material = radial;
            Assert.That(RadialGlobalRenderSystem.UsesRadialShader(renderer), Is.True);
        }

        private Material CreateMaterial(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            Assert.That(shader, Is.Not.Null, shaderName);
            var material = new Material(shader)
            {
                hideFlags = HideFlags.DontSave,
            };
            m_Objects.Add(material);
            return material;
        }
    }
}
