using Omni.Converter;
using Omni.Editor.Overlay;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager
{
    /// <summary>Quick Start と SolarSystem で、Scene View の既存操作を案内します。</summary>
    internal static class OmniSceneTutorial
    {
        // 配布時に配置先は変わりますが、Scene の meta GUID は保持されます。
        internal const string QuickStartGuid = "816b42f5a05dfc6489c4457217da657b";
        internal const string SolarSystemGuid = "9c9543178fd53cf4a88733f2c32f7337";
        private const string DismissedPrefix = "Omni.SceneTutorial.Dismissed.";
        private const string SolarOverlayId = "Omni.SolarCatalog";
        private const string HighlightName = "omni-tutorial-highlight";
        private static string s_QuickStartPath;
        private static string s_SolarSystemPath;

        static OmniSceneTutorial()
        {
            EditorApplication.projectChanged += () =>
            {
                s_QuickStartPath = null;
                s_SolarSystemPath = null;
                SceneView.RepaintAll();
            };
        }

        /// <summary>案内を担当する Scene では、従来の切り替え警告と同じ位置に表示します。</summary>
        internal static bool Update(SceneView view)
        {
            Scene scene = SceneManager.GetActiveScene();
            s_QuickStartPath ??= AssetDatabase.GUIDToAssetPath(QuickStartGuid);
            s_SolarSystemPath ??= AssetDatabase.GUIDToAssetPath(SolarSystemGuid);
            string lesson = GetLesson(scene.path, s_QuickStartPath, s_SolarSystemPath);
            if (Event.current.type != EventType.Layout)
                return lesson != null;

            VisualElement root = view.rootVisualElement;
            TutorialPanel panel = root.Q<TutorialPanel>();
            if (lesson == null || !scene.isLoaded || EditorApplication.isPlayingOrWillChangePlaymode ||
                SessionState.GetBool(DismissedPrefix + lesson, false))
            {
                panel?.RemoveFromHierarchy();
                root.Q(HighlightName)?.RemoveFromHierarchy();
                return lesson != null;
            }

            if (panel == null || panel.Lesson != lesson)
            {
                panel?.RemoveFromHierarchy();
                root.Q(HighlightName)?.RemoveFromHierarchy();
                panel = new TutorialPanel(view, lesson);
                root.Add(panel);
            }

            panel.Refresh();
            return true;
        }

        /// <summary>未保存 Scene や、同じ名前を持つ別 Scene を除外します。</summary>
        internal static string GetLesson(string path, string quickStartPath, string solarSystemPath)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            if (path == quickStartPath)
                return QuickStartGuid;
            return path == solarSystemPath ? SolarSystemGuid : null;
        }

        /// <summary>対象 View の案内と一時的な強調を所有します。</summary>
        private sealed class TutorialPanel : VisualElement
        {
            private readonly SceneView m_View;
            private readonly Label m_Instructions;
            private readonly Label m_Feedback;
            private readonly Button m_OpenCatalog;
            private bool m_SawLogarithmic;

            internal TutorialPanel(SceneView view, string lesson)
            {
                this.m_View = view;
                this.Lesson = lesson;
                this.name = "omni-scene-tutorial";
                this.AddToClassList("unity-help-box");
                this.style.position = Position.Absolute;
                this.style.left = 10;
                this.style.bottom = 30;
                this.style.width = 365;
                this.style.maxWidth = Length.Percent(94);
                this.style.flexDirection = FlexDirection.Column;
                this.style.backgroundColor = EditorGUIUtility.isProSkin
                    ? new Color(0.18f, 0.18f, 0.18f)
                    : new Color(0.85f, 0.85f, 0.85f);

                this.m_Instructions = this.AddMessage();
                this.Add(new Button(this.RevealOmni) { text = OmniL10n.Tr("Show me the Omni overlay") });
                if (lesson == SolarSystemGuid)
                {
                    this.m_OpenCatalog = new Button(this.OpenCatalog)
                    {
                        text = OmniL10n.Tr("Open the solar catalog"),
                    };
                    this.Add(this.m_OpenCatalog);
                }
                this.m_Feedback = this.AddMessage();
                this.Add(new Button(this.Dismiss) { text = OmniL10n.Tr("Dismiss") });
            }

            internal string Lesson { get; }

            internal void Refresh()
            {
                var mode = OmniRenderingModeSettings.Mode;
                bool switching = OmniSwitchActivity.IsActive;
                // 配布デモには最初から対数で描画できる Scene があり、プロジェクトの切り替え履歴は未設定です。
                bool ready = !switching && OmniRadialSwitchGuidance.IsRadialReadyCached();
                this.m_SawLogarithmic |= ready;
                string instructions;
                if (switching)
                    instructions = OmniL10n.Tr("Wait for Omni Manager to finish switching the rendering mode.");
                else if (ready)
                    instructions = this.Lesson == QuickStartGuid
                        ? OmniL10n.Tr("Compare nearby objects with distant bodies, then select Standard Rendering in Omni Manager.")
                        : OmniL10n.Tr("Open the solar catalog, search for Saturn, and activate its row to move this Scene View.");
                else if (this.Lesson == QuickStartGuid && this.m_SawLogarithmic &&
                    mode == OmniRenderingModeSettings.RenderingMode.Standard)
                    instructions = OmniL10n.Tr("Standard Rendering has been restored. You can close this guide.");
                else
                    instructions = OmniL10n.Tr("Open Omni Manager from the Omni overlay and select Logarithmic Rendering.");

                if (this.m_Instructions.text != instructions)
                {
                    this.m_Instructions.text = instructions;
                    this.m_Feedback.text = string.Empty;
                }
                this.m_OpenCatalog?.SetEnabled(ready);
            }

            private Label AddMessage()
            {
                var label = new Label();
                label.style.whiteSpace = WhiteSpace.Normal;
                this.Add(label);
                return label;
            }

            private void RevealOmni()
            {
                if (!this.TryReveal(OmniSceneOverlay.OverlayId, out var overlay))
                    return;

                // 展開後に取り付けられる操作欄を、同じ View の次の UI 更新で探します。
                this.schedule.Execute(() =>
                {
                    VisualElement overlayRoot = overlay.rootVisualElement;
                    VisualElement target = overlayRoot.Q(OmniSceneOverlay.ManagerToggleName) ?? overlayRoot;
                    this.Highlight(target);
                });
            }

            private void OpenCatalog()
            {
                if (this.TryReveal(SolarOverlayId, out _))
                    this.m_Feedback.text = OmniL10n.Tr("Search for Saturn and click its row to move the Scene View.");
            }

            private bool TryReveal(string id, out UnityEditor.Overlays.Overlay overlay)
            {
                overlay = null;
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    return false;
                if (!this.m_View.overlayCanvas.overlaysEnabled)
                {
                    this.m_Feedback.text = OmniL10n.Tr("Open the Scene View Overlays menu and turn on Show Overlays, then try again.");
                    return false;
                }
                if (!this.m_View.TryGetOverlay(id, out overlay))
                {
                    this.m_Feedback.text = OmniL10n.Tr("This overlay is unavailable in the current Scene View.");
                    return false;
                }

                overlay.displayed = true;
                overlay.collapsed = false;
                this.m_View.Repaint();
                return true;
            }

            private void Highlight(VisualElement target)
            {
                VisualElement root = this.m_View.rootVisualElement;
                root.Q(HighlightName)?.RemoveFromHierarchy();
                var border = new VisualElement { name = HighlightName, pickingMode = PickingMode.Ignore };
                border.style.position = Position.Absolute;
                border.StretchToParentSize();
                Color accent = EditorGUIUtility.isProSkin ? new Color(1f, 0.75f, 0.2f) : new Color(0.18f, 0.31f, 0.72f);
                border.style.borderTopColor = accent;
                border.style.borderBottomColor = accent;
                border.style.borderLeftColor = accent;
                border.style.borderRightColor = accent;
                border.style.borderTopWidth = 2;
                border.style.borderBottomWidth = 2;
                border.style.borderLeftWidth = 2;
                border.style.borderRightWidth = 2;
                target.Add(border);
                string hint = OmniL10n.Tr("Find Omni Manager in the outlined Omni overlay.");
                this.m_Feedback.text = hint;
                root.schedule.Execute(() =>
                {
                    if (border.parent == null)
                        return;
                    border.RemoveFromHierarchy();
                    if (this.m_Feedback.text == hint)
                        this.m_Feedback.text = string.Empty;
                }).StartingIn(5000);
            }

            private void Dismiss()
            {
                SessionState.SetBool(DismissedPrefix + this.Lesson, true);
                this.m_View.rootVisualElement.Q(HighlightName)?.RemoveFromHierarchy();
                this.RemoveFromHierarchy();
                SceneView.RepaintAll();
            }
        }
    }
}
