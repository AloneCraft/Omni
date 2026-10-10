using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni Manager のユーザー個別設定です。EditorPrefs に保存されます。
    /// </summary>
    public static class OmniManagerUserSettings
    {
        private const string Prefix = "Omni.Manager.";

        // ── UI ───────────────────────────────────────────────

        private const string KeyAutoRefresh = Prefix + "AutoRefresh";
        private const string KeyRefreshInterval = Prefix + "RefreshInterval";
        private const string KeyShowConfirmDialogs = Prefix + "ShowConfirmDialogs";

        public static bool AutoRefresh
        {
            get => EditorPrefs.GetBool(KeyAutoRefresh, true);
            set => EditorPrefs.SetBool(KeyAutoRefresh, value);
        }

        public static float RefreshInterval
        {
            get => EditorPrefs.GetFloat(KeyRefreshInterval, 2f);
            set => EditorPrefs.SetFloat(KeyRefreshInterval, Mathf.Max(0.5f, value));
        }

        public static bool ShowConfirmDialogs
        {
            get => EditorPrefs.GetBool(KeyShowConfirmDialogs, true);
            set => EditorPrefs.SetBool(KeyShowConfirmDialogs, value);
        }

        // ── AI 変換依頼 ─────────────────────────────────────────

        private const string KeyExperimentalDeferredConversion = Prefix + "ExperimentalDeferredConversion";

        /// <summary>
        /// 実験的機能: Deferred 専用の URP 自作 Shader に UniversalForward Pass を足す経路（振り分け I）を、AI への依頼に含めるか。
        /// 既定は無効で、利用者ごとの設定（EditorPrefs。他のプロジェクトにも効く）です。無効の間、プロンプトにも結果 JSON の検査にも I は現れません。
        /// </summary>
        public static bool ExperimentalDeferredConversion
        {
            get => EditorPrefs.GetBool(KeyExperimentalDeferredConversion, false);
            set => EditorPrefs.SetBool(KeyExperimentalDeferredConversion, value);
        }
    }
}
