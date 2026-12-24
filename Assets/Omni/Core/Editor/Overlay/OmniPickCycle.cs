using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Omni.Editor.Overlay.OmniSelfCenteredRadialGpuPicker;

namespace Omni.Editor.Overlay
{
    /// <summary>LogDepthVerificationなどの重なりを、同じGPU画素の手前から奥へ循環選択します。</summary>
    [InitializeOnLoad]
    internal static class OmniPickCycle
    {
        private static readonly Dictionary<SceneView, Cursor> Cursors = new();
        private static GameObject s_ExpectedSelection;
        private static bool s_RetainSelection;

        static OmniPickCycle()
        {
            Selection.selectionChanged += OnSelectionChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Reset;
            EditorApplication.quitting += Reset;
        }

        private static void OnSelectionChanged()
        {
            if (!s_RetainSelection || Selection.activeGameObject != s_ExpectedSelection) Reset();
            s_RetainSelection = false;
        }

        internal static void Reset()
        {
            Cursors.Clear();
            s_RetainSelection = false;
            s_ExpectedSelection = null;
        }

        internal static PickResult Pick(SceneView view, in Omni.Logical.SceneViewRenderContext context,
            Vector2 position, Event evt)
        {
            if (evt.shift || evt.control || evt.command || evt.alt)
            {
                Reset();
                return TryPickDetailed(view, in context, position);
            }
            if (!Cursors.TryGetValue(view, out Cursor cursor))
                Cursors.Add(view, cursor = new Cursor());
            var captured = context;
            PickResult result = cursor.Resolve(
                (excluded, pixel) => TryPickDetailed(view, in captured, position, excluded, pixel),
                Selection.activeGameObject, ResolveBase);
            if (result.Status == PickStatus.Hit)
            {
                s_ExpectedSelection = result.Hit;
                s_RetainSelection = true;
            }
            else if (result.Status == PickStatus.Miss) Reset();
            return result;
        }

        /// <summary>
        /// クリックした物の代わりに選ぶ親（PrefabのルートやSelectionBase属性を持つ親）を返します。無ければnullです。
        /// Unity標準のScene Viewのクリックと同じ規則を、公開APIだけで書いたものです。
        /// </summary>
        internal static GameObject ResolveBase(GameObject hit)
        {
            if (hit == null) return null;
            Transform outermost = null;
            bool isPrefab = PrefabUtility.IsPartOfNonAssetPrefabInstance(hit);
            if (isPrefab)
            {
                outermost = PrefabUtility.GetOutermostPrefabInstanceRoot(hit).transform;
                Transform parent = hit.transform.parent;
                if (parent == null) return null;
                if (PrefabUtility.IsPartOfNonAssetPrefabInstance(parent.gameObject) &&
                    outermost != PrefabUtility.GetOutermostPrefabInstanceRoot(parent.gameObject).transform)
                    return null;
            }

            GameObject nearestBase = null;
            GameObject prefabRoot = null;
            for (Transform current = hit.transform; current != null; current = current.parent)
            {
                GameObject candidate = current.gameObject;
                if (SceneVisibilityManager.instance.IsPickingDisabled(candidate)) continue;
                if (current == outermost) prefabRoot = candidate;
                if (isPrefab && PrefabUtility.GetNearestPrefabInstanceRoot(current) == candidate) nearestBase = candidate;
                if (HasSelectionBase(candidate)) return candidate;
            }
            return prefabRoot != null ? prefabRoot : nearestBase;
        }

        private static bool HasSelectionBase(GameObject candidate)
        {
            foreach (Component component in candidate.GetComponents<Component>())
                if (component != null && component.GetType().IsDefined(typeof(SelectionBaseAttribute), true)) return true;
            return false;
        }

        /// <summary>候補順だけを保持します。GPU失敗時は直前の循環位置を変更しません。</summary>
        internal sealed class Cursor
        {
            private readonly List<GameObject> m_Prefix = new();
            private GameObject m_Selected;
            private bool m_BaseWasSelected;
            private GameObject m_SelectionBase;

            internal PickResult Resolve(Func<ISet<GameObject>, int, PickResult> pick,
                GameObject active, Func<GameObject, GameObject> resolveBase)
            {
                var excluded = new HashSet<GameObject>();
                PickResult top = pick(excluded, -1);
                if (top.Status != PickStatus.Hit) return top;
                GameObject selectionBase = resolveBase(top.Hit);
                if (selectionBase == top.Hit) selectionBase = null;
                GameObject first = selectionBase != null ? selectionBase : top.Hit;
                bool continuing = active != null && active == m_Selected &&
                    m_Prefix.Count > 0 && m_Prefix[0] == top.Hit && m_SelectionBase == selectionBase;
                if (!continuing)
                {
                    m_SelectionBase = selectionBase;
                    return Commit(top, first, new List<GameObject> { top.Hit }, selectionBase != null);
                }
                if (m_BaseWasSelected)
                    return Commit(top, top.Hit, new List<GameObject> { top.Hit }, false);

                var prefix = new List<GameObject> { top.Hit };
                PickResult current = top;
                for (int i = 1; i < m_Prefix.Count; i++)
                {
                    if (!excluded.Add(current.Hit)) return Unavailable(current);
                    current = pick(excluded, top.SamplePixelIndex);
                    if (current.Status == PickStatus.NotReady || current.Status == PickStatus.RenderError)
                        return current;
                    if (current.Status != PickStatus.Hit || current.Hit != m_Prefix[i])
                        return Commit(top, first, new List<GameObject> { top.Hit }, selectionBase != null);
                    prefix.Add(current.Hit);
                }
                // SelectionBaseは先頭で既に提示したため、奥行き列中では重複して選びません。
                while (true)
                {
                    if (!excluded.Add(current.Hit)) return Unavailable(current);
                    current = pick(excluded, top.SamplePixelIndex);
                    if (current.Status == PickStatus.NotReady || current.Status == PickStatus.RenderError)
                        return current;
                    if (current.Status == PickStatus.Miss)
                        return Commit(top, first, new List<GameObject> { top.Hit }, selectionBase != null);
                    if (current.Hit == null || excluded.Contains(current.Hit)) return Unavailable(current);
                    prefix.Add(current.Hit);
                    if (current.Hit != selectionBase) return Commit(current, current.Hit, prefix, false);
                }
            }

            private static PickResult Unavailable(PickResult result) => new(
                PickStatus.RenderError, null, result.FailureStage, result.CandidateCount, result.DrawCount, 0);

            private PickResult Commit(PickResult result, GameObject selected, List<GameObject> prefix, bool isBase)
            {
                m_Prefix.Clear();
                m_Prefix.AddRange(prefix);
                m_Selected = selected;
                m_BaseWasSelected = isBase;
                return new PickResult(PickStatus.Hit, selected, result.FailureStage,
                    result.CandidateCount, result.DrawCount, result.DecodedId, result.SamplePixelIndex);
            }
        }
    }
}
