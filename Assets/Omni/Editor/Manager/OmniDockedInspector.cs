using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 2つの Property Editor ウィンドウを左右に並べて開くヘルパーです。
    /// <see cref="EditorUtility.OpenPropertyEditor"/> を使うため、
    /// ShaderGraph 編集やマテリアルのリッチインスペクターをそのまま利用できます。
    /// ダブルクリックのたびに前回のウィンドウを閉じて再利用します。
    /// </summary>
    internal static class OmniDockedInspector
    {
        private static EditorWindow s_LeftWindow;
        private static EditorWindow s_RightWindow;

        /// <summary>
        /// 2つのアセットを左右に並べて開きます。
        /// </summary>
        /// <param name="source">元アセット（左側に表示）。null 可。</param>
        /// <param name="omni">Omni 変換先アセット（右側に表示）。null 可。</param>
        /// <param name="hostWindow">位置の基準となる OmniManager ウィンドウ。</param>
        /// <param name="sourceIsTextAsset">source が .hlsl 等のテキストアセットの場合 true。</param>
        /// <param name="omniIsTextAsset">omni が .hlsl 等のテキストアセットの場合 true。</param>
        public static void OpenSideBySide(
            Object source,
            Object omni,
            EditorWindow hostWindow,
            bool sourceIsTextAsset = false,
            bool omniIsTextAsset = false)
        {
            // 1. 前回のウィンドウを閉じる
            ClosePreviousWindows();

            // 2. 開く前の全ウィンドウを記録
            EditorWindow[] before = GetAllVisibleEditorWindows();

            // 3. source（左）を開く
            if (source != null)
            {
                OpenAsset(source, sourceIsTextAsset);
            }

            EditorWindow[] afterSource = GetAllVisibleEditorWindows();
            s_LeftWindow = FindNewWindow(before, afterSource);

            // 4. omni（右）を開く
            if (omni != null)
            {
                OpenAsset(omni, omniIsTextAsset);
            }

            EditorWindow[] afterOmni = GetAllVisibleEditorWindows();
            s_RightWindow = FindNewWindow(afterSource, afterOmni);

            // 5. 左右に配置
            PositionSideBySide(hostWindow);
        }

        // ── private helpers ────────────────────────────────────

        private static void OpenAsset(Object obj, bool isTextAsset)
        {
            if (isTextAsset)
            {
                AssetDatabase.OpenAsset(obj);
            }
            else
            {
                EditorUtility.OpenPropertyEditor(obj);
            }
        }

        private static void ClosePreviousWindows()
        {
            if (s_LeftWindow != null)
            {
                try { s_LeftWindow.Close(); } catch { }
                s_LeftWindow = null;
            }
            if (s_RightWindow != null)
            {
                try { s_RightWindow.Close(); } catch { }
                s_RightWindow = null;
            }
        }

        private static EditorWindow[] GetAllVisibleEditorWindows()
        {
            EditorWindow[] all = Resources.FindObjectsOfTypeAll<EditorWindow>();
            var visible = new List<EditorWindow>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                EditorWindow w = all[i];
                if (w == null) continue;
                if (w.position.width < 50f || w.position.height < 20f) continue;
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

        private static void PositionSideBySide(EditorWindow hostWindow)
        {
            if (hostWindow == null) return;

            Rect host = hostWindow.position;
            float width = 450f;
            float height = host.height;

            if (s_LeftWindow != null)
            {
                s_LeftWindow.position = new Rect(
                    host.x - width - 10f,
                    host.y,
                    width,
                    height);
                s_LeftWindow.Focus();
            }

            if (s_RightWindow != null)
            {
                s_RightWindow.position = new Rect(
                    host.x + host.width + 10f,
                    host.y,
                    width,
                    height);
                s_RightWindow.Focus();
            }
        }
    }
}
