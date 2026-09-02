using Omni.BatchRendering;
using UnityEditor;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// Stable Resident増分cacheと従来の全Backend Rebuildを同じBRG描画条件で比較します。
    /// Galaxy/Gardenの性能診断用で、未設定環境の既定値は有効です。
    /// </summary>
    [InitializeOnLoad]
    internal static class RadialSceneResidentCacheDebugMenu
    {
        private const string MenuPath =
            "Omni/Debug/Stable Resident Cache (Incremental)";
        private const string PreferenceKey =
            "Omni.Debug.StableResidentCacheEnabled";

        static RadialSceneResidentCacheDebugMenu()
        {
            EditorApplication.delayCall += ApplyPersistedSetting;
        }

        [MenuItem(MenuPath, priority = 2100)]
        private static void Toggle()
        {
            bool enabled =
                !RadialSceneBatchRendererService
                    .StableResidentCacheEnabledForDebug;
            EditorPrefs.SetBool(PreferenceKey, enabled);
            RadialSceneBatchRendererService
                .SetStableResidentCacheEnabledForDebug(enabled);
            // Backend置換が完了してから、その結果を1回だけScene Viewへ提示します。
            RadialSceneBatchRendererService.RequestResidentDataUpdate();
            Menu.SetChecked(MenuPath, enabled);
        }

        [MenuItem(MenuPath, validate = true)]
        private static bool Validate()
        {
            Menu.SetChecked(
                MenuPath,
                RadialSceneBatchRendererService
                    .StableResidentCacheEnabledForDebug);
            return true;
        }

        private static void ApplyPersistedSetting()
        {
            bool enabled = EditorPrefs.GetBool(PreferenceKey, true);
            RadialSceneBatchRendererService
                .SetStableResidentCacheEnabledForDebug(enabled);
            Menu.SetChecked(MenuPath, enabled);
        }
    }
}
