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
        public void MobileTextMeshProPaths_ResolveToShadersDeclaredUnderTheMobileNamespace()
        {
            Assert.That(OmniRadialExemptShaders.MobileTextMeshProPaths.Count,Is.EqualTo(12));
            for(int index=0;index<OmniRadialExemptShaders.MobileTextMeshProPaths.Count;index++)
            {
                string path=OmniRadialExemptShaders.MobileTextMeshProPaths[index];
                Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(path);

                Assert.That(shader,Is.Not.Null,path);
                Assert.That(OmniRadialExemptShaders.IsExempt(shader),Is.True,path);
                Assert.That(OmniRadialExemptShaders.IsExemptPath(path),Is.True,path);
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
