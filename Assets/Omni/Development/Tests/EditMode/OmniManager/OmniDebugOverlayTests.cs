using System.IO;
using NUnit.Framework;
using Omni;
using Omni.Editor.Overlay;
using Omni.Localization;
using UnityEditor;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Debugのカリング診断スイッチが、肯定形のセッション状態として動作することを検証します。
    /// </summary>
    public sealed class OmniDebugOverlayTests
    {
        private string m_PreviousLocale;
        private bool m_PreviousUseCulling;
        private bool m_PreviousUseCullingSessionValue;
        private bool m_PreviousLegacyDisableCullingSessionValue;

        [SetUp]
        public void SetUp()
        {
            m_PreviousLocale = OmniL10n.CurrentLocale;
            m_PreviousUseCulling = Omni.Logical.OmniCullingDebug.UseCulling;
            m_PreviousUseCullingSessionValue = SessionState.GetBool("Omni.Debug.UseCulling", true);
            m_PreviousLegacyDisableCullingSessionValue =
                SessionState.GetBool("Omni.Debug.DisableCulling", false);
            OmniL10n.SetLocale("en");
            SessionState.SetBool("Omni.Debug.UseCulling", true);
            SessionState.SetBool("Omni.Debug.DisableCulling", false);
            Omni.Logical.OmniCullingDebug.UseCulling = true;
        }

        [TearDown]
        public void TearDown()
        {
            SessionState.SetBool("Omni.Debug.UseCulling", m_PreviousUseCullingSessionValue);
            SessionState.SetBool(
                "Omni.Debug.DisableCulling", m_PreviousLegacyDisableCullingSessionValue);
            Omni.Logical.OmniCullingDebug.UseCulling = m_PreviousUseCulling;
            OmniL10n.SetLocale(m_PreviousLocale);
        }

        [Test]
        public void CreateContent_UseCullingToggleIsOnByDefault()
        {
            VisualElement debugRoot = OmniDebugOverlay.CreateContent();
            Toggle useCulling = debugRoot.Q<Toggle>(OmniDebugOverlay.UseCullingToggleName);

            Assert.That(useCulling, Is.Not.Null);
            Assert.That(useCulling.value, Is.True);
        }

        [Test]
        public void ApplyUseCulling_OffFailsOpenAndPersistsPositiveSessionState()
        {
            // Panelへ未接続のVisualElementはUnity 6.5.10でChangeEventを配送しません。
            // UIのcallbackが呼ぶ同じ操作境界を直接検証し、生成UIがその状態を反映することも確認します。
            OmniDebugOverlay.ApplyUseCulling(false);
            VisualElement root = OmniDebugOverlay.CreateContent();
            Toggle useCulling = root.Q<Toggle>(OmniDebugOverlay.UseCullingToggleName);
            VisualElement warning = root.Q(OmniDebugOverlay.CullingDisabledWarningName);

            Assert.That(Omni.Logical.OmniCullingDebug.UseCulling, Is.False);
            Assert.That(SessionState.GetBool("Omni.Debug.UseCulling", true), Is.False);
            Assert.That(useCulling.value, Is.False);
            Assert.That(warning.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void RestoreUseCullingFromSession_NewPositiveKeyOverridesLegacyNegativeKey()
        {
            SessionState.SetBool("Omni.Debug.DisableCulling", true);
            SessionState.SetBool("Omni.Debug.UseCulling", true);

            OmniDebugOverlay.RestoreUseCullingFromSession();

            Assert.That(Omni.Logical.OmniCullingDebug.UseCulling, Is.True);
        }

        [Test]
        public void CreateContent_JapaneseLabelUsesLocalizationCatalog()
        {
            OmniL10n.SetLocale("ja");

            VisualElement root = OmniDebugOverlay.CreateContent();
            Toggle useCulling = root.Q<Toggle>(OmniDebugOverlay.UseCullingToggleName);

            Assert.That(useCulling.label, Is.EqualTo("カリングの使用"));
        }

        [Test]
        public void Source_HasNoPeriodicPolling()
        {
            string sourcePath = Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Core/Editor/Overlay/OmniDebugOverlay.cs");
            string source = File.ReadAllText(sourcePath);

            StringAssert.DoesNotContain(".Every(250)", source);
            StringAssert.DoesNotContain("schedule.Execute", source);
            StringAssert.Contains("Selection.selectionChanged-=OnSelectionChanged", source);
            StringAssert.Contains("Undo.undoRedoPerformed-=OnUndoRedoPerformed", source);
            StringAssert.Contains("SceneView.duringSceneGui-=OnSceneGui", source);
        }

        [Test]
        public void ClosedContent_DoesNotEnumerateSelectedRenderers()
        {
            UnityEngine.GameObject previousSelection = Selection.activeGameObject;
            var selected = new UnityEngine.GameObject("Debug Overlay Closed Selection");
            try
            {
                Selection.activeGameObject = selected;
                OmniDebugOverlay.ResetSelectedRendererEnumerationCountForTests();

                VisualElement root = OmniDebugOverlay.CreateContent(null, null, () => false);
                OmniDebugOverlay.NotifyContentVisibilityChanged(root);

                Assert.That(OmniDebugOverlay.SelectedRendererEnumerationCountForTests, Is.Zero);
            }
            finally
            {
                Selection.activeGameObject = previousSelection;
                UnityEngine.Object.DestroyImmediate(selected);
                OmniDebugOverlay.ResetSelectedRendererEnumerationCountForTests();
            }
        }

        [Test]
        public void RefreshGate_IdleClosedExpansionSelectionAndUndoAreEventDriven()
        {
            bool visible = false;
            int callbackCount = 0;
            var gate = new OmniOverlayRefreshGate(() => visible);

            // 未attachの通常idleと、attach済みでも閉じたFoldoutでは更新しない。
            Assert.That(gate.TryRefresh(() => callbackCount++), Is.False);
            gate.Attach();
            Assert.That(gate.TryRefresh(() => callbackCount++), Is.False);
            Assert.That(callbackCount, Is.Zero);
            Assert.That(gate.RefreshCount, Is.Zero);

            // 開いた直後、Selection変更、Undoは各イベントにつき一回だけ更新する。
            visible = true;
            Assert.That(gate.RefreshOnVisibilityTransition(() => callbackCount++), Is.True);
            Assert.That(gate.RefreshOnVisibilityTransition(() => callbackCount++), Is.False);
            Assert.That(gate.TryRefresh(() => callbackCount++), Is.True); // Selection
            Assert.That(gate.TryRefresh(() => callbackCount++), Is.True); // Undo
            Assert.That(callbackCount, Is.EqualTo(3));
            Assert.That(gate.RefreshCount, Is.EqualTo(3));

            gate.Detach();
            Assert.That(gate.TryRefresh(() => callbackCount++), Is.False);
            Assert.That(callbackCount, Is.EqualTo(3));
        }
    }
}
