using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniRadialExemptShadersTests
    {
        [Test]
        public void Paths_ResolveToUrpTwoDimensionalMaterialShaders()
        {
            Assert.That(OmniRadialExemptShaders.Paths.Count,Is.EqualTo(7));
            for(int index=0;index<OmniRadialExemptShaders.Paths.Count;index++)
            {
                string path=OmniRadialExemptShaders.Paths[index];
                Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(path);

                Assert.That(shader,Is.Not.Null,path);
                Assert.That(OmniRadialExemptShaders.IsExempt(shader),Is.True,path);
                Assert.That(OmniRadialExemptShaders.IsExemptPath(path),Is.True,path);
            }
        }

        [Test]
        public void MobileTextMeshProGuids_ResolveToShadersDeclaredUnderTheMobileNamespace()
        {
            Assert.That(OmniRadialExemptShaders.MobileTextMeshProGuids.Count,Is.EqualTo(9));
            for(int index=0;index<OmniRadialExemptShaders.MobileTextMeshProGuids.Count;index++)
            {
                string path=AssetDatabase.GUIDToAssetPath(OmniRadialExemptShaders.MobileTextMeshProGuids[index]);
                Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(path);

                Assert.That(shader,Is.Not.Null,path);
                Assert.That(shader.name,Does.StartWith("TextMeshPro/Mobile/"),path);
                Assert.That(OmniRadialExemptShaders.IsExempt(shader),Is.True,path);
                Assert.That(OmniTextMeshProText.IsSource(shader),Is.False,path);
            }
        }

        [Test]
        public void DefaultTextMeshProTextShadersAreConvertedNotExempt()
        {
            // 既定の3Dの文字のShader。置き場所によらずGUIDで見分け、対数用の文字のShaderへ替える。
            foreach(string name in new[]{ "TextMeshPro/Mobile/Distance Field","TextMeshPro/Mobile/Distance Field SSD",
                "TextMeshPro/Distance Field","TextMeshPro/Distance Field SSD" })
            {
                Shader shader=Shader.Find(name);
                Assert.That(shader,Is.Not.Null,name);
                Assert.That(OmniRadialExemptShaders.IsExempt(shader),Is.False,name);
                Assert.That(OmniTextMeshProText.IsSource(shader),Is.True,name);
            }
        }

        [Test]
        public void DesktopTextMeshProShaderGraphsAreNotExempt()
        {
            // デスクトップ向けのURP用Shader Graphは、変換対象のまま。
            Assert.That(OmniRadialExemptShaders.IsExemptPath(
                "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph"),Is.False);
            Assert.That(OmniRadialExemptShaders.IsExemptPath(
                "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph"),Is.False);
        }

        [Test]
        public void IsExempt_DoesNotMatchByNameOrOtherUrpShaders()
        {
            Shader lit=Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(lit,Is.Not.Null);
            {
                // 通常のURP Shaderと空の入力は対象外にしない
                Assert.That(OmniRadialExemptShaders.IsExempt(lit),Is.False);
                Assert.That(OmniRadialExemptShaders.IsExempt(null),Is.False);
                Assert.That(OmniRadialExemptShaders.IsExemptPath(null),Is.False);
                Assert.That(OmniRadialExemptShaders.IsExemptPath(string.Empty),Is.False);
            }
            {
                // 名前が似ているだけの別パスは対象外にしない(推測しない)
                Assert.That(OmniRadialExemptShaders.IsExemptPath(
                    "Assets/Other/Shaders/2D/Sprite-Lit-Default.shader"),Is.False);
            }
        }
    }
}
