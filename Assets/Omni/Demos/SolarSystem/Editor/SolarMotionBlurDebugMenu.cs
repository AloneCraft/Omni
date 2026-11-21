using Omni.Rendering;
using UnityEditor;

namespace Omni.SolarSystem.Editor
{
    /// <summary>
    /// 確認用に、奥行きを見るモーションブラーを強調する切り替え(<see cref="OmniMotionBlurFeature.DebugExaggerate"/>)。
    /// Play への切り替えでスクリプトが読み直されても、同じ Editor の間はオンのまま残す。
    /// 開発用: メニューは開発プロジェクト(OMNI_DEVELOPMENT)の「Window/Omni Development」だけに出す。デモは配布に入るので、
    /// 利用者のプロジェクトにはメニューを出さない(自動化の blur-exaggerate は、どちらでも Set を呼べる)。
    /// </summary>
    internal static class SolarMotionBlurDebugMenu
    {
        private const string MenuPath = "Window/Omni Development/SolarSystem/モーションブラーを強調 (確認用)";
        private const string StateKey = "Omni.SolarSystem.MotionBlurExaggerate";

        private const string ReplacementKey = "Omni.SolarSystem.MotionBlurReplacement";

        [InitializeOnLoadMethod]
        private static void Restore()
        {
            OmniMotionBlurFeature.DebugExaggerate = SessionState.GetBool(StateKey, false);
            string replacement = SessionState.GetString(ReplacementKey, "");
            OmniMotionBlurFeature.DebugReplacementShader = string.IsNullOrEmpty(replacement) ? null
                : replacement.StartsWith("Assets/", System.StringComparison.Ordinal) ? AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(replacement)
                : UnityEngine.Shader.Find(replacement);
        }

        /// <summary>確認用に、モーションブラーを付けたマテリアルの代わりに描く Fullscreen の Shader Graph を指定する(null で戻す)。見つからなければ例外。</summary>
        internal static void SetReplacement(string shaderName)
        {
            UnityEngine.Shader shader = null;
            if (!string.IsNullOrEmpty(shaderName))
            {
                // 「Assets/」で始まれば資産のパス(変換した Graph は元と同じ Shader 名になるので、名前では区別できない)。
                shader = shaderName.StartsWith("Assets/", System.StringComparison.Ordinal)
                    ? AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(shaderName)
                    : UnityEngine.Shader.Find(shaderName);
                if (shader == null) throw new System.InvalidOperationException("Shader が見つかりません: " + shaderName);
            }
            OmniMotionBlurFeature.DebugReplacementShader = shader;
            SessionState.SetString(ReplacementKey, shader != null ? shaderName : "");
        }

#if OMNI_DEVELOPMENT
        [MenuItem(MenuPath, false, 200)]
        private static void Toggle() { Set(!OmniMotionBlurFeature.DebugExaggerate); }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate() { Menu.SetChecked(MenuPath, OmniMotionBlurFeature.DebugExaggerate); return true; }
#endif

        internal static void Set(bool on)
        {
            OmniMotionBlurFeature.DebugExaggerate = on;
            SessionState.SetBool(StateKey, on);
            Menu.SetChecked(MenuPath, on);
        }
    }
}
