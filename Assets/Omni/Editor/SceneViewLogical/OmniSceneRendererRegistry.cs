using System;
using System.Collections.Generic;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>
    /// Scene View用のRenderer一覧を、Unity Sceneを正本として保持する派生キャッシュです。
    /// </summary>
    /// <remarks>
    /// <para>
    /// GalaxyなどRenderer数の多いScene Viewで、カメラcallbackやRepaintごとに
    /// <see cref="UnityEngine.Object.FindObjectsByType{T}(UnityEngine.FindObjectsInactive, UnityEngine.FindObjectsSortMode)"/>
    /// を実行しないためのEditor専用一覧です。Rendererのenabled状態、Transform、Logical poseは
    /// 呼び出し側が描画時に評価します。この一覧は所属だけをキャッシュします。
    /// </para>
    /// <para>
    /// 変更通知を取りこぼした可能性がある初回・dirty時には、空の一覧を返さず一度だけ
    /// Unity Sceneを全走査して再構築します。これは遮蔽用途でRendererを見落として線を消す
    /// false negativeを避けるfail-open契約です。描画ループが破棄済み参照を検出した場合は
    /// 次のcallbackだけをdirty化し、通常フレームの全件probeは行いません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneRendererRegistry
    {
        private static readonly Renderer[] Empty = Array.Empty<Renderer>();
        private static readonly HashSet<Renderer> RendererSet = new();
        private static readonly HashSet<Renderer> HierarchySet = new();
        private static readonly List<Renderer> HierarchyScratch = new();
        private static readonly List<Renderer> RemovalScratch = new();
        private static readonly List<Renderer> UnityBoundaryCandidateScratch = new();
        private static readonly List<Renderer> RadialBoundaryCandidateScratch = new();

        private static Renderer[] s_Renderers = Empty;
        private static Renderer[] s_UnityBoundaryCandidates = Empty;
        private static Renderer[] s_RadialBoundaryCandidates = Empty;
        private static bool s_RequiresFullRebuild = true;
        private static bool s_SnapshotDirty = true;
        private static bool s_HasSnapshot;
        private static int s_BoundaryStateRevision = 1;
        private static int s_CachedBoundaryStateRevision;
        private static int s_CachedBoundarySnapshotRevision = -1;
        private static OmniRenderCacheStamp s_SnapshotStamp;
        private static OmniRenderCacheStamp s_BoundaryCandidateStamp;
        private static bool s_HasSnapshotStamp;
        private static bool s_HasBoundaryCandidateStamp;

        private const OmniRenderCacheDomain SnapshotDependencies =
            OmniRenderCacheDomain.SceneTopology;
        private const OmniRenderCacheDomain BoundaryCandidateDependencies =
            OmniRenderCacheDomain.SceneTopology |
            OmniRenderCacheDomain.RendererState |
            OmniRenderCacheDomain.PersistentOwnership;

        /// <summary>初回・Scene境界などで実行した全Scene走査回数です。</summary>
        internal static int FullRebuildCount { get; private set; }

        /// <summary>所属内容が変わり、不変スナップショットを再構築した回数です。</summary>
        internal static int SnapshotRevision { get; private set; }

        /// <summary>境界候補の派生配列を構築した回数です。camera問い合わせでは増えません。</summary>
        internal static int BoundaryCandidateBuildCount { get; private set; }

        /// <summary>境界候補の派生構築でRenderer状態を評価した累計件数です。</summary>
        internal static long BoundaryCandidateEvaluationCount { get; private set; }

        static OmniSceneRendererRegistry()
        {
            EditorApplication.hierarchyChanged -= MarkDirty;
            EditorApplication.hierarchyChanged -= MarkBoundaryStateDirty;
            EditorApplication.hierarchyChanged += MarkBoundaryStateDirty;
            Undo.undoRedoPerformed -= MarkDirty;
            Undo.undoRedoPerformed += MarkDirty;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            ObjectChangeEvents.changesPublished -= OnObjectChangesPublished;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            AssemblyReloadEvents.beforeAssemblyReload -= ClearSnapshot;
            AssemblyReloadEvents.beforeAssemblyReload += ClearSnapshot;
        }

        /// <summary>
        /// 現在の有効Hierarchyに属するRendererの不変スナップショットを返します。
        /// </summary>
        /// <remarks>
        /// スナップショットと列挙子の取得ではGCを発生させません。返却後にUnity Objectを
        /// 破棄してはならないことは保証できないため、長時間保持する呼び出し側も
        /// <c>renderer == null</c>を確認します。
        /// </remarks>
        internal static OmniSceneRendererSnapshot GetSnapshot()
        {
            EnsureSnapshot();
            return new OmniSceneRendererSnapshot(s_Renderers);
        }

        /// <summary>
        /// 現在modeでEditor境界hideになり得るRendererだけの派生スナップショットを返します。
        /// </summary>
        /// <remarks>
        /// Camera位置には依存しません。Renderer membership/state revisionが不変ならO(1)かつGC 0です。
        /// 実際のenabled/active/Bounds所有状態はcamera callback側でも再確認します。
        /// </remarks>
        internal static OmniSceneRendererSnapshot GetBoundaryCandidates(SceneViewWarpMode mode)
        {
            EnsureBoundaryCandidates();
            return new OmniSceneRendererSnapshot(
                mode == SceneViewWarpMode.Radial
                    ? s_RadialBoundaryCandidates
                    : s_UnityBoundaryCandidates);
        }

        /// <summary>
        /// GCを発生させずにRendererスナップショットをforeach列挙します。
        /// </summary>
        internal static OmniSceneRendererEnumerable Enumerate()
        {
            return new OmniSceneRendererEnumerable(GetSnapshot());
        }

        /// <summary>
        /// Unityの通知に加えて、外部のEditor処理がScene構成を変更した直後に呼ぶ無効化入口です。
        /// </summary>
        internal static void MarkDirty()
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            s_RequiresFullRebuild = true;
            s_SnapshotDirty = true;
            MarkBoundaryStateDirty();
        }

        /// <summary>Renderer所属を変えず、Transform/enabled/active/parent等の状態だけを無効化します。</summary>
        private static void MarkBoundaryStateDirty()
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.RendererState,
                OmniRenderCacheChangeReason.RendererStateChanged);
            unchecked
            {
                s_BoundaryStateRevision++;
                if (s_BoundaryStateRevision == 0)
                {
                    s_BoundaryStateRevision = 1;
                }
            }
        }

        internal static void MarkBoundaryStateDirtyForTests()
        {
            MarkBoundaryStateDirty();
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream stream)
        {
            bool requiresFullRebuild = false;
            bool pruneDestroyed = false;
            bool boundaryStateChanged = false;
            for (int eventIndex = 0; eventIndex < stream.length; eventIndex++)
            {
                switch (stream.GetEventType(eventIndex))
                {
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                        stream.GetCreateGameObjectHierarchyEvent(
                            eventIndex, out CreateGameObjectHierarchyEventArgs created);
                        AddHierarchy(ResolveGameObject(created.entityId));
                        break;

                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                        pruneDestroyed = true;
                        break;

                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                        stream.GetChangeGameObjectStructureHierarchyEvent(
                            eventIndex,
                            out ChangeGameObjectStructureHierarchyEventArgs hierarchyChanged);
                        RefreshHierarchy(ResolveGameObject(hierarchyChanged.entityId));
                        break;

                    case ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(
                            eventIndex, out ChangeGameObjectStructureEventArgs structureChanged);
                        RefreshHierarchy(ResolveGameObject(structureChanged.entityId));
                        break;

                    case ObjectChangeKind.ChangeGameObjectParent:
                        stream.GetChangeGameObjectParentEvent(
                            eventIndex, out ChangeGameObjectParentEventArgs parentChanged);
                        boundaryStateChanged |=
                            AffectsTrackedRendererState(parentChanged.entityId);
                        break;

                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(
                            eventIndex,
                            out ChangeGameObjectOrComponentPropertiesEventArgs propertiesChanged);
                        // Scene View Camera等のEditor-only Transformは除外します。Camera移動だけで
                        // 4,000 Rendererの派生候補を再構築してはいけません。
                        boundaryStateChanged |=
                            AffectsTrackedRendererState(propertiesChanged.entityId);
                        break;

                    case ObjectChangeKind.UpdatePrefabInstances:
                        // Prefab rootごとのRendererSet全走査はO(P*N)になるため禁止します。
                        // 一括更新は通知バッチ全体で一度だけ、安全な全再構築へ倒します。
                        requiresFullRebuild = true;
                        break;

                    case ObjectChangeKind.ChangeChildrenOrder:
                    case ObjectChangeKind.ChangeRootOrder:
                    case ObjectChangeKind.CreateAssetObject:
                    case ObjectChangeKind.DestroyAssetObject:
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        // Renderer所属は変わりません。
                        break;

                    case ObjectChangeKind.ChangeScene:
                    case ObjectChangeKind.None:
                    default:
                        // 対象を特定できない通知だけは、次の参照で安全な全再構築へ倒します。
                        requiresFullRebuild = true;
                        break;
                }
            }

            if (pruneDestroyed)
            {
                PruneDestroyed();
            }

            if (requiresFullRebuild)
            {
                MarkDirty();
            }
            else if (boundaryStateChanged)
            {
                MarkBoundaryStateDirty();
            }
        }

        /// <summary>テストから本番と同じHierarchy差分適用経路を呼びます。</summary>
        internal static void RefreshHierarchyForTests(GameObject root)
        {
            RefreshHierarchy(root);
        }

        /// <summary>テストから破棄済み参照の増分除去を実行します。</summary>
        internal static void PruneDestroyedForTests()
        {
            PruneDestroyed();
        }

        private static GameObject ResolveGameObject(EntityId entityId)
        {
            UnityEngine.Object changedObject = EditorUtility.EntityIdToObject(entityId);
            return changedObject switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null,
            };
        }

        /// <summary>ObjectChangeが追跡Renderer自身またはその有効階層へ影響するかを返します。</summary>
        private static bool AffectsTrackedRendererState(EntityId entityId) =>
            AffectsTrackedRendererState(EditorUtility.EntityIdToObject(entityId));

        private static bool AffectsTrackedRendererState(UnityEngine.Object changedObject)
        {
            if (changedObject is Renderer changedRenderer)
            {
                return RendererSet.Contains(changedRenderer);
            }

            GameObject root = changedObject switch
            {
                GameObject gameObject => gameObject,
                Transform transform => transform.gameObject,
                LogicalTransform logicalTransform => logicalTransform.gameObject,
                _ => null,
            };
            if (root == null || EditorUtility.IsPersistent(root) ||
                !root.scene.IsValid() || !root.scene.isLoaded ||
                EditorSceneManager.IsPreviewSceneObject(root))
            {
                return false;
            }

            const HideFlags excludedFlags = HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave;
            if ((root.hideFlags & excludedFlags) != 0)
            {
                return false;
            }

            HierarchyScratch.Clear();
            root.GetComponentsInChildren<Renderer>(includeInactive: true, HierarchyScratch);
            bool affectsTrackedRenderer = false;
            for (int i = 0; i < HierarchyScratch.Count; i++)
            {
                if (RendererSet.Contains(HierarchyScratch[i]))
                {
                    affectsTrackedRenderer = true;
                    break;
                }
            }

            HierarchyScratch.Clear();
            return affectsTrackedRenderer;
        }

        internal static void NotifyBoundaryObjectChangeForTests(UnityEngine.Object changedObject)
        {
            if (AffectsTrackedRendererState(changedObject))
            {
                MarkBoundaryStateDirty();
            }
        }

        private static void AddHierarchy(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            HierarchyScratch.Clear();
            root.GetComponentsInChildren<Renderer>(includeInactive: true, HierarchyScratch);
            bool changed = false;
            for (int i = 0; i < HierarchyScratch.Count; i++)
            {
                Renderer renderer = HierarchyScratch[i];
                changed |= ShouldTrack(renderer) && RendererSet.Add(renderer);
            }

            HierarchyScratch.Clear();
            if (changed)
            {
                AcceptIncrementalTopologyChange();
                s_SnapshotDirty = true;
            }
            MarkBoundaryStateDirty();
        }

        private static void RefreshHierarchy(GameObject root)
        {
            if (root == null)
            {
                PruneDestroyed();
                return;
            }

            Transform rootTransform = root.transform;
            HierarchySet.Clear();
            HierarchyScratch.Clear();
            root.GetComponentsInChildren<Renderer>(includeInactive: true, HierarchyScratch);
            for (int i = 0; i < HierarchyScratch.Count; i++)
            {
                Renderer renderer = HierarchyScratch[i];
                if (ShouldTrack(renderer))
                {
                    HierarchySet.Add(renderer);
                }
            }

            RemovalScratch.Clear();
            foreach (Renderer renderer in RendererSet)
            {
                if (renderer == null || renderer.transform == rootTransform ||
                    renderer.transform.IsChildOf(rootTransform))
                {
                    if (renderer == null || !HierarchySet.Contains(renderer))
                    {
                        RemovalScratch.Add(renderer);
                    }
                }
            }

            bool changed = RemovalScratch.Count > 0;
            for (int i = 0; i < RemovalScratch.Count; i++)
            {
                RendererSet.Remove(RemovalScratch[i]);
            }

            foreach (Renderer renderer in HierarchySet)
            {
                changed |= RendererSet.Add(renderer);
            }

            HierarchySet.Clear();
            HierarchyScratch.Clear();
            RemovalScratch.Clear();
            if (changed)
            {
                AcceptIncrementalTopologyChange();
                s_SnapshotDirty = true;
            }
            MarkBoundaryStateDirty();
        }

        private static bool ShouldTrack(Renderer renderer)
        {
            if (renderer == null || EditorUtility.IsPersistent(renderer))
            {
                return false;
            }

            GameObject gameObject = renderer.gameObject;
            Scene scene = gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded ||
                EditorSceneManager.IsPreviewSceneObject(gameObject))
            {
                return false;
            }

            const HideFlags excludedFlags = HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave;
            return (renderer.hideFlags & excludedFlags) == 0 &&
                   (gameObject.hideFlags & excludedFlags) == 0;
        }

        private static void PruneDestroyed()
        {
            HierarchyScratch.Clear();
            foreach (Renderer renderer in RendererSet)
            {
                if (renderer == null)
                {
                    HierarchyScratch.Add(renderer);
                }
            }

            if (HierarchyScratch.Count == 0)
            {
                return;
            }

            for (int i = 0; i < HierarchyScratch.Count; i++)
            {
                RendererSet.Remove(HierarchyScratch[i]);
            }

            HierarchyScratch.Clear();
            AcceptIncrementalTopologyChange();
            s_SnapshotDirty = true;
            MarkBoundaryStateDirty();
        }

        /// <summary>
        /// RendererSetへ適用済みの差分だけを中央世代へ公開します。これにより別キャッシュは
        /// staleを検出でき、このRegistry自身は全Scene再走査へ戻らず配列だけを作り直せます。
        /// </summary>
        private static void AcceptIncrementalTopologyChange()
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.HierarchyMembershipChanged);
            s_SnapshotStamp = OmniRenderCacheCoherency.Capture();
            s_HasSnapshotStamp = true;
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            MarkDirty();
        }

        private static void OnSceneClosed(Scene scene)
        {
            MarkDirty();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            MarkDirty();
        }

        private static void ClearSnapshot()
        {
            RendererSet.Clear();
            HierarchySet.Clear();
            HierarchyScratch.Clear();
            RemovalScratch.Clear();
            UnityBoundaryCandidateScratch.Clear();
            RadialBoundaryCandidateScratch.Clear();
            s_Renderers = Empty;
            s_UnityBoundaryCandidates = Empty;
            s_RadialBoundaryCandidates = Empty;
            s_HasSnapshot = false;
            s_RequiresFullRebuild = true;
            s_SnapshotDirty = true;
            s_CachedBoundaryStateRevision = 0;
            s_CachedBoundarySnapshotRevision = -1;
            s_HasSnapshotStamp = false;
            s_HasBoundaryCandidateStamp = false;
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology |
                OmniRenderCacheDomain.RendererState,
                OmniRenderCacheChangeReason.CacheReset);
            MarkBoundaryStateDirty();
        }

        private static void EnsureSnapshot()
        {
            if (s_HasSnapshot &&
                (!s_HasSnapshotStamp ||
                 !OmniRenderCacheCoherency.IsCurrent(
                     s_SnapshotStamp, SnapshotDependencies)))
            {
                // このRegistry以外から発行されたScene世代を取りこぼした場合だけfail-openで
                // 一度全再構築します。増分変更はAcceptIncrementalTopologyChangeで受理済みです。
                s_RequiresFullRebuild = true;
                s_SnapshotDirty = true;
            }

            if (!s_HasSnapshot || s_RequiresFullRebuild)
            {
                // Scene境界や特定不能な通知だけは、Unity Sceneから一度だけ再取得します。
                // 非アクティブRendererも所属へ含め、描画時の状態判定は呼び出し側へ委ねます。
                RendererSet.Clear();
                Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Include);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (ShouldTrack(renderer))
                    {
                        RendererSet.Add(renderer);
                    }
                }

                FullRebuildCount++;
                s_RequiresFullRebuild = false;
                s_SnapshotDirty = true;
            }

            if (!s_SnapshotDirty)
            {
                return;
            }

            PruneDestroyed();
            s_Renderers = new Renderer[RendererSet.Count];
            RendererSet.CopyTo(s_Renderers);
            s_HasSnapshot = true;
            s_SnapshotDirty = false;
            SnapshotRevision++;
            s_SnapshotStamp = OmniRenderCacheCoherency.Capture();
            s_HasSnapshotStamp = true;
        }

        /// <summary>membership/state revisionごとに、mode別の小さな境界候補を一度だけ構築します。</summary>
        private static void EnsureBoundaryCandidates()
        {
            EnsureSnapshot();
            if (s_CachedBoundarySnapshotRevision == SnapshotRevision &&
                s_CachedBoundaryStateRevision == s_BoundaryStateRevision &&
                s_HasBoundaryCandidateStamp &&
                OmniRenderCacheCoherency.IsCurrent(
                    s_BoundaryCandidateStamp,
                    BoundaryCandidateDependencies))
            {
                return;
            }

            int sourceSnapshotRevision = SnapshotRevision;
            int sourceStateRevision = s_BoundaryStateRevision;
            bool foundDestroyedReference = false;
            UnityBoundaryCandidateScratch.Clear();
            RadialBoundaryCandidateScratch.Clear();
            for (int i = 0; i < s_Renderers.Length; i++)
            {
                Renderer renderer = s_Renderers[i];
                BoundaryCandidateEvaluationCount++;
                if (renderer == null)
                {
                    // 破棄通知の遅延は現在フレームでは可視側へ倒し、次の参照だけを再構築します。
                    foundDestroyedReference = true;
                    continue;
                }

                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    !OmniEditorSpatialBoundary.TryEvaluateBoundaryCandidates(
                        renderer, out bool unityCandidate, out bool radialCandidate))
                {
                    continue;
                }

                // 過去フレームの境界hideが焼き付いた場合、modeに関係なくcallbackへ渡して
                // Bounds所有側の復旧判定を行えるようにします。外部所有のforceRenderingOffは
                // callback側が従来どおり変更しません。
                bool forceOffRecoveryCandidate = renderer.forceRenderingOff;
                if (unityCandidate || forceOffRecoveryCandidate)
                {
                    UnityBoundaryCandidateScratch.Add(renderer);
                }

                if (radialCandidate || forceOffRecoveryCandidate)
                {
                    RadialBoundaryCandidateScratch.Add(renderer);
                }
            }

            s_UnityBoundaryCandidates = UnityBoundaryCandidateScratch.Count == 0
                ? Empty
                : UnityBoundaryCandidateScratch.ToArray();
            s_RadialBoundaryCandidates = RadialBoundaryCandidateScratch.Count == 0
                ? Empty
                : RadialBoundaryCandidateScratch.ToArray();
            UnityBoundaryCandidateScratch.Clear();
            RadialBoundaryCandidateScratch.Clear();
            s_CachedBoundarySnapshotRevision = sourceSnapshotRevision;
            s_CachedBoundaryStateRevision = sourceStateRevision;
            s_BoundaryCandidateStamp = OmniRenderCacheCoherency.Capture();
            s_HasBoundaryCandidateStamp = true;
            BoundaryCandidateBuildCount++;

            if (foundDestroyedReference)
            {
                // 現在の候補はnullを除外済みなので安全に返せます。次回だけmembershipを再取得します。
                MarkDirty();
            }
        }


    }

    /// <summary>
    /// <see cref="OmniSceneRendererRegistry"/>が返すRenderer配列を、配列公開なしで読む値です。
    /// </summary>
    internal readonly struct OmniSceneRendererSnapshot
    {
        private readonly Renderer[] m_Renderers;

        internal OmniSceneRendererSnapshot(Renderer[] renderers)
        {
            m_Renderers = renderers ?? Array.Empty<Renderer>();
        }

        /// <summary>スナップショットに含まれるRenderer数です。</summary>
        internal int Count => m_Renderers.Length;

        /// <summary>指定位置のRendererを返します。</summary>
        internal Renderer this[int index] => m_Renderers[index];

        /// <summary>GCを発生させないforeach用の列挙子を返します。</summary>
        internal Enumerator GetEnumerator()
        {
            return new Enumerator(m_Renderers);
        }

        /// <summary>配列をboxingせずに走査するforeach用列挙子です。</summary>
        internal struct Enumerator
        {
            private readonly Renderer[] m_Renderers;
            private int m_Index;

            internal Enumerator(Renderer[] renderers)
            {
                m_Renderers = renderers;
                m_Index = -1;
            }

            internal Renderer Current => m_Renderers[m_Index];

            internal bool MoveNext()
            {
                int next = m_Index + 1;
                if (next >= m_Renderers.Length)
                {
                    return false;
                }

                m_Index = next;
                return true;
            }
        }
    }

    /// <summary>
    /// <see cref="OmniSceneRendererRegistry.Enumerate"/>専用のGCを発生させないforeach値です。
    /// </summary>
    internal readonly struct OmniSceneRendererEnumerable
    {
        private readonly OmniSceneRendererSnapshot m_Snapshot;

        internal OmniSceneRendererEnumerable(OmniSceneRendererSnapshot snapshot)
        {
            m_Snapshot = snapshot;
        }

        /// <summary>Rendererスナップショットの値型列挙子を返します。</summary>
        internal OmniSceneRendererSnapshot.Enumerator GetEnumerator()
        {
            return m_Snapshot.GetEnumerator();
        }
    }
}
