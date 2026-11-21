using System;
using System.Collections.Generic;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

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
        internal static event Action<Object> PropertyEditorChanged;

        /// <summary>対象の Property Editor ウィンドウが（追跡できている範囲で）開いているかを返します。</summary>
        internal static bool IsPropertyEditorOpen(Object target)
        {
            return target != null &&
                s_OpenEditors.TryGetValue(target, out EditorWindow window) && window != null;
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
                if (s_OpenEditors.Remove(target, out EditorWindow window))
                {
                    if (window != null)
                    {
                        window.Close();
                    }
                    StopWatchingWhenEmpty();
                    PropertyEditorChanged?.Invoke(target);
                }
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
                if (s_OpenEditors.Count == 0)
                {
                    EditorApplication.update += ObserveWindowClosures;
                }
                s_OpenEditors[target] = opened;
                PropertyEditorChanged?.Invoke(target);
            }
        }

        private static void ObserveWindowClosures()
        {
            List<Object> closed = null;
            foreach (var pair in s_OpenEditors)
            {
                if (pair.Value == null)
                {
                    (closed ??= new List<Object>()).Add(pair.Key);
                }
            }

            if (closed == null) return;

            foreach (Object target in closed)
            {
                s_OpenEditors.Remove(target);
                PropertyEditorChanged?.Invoke(target);
            }
            StopWatchingWhenEmpty();
        }

        private static void StopWatchingWhenEmpty()
        {
            if (s_OpenEditors.Count == 0)
            {
                EditorApplication.update -= ObserveWindowClosures;
            }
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
            return ResolveRadialDriverOn(Omni.Logical.WarpCameraSelection.Resolve(state));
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
