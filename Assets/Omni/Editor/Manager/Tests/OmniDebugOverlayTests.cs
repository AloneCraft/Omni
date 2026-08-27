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
            m_PreviousUseCulling = OmniCullingDebug.UseCulling;
            m_PreviousUseCullingSessionValue = SessionState.GetBool("Omni.Debug.UseCulling", true);
            m_PreviousLegacyDisableCullingSessionValue =
                SessionState.GetBool("Omni.Debug.DisableCulling", false);
            OmniL10n.SetLocale("en");
            SessionState.SetBool("Omni.Debug.UseCulling", true);
            SessionState.SetBool("Omni.Debug.DisableCulling", false);
            OmniCullingDebug.UseCulling = true;
        }

        [TearDown]
        public void TearDown()
        {
            SessionState.SetBool("Omni.Debug.UseCulling", m_PreviousUseCullingSessionValue);
            SessionState.SetBool(
                "Omni.Debug.DisableCulling", m_PreviousLegacyDisableCullingSessionValue);
            OmniCullingDebug.UseCulling = m_PreviousUseCulling;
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
        public void UseCullingToggle_OffFailsOpenAndPersistsPositiveSessionState()
        {
            VisualElement root = OmniDebugOverlay.CreateContent();
            Toggle useCulling = root.Q<Toggle>(OmniDebugOverlay.UseCullingToggleName);
            VisualElement warning = root.Q(OmniDebugOverlay.CullingDisabledWarningName);

            useCulling.value = false;

            Assert.That(OmniCullingDebug.UseCulling, Is.False);
            Assert.That(SessionState.GetBool("Omni.Debug.UseCulling", true), Is.False);
            Assert.That(warning.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void RestoreUseCullingFromSession_NewPositiveKeyOverridesLegacyNegativeKey()
        {
            SessionState.SetBool("Omni.Debug.DisableCulling", true);
            SessionState.SetBool("Omni.Debug.UseCulling", true);

            OmniDebugOverlay.RestoreUseCullingFromSession();

            Assert.That(OmniCullingDebug.UseCulling, Is.True);
        }

        [Test]
        public void CreateContent_JapaneseLabelUsesLocalizationCatalog()
        {
            OmniL10n.SetLocale("ja");

            VisualElement root = OmniDebugOverlay.CreateContent();
            Toggle useCulling = root.Q<Toggle>(OmniDebugOverlay.UseCullingToggleName);

            Assert.That(useCulling.label, Is.EqualTo("カリングの使用"));
        }
    }
}