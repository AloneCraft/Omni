using Omni.Editor.State;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Localization
{
    /// <summary>
    /// 起動時（ドメインリロード直後）に<see cref="OmniEditorSettings.UiLanguage"/>を
    /// <see cref="OmniL10n"/>へ反映し、言語変更時にScene ViewとEditorWindowを再描画します。
    /// </summary>
    /// <remarks>
    /// UI Toolkit製の3つのOverlay（Omni Navigator/Omni Settings/Omni Debug）は既に
    /// 250ms間隔の<c>schedule.Execute(...).Every(250)</c>で動的ラベルを更新しているため、
    /// 固定ラベルもそのtick内で<c>OmniL10n.Tr(...)</c>を呼び直せば、この再描画を待たずに
    /// 次のtickで自然に切り替わります。ここでのRepaintは、IMGUI（Project Settings・
    /// Omni Manager・各種Inspector）がユーザー操作なしには再描画されないのを補うためのものです。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniL10nBootstrap
    {
        static OmniL10nBootstrap()
        {
            OmniL10n.SetLocale(OmniEditorSettings.instance.UiLanguage);
            OmniL10n.Changed += OnLocaleChanged;
        }

        private static void OnLocaleChanged()
        {
            SceneView.RepaintAll();

            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                window.Repaint();
            }
        }
    }
}
