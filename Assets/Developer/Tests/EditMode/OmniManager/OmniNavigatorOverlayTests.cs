using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>一つの世界のエディターで、三つのオーバーレイを統合した使い勝手と保存状態を検証します。</summary>
    public sealed class OmniNavigatorOverlayTests
    {
        [UnityTest]
        public IEnumerator SourceInspector_ClosingManagedWindowNotifiesOnce()
        {
            var target = new GameObject("Source Inspector lifecycle test");
            EditorWindow sourceWindow = null;
            int closedNotifications = 0;
            void OnChanged(Object changed)
            {
                if (changed == target && !OmniInspectorTargets.IsPropertyEditorOpen(target))
                    closedNotifications++;
            }

            OmniInspectorTargets.PropertyEditorChanged += OnChanged;
            try
            {
                EditorWindow[] before = Resources.FindObjectsOfTypeAll<EditorWindow>();
                OmniInspectorTargets.SetPropertyEditorOpen(target, true);
                sourceWindow = Resources.FindObjectsOfTypeAll<EditorWindow>()
                    .Single(window => window.GetType().Name == "PropertyEditor" && !before.Contains(window));
                Assert.That(OmniInspectorTargets.IsPropertyEditorOpen(target), Is.True);

                sourceWindow.Close();
                for (int i = 0; i < 10 && closedNotifications == 0; i++)
                    yield return null;

                Assert.That(OmniInspectorTargets.IsPropertyEditorOpen(target), Is.False);
                Assert.That(closedNotifications, Is.EqualTo(1));
            }
            finally
            {
                OmniInspectorTargets.PropertyEditorChanged -= OnChanged;
                OmniInspectorTargets.SetPropertyEditorOpen(target, false);
                if (sourceWindow != null) sourceWindow.Close();
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void PositionSync_SurvivesStateRecreationForTheSameViewOnly()
        {
            SceneView first = ScriptableObject.CreateInstance<SceneView>();
            SceneView second = ScriptableObject.CreateInstance<SceneView>();
            var original = new OmniViewState(first);
            try
            {
                original.FollowSourceCamera = true;
                Assert.That(new OmniViewState(first).FollowSourceCamera, Is.True);
                Assert.That(new OmniViewState(second).FollowSourceCamera, Is.False);
                original.FollowSourceCamera = false;
                Assert.That(new OmniViewState(first).FollowSourceCamera, Is.False);
            }
            finally
            {
                original.FollowSourceCamera = false;
                Object.DestroyImmediate(second);
                Object.DestroyImmediate(first);
            }
        }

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
                DropdownField rotationBasis = root.Q<DropdownField>(
                    OmniSettingsOverlay.LookRotationBasisFieldName);

                Assert.That(managerToggle, Is.Not.Null);
                Assert.That(root.Q<VisualElement>("omni-manager-status"), Is.Null);
                Assert.That(debugFoldout, Is.Not.Null);
                Assert.That(settingsFoldout, Is.Not.Null);
                Assert.That(debugFoldout.text, Is.EqualTo(OmniL10n.Tr("Debug")));
                Assert.That(settingsFoldout.text, Is.EqualTo(
                    OmniL10n.Tr("Controls and Display")));
                Assert.That(rotationBasis, Is.Not.Null);
                Assert.That(root.ElementAt(0), Is.SameAs(rotationBasis));
                Assert.That(debugFoldout.value, Is.False);
                Assert.That(settingsFoldout.value, Is.False);
                Assert.That(managerToggle.value, Is.EqualTo(OmniManagerOverlayBridge.IsVisible));
                Assert.That(managerToggle.ClassListContains(
                    OmniSceneOverlay.CompactToggleClassName), Is.True);
                Assert.That(managerToggle.Q<VisualElement>(
                    className: "unity-toggle__input").ClassListContains(
                    OmniSceneOverlay.CompactToggleInputClassName), Is.True);
                Assert.That(debugFoldout.Q<VisualElement>(
                    className: "unity-toggle__input").ClassListContains(
                    OmniSceneOverlay.CompactToggleInputClassName), Is.False);
                Assert.That(settingsFoldout.Q<VisualElement>(
                    className: "unity-toggle__input").ClassListContains(
                    OmniSceneOverlay.CompactToggleInputClassName), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void CreateContent_OffersLanguageChoiceWithAutoFirst()
        {
            string original = Omni.Editor.State.OmniEditorSettings.instance.UiLanguage;
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Omni.Editor.State.OmniEditorSettings.instance.UiLanguage = "en";
                DropdownField language = OmniSceneOverlay.CreateContent(sceneView, () => { })
                    .Q<DropdownField>(OmniSettingsOverlay.LanguageFieldName);
                Assert.That(language, Is.Not.Null);
                Assert.That(language.choices, Has.Count.EqualTo(OmniL10n.AvailableLocales.Count + 1));
                Assert.That(language.choices[0], Is.EqualTo("Auto (OS language)"));
                Assert.That(language.index, Is.EqualTo(1 + new System.Collections.Generic.List<string>(
                    OmniL10n.AvailableLocales).IndexOf("en")));
            }
            finally
            {
                Omni.Editor.State.OmniEditorSettings.instance.UiLanguage = original;
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void ManagerFrame_ClickDoesNotOpenManager()
        {
            Action originalHandler = OmniManagerOverlayBridge.ManagerOpenHandlerForTests;
            bool wasVisible = OmniManagerOverlayBridge.IsVisible;
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            int openCount = 0;
            try
            {
                OmniManagerOverlayBridge.SetVisible(false);
                OmniManagerOverlayBridge.SetOpenHandlerForTests(() => openCount++);
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                VisualElement managerEntry = root.Q<VisualElement>(
                    OmniSceneOverlay.ManagerToggleContainerName);
                Toggle managerToggle = root.Q<Toggle>(OmniSceneOverlay.ManagerToggleName);

                using (ClickEvent clickEvent = ClickEvent.GetPooled())
                {
                    managerEntry.SendEvent(clickEvent);
                }

                Assert.That(openCount, Is.Zero);
                Assert.That(managerToggle.value, Is.False);
            }
            finally
            {
                OmniManagerOverlayBridge.SetOpenHandlerForTests(originalHandler);
                if (wasVisible)
                {
                    originalHandler();
                }

                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void ManagerFrame_UsesThemeStyleWithoutGridColorDependencies()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                VisualElement managerEntry = root.Q<VisualElement>(
                    OmniSceneOverlay.ManagerToggleContainerName);
                Assert.That(managerEntry.ClassListContains("omni-manager-frame"), Is.True);
                Assert.That(root.ClassListContains("omni-overlay-panel"), Is.True);

                string sourcePath = Path.Combine(
                    Application.dataPath,
                    "Omni/Core/Editor/Overlay/OmniSceneOverlay.cs");
                string source = File.ReadAllText(sourcePath);
                StringAssert.DoesNotContain("managerEntry.RegisterCallback<ClickEvent>", source);
                int managerEntryIndex = source.IndexOf("ManagerToggleContainerName", StringComparison.Ordinal);
                int managerSectionEnd = source.IndexOf("var debugFoldout", managerEntryIndex, StringComparison.Ordinal);
                StringAssert.DoesNotContain("GridXAxisColor", source.Substring(
                    managerEntryIndex, managerSectionEnd - managerEntryIndex));

                string stylePath = Path.Combine(
                    Application.dataPath,
                    "Omni/Core/Editor/Overlay/OmniSceneOverlay.uss");
                string style = File.ReadAllText(stylePath);
                StringAssert.Contains(".omni-compact-toggle-input {", style);
                StringAssert.Contains(".omni-compact-toggle-input:checked", style);
                StringAssert.DoesNotContain(
                    ".omni-overlay-panel .unity-toggle__input {", style);
                StringAssert.Contains("#1765ad", style);
                StringAssert.Contains("max-width: 18px", style);
                StringAssert.Contains("flex-grow: 0", style);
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
        public void PerspectiveContent_GuidesToManagerWhenNoRadialCameraExists()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                VisualElement guide = root.Q<VisualElement>(OmniSceneOverlay.NoRadialSceneGuideName);

                Assert.That(guide, Is.Not.Null);
                Assert.That(guide.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(
                    guide.Q<Button>(OmniSceneOverlay.NoRadialSceneOpenManagerButtonName), Is.Not.Null);
                Assert.That(
                    OmniManagerWindow.GuideProjectLogarithmicRendering,
                    Is.EqualTo(OmniManagerOverlayBridge.GuideProjectLogarithmicRendering));
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void PerspectiveContent_ShowsExpandedRadialDetailsOnlyForRadialCamera()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                Button camera = root.Q<Button>(OmniSceneOverlay.WarpCameraFieldName);
                DropdownField viewpoint = root.Q<DropdownField>(OmniSceneOverlay.RadialViewpointFieldName);
                VisualElement details = root.Q<VisualElement>(OmniSceneOverlay.RadialDetailsName);

                Assert.That(camera, Is.Not.Null);
                Assert.That(camera.text, Is.EqualTo(OmniL10n.Tr("Standard Camera")));
                Assert.That(root.Q<VisualElement>("omni-coordinate-unity"), Is.Null);
                Assert.That(root.Q<VisualElement>("omni-radial-status"), Is.Null);
                Assert.That(root.Q<VisualElement>(OmniSceneOverlay.CoordinateXFieldName), Is.Not.Null);
                {
                    //視点は折り畳まないドロップダウンで、客観・主観の2項目です。
                    Assert.That(viewpoint, Is.Not.Null);
                    Assert.That(viewpoint.choices, Is.EqualTo(new[]
                    {
                        OmniL10n.Tr("Objective"),
                        OmniL10n.Tr("Subjective"),
                    }));
                    // 既定のExploreFromSceneView=trueは、RadialCameraの設定をScene Viewへ適用する主観です。
                    Assert.That(viewpoint.value, Is.EqualTo(OmniL10n.Tr("Subjective")));
                    Assert.That(root.Q<Foldout>("omni-radial-advanced"), Is.Null,
                        "カメラ・表示詳細の折り畳みは廃止しました。");
                }
                {
                    //視点・Inspector・視点合わせ・変形前・変形後・対応点は同じ展開領域に置きます。
                    Assert.That(details, Is.Not.Null);
                    Assert.That(viewpoint.parent, Is.SameAs(details));
                    Assert.That(details.Q<Toggle>(OmniSceneOverlay.ShowRadialDriverToggleName), Is.Not.Null);
                    //カメラとの同期は位置（チェックボックス）と角度（ボタン）を同じ行に置きます。
                    Assert.That(details.Q<Toggle>(OmniSceneOverlay.SyncToggleName), Is.Not.Null);
                    Assert.That(details.Q<Button>(OmniSceneOverlay.SyncRotationButtonName), Is.Not.Null);
                    Assert.That(details.Q<EnumField>(OmniSceneOverlay.StandardDisplayModeFieldName), Is.Not.Null);
                    Assert.That(details.Q<EnumField>(OmniSceneOverlay.RadialDisplayModeFieldName), Is.Not.Null);
                    Assert.That(details.Q<Toggle>(OmniSceneOverlay.ConnectionWireToggleName), Is.Not.Null);
                }
                {
                    //RadialCameraが標準カメラ（未選択）のときは、展開領域を丸ごと隠します。
                    Assert.That(details.style.display.value, Is.EqualTo(DisplayStyle.None));
                }
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void ManagerBridge_RegistersManagerWindowWithoutMenuPath()
        {
            PropertyInfo openHandlerProperty = typeof(OmniManagerOverlayBridge).GetProperty(
                "ManagerOpenHandlerForTests",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(openHandlerProperty, Is.Not.Null);

            Action openHandler = (Action)openHandlerProperty.GetValue(null);
            Assert.That(openHandler, Is.Not.Null);
            Assert.That(openHandler.Method.DeclaringType, Is.EqualTo(typeof(OmniManagerWindow)));
            Assert.That(openHandler.Method.Name, Is.EqualTo(nameof(OmniManagerWindow.Open)));

            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni/Core/Editor/Overlay/OmniSceneOverlay.cs");
            string source = File.ReadAllText(sourcePath);
            StringAssert.DoesNotContain("ExecuteMenuItem", source);
            StringAssert.DoesNotContain("Window/Omni/Omni Manager", source);
        }

        [Test]
        public void ManagerBridge_SetVisibleInvokesRegisteredHandler()
        {
            Action originalHandler = OmniManagerOverlayBridge.ManagerOpenHandlerForTests;
            bool wasVisible = OmniManagerOverlayBridge.IsVisible;
            int openCount = 0;

            try
            {
                if (wasVisible)
                {
                    OmniManagerOverlayBridge.SetVisible(false);
                }

                OmniManagerOverlayBridge.RegisterOpenHandler(() => openCount++);
                OmniManagerOverlayBridge.SetVisible(true);

                Assert.That(openCount, Is.EqualTo(1));
            }
            finally
            {
                OmniManagerOverlayBridge.RegisterOpenHandler(originalHandler);
                if (wasVisible)
                {
                    originalHandler();
                }
            }
        }

        [Test]
        public void ManagerBridge_VisibilityChangesSynchronizeOverlayToggle()
        {
            Action originalHandler = OmniManagerOverlayBridge.ManagerOpenHandlerForTests;
            bool wasVisible = OmniManagerOverlayBridge.IsVisible;
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            EditorWindow trackedWindow = ScriptableObject.CreateInstance<EditorWindow>();
            VisualElement root = null;

            try
            {
                if (wasVisible)
                {
                    OmniManagerOverlayBridge.SetVisible(false);
                }

                root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                OmniSceneOverlay.AttachForTests(root);
                Toggle managerToggle = root.Q<Toggle>(OmniSceneOverlay.ManagerToggleName);
                Assert.That(managerToggle.value, Is.False);

                OmniManagerOverlayBridge.Register(trackedWindow);
                Assert.That(managerToggle.value, Is.True);

                OmniManagerOverlayBridge.Unregister(trackedWindow);
                Assert.That(managerToggle.value, Is.False);
            }
            finally
            {
                if (root != null)
                {
                    OmniSceneOverlay.DetachForTests(root);
                }

                OmniManagerOverlayBridge.Unregister(trackedWindow);
                Object.DestroyImmediate(trackedWindow);
                Object.DestroyImmediate(sceneView);

                if (wasVisible)
                {
                    originalHandler();
                }
            }
        }

        [Test]
        public void SceneOverlaySource_HasNoPeriodicPollingOrIdleRepaintPump()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni/Core/Editor/Overlay/OmniSceneOverlay.cs");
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
        public void NaturalSceneGui_NavigationDiagnosticChangeRefreshesStatusOnce()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                TextField status = root.Q<TextField>(OmniSceneOverlay.NavigationStatusLabelName);
                Assert.That(status, Is.Not.Null);
                {
                    //UB-048。視点が動かなくても、ルーターの診断が変わればNavigator行を更新するテスト
                    Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter.SetDiagnosticForTesting(
                        sceneView, "Navigator: Orbit: logical pivot (dragging)");
                    OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                    Assert.That(status.text, Is.EqualTo("Navigator: Orbit: logical pivot (dragging)"));
                }
                {
                    //マウスを離した後の"completed"へ変わったら、座標の再描画を1回だけ行い表示を追随させるテスト
                    OmniSceneOverlay.RefreshCounts beforeCompleted =
                        OmniSceneOverlay.GetRefreshCountsForTests(root);
                    Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter.SetDiagnosticForTesting(
                        sceneView, "Navigator: Orbit: logical pivot (completed)");
                    OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                    OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                    Assert.That(status.text, Is.EqualTo("Navigator: Orbit: logical pivot (completed)"));
                    Assert.That(
                        OmniSceneOverlay.GetRefreshCountsForTests(root).Coordinate,
                        Is.EqualTo(beforeCompleted.Coordinate + 1));
                }
            }
            finally
            {
                Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter.RemoveStateForTesting(sceneView);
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

        /// <summary>
        /// Radial描画側がveto cacheを無効化したら、視点が動かなくても次のSceneGUIで状態欄を再計算することを固定します。
        /// </summary>
        /// <remarks>
        /// UB-013: シーンを開き直すとScene BRGの所有権確定前に「Radial対象が1つもありません」が確定し、
        /// BRGが所有した後もカメラを動かすまで警告が残っていた。
        /// </remarks>
        [Test]
        public void NaturalSceneGui_ViewportVetoInvalidationRefreshesExternalState()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                VisualElement root = OmniSceneOverlay.CreateContent(sceneView, () => { });
                OmniSceneOverlay.AttachForTests(root);
                try
                {
                    OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                    OmniSceneOverlay.RefreshCounts before =
                        OmniSceneOverlay.GetRefreshCountsForTests(root);
                    {
                        // veto cacheの無効化が次のSceneGUIで状態欄を1回だけ再計算する
                        RadialGlobalRenderSystem.MarkDirty();
                        OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                        OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                        OmniSceneOverlay.RefreshCounts after =
                            OmniSceneOverlay.GetRefreshCountsForTests(root);
                        Assert.That(after.ExternalState, Is.EqualTo(before.ExternalState + 1));
                    }
                    {
                        // Detach後は通知を受け取らない
                        OmniSceneOverlay.DetachForTests(root);
                        OmniSceneOverlay.RefreshCounts detached =
                            OmniSceneOverlay.GetRefreshCountsForTests(root);
                        RadialGlobalRenderSystem.MarkDirty();
                        OmniSceneOverlay.ProcessNaturalSceneGuiForTests(root, sceneView);
                        OmniSceneOverlay.RefreshCounts afterDetached =
                            OmniSceneOverlay.GetRefreshCountsForTests(root);
                        Assert.That(afterDetached.ExternalState, Is.EqualTo(detached.ExternalState));
                    }
                }
                finally
                {
                    OmniSceneOverlay.DetachForTests(root);
                }
            }
            finally
            {
                Object.DestroyImmediate(sceneView);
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
