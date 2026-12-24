using System;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>標準Hierarchy Viewへの選択同期結果を表します。</summary>
    internal enum OmniHierarchySelectionSyncResult
    {
        /// <summary>登録済みadapterが選択を所有していません。</summary>
        NotHandled,
        /// <summary>選択は所有されていますが、現在のViewではnodeを利用できません。</summary>
        Unavailable,
        /// <summary>Unity標準同期によって、すでに同じnodeが選択されています。</summary>
        AlreadySynchronized,
        /// <summary>Omniの補完処理でnodeを選択し、表示位置へ移動しました。</summary>
        Synchronized,
        /// <summary>同期中にUnityのグローバル選択が変わったため処理を中止しました。</summary>
        SelectionChanged,
    }

    /// <summary>
    /// 非GameObjectのUnity選択を、Unity標準同期の後に標準Hierarchyへ補完同期します。
    /// </summary>
    /// <remarks>
    /// 選択状態の正本は常に<see cref="Selection"/>です。この型はHierarchyの表示状態だけを
    /// 補完し、選択Objectを生成・置換しません。Unity標準同期が行を選択済みなら何もしません。
    /// 窓が固定されているかは公開されていないため、最後に使った窓だけを同期します。固定した別の窓は動かしません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniHierarchySelectionSynchronizer
    {
        private static UnityEngine.Object s_PendingSelection;
        private static int s_PendingRevision;
        private static bool s_SynchronizationScheduled;
        private static HierarchyWindow s_LastUsedWindow;
        private static bool s_UnexpectedFailureReported;

        internal static string LastSyncDiagnostic { get; private set; } = "not-observed";

        static OmniHierarchySelectionSynchronizer()
        {
            Selection.selectionChanged -= OnSelectionChanged;
            Selection.selectionChanged += OnSelectionChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting -= Dispose;
            EditorApplication.quitting += Dispose;
            EditorWindow.windowFocusChanged -= RememberUsedWindow;
            EditorWindow.windowFocusChanged += RememberUsedWindow;
            RememberUsedWindow();
            OnSelectionChanged();
        }

        private static void RememberUsedWindow()
        {
            if (EditorWindow.focusedWindow is HierarchyWindow window) s_LastUsedWindow = window;
        }

        private static void OnSelectionChanged()
        {
            s_PendingSelection = Selection.activeObject;
            s_PendingRevision++;
            if (s_SynchronizationScheduled)
            {
                return;
            }

            s_SynchronizationScheduled = true;
            // UnityのHierarchyGlobalSelectionHandlerが予約したpost-update同期を先に通します。
            // その次のEditor更新で未同期Viewだけを補完します。
            EditorApplication.delayCall += ArmSynchronizationAfterUnityUpdate;
        }

        private static void ArmSynchronizationAfterUnityUpdate()
        {
            EditorApplication.delayCall -= ArmSynchronizationAfterUnityUpdate;
            EditorApplication.update -= SynchronizeAfterUnityUpdate;
            EditorApplication.update += SynchronizeAfterUnityUpdate;
        }

        private static void SynchronizeAfterUnityUpdate()
        {
            EditorApplication.update -= SynchronizeAfterUnityUpdate;
            s_SynchronizationScheduled = false;

            UnityEngine.Object selected = s_PendingSelection;
            int revision = s_PendingRevision;
            if (!IsCurrentSelection(selected, revision))
            {
                LastSyncDiagnostic = "selection-changed";
                return;
            }

            HierarchyWindow[] windows = Resources.FindObjectsOfTypeAll<HierarchyWindow>();
            LastSyncDiagnostic = $"windows={windows.Length}";
            HierarchyWindow window = s_LastUsedWindow != null ? s_LastUsedWindow
                : windows.Length == 1 ? windows[0] : null;
            if (window == null)
            {
                LastSyncDiagnostic += "; no-used-window";
                return;
            }

            try
            {
                LastSyncDiagnostic = SynchronizeView(window.View, selected).ToString();
            }
            catch (MissingReferenceException)
            {
                // Hierarchy Windowを閉じたEditor更新と重なった場合は次の選択変更に委ねます。
            }
            catch (ObjectDisposedException)
            {
                // Viewの破棄と重なった場合は選択正本を変更せずFail Closedします。
            }
            catch (InvalidOperationException)
            {
                // Hierarchy更新中やDomain Reload境界ではView操作を行いません。
            }
            catch (Exception exception)
            {
                ReportUnexpectedFailure(exception);
            }
        }

        /// <summary>
        /// 指定Hierarchy Viewへ現在の選択を補完同期します。
        /// </summary>
        /// <param name="view">同期先の標準Hierarchy View。nullは未処理になります。</param>
        /// <param name="selected">
        /// 同期開始時の<see cref="Selection.activeObject"/>。現在値と参照が異なる場合は中止します。
        /// </param>
        /// <returns>標準同期済み、補完同期済み、または同期不能の区分。</returns>
        internal static OmniHierarchySelectionSyncResult SynchronizeView(
            HierarchyView view,
            UnityEngine.Object selected)
        {
            if (view == null || selected == null)
            {
                return OmniHierarchySelectionSyncResult.NotHandled;
            }

            OmniHierarchySelectionNodeResolution resolution =
                OmniNavigationSelectionTargetRegistry.ResolveHierarchyNode(
                    selected, view, out HierarchyNode node);
            if (resolution == OmniHierarchySelectionNodeResolution.NotHandled)
            {
                return OmniHierarchySelectionSyncResult.NotHandled;
            }

            if (resolution == OmniHierarchySelectionNodeResolution.Unavailable)
            {
                return OmniHierarchySelectionSyncResult.Unavailable;
            }

            Hierarchy hierarchy = view.Source;
            if (hierarchy == null || !hierarchy.IsCreated || !hierarchy.Exists(in node))
            {
                return OmniHierarchySelectionSyncResult.Unavailable;
            }

            if (!ReferenceEquals(Selection.activeObject, selected))
            {
                return OmniHierarchySelectionSyncResult.SelectionChanged;
            }

            if (view.IsSelected(in node))
            {
                return OmniHierarchySelectionSyncResult.AlreadySynchronized;
            }

            view.SetSelection(in node);
            if (!ReferenceEquals(Selection.activeObject, selected))
            {
                return OmniHierarchySelectionSyncResult.SelectionChanged;
            }

            // Frameは親展開と表示位置の移動だけを行い、View.Filterを変更しません。
            // フィルター対象外のnodeは表示不能のままですが、ユーザーの検索条件を保持します。
            view.Frame(in node);
            if (!ReferenceEquals(Selection.activeObject, selected))
            {
                return OmniHierarchySelectionSyncResult.SelectionChanged;
            }

            return OmniHierarchySelectionSyncResult.Synchronized;
        }

        private static bool IsCurrentSelection(UnityEngine.Object selected, int revision)
        {
            return revision == s_PendingRevision &&
                   selected != null &&
                   ReferenceEquals(Selection.activeObject, selected);
        }

        private static void ReportUnexpectedFailure(Exception exception)
        {
            if (s_UnexpectedFailureReported)
            {
                return;
            }

            s_UnexpectedFailureReported = true;
            Debug.LogException(exception);
        }

        private static void Dispose()
        {
            Selection.selectionChanged -= OnSelectionChanged;
            EditorWindow.windowFocusChanged -= RememberUsedWindow;
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            EditorApplication.quitting -= Dispose;
            EditorApplication.delayCall -= ArmSynchronizationAfterUnityUpdate;
            EditorApplication.update -= SynchronizeAfterUnityUpdate;
            s_SynchronizationScheduled = false;
            s_PendingSelection = null;
        }
    }
}
