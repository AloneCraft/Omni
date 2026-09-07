using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity 6000.5のクリック/クラッチ判定との接続です。公開のキャンセルAPIがないため、
    /// 保留中のScene View/Menuのみ解除し、FPSやWASDのクラッチとMouseUpは保持します。
    /// </summary>
    internal static class OmniSceneMenuShortcut
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Integration = typeof(ShortcutManager).Assembly.GetType(
            "UnityEditor.ShortcutManagement.ShortcutIntegration");
        private static readonly PropertyInfo Instance = Integration?.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly PropertyInfo Trigger = Instance?.PropertyType.GetProperty("trigger", Members);
        private static readonly FieldInfo Pending = Trigger?.PropertyType.GetField("m_ActiveMouseActionEntry", Members);
        private static readonly MethodInfo Reset = Trigger?.PropertyType.GetMethod("ResetActiveMouseActionEntry", Members);
        private static readonly FieldInfo Key = Pending?.FieldType.GetField("Item1");
        private static readonly FieldInfo Entry = Pending?.FieldType.GetField("Item2");
        private static readonly FieldInfo Context = Pending?.FieldType.GetField("Item3");
        private static readonly PropertyInfo Identifier = Entry?.FieldType.GetProperty("identifier", Members);
        private static readonly MethodInfo ResetCandidates = Trigger?.PropertyType.GetMethod("ResetMouseShortcuts", Members);
        private static readonly PropertyInfo PendingClutches = Trigger?.PropertyType.GetProperty("activeMouseClutchEntries", Members);
        private static bool s_Warned;

        internal static bool IsSupported => Instance != null && Trigger != null && Pending != null &&
            Reset != null && Key != null && Entry != null && Context != null && Identifier != null && ResetCandidates != null && PendingClutches != null;

        /// <summary>ボタン解放後に未開始のクラッチ候補を残しません。開始済みクラッチはUnityがMouseUpで解放します。</summary>
        internal static void ReleasePendingCandidates()
        {
            if (IsSupported) ResetCandidates.Invoke(Trigger.GetValue(Instance.GetValue(null)), null);
        }

        internal static bool HasPendingClutchCandidates => IsSupported &&
            ((System.Collections.ICollection)PendingClutches.GetValue(Trigger.GetValue(Instance.GetValue(null)))).Count > 0;

        internal static bool CancelPendingMenu(SceneView view)
        {
            if (!IsSupported)
            {
                if (!s_Warned)
                    Debug.LogWarning("Omni: このUnityのScene View/Menu予約解除APIに対応していません。");
                s_Warned = true;
                return false;
            }
            object trigger = Trigger.GetValue(Instance.GetValue(null));
            object pending = Pending.GetValue(trigger);
            if ((KeyCode)Key.GetValue(pending) != KeyCode.Mouse1) return false;
            object entry = Entry.GetValue(pending);
            object context = Context.GetValue(pending);
            if (entry == null || context == null || Identifier.GetValue(entry)?.ToString() != "Scene View/Menu")
                return false;
            if (!ReferenceEquals(context.GetType().GetProperty("window", Members)?.GetValue(context), view))
                return false;
            Reset.Invoke(trigger, null);
            return true;
        }
    }
}
