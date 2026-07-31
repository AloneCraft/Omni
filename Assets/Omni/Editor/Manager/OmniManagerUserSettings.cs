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

        private const string KeyRowSize = Prefix + "RowSize";
        private const string KeyShowDetails = Prefix + "ShowDetails";
        private const string KeyAutoRefresh = Prefix + "AutoRefresh";
        private const string KeyRefreshInterval = Prefix + "RefreshInterval";
        private const string KeyShowConfirmDialogs = Prefix + "ShowConfirmDialogs";

        public static float RowSize
        {
            get => EditorPrefs.GetFloat(KeyRowSize, 22f);
            set => EditorPrefs.SetFloat(KeyRowSize, value);
        }

        public static bool ShowDetails
        {
            get => EditorPrefs.GetBool(KeyShowDetails, true);
            set => EditorPrefs.SetBool(KeyShowDetails, value);
        }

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

        // ── 無視された問題の管理 ─────────────────────────────

        private const string KeyIgnoredIssues = Prefix + "IgnoredIssues";

        public static string IgnoredIssues
        {
            get => EditorPrefs.GetString(KeyIgnoredIssues, "");
            set => EditorPrefs.SetString(KeyIgnoredIssues, value);
        }
    }
}
