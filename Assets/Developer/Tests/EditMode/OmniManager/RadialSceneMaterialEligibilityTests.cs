using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>保存対象外の Renderer を状態走査へ混入させないための回帰テストです。</summary>
    public sealed class RadialSceneMaterialEligibilityTests
    {
        private readonly List<Object> m_Created = new List<Object>();
        private Scene m_Scene;
        private bool m_OwnsScene;

        [SetUp]
        public void SetUp()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(activeScene.path))
            {
                m_Scene = activeScene;
                m_OwnsScene = false;
                return;
            }

            m_Scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            m_OwnsScene = true;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = m_Created.Count - 1; i >= 0; i--)
            {
                if (m_Created[i] != null)
                {
                    Object.DestroyImmediate(m_Created[i]);
                }
            }

            m_Created.Clear();

            if (m_OwnsScene && m_Scene.IsValid())
            {
                EditorSceneManager.CloseScene(m_Scene, removeScene: true);
            }

            m_OwnsScene = false;
        }

        [Test]
        public void DontSaveRendererWithRuntimeMaterial_IsExcluded()
        {
            Renderer renderer = CreateRenderer("OmniTest_DontSaveRenderer");
            renderer.hideFlags = HideFlags.DontSaveInEditor;

            CollectionAssert.DoesNotContain(
                RadialSceneMaterialState.EnumerateRenderers().ToArray(), renderer);
        }

        [Test]
        public void RendererBelowDontSaveParent_IsExcluded()
        {
            var parent = new GameObject("OmniTest_DontSaveParent");
            m_Created.Add(parent);
            SceneManager.MoveGameObjectToScene(parent, m_Scene);
            parent.hideFlags = HideFlags.HideAndDontSave;
            Renderer renderer = CreateRenderer("OmniTest_DontSaveChild");
            renderer.transform.SetParent(parent.transform, false);

            CollectionAssert.DoesNotContain(
                RadialSceneMaterialState.EnumerateRenderers().ToArray(), renderer);
        }

        [Test]
        public void PreviewSceneRendererWithRuntimeMaterial_IsExcluded()
        {
            Scene preview = EditorSceneManager.NewPreviewScene();
            var go = new GameObject("OmniTest_PreviewRenderer");
            SceneManager.MoveGameObjectToScene(go, preview);
            Renderer renderer = go.AddComponent<MeshRenderer>();

            try
            {
                CollectionAssert.DoesNotContain(
                    RadialSceneMaterialState.EnumerateRenderers().ToArray(), renderer);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        [Test]
        public void NormalSceneRendererWithRuntimeMaterial_RemainsUnreliable()
        {
            string objectName = "OmniTest_PersistentRuntimeMaterial";
            CreateRenderer(objectName);

            RadialSceneState state = RadialSceneMaterialState.Scan();

            Assert.That(state.Unreliable, Is.True);
            Assert.That(state.Unresolved.Any(item => item.Contains(objectName)), Is.True);
        }

        /// <summary>
        /// 対数契約を直接実装したShaderのMaterialは標準版を持たないため、適用済みに数えません。
        /// 数えると、このMaterialを使うSceneは標準レンダリングへ切り替えられなくなります。
        /// </summary>
        [Test]
        public void NativeRadialMaterial_IsNotCountedAsApplied()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Scenes/Terminal/Art/Props/Materials/StencilOnly_Mat.mat");
            Assert.That(material, Is.Not.Null);
            Assert.That(RadialSourceResolver.IsRadialInjected(material), Is.True);
            RadialSceneState before = RadialSceneMaterialState.Scan();

            var go = new GameObject("OmniTest_NativeRadialRenderer");
            m_Created.Add(go);
            SceneManager.MoveGameObjectToScene(go, m_Scene);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            RadialSceneState after = RadialSceneMaterialState.Scan();

            Assert.That(after.NativeRadialSlots - before.NativeRadialSlots, Is.EqualTo(1));
            Assert.That(after.AppliedSlots, Is.EqualTo(before.AppliedSlots));
            Assert.That(after.ApplicableSlots, Is.EqualTo(before.ApplicableSlots));
        }

        private Renderer CreateRenderer(string name)
        {
            var go = new GameObject(name);
            m_Created.Add(go);
            SceneManager.MoveGameObjectToScene(go, m_Scene);
            var renderer = go.AddComponent<MeshRenderer>();
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"))
            {
                name = name + "_RuntimeMaterial",
            };
            m_Created.Add(material);
            renderer.sharedMaterial = material;
            return renderer;
        }
    }
}
