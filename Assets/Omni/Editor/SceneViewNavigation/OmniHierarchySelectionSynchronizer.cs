using System;
using System.Reflection;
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
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniHierarchySelectionSynchronizer
    {
        private const string LockPropertyName = "IsLocked";

        private static UnityEngine.Object s_PendingSelection;
        private static int s_PendingRevision;
        private static bool s_SynchronizationScheduled;
        private static PropertyInfo s_LockProperty;
        private static bool s_LockContractUnavailableReported;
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
            OnSelectionChanged();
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
            foreach (HierarchyWindow window in windows)
            {
                if (!IsCurrentSelection(selected, revision))
                {
                    return;
                }

                if (window == null)
                {
                    LastSyncDiagnostic = "window-destroyed";
                    continue;
                }

                if (!TryGetWindowLocked(window, out bool locked))
                {
                    LastSyncDiagnostic = "lock-unavailable";
                    continue;
                }

                if (locked)
                {
                    LastSyncDiagnostic = "window-locked";
                    continue;
                }

                try
                {
                    OmniHierarchySelectionSyncResult result =
                        SynchronizeView(window.View, selected);
                    LastSyncDiagnostic = result.ToString();
                    if (result == OmniHierarchySelectionSyncResult.SelectionChanged)
                    {
                        return;
                    }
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

        private static bool TryGetWindowLocked(HierarchyWindow window, out bool locked)
        {
            locked = true;
            try
            {
                s_LockProperty ??= typeof(HierarchyWindow).GetProperty(
                    LockPropertyName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo getter = s_LockProperty?.GetGetMethod(nonPublic: true);
                if (s_LockProperty == null ||
                    s_LockProperty.DeclaringType != typeof(HierarchyWindow) ||
                    s_LockProperty.PropertyType != typeof(bool) ||
                    s_LockProperty.GetIndexParameters().Length != 0 ||
                    getter == null || getter.IsStatic ||
                    getter.ReturnType != typeof(bool) ||
                    getter.GetParameters().Length != 0)
                {
                    ReportLockContractUnavailable();
                    return false;
                }

                if (s_LockProperty.GetValue(window) is not bool resolved)
                {
                    ReportLockContractUnavailable();
                    return false;
                }

                locked = resolved;
                return true;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
            catch (MissingReferenceException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (Exception exception)
            {
                ReportUnexpectedFailure(exception);
                return false;
            }
        }

        private static void ReportLockContractUnavailable()
        {
            if (s_LockContractUnavailableReported)
            {
                return;
            }

            s_LockContractUnavailableReported = true;
            Debug.LogWarning(
                "[Omni] Unity 6.6 HierarchyWindow.IsLocked契約を確認できないため、" +
                "Entity選択のHierarchy表示同期をFail Closedしました。");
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
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            EditorApplication.quitting -= Dispose;
            EditorApplication.delayCall -= ArmSynchronizationAfterUnityUpdate;
            EditorApplication.update -= SynchronizeAfterUnityUpdate;
            s_SynchronizationScheduled = false;
            s_PendingSelection = null;
        }
    }
}
