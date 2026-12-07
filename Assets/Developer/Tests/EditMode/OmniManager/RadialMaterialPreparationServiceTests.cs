using System.Collections.Generic;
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
        private static readonly string Folder = "Assets/__RadialMaterialPreparationServiceTests";
        private const string UrpDecalGraphPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";
        private readonly List<string> m_GeneratedPaths = new List<string>();

        [TearDown]
        public void TearDown()
        {
            foreach (string generatedPath in this.m_GeneratedPaths)
            {
                AssetDatabase.DeleteAsset(generatedPath);
            }
            this.m_GeneratedPaths.Clear();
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
                if (generated != source) this.m_GeneratedPaths.Add(AssetDatabase.GetAssetPath(generated));
                Assert.That(generated, Is.Not.SameAs(source),
                    "保存に残った値だけで変換済みとみなすと、URP ShaderのままRadialとして使われます。");
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(generated), Is.True);
                Assert.That(source.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"),
                    "元のMaterialを書き換えてはいけません。");
            }
            {
                //URP既定のDecal GraphのMaterialは、利用者の環境で生成した対数のDecal Graphへ解決する
                if (!AssetDatabase.IsValidFolder(Folder))
                {
                    AssetDatabase.CreateFolder("Assets", "__RadialMaterialPreparationServiceTests");
                }
                var urpDecal = AssetDatabase.LoadAssetAtPath<Shader>(UrpDecalGraphPath);
                Assert.That(urpDecal, Is.Not.Null);
                RadialTestShaders.Load("Shaders/Decal.shadergraph");
                Assert.That(OmniShaderCatalogResolver.TryResolve(
                        urpDecal, out Shader bundled, out string catalogReason),
                    Is.True, catalogReason);
                var source = new Material(urpDecal);
                AssetDatabase.CreateAsset(source, Folder + "/UrpDecal.mat");

                Assert.That(RadialMaterialPreparationService.TryEnsure(
                        source, false, out Material generated, out _, out string reason),
                    Is.True, reason);
                if (generated != source) this.m_GeneratedPaths.Add(AssetDatabase.GetAssetPath(generated));
                Assert.That(generated, Is.Not.SameAs(source));
                Assert.That(generated.shader, Is.SameAs(bundled));
                Assert.That(RadialSourceResolver.IsRadialInjected(generated), Is.True);
                Assert.That(source.shader, Is.SameAs(urpDecal), "元のMaterialを書き換えてはいけません。");
            }
        }
    }
}
