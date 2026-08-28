using System.IO;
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

        [Test]
        public void SceneOverlaySource_HasNoPeriodicPollingOrIdleRepaintPump()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni/Editor/Overlay/OmniSceneOverlay.cs");
            string source = File.ReadAllText(sourcePath);

            StringAssert.DoesNotContain(".Every(250)", source);
            StringAssert.DoesNotContain("schedule.Execute", source);
            StringAssert.DoesNotContain("QueuePlayerLoopUpdate", source);
            StringAssert.DoesNotContain("RepaintAll", source);
        }

        [Test]
        public void NaturalSceneGui_UnchangedSnapshotDoesNotRefreshOrRequestRepaint()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            int repaintCount = 0;
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(
                    sceneView, () => repaintCount++);
                OmniSceneOverlay.RefreshCounts before =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);

                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);

                OmniSceneOverlay.RefreshCounts after =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);
                Assert.That(after.Coordinate, Is.EqualTo(before.Coordinate));
                Assert.That(after.Projection, Is.EqualTo(before.Projection));
                Assert.That(after.ExternalState, Is.EqualTo(before.ExternalState));
                Assert.That(repaintCount, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void NaturalSceneGui_PositionProjectionAndDirtyStateRefreshExactlyOnce()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Assert.That(sceneView.camera, Is.Not.Null);
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                OmniSceneOverlay.RefreshCounts initial =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);

                sceneView.camera.transform.position += new Vector3(3.0f, -2.0f, 1.0f);
                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                OmniSceneOverlay.RefreshCounts afterPosition =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);
                Assert.That(afterPosition.Coordinate, Is.EqualTo(initial.Coordinate + 1));
                Assert.That(afterPosition.Projection, Is.EqualTo(initial.Projection));

                sceneView.camera.projectionMatrix = Matrix4x4.Ortho(
                    -3.0f, 5.0f, -7.0f, 11.0f, 0.25f, 1234.0f);
                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                OmniSceneOverlay.RefreshCounts afterProjection =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);
                Assert.That(afterProjection.Coordinate, Is.EqualTo(afterPosition.Coordinate));
                Assert.That(afterProjection.Projection, Is.EqualTo(afterPosition.Projection + 1));

                OmniSceneOverlay.MarkExternalStateDirtyForTests(root);
                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                OmniSceneOverlay.RefreshCounts afterDirty =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);
                Assert.That(
                    afterDirty.ExternalState,
                    Is.EqualTo(afterProjection.ExternalState + 1));
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void NaturalSceneGui_DifferentSceneViewDoesNotMixRefreshState()
        {
            SceneView owner = ScriptableObject.CreateInstance<SceneView>();
            SceneView other = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(owner, () => { });
                OmniSceneOverlay.RefreshCounts before =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);

                if (other.camera != null)
                {
                    other.camera.transform.position += Vector3.one;
                }

                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, other);
                OmniSceneOverlay.RefreshCounts after =
                    OmniSceneOverlay.GetRefreshCountsForTests(root);

                Assert.That(after.Coordinate, Is.EqualTo(before.Coordinate));
                Assert.That(after.Projection, Is.EqualTo(before.Projection));
                Assert.That(after.ExternalState, Is.EqualTo(before.ExternalState));
            }
            finally
            {
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void CreateContent_GenericOwnerStillBuildsCollapsedSections()
        {
            EditorWindow owner = ScriptableObject.CreateInstance<EditorWindow>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(owner, () => { });

                Assert.That(root.Q<Foldout>(OmniSceneOverlay.DebugFoldoutName), Is.Not.Null);
                Assert.That(root.Q<Foldout>(OmniSceneOverlay.SettingsFoldoutName), Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

    }
}
