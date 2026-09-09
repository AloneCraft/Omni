using System.Collections.Generic;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// オーバーレイから「実物のコンポーネント」へ到達するための解決とウィンドウ起動をまとめます。
    /// <see cref="Selection"/>は一切触りません。Property Editorは開いた対象にロックされた
    /// 独立ウィンドウなので、Hierarchyの選択を変えずに編集できます。
    /// </summary>
    internal static class OmniInspectorTargets
    {
        private static readonly Dictionary<Object, EditorWindow> s_OpenEditors = new();
        private static readonly HashSet<Object> s_PresumedOpen = new();

        /// <summary>対象の Property Editor ウィンドウが（追跡できている範囲で）開いているかを返します。</summary>
        internal static bool IsPropertyEditorOpen(Object target)
        {
            if (target == null)
            {
                return false;
            }

            if (s_OpenEditors.TryGetValue(target, out EditorWindow window))
            {
                if (window != null)
                {
                    return true;
                }

                s_OpenEditors.Remove(target);
                s_PresumedOpen.Remove(target);
                return false;
            }

            return s_PresumedOpen.Contains(target);
        }

        /// <summary>対象を Property Editor ウィンドウで開閉します。null なら何もしません。</summary>
        internal static void SetPropertyEditorOpen(Object target, bool open)
        {
            if (target == null)
            {
                return;
            }

            if (!open)
            {
                if (s_OpenEditors.TryGetValue(target, out EditorWindow window))
                {
                    s_OpenEditors.Remove(target);
                    if (window != null)
                    {
                        window.Close();
                    }
                }

                s_PresumedOpen.Remove(target);
                return;
            }

            if (IsPropertyEditorOpen(target))
            {
                return;
            }

            EditorWindow[] before = FindAllPropertyEditorWindows();
            EditorUtility.OpenPropertyEditor(target);
            EditorWindow[] after = FindAllPropertyEditorWindows();

            EditorWindow opened = FindSingleNewWindow(before, after);
            if (opened != null)
            {
                s_OpenEditors[target] = opened;
            }

            s_PresumedOpen.Add(target);
        }

        private static EditorWindow[] FindAllPropertyEditorWindows()
        {
            Object[] all = Resources.FindObjectsOfTypeAll(typeof(EditorWindow));
            var result = new List<EditorWindow>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is EditorWindow window && window.GetType().Name == "PropertyEditor")
                {
                    result.Add(window);
                }
            }

            return result.ToArray();
        }

        private static EditorWindow FindSingleNewWindow(EditorWindow[] before, EditorWindow[] after)
        {
            EditorWindow found = null;
            for (int i = 0; i < after.Length; i++)
            {
                EditorWindow candidate = after[i];
                bool isNew = true;
                for (int j = 0; j < before.Length; j++)
                {
                    if (ReferenceEquals(before[j], candidate))
                    {
                        isNew = false;
                        break;
                    }
                }

                if (!isNew)
                {
                    continue;
                }

                if (found != null)
                {
                    return null;
                }

                found = candidate;
            }

            return found;
        }

        /// <summary>現在ゲームビューが使うカメラの<see cref="RadialCamera"/>を返します。</summary>
        internal static RadialCamera ResolveActiveRadialDriver()
        {
            return ResolveRadialDriverOn(Omni.Logical.ActiveCameraResolver.Resolve());
        }

        /// <summary>指定した Scene View が基準にしているカメラの<see cref="RadialCamera"/>を返します。</summary>
        internal static RadialCamera ResolveActiveRadialDriver(OmniViewState state)
        {
            Camera camera = Omni.Logical.WarpCameraSelection.Resolve(state);
            if (camera == null)
            {
                camera = Omni.Logical.ActiveCameraResolver.Resolve();
            }

            return ResolveRadialDriverOn(camera);
        }

        private static RadialCamera ResolveRadialDriverOn(Camera camera)
        {
            if (camera == null)
            {
                return null;
            }

            return camera.TryGetComponent(out RadialCamera driver) ? driver : null;
        }
    }
}
