using System;
using System.Collections.Generic;
using Omni.Bake;
using Omni.Core;
using Omni.Diagnostics;
using UnityEngine;

namespace Omni
{
    /// <summary>ベイク済みBVHを使った通常MeshRendererカリングの実行結果です。</summary>
    internal enum RadialIndexedCullingResult : byte
    {
        /// <summary>適用条件を満たさず、従来のfail-open経路を使います。</summary>
        NotApplicable,

        /// <summary>検証済みBVHから候補を適用しました。</summary>
        Indexed,

        /// <summary>陳腐化を検出し、全静的候補を可視側へ倒しました。</summary>
        FailOpen,
    }

    /// <summary>
    /// schema v2 Bake BVHをordinary MeshRendererへ接続する非保存Runtime registryです。
    /// Garden/GalaxyのScene ViewとGame Viewで使い、Scene/Prefabへ状態を保存しません。
    /// </summary>
    internal static class RadialIndexedRendererCulling
    {
        private sealed class BindingState
        {
            internal RadialBakeSpatialQueryContext Context;
            internal readonly List<Renderer> IndexedRenderers = new();

            internal BindingState(in RadialBakeSpatialQueryContext context)
            {
                this.Context = context;
            }
        }

        private sealed class ViewState
        {
            internal Camera Camera;
            internal readonly Plane[] FrustumPlanes = new Plane[6];
            internal readonly List<int> CandidateEntryIndices = new();
            internal readonly HashSet<Renderer> ActiveRendererSet = new();

            internal void EnsureCapacity(int candidateCapacity, int activeCapacity)
            {
                if (this.CandidateEntryIndices.Capacity < candidateCapacity)
                {
                    this.CandidateEntryIndices.Capacity = candidateCapacity;
                }

                this.ActiveRendererSet.EnsureCapacity(activeCapacity);
            }

            internal void Begin(Camera camera)
            {
                this.Camera = camera;
                this.CandidateEntryIndices.Clear();
                this.ActiveRendererSet.Clear();
            }

            internal bool IsDestroyed
            {
                get
                {
                    return !ReferenceEquals(this.Camera, null) && this.Camera == null;
                }
            }
        }

        private static readonly List<BindingState> s_Bindings = new();
        private static readonly HashSet<Renderer> s_IndexedStaticRenderers = new();
        private static readonly HashSet<Renderer> s_FastRebuildSet = new();
        private static readonly HashSet<RadialBakeBinding> s_StaleBindings = new();
        private static readonly HashSet<Renderer> s_IndexedFailOpenRenderers = new();
        private static readonly Dictionary<ulong, ViewState> s_Views = new();
        private static readonly List<ulong> s_ViewKeyScratch = new();
#if UNITY_EDITOR
        private static readonly List<Renderer> s_EditorRendererScratch = new();
#endif

        private static RadialBakeBinding[] s_BindingOverrideForTests;
        private static int s_MaxCandidateCapacity;
        private static int s_MaxActiveCapacity;
        private static int s_LastCandidateCount;
        private static int s_LastFailOpenCount;

        static RadialIndexedRendererCulling()
        {
#if UNITY_EDITOR
            UnityEditor.Undo.undoRedoPerformed -= InvalidateAllEditorContent;
            UnityEditor.Undo.undoRedoPerformed += InvalidateAllEditorContent;
            UnityEditor.EditorApplication.projectChanged -= InvalidateAllEditorContent;
            UnityEditor.EditorApplication.projectChanged += InvalidateAllEditorContent;
            UnityEditor.ObjectChangeEvents.changesPublished -= OnObjectChangesPublished;
            UnityEditor.ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
#endif
        }

        /// <summary>現在BVHへ接続済みのordinary static Renderer数です。</summary>
        internal static int IndexedRendererCount => s_IndexedStaticRenderers.Count;

        /// <summary>直近Cameraで保守Boundsを適用した候補数です。</summary>
        internal static int LastCandidateCount => s_LastCandidateCount;

        /// <summary>直近Cameraで陳腐化または演算失敗へ倒したBinding/Renderer数です。</summary>
        internal static int LastFailOpenCount => s_LastFailOpenCount;

        /// <summary>指定Rendererが検証済みBVHのstatic fast対象ならtrueです。</summary>
        internal static bool IsIndexedStatic(Renderer renderer)
        {
            return renderer != null && s_IndexedStaticRenderers.Contains(renderer);
        }

        /// <summary>Bakerが対応表を原子的に再コミットしたBindingだけをstaleから復帰させます。</summary>
        internal static void NotifyBakeCommitted(RadialBakeBinding binding)
        {
            if (binding != null)
            {
                s_StaleBindings.Remove(binding);
            }
        }

        /// <summary>Reconcileがindexed対象をAuthoring Boundsへ戻したことを追跡集合へ反映します。</summary>
        internal static void NotifySharedBoundsRestored(Renderer renderer)
        {
            if (!ReferenceEquals(renderer, null))
            {
                s_IndexedFailOpenRenderers.Remove(renderer);
            }
        }

        /// <summary>
        /// dirty target refreshでBinding/BVH/Renderer対応を完全検証し直します。
        /// fingerprintとBVH構造の重い検査はこのcold pathに限定されます。
        /// </summary>
        /// <param name="fastTargets">同じrefreshで構造適格と判定済みのordinary Renderer列です。</param>
        internal static void Rebuild(IReadOnlyList<Renderer> fastTargets)
        {
            PruneDestroyedViews();
            s_Bindings.Clear();
            s_IndexedStaticRenderers.Clear();
            s_FastRebuildSet.Clear();
            s_MaxCandidateCapacity = 0;
            s_MaxActiveCapacity = 0;

            if (fastTargets != null)
            {
                for (int index = 0; index < fastTargets.Count; index++)
                {
                    Renderer renderer = fastTargets[index];
                    if (renderer != null)
                    {
                        s_FastRebuildSet.Add(renderer);
                    }
                }
            }

            RadialBakeBinding[] bindings = s_BindingOverrideForTests ??
                UnityEngine.Object.FindObjectsByType<RadialBakeBinding>();
            Array.Sort(bindings, BindingInstanceIdComparer.Instance);
            for (int bindingIndex = 0; bindingIndex < bindings.Length; bindingIndex++)
            {
                RadialBakeBinding binding = bindings[bindingIndex];
                if (!RadialBakeSpatialQuery.TryCreateValidatedContext(
                        binding, out RadialBakeSpatialQueryContext context))
                {
                    continue;
                }

                var state = new BindingState(in context);
                Omni.Rendering.Radial.BakeEntry[] entries = context.Data.Entries;
                int staticEntryCount = 0;
                for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
                {
                    if (!entries[entryIndex].IsStatic)
                    {
                        continue;
                    }

                    staticEntryCount++;
                    if (!entries[entryIndex].TryGetBounds(out Omni.Logical.Aabb bakedBounds))
                    {
                        continue;
                    }

                    Renderer renderer = binding.GetRenderer(entryIndex);
                    if (!s_FastRebuildSet.Contains(renderer) ||
                        !TryGetUnmodifiedMeshBounds(renderer, out Bounds meshBounds))
                    {
                        // custom Renderer.localBoundsはBakerのmesh.bounds正本と一致しない。
                        // 短期経路ではindexedから除外し、既存shared fail-openへ残す。
                        continue;
                    }

                    if (!renderer.gameObject.isStatic)
                    {
                        s_StaleBindings.Add(binding);
                        continue;
                    }

                    if (!Omni.Logical.RenderPose.TryResolve(
                            renderer.transform, out Omni.Logical.RenderPose livePose) ||
                        !livePose.TryGetWorldAabb(meshBounds, out Omni.Logical.Aabb liveBounds) ||
                        !liveBounds.Equals(bakedBounds))
                    {
                        // fingerprintはlive Transform/Meshの変更を含まないため、ロード時点の
                        // 陳腐化もここで検出し、Binding全体をfail-openへ倒す。
                        s_StaleBindings.Add(binding);
                    }

                    if (s_IndexedStaticRenderers.Add(renderer))
                    {
                        state.IndexedRenderers.Add(renderer);
                    }
                }

                s_MaxCandidateCapacity = Mathf.Max(
                    s_MaxCandidateCapacity, staticEntryCount);

                if (state.IndexedRenderers.Count <= 0)
                {
                    continue;
                }

                s_Bindings.Add(state);
                s_MaxActiveCapacity += state.IndexedRenderers.Count;
            }

            foreach (ViewState view in s_Views.Values)
            {
                view.EnsureCapacity(s_MaxCandidateCapacity, s_MaxActiveCapacity);
            }

            s_FastRebuildSet.Clear();
        }

        /// <summary>Preview Scene fixtureだけを使って本番と同じ完全検証を行うテスト接合点です。</summary>
        internal static void RebuildForTests(
            IReadOnlyList<Renderer> fastTargets,
            params RadialBakeBinding[] bindings)
        {
            s_BindingOverrideForTests = bindings ?? Array.Empty<RadialBakeBinding>();
            try
            {
                Rebuild(fastTargets);
            }
            finally
            {
                s_BindingOverrideForTests = null;
            }
        }

        /// <summary>
        /// 自己中心透視Cameraのside-plane候補だけへ保守Boundsを適用します。
        /// near/farは非線形写像なのでBVH除外に使わず、GPU clipへ委ねます。
        /// </summary>
        internal static RadialIndexedCullingResult ApplyForCamera(
            Camera camera,
            in Omni.Logical.Position3 logicalWarpCenter,
            in Omni.Logical.Position3 logicalEye,
            Vector3 physicalCameraCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            ulong cameraRevision)
        {
            s_LastCandidateCount = 0;
            s_LastFailOpenCount = 0;
            if (camera == null || camera.orthographic ||
                !logicalEye.Equals(logicalWarpCenter) ||
                s_Bindings.Count == 0 || s_IndexedStaticRenderers.Count == 0)
            {
                return RadialIndexedCullingResult.NotApplicable;
            }

            ulong cameraId = EntityId.ToULong(camera.GetEntityId());
            if (!s_Views.TryGetValue(cameraId, out ViewState view))
            {
                view = new ViewState();
                view.EnsureCapacity(s_MaxCandidateCapacity, s_MaxActiveCapacity);
                s_Views.Add(cameraId, view);
            }
            view.Begin(camera);

            if (!RadialSidePlaneEvaluator.TryCreate(
                    camera, in logicalEye, view.FrustumPlanes,
                    out RadialSidePlaneEvaluator evaluator))
            {
                evaluator = RadialSidePlaneEvaluator.FailOpen(in logicalEye);
                s_LastFailOpenCount++;
            }

            RadialIndexedCullingResult aggregate = RadialIndexedCullingResult.Indexed;
            for (int bindingIndex = 0; bindingIndex < s_Bindings.Count; bindingIndex++)
            {
                BindingState state = s_Bindings[bindingIndex];
                if (s_StaleBindings.Contains(state.Context.Binding))
                {
                    ApplyBindingFailOpen(state, view);
                    aggregate = RadialIndexedCullingResult.FailOpen;
                    s_LastFailOpenCount++;
                    continue;
                }

                RadialBakeSpatialQueryResult queryResult;
                using (OmniPerformanceMarkers.RadialCulling.Auto())
                {
                    queryResult = RadialBakeSpatialQuery.CollectStaticCandidateEntryIndices(
                        in state.Context,
                        ref evaluator,
                        view.CandidateEntryIndices);
                }
                if (queryResult == RadialBakeSpatialQueryResult.FailOpen)
                {
                    // stale contextの旧LogicalBoundsは現Rendererを包む保証がない。
                    // Entryを参照せず、Bindingに属するindexed集合を有限shared Boundsへ倒す。
                    ApplyBindingFailOpen(state, view);
                    aggregate = RadialIndexedCullingResult.FailOpen;
                    s_LastFailOpenCount++;
                    continue;
                }

                RadialBakeBinding binding = state.Context.Binding;
                Omni.Rendering.Radial.BakeData data = state.Context.Data;
                Omni.Rendering.Radial.BakeEntry[] entries = data != null
                    ? data.Entries
                    : Array.Empty<Omni.Rendering.Radial.BakeEntry>();
                for (int candidateIndex = 0;
                     candidateIndex < view.CandidateEntryIndices.Count;
                     candidateIndex++)
                {
                    int entryIndex = view.CandidateEntryIndices[candidateIndex];
                    if (entryIndex < 0 || entryIndex >= entries.Length ||
                        !entries[entryIndex].IsStatic ||
                        !entries[entryIndex].TryGetBounds(out Omni.Logical.Aabb logicalBounds))
                    {
                        continue;
                    }

                    Renderer renderer = binding != null
                        ? binding.GetRenderer(entryIndex)
                        : null;
                    if (!IsIndexedStatic(renderer) ||
                        !view.ActiveRendererSet.Add(renderer))
                    {
                        continue;
                    }

                    // shared fail-openから回復する候補は、Authoring Boundsへ戻してから
                    // camera差分scopeへ移す。巨大Boundsを復元先として記録してはいけない。
                    RestoreIndexedSharedFailOpen(renderer);
                    bool boundsBuilt;
                    RadialCullingBoundsResult boundsResult;
                    using (OmniPerformanceMarkers.RadialBoundsBuild.Auto())
                    {
                        boundsBuilt = RadialCullingBoundsBuilder.TryBuild(
                            in logicalBounds,
                            in logicalWarpCenter,
                            in logicalEye,
                            physicalCameraCenter,
                            in settings,
                            includeUnwarpedCullingVolume,
                            cameraRevision,
                            EntityId.ToULong(renderer.GetEntityId()),
                            out boundsResult);
                    }

                    bool applied = false;
                    if (boundsBuilt && boundsResult.IsVisibleCandidate)
                    {
                        using (OmniPerformanceMarkers.RadialBoundsApply.Auto())
                        {
                            applied = RadialRendererBoundsRegistry.TryApply(
                                renderer, in boundsResult.WorldBounds);
                        }
                    }

                    if (applied)
                    {
                        s_LastCandidateCount++;
                        continue;
                    }

                    // TryBuild=falseが返す8mの診断Boundsは、near>8mでfalse-negativeに
                    // なり得るため使用しない。構造適格時に証明済みの巨大有限shared Boundsへ倒す。
                    aggregate = RadialIndexedCullingResult.FailOpen;
                    s_LastFailOpenCount++;
                    view.ActiveRendererSet.Remove(renderer);
                    ApplyRendererSharedFailOpen(renderer);
                }
            }

            return aggregate;
        }

        /// <summary>
        /// 描画終了時はmanaged scratchだけを解放します。Boundsは次viewまで保持し、
        /// 次のBegin/EndScopeがmissingだけを差分復元します。
        /// </summary>
        internal static void EndCamera(Camera camera)
        {
            if (camera == null || !s_Views.TryGetValue(
                    EntityId.ToULong(camera.GetEntityId()), out ViewState view))
            {
                return;
            }

            view.CandidateEntryIndices.Clear();
            view.ActiveRendererSet.Clear();
        }

        /// <summary>旧active-view scratchを破棄します。Boundsの完全復元はRegistryが所有します。</summary>
        internal static void AbortActiveCamera()
        {
        }

        /// <summary>全一時Boundsと検証済みRuntime cacheを破棄します。</summary>
        internal static void ClearAll()
        {
            RadialRendererBoundsRegistry.RestoreActiveBounds();
            foreach (Renderer renderer in s_IndexedFailOpenRenderers)
            {
                if (renderer != null)
                {
                    RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
                }
            }
            s_Bindings.Clear();
            s_IndexedStaticRenderers.Clear();
            s_FastRebuildSet.Clear();
            s_StaleBindings.Clear();
            s_IndexedFailOpenRenderers.Clear();
            s_Views.Clear();
            s_ViewKeyScratch.Clear();
            s_BindingOverrideForTests = null;
            s_MaxCandidateCapacity = 0;
            s_MaxActiveCapacity = 0;
            s_LastCandidateCount = 0;
            s_LastFailOpenCount = 0;
        }

        private static void RestoreIndexedSharedFailOpen(Renderer renderer)
        {
            if (renderer == null || !s_IndexedFailOpenRenderers.Remove(renderer))
            {
                return;
            }

            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
        }

        private static void ApplyBindingFailOpen(
            BindingState state,
            ViewState view)
        {
            for (int index = 0; index < state.IndexedRenderers.Count; index++)
            {
                Renderer renderer = state.IndexedRenderers[index];
                if (renderer == null || !view.ActiveRendererSet.Add(renderer))
                {
                    continue;
                }

                ApplyRendererSharedFailOpen(renderer);

                s_LastCandidateCount++;
            }
        }

        private static void ApplyRendererSharedFailOpen(Renderer renderer)
        {
            bool applied;
            using (OmniPerformanceMarkers.RadialBoundsBuild.Auto())
            {
                applied = RadialGlobalRenderSystem.TryBuildCurrentSharedFailOpenWorldBounds(
                    out Bounds failOpenWorldBounds);
                if (applied)
                {
                    using (OmniPerformanceMarkers.RadialBoundsApply.Auto())
                    {
                        applied = RadialRendererBoundsRegistry.TryApplySharedFailOpen(
                            renderer, in failOpenWorldBounds);
                    }
                }
            }

            if (applied)
            {
                s_IndexedFailOpenRenderers.Add(renderer);
            }
        }

        private static bool TryGetUnmodifiedMeshBounds(
            Renderer renderer,
            out Bounds meshBounds)
        {
            meshBounds = default;
            if (renderer is not MeshRenderer meshRenderer ||
                !meshRenderer.TryGetComponent(out MeshFilter filter) ||
                filter.sharedMesh == null ||
                !RadialRendererBoundsRegistry.TryGetSharedFailOpenSourceLocalBounds(
                    renderer, out Bounds authoringBounds))
            {
                return false;
            }

            meshBounds = filter.sharedMesh.bounds;
            return authoringBounds.Equals(meshBounds);
        }

        private static void PruneDestroyedViews()
        {
            s_ViewKeyScratch.Clear();
            foreach (KeyValuePair<ulong, ViewState> pair in s_Views)
            {
                if (pair.Value == null || pair.Value.IsDestroyed)
                {
                    s_ViewKeyScratch.Add(pair.Key);
                }
            }

            for (int index = 0; index < s_ViewKeyScratch.Count; index++)
            {
                s_Views.Remove(s_ViewKeyScratch[index]);
            }

            s_ViewKeyScratch.Clear();
        }

        private sealed class BindingInstanceIdComparer : IComparer<RadialBakeBinding>
        {
            internal static readonly BindingInstanceIdComparer Instance = new();

            public int Compare(RadialBakeBinding left, RadialBakeBinding right)
            {
                ulong leftId = left != null
                    ? EntityId.ToULong(left.GetEntityId())
                    : 0UL;
                ulong rightId = right != null
                    ? EntityId.ToULong(right.GetEntityId())
                    : 0UL;
                return leftId.CompareTo(rightId);
            }
        }

#if UNITY_EDITOR
        private static void InvalidateAllEditorContent()
        {
            for (int index = 0; index < s_Bindings.Count; index++)
            {
                RadialBakeBinding binding = s_Bindings[index].Context.Binding;
                if (binding != null)
                {
                    s_StaleBindings.Add(binding);
                }
            }
        }

        private static void OnObjectChangesPublished(
            ref UnityEditor.ObjectChangeEventStream stream)
        {
            for (int eventIndex = 0; eventIndex < stream.length; eventIndex++)
            {
                switch (stream.GetEventType(eventIndex))
                {
                    case UnityEditor.ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(
                            eventIndex,
                            out UnityEditor.ChangeGameObjectOrComponentPropertiesEventArgs properties);
                        if (AffectsIndexedRenderer(properties.entityId))
                        {
                            InvalidateAllEditorContent();
                            return;
                        }
                        break;

                    case UnityEditor.ObjectChangeKind.ChangeGameObjectParent:
                        stream.GetChangeGameObjectParentEvent(
                            eventIndex,
                            out UnityEditor.ChangeGameObjectParentEventArgs parent);
                        if (AffectsIndexedRenderer(parent.entityId))
                        {
                            InvalidateAllEditorContent();
                            return;
                        }
                        break;

                    case UnityEditor.ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(
                            eventIndex,
                            out UnityEditor.ChangeGameObjectStructureEventArgs structure);
                        if (AffectsIndexedRenderer(structure.entityId))
                        {
                            InvalidateAllEditorContent();
                            return;
                        }
                        break;

                    case UnityEditor.ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                        stream.GetChangeGameObjectStructureHierarchyEvent(
                            eventIndex,
                            out UnityEditor.ChangeGameObjectStructureHierarchyEventArgs hierarchy);
                        if (AffectsIndexedRenderer(hierarchy.entityId))
                        {
                            InvalidateAllEditorContent();
                            return;
                        }
                        break;

                    case UnityEditor.ObjectChangeKind.UpdatePrefabInstances:
                    case UnityEditor.ObjectChangeKind.ChangeAssetObjectProperties:
                        InvalidateAllEditorContent();
                        return;
                }
            }
        }

        private static bool AffectsIndexedRenderer(EntityId entityId)
        {
            UnityEngine.Object changed = UnityEditor.EditorUtility.EntityIdToObject(entityId);
            if (changed is Renderer renderer)
            {
                return s_IndexedStaticRenderers.Contains(renderer);
            }

            if (changed is Mesh mesh)
            {
                foreach (Renderer indexed in s_IndexedStaticRenderers)
                {
                    if (indexed is MeshRenderer &&
                        indexed.TryGetComponent(out MeshFilter filter) &&
                        filter.sharedMesh == mesh)
                    {
                        return true;
                    }
                }

                return false;
            }

            GameObject root = changed switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null,
            };
            if (root == null)
            {
                return false;
            }

            s_EditorRendererScratch.Clear();
            root.GetComponentsInChildren(includeInactive: true, s_EditorRendererScratch);
            bool affects = false;
            for (int index = 0; index < s_EditorRendererScratch.Count; index++)
            {
                if (s_IndexedStaticRenderers.Contains(s_EditorRendererScratch[index]))
                {
                    affects = true;
                    break;
                }
            }

            s_EditorRendererScratch.Clear();
            return affects;
        }
#endif
    }

    /// <summary>
    /// 自己中心Radial写像で方向が不変であることを利用し、透視錐台の4 side planeだけを
    /// Logical AABBへ適用します。数値的にOutsideを証明できない場合は必ず可視側へ倒します。
    /// </summary>
    internal readonly struct RadialSidePlaneEvaluator : IRadialBakeSpatialRelationEvaluator
    {
        private const float FloatRoundingUnit = 1.192092896e-7f;
        private const float MinimumDotGuard = 1.0e-6f;

        private readonly Omni.Logical.Position3 m_Eye;
        private readonly Vector3 m_LeftNormal;
        private readonly Vector3 m_RightNormal;
        private readonly Vector3 m_BottomNormal;
        private readonly Vector3 m_TopNormal;
        private readonly bool m_IsValid;

        private RadialSidePlaneEvaluator(
            in Omni.Logical.Position3 logicalEye,
            Vector3 leftNormal,
            Vector3 rightNormal,
            Vector3 bottomNormal,
            Vector3 topNormal,
            bool isValid)
        {
            this.m_Eye = logicalEye;
            this.m_LeftNormal = leftNormal;
            this.m_RightNormal = rightNormal;
            this.m_BottomNormal = bottomNormal;
            this.m_TopNormal = topNormal;
            this.m_IsValid = isValid;
        }

        /// <summary>Camera投影から非割当のside-plane評価器を作ります。</summary>
        internal static bool TryCreate(
            Camera camera,
            in Omni.Logical.Position3 logicalEye,
            Plane[] frustumPlanes,
            out RadialSidePlaneEvaluator evaluator)
        {
            evaluator = default;
            if (camera == null || camera.orthographic ||
                frustumPlanes == null || frustumPlanes.Length < 6)
            {
                return false;
            }

            GeometryUtility.CalculateFrustumPlanes(camera, frustumPlanes);
            Vector3 left = frustumPlanes[0].normal;
            Vector3 right = frustumPlanes[1].normal;
            Vector3 bottom = frustumPlanes[2].normal;
            Vector3 top = frustumPlanes[3].normal;
            if (!TryNormalize(ref left) || !TryNormalize(ref right) ||
                !TryNormalize(ref bottom) || !TryNormalize(ref top))
            {
                return false;
            }

            evaluator = new RadialSidePlaneEvaluator(
                in logicalEye, left, right, bottom, top, true);
            return true;
        }

        /// <summary>投影解決不能時に全AABBをIndeterminateへ倒す評価器です。</summary>
        internal static RadialSidePlaneEvaluator FailOpen(
            in Omni.Logical.Position3 logicalEye)
        {
            return new RadialSidePlaneEvaluator(
                in logicalEye,
                Vector3.zero,
                Vector3.zero,
                Vector3.zero,
                Vector3.zero,
                false);
        }

        /// <inheritdoc />
        public RadialBakeSpatialRelation Evaluate(in Omni.Logical.Aabb bounds)
        {
            if (!this.m_IsValid ||
                !bounds.TryGetMinimum(out Omni.Logical.Position3 minimum) ||
                !bounds.TryGetMaximum(out Omni.Logical.Position3 maximum))
            {
                return RadialBakeSpatialRelation.Indeterminate;
            }

            bool indeterminate = false;
            if (EvaluatePlane(this.m_LeftNormal, in minimum, in maximum, ref indeterminate) ||
                EvaluatePlane(this.m_RightNormal, in minimum, in maximum, ref indeterminate) ||
                EvaluatePlane(this.m_BottomNormal, in minimum, in maximum, ref indeterminate) ||
                EvaluatePlane(this.m_TopNormal, in minimum, in maximum, ref indeterminate))
            {
                return RadialBakeSpatialRelation.Outside;
            }

            return indeterminate
                ? RadialBakeSpatialRelation.Indeterminate
                : RadialBakeSpatialRelation.Intersecting;
        }

        private bool EvaluatePlane(
            Vector3 normal,
            in Omni.Logical.Position3 minimum,
            in Omni.Logical.Position3 maximum,
            ref bool indeterminate)
        {
            Omni.Logical.Vector3 minimumValue = minimum.Value;
            Omni.Logical.Vector3 maximumValue = maximum.Value;
            var support = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                normal.x >= 0.0f ? maximumValue.X : minimumValue.X,
                normal.y >= 0.0f ? maximumValue.Y : minimumValue.Y,
                normal.z >= 0.0f ? maximumValue.Z : minimumValue.Z));
            if (!Omni.Logical.Position3.TryDifference(
                    support, this.m_Eye, out Omni.Logical.Vector3 relative) ||
                !Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(
                    in relative, out Vector3 mantissa, out float exponent) ||
                !float.IsFinite(exponent))
            {
                indeterminate = true;
                return false;
            }

            float dot = Vector3.Dot(normal, mantissa);
            float absoluteSum =
                Mathf.Abs(normal.x * mantissa.x) +
                Mathf.Abs(normal.y * mantissa.y) +
                Mathf.Abs(normal.z * mantissa.z);
            float guard = Mathf.Max(
                MinimumDotGuard,
                absoluteSum * FloatRoundingUnit * 32.0f);
            if (!float.IsFinite(dot) || !float.IsFinite(guard))
            {
                indeterminate = true;
                return false;
            }

            if (dot < -guard)
            {
                return true;
            }

            // guard内は計算自体には成功している。Outsideを証明できないだけなので
            // Intersectingとして葉まで精査し、subtree丸ごとの追加を避ける。
            return false;
        }

        private static bool TryNormalize(ref Vector3 value)
        {
            float lengthSquared = value.sqrMagnitude;
            if (!float.IsFinite(lengthSquared) || lengthSquared <= 1.0e-12f)
            {
                return false;
            }

            value /= Mathf.Sqrt(lengthSquared);
            return float.IsFinite(value.x) &&
                float.IsFinite(value.y) &&
                float.IsFinite(value.z);
        }
    }
}
