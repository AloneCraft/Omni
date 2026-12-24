using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>奥行きの補正に使うデカールの一覧が、全物体の検索と同じ有効な投影体を含むことを確かめます。</summary>
    public sealed class OmniDecalProjectorListTests
    {
        private Camera m_Camera;
        private readonly List<DecalRendererFeature> m_Disabled = new();
        private readonly List<Material> m_Materials = new();

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            OmniDecalEntityGuard.InvalidateProjectors();
            m_Camera = new GameObject("Camera", typeof(Camera)).GetComponent<Camera>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (DecalRendererFeature feature in m_Disabled) feature.SetActive(true);
            m_Disabled.Clear();
            OmniDecalEntityGuard.InvalidateProjectors();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (Material material in m_Materials) UnityEngine.Object.DestroyImmediate(material);
            m_Materials.Clear();
        }

        [Test]
        public void 一覧は追加と無効化と削除と材質変更の後も検索と一致する()
        {
            var projectors = new List<DecalProjector>();
            for (int i = 0; i < 20; i++) projectors.Add(Create(i % 3));
            AssertMatchesSearch(20);

            projectors[0].enabled = false;
            projectors[7].gameObject.SetActive(false);
            UnityEngine.Object.DestroyImmediate(projectors[19].gameObject);
            UnityEngine.Object.DestroyImmediate(projectors[4]);
            AssertMatchesSearch(16, refresh: false);

            projectors[0].enabled = true;
            projectors[7].gameObject.SetActive(true);
            // 休止から戻した投影体は、探し直さなくても一覧に入っている。
            AssertMatchesSearch(18, refresh: false);

            projectors[1].material = MaterialAt(2);
            for (int i = 0; i < 9; i++) Create(1);
            AssertMatchesSearch(27);
        }

        [Test]
        public void 再生中は間隔を空けて再生していない時は毎回調べ直す()
        {
            Assert.That(OmniDecalEntityGuard.IsProjectorListExpired(playing: true, now: 1.0, expireAt: 1.1), Is.False);
            Assert.That(OmniDecalEntityGuard.IsProjectorListExpired(playing: true, now: 1.1, expireAt: 1.1), Is.True);
            Assert.That(OmniDecalEntityGuard.IsProjectorListExpired(playing: false, now: 1.0, expireAt: 1.1), Is.True);
        }

        [Test]
        public void デカールを描くカメラかどうかは有効なDecal機能の有無で決まる()
        {
            Assert.That(OmniDecalEntityGuard.DrawsDecals(m_Camera), Is.True);
            foreach (ScriptableRendererData data in UniversalRenderPipeline.asset.rendererDataList)
            {
                if (data == null) continue;
                foreach (DecalRendererFeature feature in data.rendererFeatures.OfType<DecalRendererFeature>())
                {
                    if (!feature.isActive) continue;
                    feature.SetActive(false);
                    m_Disabled.Add(feature);
                }
            }

            Assert.That(m_Disabled, Is.Not.Empty, "この試験には Decal を持つ Renderer が要る");
            Assert.That(OmniDecalEntityGuard.DrawsDecals(m_Camera), Is.False);
        }

        private static void AssertMatchesSearch(int expected, bool refresh = true)
        {
            if (refresh) OmniDecalEntityGuard.InvalidateProjectors();
            DecalProjector[] active = OmniDecalEntityGuard.CollectProjectors()
                .Where(p => p && p.isActiveAndEnabled).Distinct().ToArray();
            Assert.That(active, Is.EquivalentTo(UnityEngine.Object.FindObjectsByType<DecalProjector>()
                .Where(p => p.isActiveAndEnabled)));
            Assert.That(active.Length, Is.EqualTo(expected));
        }

        private DecalProjector Create(int material)
        {
            var go = new GameObject("Decal");
            go.SetActive(false);
            var projector = go.AddComponent<DecalProjector>();
            projector.material = MaterialAt(material);
            go.SetActive(true);
            return projector;
        }

        private Material MaterialAt(int index)
        {
            while (m_Materials.Count <= index)
                m_Materials.Add(new Material(Shader.Find("Universal Render Pipeline/Unlit")));
            return m_Materials[index];
        }
    }
}
