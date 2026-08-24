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
    }
}
