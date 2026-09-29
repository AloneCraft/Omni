using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary><see cref="RadialMaterialPreparationService"/> がRadial版のMaterialを用意することを確かめます。</summary>
    [TestFixture]
    public sealed class RadialMaterialPreparationServiceTests
    {
        private const string Folder = "Assets/__RadialMaterialPreparationServiceTests";
        private string m_GeneratedPath;

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(m_GeneratedPath))
            {
                AssetDatabase.DeleteAsset(m_GeneratedPath);
                m_GeneratedPath = null;
            }
            AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void TryEnsure()
        {
            {
                //過去の切替の値が保存に残ったURP Materialは、元のまま返さずRadial版を作る
                if (!AssetDatabase.IsValidFolder(Folder))
                {
                    AssetDatabase.CreateFolder("Assets", "__RadialMaterialPreparationServiceTests");
                }
                var source = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                source.SetFloat(RadialMaterialContract.UseRadialTransformProperty, -1f);
                AssetDatabase.CreateAsset(source, Folder + "/LeftoverRadialProperty.mat");

                Assert.That(RadialMaterialPreparationService.TryEnsure(
                        source, false, out Material generated, out _, out string reason),
                    Is.True, reason);
                m_GeneratedPath = generated == source ? null : AssetDatabase.GetAssetPath(generated);
                Assert.That(generated, Is.Not.SameAs(source),
                    "保存に残った値だけで変換済みとみなすと、URP ShaderのままRadialとして使われます。");
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(generated), Is.True);
                Assert.That(source.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"),
                    "元のMaterialを書き換えてはいけません。");
            }
        }
    }
}
