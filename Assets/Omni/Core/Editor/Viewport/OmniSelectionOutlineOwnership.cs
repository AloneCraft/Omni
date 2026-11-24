using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// 現在のグローバル選択を、Omni自前輪郭とUnity標準輪郭のどちらが描くかを表します。
    /// </summary>
    internal enum OmniSelectionOutlineRoute
    {
        /// <summary>輪郭を必要とする選択がありません。</summary>
        None,

        /// <summary>GameObject／Componentだけの選択をOmni自前輪郭で描きます。</summary>
        OmniCustom,

        /// <summary>Entity Proxyなどの非GameObject選択をUnity標準輪郭へ委ねます。</summary>
        UnityNative,
    }

    /// <summary>
    /// UnityのグローバルSelectionから、選択輪郭の唯一の描画所有者を決めます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>AnnotationUtility.showSelectionOutline</c>の設定は全Scene Viewで共有されます。そのためScene Viewごとに
    /// 所有権を決めず、選択変更時に一度だけこの分類を更新します。
    /// </para>
    /// <para>
    /// Entity固有型には依存しません。GameObject／Componentとして完全に扱えない選択が一つでも
    /// あればUnity標準へ委ねることで、Entities Graphicsなど各描画経路が持つ正規のSelection Passを
    /// 使用します。
    /// </para>
    /// </remarks>
    internal static class OmniSelectionOutlineOwnership
    {
        private static OmniSelectionOutlineRoute s_CurrentRoute = OmniSelectionOutlineRoute.None;
        private static readonly List<Renderer> RendererScratch = new();

        /// <summary>最後に現在のSelectionから確定したグローバル描画経路です。</summary>
        internal static OmniSelectionOutlineRoute CurrentRoute => s_CurrentRoute;

        /// <summary>Omni自前輪郭が現在の選択を描く場合だけtrueです。</summary>
        internal static bool ShouldDrawCustomOutline =>
            s_CurrentRoute == OmniSelectionOutlineRoute.OmniCustom;

        /// <summary>Unity標準輪郭を一時的に抑止すべき場合だけtrueです。</summary>
        internal static bool ShouldSuppressNativeOutline =>
            s_CurrentRoute == OmniSelectionOutlineRoute.OmniCustom;

        /// <summary>
        /// 現在のUnity Selectionを読み、全Scene Viewで共有する描画経路を更新します。
        /// </summary>
        /// <returns>更新後の描画経路。</returns>
        internal static OmniSelectionOutlineRoute RefreshFromSelection()
        {
            s_CurrentRoute = ResolveRoute(
                Selection.activeObject,
                Selection.activeContext,
                Selection.objects);
            return s_CurrentRoute;
        }

        /// <summary>
        /// 選択内容から輪郭の描画経路を決めます。
        /// </summary>
        /// <param name="activeObject">Unityのactive object。未選択ならnull。</param>
        /// <param name="activeContext">Entity Proxyなどのactive context。未使用ならnull。</param>
        /// <param name="selectedObjects">Unityの選択集合。nullは空集合として扱います。</param>
        /// <returns>全Scene Viewで共有すべき描画経路。</returns>
        internal static OmniSelectionOutlineRoute ResolveRoute(
            Object activeObject,
            Object activeContext,
            IReadOnlyList<Object> selectedObjects)
        {
            // activeContextはSelection.objectsに含まれないことがあります。Entity Proxyがここだけに
            // 入る場合もUnity標準Selection Passを使えるよう、先に独立して判定します。
            if (activeContext != null && !IsGameObjectOrComponent(activeContext))
            {
                return OmniSelectionOutlineRoute.UnityNative;
            }

            bool hasSelection = false;
            if (activeObject != null)
            {
                hasSelection = true;
                if (!IsCustomOutlineTarget(activeObject))
                {
                    return OmniSelectionOutlineRoute.UnityNative;
                }
            }

            if (selectedObjects != null)
            {
                for (int i = 0; i < selectedObjects.Count; i++)
                {
                    Object selected = selectedObjects[i];
                    if (selected == null)
                    {
                        continue;
                    }

                    hasSelection = true;
                    if (!IsCustomOutlineTarget(selected))
                    {
                        // GameObjectとの混合選択も一括してUnity標準へ委ねます。経路を混ぜると
                        // GameObject側だけ輪郭が二重になるためです。
                        return OmniSelectionOutlineRoute.UnityNative;
                    }
                }
            }

            return hasSelection
                ? OmniSelectionOutlineRoute.OmniCustom
                : OmniSelectionOutlineRoute.None;
        }

        private static bool IsCustomOutlineTarget(Object selected)
        {
            GameObject gameObject = selected switch
            {
                GameObject selectedGameObject => selectedGameObject,
                Component component => component.gameObject,
                _ => null,
            };
            if (gameObject == null)
            {
                return false;
            }

            // 自前輪郭はMeshFilterと同じGameObjectのMeshRendererだけを描けます。
            // 未対応Rendererが一つでも混ざる選択では、標準輪郭へ一括して委ねます。
            gameObject.GetComponentsInChildren(false, RendererScratch);
            bool hasDrawableMesh = false;
            for (int i = 0; i < RendererScratch.Count; i++)
            {
                Renderer renderer = RendererScratch[i];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                if (renderer is not MeshRenderer ||
                    !renderer.TryGetComponent(out MeshFilter filter) ||
                    filter.sharedMesh == null ||
                    !filter.sharedMesh.isReadable ||
                    filter.sharedMesh.vertexCount == 0)
                {
                    return false;
                }

                hasDrawableMesh = true;
            }

            return hasDrawableMesh;
        }

        /// <summary>診断用: 今の経路と、自前輪郭にできない最初の Renderer とその理由(comparison-status の outline)。</summary>
        internal static string DescribeForDiagnostics()
        {
            string reason = "-";
            foreach (Object selected in Selection.objects)
            {
                GameObject gameObject = selected as GameObject ?? (selected as Component)?.gameObject;
                if (gameObject == null)
                {
                    reason = selected != null ? "non-gameobject:" + selected.GetType().Name : "-";
                    break;
                }

                gameObject.GetComponentsInChildren(false, RendererScratch);
                foreach (Renderer renderer in RendererScratch)
                {
                    if (renderer == null || !renderer.enabled)
                    {
                        continue;
                    }

                    MeshFilter filter = null;
                    string why = renderer is not MeshRenderer ? "not-mesh-renderer:" + renderer.GetType().Name
                        : !renderer.TryGetComponent(out filter) || filter.sharedMesh == null ? "no-mesh"
                        : !filter.sharedMesh.isReadable ? "unreadable:" + filter.sharedMesh.name
                        : filter.sharedMesh.vertexCount == 0 ? "empty:" + filter.sharedMesh.name : null;
                    if (why != null)
                    {
                        reason = renderer.name + ":" + why;
                        break;
                    }
                }

                if (reason != "-")
                {
                    break;
                }
            }

            return s_CurrentRoute + "(first=" + reason + ")";
        }

        private static bool IsGameObjectOrComponent(Object selected)
        {
            return selected is GameObject || selected is Component;
        }
    }
}
