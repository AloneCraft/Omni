using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>他社のパッケージが持つ隠し材質だけを差し替え、作り直しに追従し、元へ戻せることを確かめます。</summary>
    public sealed class OmniHiddenMaterialShadersTests
    {
        private readonly List<Object> m_Created = new();
        private Shader m_Original;
        private Shader m_Replacement;
        private Material m_Asset;

        [SetUp]
        public void SetUp()
        {
            m_Original = CreateShader("Original");
            m_Replacement = CreateShader("Replacement");
            m_Asset = new Material(m_Original);
            m_Created.Add(m_Asset);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object item in m_Created) Object.DestroyImmediate(item);
            m_Created.Clear();
        }

        [Test]
        public void 隠し材質だけを差し替えて作り直しに追従し元へ戻す()
        {
            Material first = Hidden();
            var shaders = new OmniHiddenMaterialShaders(m_Original, m_Replacement);
            shaders.Apply(1);
            Assert.That(first.shader, Is.SameAs(m_Replacement));
            Assert.That(m_Asset.shader, Is.SameAs(m_Original), "利用者の材質に触れた");

            Object.DestroyImmediate(first);
            Material second = Hidden();
            shaders.Apply(1);
            Assert.That(second.shader, Is.SameAs(m_Replacement));

            second.shader = m_Original;
            shaders.Apply(1);
            Assert.That(second.shader, Is.SameAs(m_Replacement));

            shaders.Restore();
            Assert.That(second.shader, Is.SameAs(m_Original));
            Assert.That(m_Asset.shader, Is.SameAs(m_Original));
        }

        [Test]
        public void 二つの持ち主が同じ材質を見ても互いに作り直しを見つける()
        {
            Material a = Hidden();
            Material b = Hidden();
            var first = new OmniHiddenMaterialShaders(m_Original, m_Replacement);
            var second = new OmniHiddenMaterialShaders(m_Original, m_Replacement);
            first.Apply(1);
            second.Apply(1);
            Object.DestroyImmediate(a);
            Material recreated = Hidden();
            second.Apply(1);
            Assert.That(recreated.shader, Is.SameAs(m_Replacement));
            Assert.That(b.shader, Is.SameAs(m_Replacement));
            first.Restore();
            second.Restore();
            Assert.That(recreated.shader, Is.SameAs(m_Original));
            Assert.That(b.shader, Is.SameAs(m_Original));
        }

        private Material Hidden()
        {
            var material = new Material(m_Original) { hideFlags = HideFlags.HideAndDontSave };
            m_Created.Add(material);
            return material;
        }

        private Shader CreateShader(string name)
        {
            Shader shader = UnityEditor.ShaderUtil.CreateShaderAsset(
                "Shader \"Hidden/OmniTests/HiddenMaterial" + name + "\" { SubShader { Pass { } } }", true);
            m_Created.Add(shader);
            return shader;
        }
    }
}
