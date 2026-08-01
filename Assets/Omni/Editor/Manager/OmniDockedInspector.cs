using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 2つの Editor ウィンドウを左右に並べて開くヘルパーです。
    /// Property Editor（Material用）と ShaderGraph Editor（Shader用）の両対応。
    /// </summary>
    internal static class OmniDockedInspector
    {
        private static EditorWindow s_LeftWindow;
        private static EditorWindow s_RightWindow;
        private static Rect s_HostRect;

        private const string SG_WINDOW = "UnityEditor.ShaderGraph.Drawing.MaterialGraphEditWindow";

        public static void OpenSideBySide(
            Object source, Object omni, EditorWindow hostWindow,
            bool sourceIsTextAsset = false, bool omniIsTextAsset = false)
        {
            ClosePreviousWindows();

            if (hostWindow != null)
                s_HostRect = hostWindow.position;

            // 1. 開く前のウィンドウを記録
            EditorWindow[] before = GetAllVisibleEditorWindows();

            // 2. source → 左
            if (source != null)
                OpenAsset(source, sourceIsTextAsset);

            EditorWindow[] afterSource = GetAllVisibleEditorWindows();
            s_LeftWindow = FindNewWindow(before, afterSource);

            // 3. omni → 右
            if (omni != null)
                OpenAsset(omni, omniIsTextAsset);

            EditorWindow[] afterOmni = GetAllVisibleEditorWindows();
            s_RightWindow = FindNewWindow(afterSource, afterOmni);

            // 4. 配置（即時）
            PositionSideBySide();

            // 5. ShaderGraph は遅延検索が必要な場合がある
            if ((s_LeftWindow == null || s_RightWindow == null) &&
                (sourceIsTextAsset || omniIsTextAsset))
            {
                int retry = 0;
                EditorApplication.CallbackFunction delayed = null;
                delayed = () =>
                {
                    retry++;
                    if (retry > 15) return;
                    if (s_LeftWindow != null && s_RightWindow != null) return;

                    EditorWindow[] all = GetAllVisibleEditorWindows();
                    var sgList = new List<EditorWindow>();
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (all[i] != null && all[i].GetType().FullName == SG_WINDOW
                            && all[i] != s_LeftWindow && all[i] != s_RightWindow)
                            sgList.Add(all[i]);
                    }

                    if (s_LeftWindow == null && sgList.Count >= 1)
                        s_LeftWindow = sgList[0];
                    if (s_RightWindow == null && sgList.Count >= 2)
                        s_RightWindow = sgList[1];

                    if (s_LeftWindow != null && s_RightWindow != null)
                    {
                        PositionSideBySide();
                        return;
                    }

                    EditorApplication.delayCall += delayed;
                };
                EditorApplication.delayCall += delayed;
            }
        }

        // ── 開く／閉じる ──────────────────────────────────────

        private static void OpenAsset(Object obj, bool isTextAsset)
        {
            if (isTextAsset)
                AssetDatabase.OpenAsset(obj);
            else
                EditorUtility.OpenPropertyEditor(obj);
        }

        private static void ClosePreviousWindows()
        {
            if (s_LeftWindow != null) { try { s_LeftWindow.Close(); } catch { } s_LeftWindow = null; }
            if (s_RightWindow != null) { try { s_RightWindow.Close(); } catch { } s_RightWindow = null; }
        }

        // ── ウィンドウ検索 ────────────────────────────────────

        private static EditorWindow[] GetAllVisibleEditorWindows()
        {
            EditorWindow[] all = Resources.FindObjectsOfTypeAll<EditorWindow>();
            var visible = new List<EditorWindow>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                EditorWindow w = all[i];
                if (w == null) continue;
                if (w.position.width < 100f || w.position.height < 20f) continue;
                visible.Add(w);
            }
            return visible.ToArray();
        }

        private static EditorWindow FindNewWindow(EditorWindow[] before, EditorWindow[] after)
        {
            for (int i = after.Length - 1; i >= 0; i--)
            {
                EditorWindow candidate = after[i];
                if (candidate == null) continue;
                if (candidate.position == s_HostRect) continue; // ホスト除外
                // InspectorWindow（メインドッキングInspector）は除外
                if (candidate.GetType().Name == "InspectorWindow") continue;

                bool isNew = true;
                for (int j = 0; j < before.Length; j++)
                {
                    if (ReferenceEquals(before[j], candidate))
                    {
                        isNew = false;
                        break;
                    }
                }
                if (isNew) return candidate;
            }
            return null;
        }

        // ── 配置 ──────────────────────────────────────────────

        private static void PositionSideBySide()
        {
            if (s_HostRect.width < 10f) return;

            float width = 500f;
            float height = s_HostRect.height;

            if (s_LeftWindow != null)
            {
                s_LeftWindow.position = new Rect(
                    s_HostRect.x - width - 10f, s_HostRect.y, width, height);
            }
            if (s_RightWindow != null)
            {
                s_RightWindow.position = new Rect(
                    s_HostRect.x + s_HostRect.width + 10f, s_HostRect.y, width, height);
            }
        }
    }
}
