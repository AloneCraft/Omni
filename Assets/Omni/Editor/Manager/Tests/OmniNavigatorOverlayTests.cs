using NUnit.Framework;
using Omni.Editor.Overlay;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>一つの世界のエディターで、三つのオーバーレイを統合した使い勝手と保存状態を検証します。</summary>
    public sealed class OmniNavigatorOverlayTests
    {
        [Test]
        public void CreateContent_HasCollapsedDiagnosticsAndSettingsSections()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });

                Toggle managerToggle = root.Q<Toggle>(OmniSceneOverlay.ManagerToggleName);
                Foldout debugFoldout = root.Q<Foldout>(OmniSceneOverlay.DebugFoldoutName);
                Foldout settingsFoldout = root.Q<Foldout>(OmniSceneOverlay.SettingsFoldoutName);

                Assert.That(managerToggle, Is.Not.Null);
                Assert.That(debugFoldout, Is.Not.Null);
                Assert.That(settingsFoldout, Is.Not.Null);
                Assert.That(debugFoldout.value, Is.False);
                Assert.That(settingsFoldout.value, Is.False);
                Assert.That(managerToggle.value, Is.EqualTo(OmniManagerOverlayBridge.IsVisible));
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void FormerOverlays_AreNoLongerRegistered()
        {
            Assert.That(typeof(OmniDebugOverlay).GetCustomAttributes(typeof(OverlayAttribute), true), Is.Empty);
            Assert.That(typeof(OmniSettingsOverlay).GetCustomAttributes(typeof(OverlayAttribute), true), Is.Empty);
        }

        [Test]
        public void ManagerBridge_RegisterAndUnregisterTracksWindow()
        {
            EditorWindow window = ScriptableObject.CreateInstance<EditorWindow>();
            bool initialVisibility = OmniManagerOverlayBridge.IsVisible;
            try
            {
                OmniManagerOverlayBridge.Register(window);
                Assert.That(OmniManagerOverlayBridge.IsVisible, Is.True);

                OmniManagerOverlayBridge.Unregister(window);
                Assert.That(OmniManagerOverlayBridge.IsVisible, Is.EqualTo(initialVisibility));
            }
            finally
            {
                OmniManagerOverlayBridge.Unregister(window);
                Object.DestroyImmediate(window);
            }
        }
    }
}
