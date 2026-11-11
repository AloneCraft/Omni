using Omni.Rendering;
using UnityEditor;

namespace Omni.SolarSystem.Editor
{
    /// <summary>
    /// 確認用に、奥行きを見るモーションブラーを強調する切り替え(<see cref="OmniMotionBlurFeature.DebugExaggerate"/>)。
    /// Play への切り替えでスクリプトが読み直されても、同じ Editor の間はオンのまま残す。
    /// </summary>
    internal static class SolarMotionBlurDebugMenu
    {
        private const string MenuPath = "Omni/SolarSystem/モーションブラーを強調 (確認用)";
        private const string StateKey = "Omni.SolarSystem.MotionBlurExaggerate";

        [InitializeOnLoadMethod]
        private static void Restore() { OmniMotionBlurFeature.DebugExaggerate = SessionState.GetBool(StateKey, false); }

        [MenuItem(MenuPath, false, 200)]
        private static void Toggle() { Set(!OmniMotionBlurFeature.DebugExaggerate); }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate() { Menu.SetChecked(MenuPath, OmniMotionBlurFeature.DebugExaggerate); return true; }

        internal static void Set(bool on)
        {
            OmniMotionBlurFeature.DebugExaggerate = on;
            SessionState.SetBool(StateKey, on);
            Menu.SetChecked(MenuPath, on);
        }
    }
}
