using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// タブの見出しと一覧のアイコンの契約。マテリアルとシェーダーは Project ウィンドウと同じ Unity のアイコンを使い、
    /// 事前計算と一括描画は、形を持つ別々の絵を描きます。
    /// </summary>
    public sealed class OmniManagerTabIconsTests
    {
        [Test]
        public void ShadersTab_ShowsTheShaderGraphAndHandWrittenShaderIconsOfUnity()
        {
            IReadOnlyList<Texture> icons = OmniManagerTabIcons.For(new ShadersTab());

            Assert.That(icons, Has.Count.EqualTo(2));
            Assert.That(icons[0], Is.SameAs(OmniAssetIcons.ShaderGraph));
            Assert.That(icons[1], Is.SameAs(AssetPreview.GetMiniTypeThumbnail(typeof(Shader))));
            Assert.That(icons[0], Is.Not.SameAs(icons[1]), "この開発リポジトリには .shadergraph があるので、Shader Graph のアイコンを受け取れるはずです。");
        }

        [Test]
        public void ShaderSourceIcon_FollowsTheFileKind()
        {
            Assert.That(OmniAssetIcons.ForShaderSource("Assets/A.shadergraph"), Is.SameAs(OmniAssetIcons.ShaderGraph));
            Assert.That(OmniAssetIcons.ForShaderSource("Packages/x/Lit.shader"), Is.SameAs(OmniAssetIcons.Shader));
            Assert.That(OmniAssetIcons.ForShaderSource(null), Is.SameAs(OmniAssetIcons.Shader));
        }

        [Test]
        public void MaterialVariantIcon_IsTheOneUnityGivesAVariant()
        {
            Material parent = new Material(Shader.Find("Hidden/InternalErrorShader"));
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/OmniTabIconProbeParent.mat");
            AssetDatabase.CreateAsset(parent, path);
            var variant = new Material(parent) { parent = parent };
            try
            {
                Assert.That(variant.isVariant, Is.True);
                Assert.That(OmniAssetIcons.MaterialVariant, Is.Not.Null);
                Assert.That(OmniAssetIcons.MaterialVariant, Is.SameAs(AssetPreview.GetMiniThumbnail(variant)));
                Assert.That(OmniAssetIcons.MaterialVariant, Is.Not.SameAs(OmniAssetIcons.Material));
            }
            finally
            {
                Object.DestroyImmediate(variant);
                AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void MaterialsTab_ShowsMaterialAndVariantIcons()
        {
            IReadOnlyList<Texture> icons = OmniManagerTabIcons.For(new MaterialsTab());

            Assert.That(icons, Has.Count.EqualTo(2));
            Assert.That(icons[0], Is.SameAs(AssetPreview.GetMiniTypeThumbnail(typeof(Material))));
            Assert.That(icons[1], Is.SameAs(OmniAssetIcons.MaterialVariant));
        }

        [Test]
        public void DrawnTabs_GetDistinctIconsWithTransparentCornersAndAPaintedShape()
        {
            var bake = (Texture2D)OmniManagerTabIcons.For(new BakeTab())[0];
            var batched = (Texture2D)OmniManagerTabIcons.For(new SceneBrgTab())[0];

            foreach (Texture2D icon in new[] { bake, batched })
            {
                Assert.That(icon.width, Is.EqualTo(icon.height));
                Assert.That(icon.GetPixel(0, 0).a, Is.EqualTo(0f), icon.name);
                int painted = 0;
                foreach (Color pixel in icon.GetPixels())
                    if (pixel.a > 0.5f) painted++;
                Assert.That(painted, Is.GreaterThan(icon.width * icon.height / 5), icon.name);
            }
            Assert.That(bake.GetPixels(), Is.Not.EqualTo(batched.GetPixels()));
        }

        [Test]
        public void BackArrow_PointsLeft()
        {
            Texture2D back = OmniManagerTabIcons.Back;
            int middle = back.height / 2;

            // 矢じりの先は左寄りの中段にあり、上下の端は空いています。
            Assert.That(back.GetPixel(back.width / 4, middle).a, Is.GreaterThan(0.5f));
            Assert.That(back.GetPixel(back.width / 4, 1).a, Is.EqualTo(0f));
            Assert.That(back.GetPixel(back.width / 4, back.height - 2).a, Is.EqualTo(0f));
            // 右の軸は細く、中段だけが塗られます。
            Assert.That(back.GetPixel(back.width * 3 / 4, middle).a, Is.GreaterThan(0.5f));
            Assert.That(back.GetPixel(back.width * 3 / 4, back.height / 4).a, Is.EqualTo(0f));
        }

        [Test]
        public void Draw_SmoothsTheEdgeOfAShape()
        {
            Texture2D texture = OmniManagerTabIcons.Draw(8, (x, y) => x < 0.5f ? Color.white : Color.clear);

            Assert.That(texture.GetPixel(0, 4).a, Is.EqualTo(1f));
            Assert.That(texture.GetPixel(7, 4).a, Is.EqualTo(0f));
            Object.DestroyImmediate(texture);
        }
    }
}
