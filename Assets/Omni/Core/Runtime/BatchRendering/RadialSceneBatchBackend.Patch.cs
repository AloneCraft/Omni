using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Localization;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 稼働中Scene BRGのRenderer membershipだけを差分更新します。
    /// 通常フレームでは呼ばず、生成・破棄などの構造通知を受けた安全境界でだけ実行します。
    /// </summary>
    internal sealed unsafe partial class RadialSceneBatchBackend
    {
        /// <summary>
        /// 現在Sceneのmembershipをcold scanし、同じGPU page内なら既存slotを維持して
        /// 追加・削除だけを反映します。page容量超過は呼び出し元へRebuild要求として返します。
        /// </summary>
        internal RadialSceneBatchPatchResult TryPatchMembership(
            RadialBrgMaterialManifest manifest,
            out string reason)
        {
            using var profile = s_MembershipPatchMarker.Auto();
            reason = string.Empty;
            if (!IsActive || m_Disposed || manifest == null)
            {
                reason = OmniL10n.Tr("Scene BRG backend is not active or the Manifest is unavailable.");
                return RadialSceneBatchPatchResult.Failed;
            }

            RadialGlobalRenderSystem.RefreshTargets();
            var renderers = new List<MeshRenderer>(Math.Max(16, m_ResidentCount + 8));
            CollectSceneRenderers(renderers);
            RadialBatchRendererRegistry.AppendRegisteredRenderers(renderers);
            var instances = new List<InstanceBuildRecord>(renderers.Count);
            var references = new List<DrawReferenceBuildRecord>(
                Math.Max(renderers.Count * 2, m_DrawReferences.Count));
            var nextSlots = new HashSet<int>();
            var additions = new List<InstanceBuildRecord>();
            var removals = new List<RadialSceneResidentHandle>();
            var addedSlots = new List<int>();
            NativeArray<SceneBatchData> nextBatches = default;
            NativeArray<int> nextBatchInstanceIds = default;

            m_ResidentStateIndex.BeginRegistration();
            m_ResidentRegistrationActive = true;
            try
            {
                RadialSceneBatchInitializationResult buildResult =
                    TryBuildRecords(
                        renderers,
                        manifest,
                        instances,
                        references,
                        out reason,
                        preserveResidentPoses: true);
                if (buildResult == RadialSceneBatchInitializationResult.Failed)
                {
                    RollbackResidentRegistration();
                    return RadialSceneBatchPatchResult.Failed;
                }

                references.Sort(s_DrawReferenceComparison);
                for (int index = 0; index < instances.Count; index++)
                {
                    InstanceBuildRecord instance = instances[index];
                    int resident = instance.ResidentIndex;
                    nextSlots.Add(resident);
                    bool alreadyResident =
                        resident > 0 &&
                        resident < m_RendererByResident.Length &&
                        ReferenceEquals(
                            m_RendererByResident[resident],
                            instance.Renderer);
                    if (!alreadyResident)
                    {
                        additions.Add(instance);
                        addedSlots.Add(resident);
                    }
                }

                for (int resident = 1;
                     resident < m_RendererByResident.Length;
                     resident++)
                {
                    if (ReferenceEquals(m_RendererByResident[resident], null) ||
                        nextSlots.Contains(resident))
                    {
                        continue;
                    }

                    if (!m_ResidentStateIndex.TryGetHandleBySlot(
                            resident,
                            out RadialSceneResidentHandle handle))
                    {
                        m_ResidentStateIndex.RecordDependencyLookupMiss();
                        reason = OmniL10n.Tr(
                            "Resident slot {0} lost its current generation during Patch.",
                            resident);
                        RollbackResidentRegistration();
                        EnterFatalFault(reason, resident);
                        return RadialSceneBatchPatchResult.Failed;
                    }

                    removals.Add(handle);
                }

                int requiredGpuCapacity = m_ResidentStateIndex.RequiredGpuCapacity;
                if (requiredGpuCapacity >
                    m_Layout.InstanceCapacity)
                {
                    m_ResidentStateIndex.ReserveGpuCapacityForGrowth(m_Layout.InstanceCapacity);
                    RollbackResidentRegistration();
                    reason = OmniL10n.Tr(
                        "Resident page capacity {0} is insufficient for {1} slots.",
                        m_Layout.InstanceCapacity,
                        requiredGpuCapacity);
                    return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                }

                int changedResidentCount = additions.Count + removals.Count;
                if (changedResidentCount == 0)
                {
                    CommitResidentRegistration();
                    return RadialSceneBatchPatchResult.NoChanges;
                }

                if (!TryPrepareAddedResidentSH(additions, out reason))
                {
                    RollbackResidentRegistration();
                    return RadialSceneBatchPatchResult.Failed;
                }

                EnsureBatchResources(references);
                CreateBatchArrays(
                    references,
                    out nextBatches,
                    out nextBatchInstanceIds);

                for (int index = 0; index < removals.Count; index++)
                {
                    RemoveResident(removals[index]);
                }

                RemoveRendererOwnerships(removals);
                for (int index = 0; index < additions.Count; index++)
                {
                    InstanceBuildRecord addition = additions[index];
                    AddResident(in addition, m_AddedResidentSHScratch[index]);
                }

                CommitResidentRegistration();
                SwapBatchSnapshots(
                    references,
                    ref nextBatches,
                    ref nextBatchInstanceIds);
                m_ResidentCount = instances.Count;
                SortSlotsAscendingWithoutAllocation(addedSlots);
                if (addedSlots.Count > 0)
                {
                    bool fullUpload = UploadAddedResidents(addedSlots);
                    m_ResidentStateIndex.RecordGpuUpload(
                        addedSlots.Count,
                        fullUpload);
                }

                // 追加したLogical対象だけを各cameraへ同フレーム内に公開します。
                // 削除はbatch参照を外し、slot再利用時は新しい位置を送るため旧値を描画しません。
                if (!RefreshActiveCameraRelativeTransformData(addedSlots))
                {
                    throw new InvalidOperationException(
                        "Failed to refresh camera-relative BRG transform data after membership patch.");
                }

                m_ResidentStateIndex.RecordPatch(changedResidentCount);
                PruneUnusedBatchResources(references);
                return RadialSceneBatchPatchResult.Applied;
            }
            catch (Exception exception)
            {
                if (nextBatches.IsCreated)
                {
                    nextBatches.Dispose();
                }

                if (nextBatchInstanceIds.IsCreated)
                {
                    nextBatchInstanceIds.Dispose();
                }

                RollbackResidentRegistration();
                reason = exception.Message;
                EnterFatalFault(reason);
                return RadialSceneBatchPatchResult.Failed;
            }
        }

        /// <summary>
        /// 公開Registryまたはresident relayがRenderer IDまで特定した変更だけを反映します。
        /// 既存residentのUnityプロパティと全球Sceneは走査せず、追加分だけをBuildRecordsへ渡します。
        /// </summary>
        internal RadialSceneBatchPatchResult TryPatchKnownMembership(
            RadialBrgMaterialManifest manifest,
            IReadOnlyList<MeshRenderer> requestedAdditions,
            IReadOnlyList<ulong> requestedRemovalEntityIds,
            IReadOnlyList<MeshRenderer> requestedRebinds,
            out string reason)
        {
            using var profile = s_MembershipPatchMarker.Auto();
            reason = string.Empty;
            if (!IsActive || m_Disposed || manifest == null)
            {
                reason = OmniL10n.Tr(
                    "Scene BRG backend is not active or the Manifest is unavailable.");
                return RadialSceneBatchPatchResult.Failed;
            }

            HashSet<ulong> removalEntityIds = m_KnownPatchRemovalEntityIds;
            removalEntityIds.Clear();
            HashSet<int> removalSlots = m_KnownPatchRemovalSlots;
            removalSlots.Clear();
            List<RadialSceneResidentHandle> removals = m_KnownPatchRemovals;
            removals.Clear();
            if (requestedRemovalEntityIds != null)
            {
                for (int index = 0;
                     index < requestedRemovalEntityIds.Count;
                     index++)
                {
                    ulong entityId = requestedRemovalEntityIds[index];
                    if (entityId == 0UL ||
                        !removalEntityIds.Add(entityId) ||
                        !m_ResidentStateIndex.TryGetHandle(
                            entityId,
                            out RadialSceneResidentHandle handle))
                    {
                        continue;
                    }

                    if (handle.Slot <= 0 ||
                        handle.Slot >= m_RendererByResident.Length ||
                        ReferenceEquals(
                            m_RendererByResident[handle.Slot],
                            null))
                    {
                        reason = OmniL10n.Tr(
                            "Known removal {0} lost its resident slot {1}.",
                            entityId,
                            handle.Slot);
                        return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                    }

                    removalSlots.Add(handle.Slot);
                    removals.Add(handle);
                }
            }

            HashSet<ulong> additionEntityIds = m_KnownPatchAdditionEntityIds;
            additionEntityIds.Clear();
            List<MeshRenderer> additionCandidates =
                m_KnownPatchAdditionCandidates;
            additionCandidates.Clear();
            if (requestedAdditions != null)
            {
                for (int index = 0; index < requestedAdditions.Count; index++)
                {
                    MeshRenderer renderer = requestedAdditions[index];
                    if (renderer == null)
                    {
                        continue;
                    }

                    ulong entityId =
                        EntityId.ToULong(renderer.GetEntityId());
                    if (entityId == 0UL ||
                        !additionEntityIds.Add(entityId))
                    {
                        continue;
                    }

                    if (removalEntityIds.Contains(entityId))
                    {
                        reason = OmniL10n.Tr(
                            "Renderer {0} was requested for both addition and removal.",
                            renderer.name);
                        return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                    }

                    if (m_ResidentStateIndex.TryGetHandle(
                            entityId,
                            out RadialSceneResidentHandle existingHandle))
                    {
                        bool sameRenderer =
                            existingHandle.Slot > 0 &&
                            existingHandle.Slot < m_RendererByResident.Length &&
                            ReferenceEquals(
                                m_RendererByResident[existingHandle.Slot],
                                renderer);
                        if (!sameRenderer)
                        {
                            reason = OmniL10n.Tr(
                                "Renderer {0} collides with resident slot {1}.",
                                renderer.name,
                                existingHandle.Slot);
                            return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                        }

                        continue;
                    }

                    additionCandidates.Add(renderer);
                }
            }

            HashSet<ulong> rebindEntityIds = m_KnownPatchRebindEntityIds;
            rebindEntityIds.Clear();
            HashSet<int> rebindSlots = m_KnownPatchRebindSlots;
            rebindSlots.Clear();
            List<MeshRenderer> rebindCandidates =
                m_KnownPatchRebindCandidates;
            rebindCandidates.Clear();
            if (requestedRebinds != null)
            {
                for (int index = 0; index < requestedRebinds.Count; index++)
                {
                    MeshRenderer renderer = requestedRebinds[index];
                    if (renderer == null)
                    {
                        continue;
                    }

                    ulong entityId =
                        EntityId.ToULong(renderer.GetEntityId());
                    if (entityId == 0UL ||
                        !rebindEntityIds.Add(entityId) ||
                        additionEntityIds.Contains(entityId) ||
                        removalEntityIds.Contains(entityId))
                    {
                        continue;
                    }

                    if (!m_ResidentStateIndex.TryGetHandle(
                            entityId,
                            out RadialSceneResidentHandle handle) ||
                        handle.Slot <= 0 ||
                        handle.Slot >= m_RendererByResident.Length ||
                        !ReferenceEquals(
                            m_RendererByResident[handle.Slot],
                            renderer))
                    {
                        reason = OmniL10n.Tr(
                            "Renderer {0} lost its resident while rebinding Mesh.",
                            renderer.name);
                        return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                    }

                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    Mesh mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh == null)
                    {
                        reason = OmniL10n.Tr(
                            "Renderer {0} has no drawable Mesh while rebinding.",
                            renderer.name);
                        return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                    }

                    if (ReferenceEquals(m_MeshByResident[handle.Slot], mesh))
                    {
                        continue;
                    }

                    rebindSlots.Add(handle.Slot);
                    rebindCandidates.Add(renderer);
                }
            }

            if (additionCandidates.Count == 0 &&
                removals.Count == 0 &&
                rebindCandidates.Count == 0)
            {
                return RadialSceneBatchPatchResult.NoChanges;
            }

            List<InstanceBuildRecord> instances = m_KnownPatchInstances;
            instances.Clear();
            List<InstanceBuildRecord> rebindInstances =
                m_KnownPatchRebindInstances;
            rebindInstances.Clear();
            List<DrawReferenceBuildRecord> references =
                m_KnownPatchReferences;
            references.Clear();
            List<int> addedSlots = m_KnownPatchAddedSlots;
            addedSlots.Clear();
            NativeArray<SceneBatchData> nextBatches = default;
            NativeArray<int> nextBatchInstanceIds = default;

            m_ResidentStateIndex.BeginRegistration();
            m_ResidentRegistrationActive = true;
            try
            {
                // BeginRegistrationのcommitは「見なかった既存entity」を削除するため、
                // 削除対象以外のHandleだけを正本slotのまま保持します。ここでは材質、
                // Mesh、BatchKeyなどのUnityプロパティは読み直しません。
                using (s_PatchRetainMarker.Auto())
                {
                    for (int resident = 1;
                         resident < m_RendererByResident.Length;
                         resident++)
                    {
                        MeshRenderer renderer = m_RendererByResident[resident];
                        if (ReferenceEquals(renderer, null) ||
                            removalSlots.Contains(resident))
                        {
                            continue;
                        }

                        if (renderer == null)
                        {
                            reason = OmniL10n.Tr(
                                "Resident slot {0} was destroyed without a known removal.",
                                resident);
                            RollbackResidentRegistration();
                            return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                        }

                        RadialSceneResidentHandle retained =
                            m_ResidentStateIndex.Acquire(
                                EntityId.ToULong(renderer.GetEntityId()));
                        if (retained.Slot != resident)
                        {
                            reason = OmniL10n.Tr(
                                "Resident slot {0} changed to {1} while retaining membership.",
                                resident,
                                retained.Slot);
                            RollbackResidentRegistration();
                            return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                        }
                    }
                }

                // 足す分の登録(BuildRecords)は重い(木が数千本なら 1 回数百 ms)。容量が足りないことが登録の前に分かるなら、
                // 登録をしてから取り消すのではなく、ここで全体の作り直しへ切り替える(登録の後の確認は、下限で見落とした場合のために残す)。
                int minimumGpuCapacity = m_ResidentStateIndex.MinimumGpuCapacityAfterAdding(
                    additionCandidates.Count,
                    removals.Count);
                if (minimumGpuCapacity > m_Layout.InstanceCapacity)
                {
                    m_ResidentStateIndex.ReserveGpuCapacityForGrowth(m_Layout.InstanceCapacity);
                    RollbackResidentRegistration();
                    reason = OmniL10n.Tr(
                        "Resident page capacity {0} is insufficient for {1} slots.",
                        m_Layout.InstanceCapacity,
                        minimumGpuCapacity);
                    return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                }

                using (s_PatchReferencesMarker.Auto())
                {
                    for (int index = 0; index < m_DrawReferences.Count; index++)
                    {
                        DrawReferenceBuildRecord reference =
                            m_DrawReferences[index];
                        if (!removalSlots.Contains(reference.ResidentIndex) &&
                            !rebindSlots.Contains(reference.ResidentIndex))
                        {
                            references.Add(reference);
                        }
                    }
                }

                RadialSceneBatchInitializationResult rebindResult =
                    TryBuildRecords(
                        rebindCandidates,
                        manifest,
                        rebindInstances,
                        references,
                        out reason,
                        preserveResidentPoses: true);
                if (rebindResult == RadialSceneBatchInitializationResult.Failed ||
                    rebindInstances.Count != rebindCandidates.Count)
                {
                    RollbackResidentRegistration();
                    return rebindResult == RadialSceneBatchInitializationResult.Failed
                        ? RadialSceneBatchPatchResult.Failed
                        : RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                }

                RadialSceneBatchInitializationResult buildResult =
                    TryBuildRecords(
                        additionCandidates,
                        manifest,
                        instances,
                        references,
                        out reason,
                        preserveResidentPoses: false,
                        replacementHandles: removals);
                if (buildResult == RadialSceneBatchInitializationResult.Failed)
                {
                    RollbackResidentRegistration();
                    return RadialSceneBatchPatchResult.Failed;
                }

                for (int index = 0; index < instances.Count; index++)
                {
                    addedSlots.Add(instances[index].ResidentIndex);
                }

                int requiredGpuCapacity = m_ResidentStateIndex.RequiredGpuCapacity;
                if (requiredGpuCapacity >
                    m_Layout.InstanceCapacity)
                {
                    m_ResidentStateIndex.ReserveGpuCapacityForGrowth(m_Layout.InstanceCapacity);
                    RollbackResidentRegistration();
                    reason = OmniL10n.Tr(
                        "Resident page capacity {0} is insufficient for {1} slots.",
                        m_Layout.InstanceCapacity,
                        requiredGpuCapacity);
                    return RadialSceneBatchPatchResult.RequiresLayoutRebuild;
                }

                int changedResidentCount =
                    instances.Count + removals.Count + rebindInstances.Count;
                if (changedResidentCount == 0)
                {
                    CommitResidentRegistration();
                    return RadialSceneBatchPatchResult.NoChanges;
                }

                if (!TryPrepareAddedResidentSH(instances, out reason))
                {
                    RollbackResidentRegistration();
                    return RadialSceneBatchPatchResult.Failed;
                }

                using (s_PatchBatchesMarker.Auto())
                {
                    references.Sort(
                        s_DrawReferenceComparison);
                    EnsureBatchResources(references);
                    CreateBatchArrays(
                        references,
                        out nextBatches,
                        out nextBatchInstanceIds);
                }

                using (s_PatchApplyMarker.Auto())
                {
                    for (int index = 0; index < removals.Count; index++)
                    {
                        RemoveResident(removals[index]);
                    }

                    RemoveRendererOwnerships(removals);
                    for (int index = 0; index < instances.Count; index++)
                    {
                        InstanceBuildRecord addition = instances[index];
                        AddResident(in addition, m_AddedResidentSHScratch[index]);
                    }

                    for (int index = 0; index < rebindInstances.Count; index++)
                    {
                        InstanceBuildRecord rebind = rebindInstances[index];
                        RebindResidentMesh(in rebind);
                    }
                }

                using (s_PatchCommitMarker.Auto())
                {
                    CommitResidentRegistration();
                    SwapBatchSnapshots(
                        references,
                        ref nextBatches,
                        ref nextBatchInstanceIds);
                }
                m_ResidentCount = m_ResidentStateIndex.LiveCount;
                SortSlotsAscendingWithoutAllocation(addedSlots);
                using (s_PatchUploadMarker.Auto())
                {
                    if (addedSlots.Count > 0)
                    {
                        bool fullUpload = UploadAddedResidents(addedSlots);
                        m_ResidentStateIndex.RecordGpuUpload(
                            addedSlots.Count,
                            fullUpload);
                    }
                }

                using (s_PatchRefreshMarker.Auto())
                {
                    if (!RefreshActiveCameraRelativeTransformData(addedSlots))
                    {
                        throw new InvalidOperationException(
                            "Failed to refresh camera-relative BRG transform data " +
                            "after known membership patch.");
                    }
                }

                m_ResidentStateIndex.RecordPatch(changedResidentCount);
                m_ResidentStateIndex.RecordRebind(rebindInstances.Count);
                using (s_PatchPruneMarker.Auto())
                {
                    PruneUnusedBatchResources(references);
                }
                return RadialSceneBatchPatchResult.Applied;
            }
            catch (Exception exception)
            {
                if (nextBatches.IsCreated)
                {
                    nextBatches.Dispose();
                }

                if (nextBatchInstanceIds.IsCreated)
                {
                    nextBatchInstanceIds.Dispose();
                }

                RollbackResidentRegistration();
                reason = exception.Message;
                EnterFatalFault(reason);
                return RadialSceneBatchPatchResult.Failed;
            }
        }

        /// <summary>
        /// 所有権、Transform、Logical Handleを維持したまま、対象residentのMeshとBoundsだけを
        /// 新しい二重バッファへ差し替えます。DrawReferenceは呼出元が原子的に交換します。
        /// </summary>
        private void RebindResidentMesh(in InstanceBuildRecord source)
        {
            int resident = source.ResidentIndex;
            if (resident <= 0 ||
                resident >= m_RendererByResident.Length ||
                !ReferenceEquals(m_RendererByResident[resident], source.Renderer))
            {
                throw new InvalidOperationException(
                    $"Resident slot {resident} changed before Mesh rebind.");
            }

            m_MeshByResident[resident] = source.Mesh;
            if (source.Renderer.isPartOfStaticBatch)
            {
                m_StaticBatchResidents.Add(resident);
            }
            else
            {
                m_StaticBatchResidents.Remove(resident);
            }
            Bounds localBounds = CreateResidentLocalBounds(in source);
            m_LocalBoundsCenter[resident] = localBounds.center;
            m_LocalBoundsExtents[resident] = localBounds.extents;
            m_Instances[resident] = CreateInstanceData(
                source.Renderer,
                localBounds,
                source.Renderer.localToWorldMatrix,
                source.FlipWinding);
        }

        /// <summary>
        /// 追加resident全件のSHを、slotやRenderer所有権を変更する前に全体の作り直しと同じ規則で求めます。
        /// Light Probeの焼成空間を解決できない物が1件でもあれば、全体の作り直しと同じくFail Closedとし、
        /// 呼出元は変更前の状態のまま差分更新を失敗させます。結果は追加順に
        /// <see cref="m_AddedResidentSHScratch"/>へ置きます。
        /// </summary>
        private bool TryPrepareAddedResidentSH(
            List<InstanceBuildRecord> additions,
            out string reason)
        {
            reason = string.Empty;
            List<SHCoefficients> coefficients = m_AddedResidentSHScratch;
            coefficients.Clear();
            for (int index = 0; index < additions.Count; index++)
            {
                MeshRenderer renderer = additions[index].Renderer;
                Matrix4x4 objectToWorld = renderer.localToWorldMatrix;
                if (!TryComputeResidentSHCoefficients(
                        renderer,
                        in objectToWorld,
                        out SHCoefficients value,
                        out reason))
                {
                    coefficients.Clear();
                    return false;
                }

                coefficients.Add(value);
            }

            return true;
        }

        /// <summary>
        /// 新しいresident 1件を既存pageへ配置し、元Rendererの所有権を取得します。
        /// SHは<see cref="TryPrepareAddedResidentSH"/>で事前に検証・計算した値を受け取ります。
        /// </summary>
        private void AddResident(
            in InstanceBuildRecord source,
            in SHCoefficients sphericalHarmonics)
        {
            int resident = source.ResidentIndex;
            if (resident <= 0 || resident >= m_Layout.InstanceCapacity)
            {
                throw new InvalidOperationException(
                    $"Resident slot {resident} is outside GPU capacity " +
                    $"{m_Layout.InstanceCapacity}.");
            }

            MeshRenderer renderer = source.Renderer;
            Matrix4x4 objectToWorld = renderer.localToWorldMatrix;
            Matrix4x4 worldToObject = objectToWorld.inverse;
            m_ObjectToWorld[resident] = RadialPackedMatrix.FromMatrix(in objectToWorld);
            m_WorldToObject[resident] = RadialPackedMatrix.FromMatrix(in worldToObject);
            m_PreviousObjectToWorld[resident] = m_ObjectToWorld[resident];
            m_PreviousWorldToObject[resident] = m_WorldToObject[resident];
            m_LightmapScaleOffset[resident] = renderer.lightmapScaleOffset;
            m_SphericalHarmonics[resident] = sphericalHarmonics;
            m_UseRadialTransform[resident] = source.UsesRadialPose ? 1f : -1f;
            m_UseRigidAnchor[resident] =
                source.CameraFacingLabel
                    ? 2f
                    : RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer) ? 1f : 0f;
            m_LabelVisible[resident] = 1f;
            Bounds localBounds = CreateResidentLocalBounds(in source);
            m_LocalBoundsCenter[resident] = localBounds.center;
            m_LocalBoundsExtents[resident] = localBounds.extents;
            if (renderer.isPartOfStaticBatch)
            {
                m_StaticBatchResidents.Add(resident);
            }
            m_Instances[resident] =
                CreateInstanceData(renderer, localBounds, objectToWorld, source.FlipWinding);
            SetResidentRenderer(resident, renderer);
            m_MeshByResident[resident] = source.Mesh;

            int transformIndex = m_Transforms.length;
            m_Transforms.Add(renderer.transform);
            m_TransformResidentIndices[transformIndex] = resident;
            m_TransformIndexByResident[resident] = transformIndex;

            if (source.UsesRadialPose)
            {
                WriteRadialTransform(resident, in source.RadialTransform);
                WriteCameraRelativeTransform(0, resident, in source.RadialTransform);
                m_LogicalPoseByResident[resident] = source.LogicalPose;
                AddResidentEntry(new Resident(
                    source.ResidentHandle,
                    renderer));
                m_PreciseRendererByResident[resident] = renderer;
                if (source.Precise)
                {
                    RegisterDependencies(
                        renderer.transform,
                        source.ResidentHandle);
                }
            }

            var relay = renderer.gameObject
                .AddComponent<RadialSceneBatchVisibilityRelay>();
            relay.hideFlags = HideFlags.HideAndDontSave;
            relay.Configure(this, resident, renderer);
            AddVisibilityRelay(relay);
            m_VisibilityRelayByResident[resident] = relay;

            RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);
            RadialRendererSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquirePersistent(renderer);
            m_Ownership.Add(new RendererOwnership(
                source.ResidentHandle,
                renderer,
                lease));
        }

        /// <summary>
        /// 削除residentのTransform、依存、relayをslot単位で解放します。所有権は
        /// <see cref="RemoveRendererOwnerships"/>がまとめて解放します。
        /// </summary>
        private void RemoveResident(RadialSceneResidentHandle handle)
        {
            int resident = handle.Slot;
            int transformIndex =
                resident < m_TransformIndexByResident.Length
                    ? m_TransformIndexByResident[resident]
                    : -1;
            if (transformIndex >= 0 && transformIndex < m_Transforms.length)
            {
                int lastTransformIndex = m_Transforms.length - 1;
                int movedResident =
                    m_TransformResidentIndices[lastTransformIndex];
                m_Transforms.RemoveAtSwapBack(transformIndex);
                if (transformIndex != lastTransformIndex)
                {
                    m_TransformResidentIndices[transformIndex] = movedResident;
                    m_TransformIndexByResident[movedResident] = transformIndex;
                }

                m_TransformResidentIndices[lastTransformIndex] = 0;
                m_TransformIndexByResident[resident] = -1;
            }

            RemovePreciseResident(handle);
            RemoveVisibilityRelay(resident);
            ClearResidentSlot(resident);
        }

        private void RemovePreciseResident(RadialSceneResidentHandle handle)
        {
            if (m_ResidentListIndex.Remove(handle, out int listIndex))
            {
                // 最後の要素をこの位置へ移して消す(並び順に意味は無い)
                int last = m_Residents.Count - 1;
                if (listIndex != last)
                {
                    Resident moved = m_Residents[last];
                    m_Residents[listIndex] = moved;
                    m_ResidentListIndex[moved.Handle] = listIndex;
                }

                m_Residents.RemoveAt(last);
            }

            RemoveDependencies(handle);
            m_DirtyResidents.Remove(handle.Slot);
            m_DirtyDependencyResidents.Remove(handle.Slot);
            m_PreciseRendererByResident[handle.Slot] = null;
        }

        /// <summary>親替え・破棄時に、指定した世代のresidentだけを依存表から外します。</summary>
        private void RemoveDependencies(RadialSceneResidentHandle handle)
        {
            List<ulong> emptyDependencies = m_EmptyDependencyScratch;
            emptyDependencies.Clear();
            // 登録した鍵だけを見る
            if (m_DependencyKeysByResident.Remove(handle, out List<ulong> keys))
            {
                for (int keyIndex = 0; keyIndex < keys.Count; keyIndex++)
                {
                    ulong key = keys[keyIndex];
                    if (!m_Dependents.TryGetValue(key, out List<RadialSceneResidentHandle> list))
                    {
                        continue;
                    }

                    for (int index = list.Count - 1; index >= 0; index--)
                    {
                        if (list[index] == handle)
                        {
                            list.RemoveAt(index);
                        }
                    }

                    if (list.Count == 0 && !emptyDependencies.Contains(key))
                    {
                        emptyDependencies.Add(key);
                    }
                }

                keys.Clear();
                m_DependencyKeyListPool.Push(keys);
                for (int index = 0; index < emptyDependencies.Count; index++)
                {
                    m_Dependents.Remove(emptyDependencies[index]);
                }

                return;
            }

            // 控えに無い常駐物は、依存を 1 つも登録していない(登録はすべて RegisterDependencies を通り、そこで鍵を控える)。
        }

        private void AddVisibilityRelay(RadialSceneBatchVisibilityRelay relay)
        {
            m_VisibilityRelayIndex[relay] = m_VisibilityRelays.Count;
            m_VisibilityRelays.Add(relay);
        }

        private void RemoveVisibilityRelay(int resident)
        {
            RadialSceneBatchVisibilityRelay relay =
                resident < m_VisibilityRelayByResident.Length
                    ? m_VisibilityRelayByResident[resident]
                    : null;
            m_VisibilityRelayByResident[resident] = null;
            if (!ReferenceEquals(relay, null) &&
                m_VisibilityRelayIndex.Remove(relay, out int listIndex))
            {
                // 最後の要素をこの位置へ移して消す(並び順に意味は無い)
                int last = m_VisibilityRelays.Count - 1;
                if (listIndex != last)
                {
                    RadialSceneBatchVisibilityRelay moved = m_VisibilityRelays[last];
                    m_VisibilityRelays[listIndex] = moved;
                    m_VisibilityRelayIndex[moved] = listIndex;
                }

                m_VisibilityRelays.RemoveAt(last);
            }

            if (relay == null)
            {
                return;
            }

            relay.Detach();
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(relay);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(relay);
            }
        }

        /// <summary>
        /// 削除residentの所有権を、一覧を1回だけたどって解放します。多数を同時に外すとき、1件ごとに一覧を
        /// 探しません。slotを再利用する追加より先に呼びます。
        /// </summary>
        private void RemoveRendererOwnerships(List<RadialSceneResidentHandle> handles)
        {
            if (handles.Count == 0)
            {
                return;
            }

            HashSet<int> slots = m_RemovedOwnershipSlots;
            slots.Clear();
            for (int index = 0; index < handles.Count; index++)
            {
                slots.Add(handles[index].Slot);
            }

            int kept = 0;
            for (int index = 0; index < m_Ownership.Count; index++)
            {
                RendererOwnership ownership = m_Ownership[index];
                if (!slots.Contains(ownership.ResidentIndex))
                {
                    m_Ownership[kept++] = ownership;
                    continue;
                }

                RadialRendererSuppressionRegistry.ReleasePersistent(
                    ownership.Lease);
                if (ownership.Renderer != null)
                {
                    RadialGlobalRenderSystem.SetWarpExcluded(
                        ownership.Renderer,
                        false);
                }
            }

            m_Ownership.RemoveRange(kept, m_Ownership.Count - kept);
        }

        private void ClearResidentSlot(int resident)
        {
            m_ObjectToWorld[resident] = default;
            m_WorldToObject[resident] = default;
            m_PreviousObjectToWorld[resident] = default;
            m_PreviousWorldToObject[resident] = default;
            m_LightmapScaleOffset[resident] = default;
            m_SphericalHarmonics[resident] = default;
            m_UseRadialTransform[resident] = default;
            m_RadialTransformRelative[resident] = default;
            m_RadialTransformExponents[resident] = default;
            if (m_CameraRelativeTransformRelative.IsCreated)
            {
                for (int slot = 0;
                     slot < RadialSceneBatchGpuLayout.CameraPacketCapacity;
                     slot++)
                {
                    int cameraRelativeIndex = checked(
                        slot * m_Layout.InstanceCapacity + resident);
                    m_CameraRelativeTransformRelative[cameraRelativeIndex] = default;
                    m_CameraRelativeTransformExponents[cameraRelativeIndex] = default;
                    m_CameraRelativeFacePlaneEyeHigh[cameraRelativeIndex] = default;
                    m_CameraRelativeFacePlaneEyeLow[cameraRelativeIndex] = default;
                }
            }
            m_RadialBasisRow0[resident] = default;
            m_RadialBasisRow1[resident] = default;
            m_RadialBasisRow2[resident] = default;
            m_RadialNormalRow0[resident] = default;
            m_RadialNormalRow1[resident] = default;
            m_RadialNormalRow2[resident] = default;
            m_UseRigidAnchor[resident] = default;
            m_LabelVisible[resident] = default;
            m_LocalBoundsCenter[resident] = default;
            m_LocalBoundsExtents[resident] = default;
            m_Instances[resident] = default;
            m_StaticBatchResidents.Remove(resident);
            m_TransformChangedResidents[resident] = default;
            SetResidentRenderer(resident, null);
            m_MeshByResident[resident] = null;
            m_LogicalPoseByResident[resident] = default;
            m_FacePlaneBasisByResident[resident] = default;
        }

        private void SwapBatchSnapshots(
            List<DrawReferenceBuildRecord> references,
            ref NativeArray<SceneBatchData> nextBatches,
            ref NativeArray<int> nextBatchInstanceIds)
        {
            NativeArray<SceneBatchData> previousBatches = m_Batches;
            NativeArray<int> previousInstanceIds = m_BatchInstanceIds;
            m_Batches = nextBatches;
            m_BatchInstanceIds = nextBatchInstanceIds;
            nextBatches = default;
            nextBatchInstanceIds = default;
            if (previousBatches.IsCreated)
            {
                previousBatches.Dispose();
            }

            if (previousInstanceIds.IsCreated)
            {
                previousInstanceIds.Dispose();
            }

            m_DrawReferences.Clear();
            m_DrawReferences.AddRange(references);
        }

        /// <summary>追加slotの全instance属性だけをGPUへ送ります。</summary>
        private bool UploadAddedResidents(List<int> sortedResidents)
        {
            if (ShouldUseFullUpload(sortedResidents.Count))
            {
                UploadAllResidentData();
                return true;
            }

            UploadArrayRanges(
                m_ObjectToWorld,
                m_Layout.ObjectToWorldOffset,
                sortedResidents);
            UploadArrayRanges(
                m_WorldToObject,
                m_Layout.WorldToObjectOffset,
                sortedResidents);
            UploadArrayRanges(
                m_PreviousObjectToWorld,
                m_Layout.PreviousObjectToWorldOffset,
                sortedResidents);
            UploadArrayRanges(
                m_PreviousWorldToObject,
                m_Layout.PreviousWorldToObjectOffset,
                sortedResidents);
            UploadArrayRanges(
                m_LightmapScaleOffset,
                m_Layout.LightmapScaleOffsetOffset,
                sortedResidents);
            UploadArrayRanges(
                m_SphericalHarmonics,
                m_Layout.SphericalHarmonicsOffset,
                sortedResidents);
            UploadArrayRanges(
                m_UseRadialTransform,
                m_Layout.RadialUseTransformOffset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialTransformRelative,
                m_Layout.RadialTransformRelativeOffset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialTransformExponents,
                m_Layout.RadialTransformExponentsOffset,
                sortedResidents);
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeTransformRelative,
                m_Layout.GetCameraRelativeTransformRelativeOffset(0),
                0,
                sortedResidents);
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeTransformExponents,
                m_Layout.GetCameraRelativeTransformExponentsOffset(0),
                0,
                sortedResidents);
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeFacePlaneEyeHigh,
                m_Layout.GetFacePlaneEyeObjectHighOffset(0),
                0,
                sortedResidents);
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeFacePlaneEyeLow,
                m_Layout.GetFacePlaneEyeObjectLowOffset(0),
                0,
                sortedResidents);
            UploadArrayRanges(
                m_RadialBasisRow0,
                m_Layout.RadialBasisRow0Offset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialBasisRow1,
                m_Layout.RadialBasisRow1Offset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialBasisRow2,
                m_Layout.RadialBasisRow2Offset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialNormalRow0,
                m_Layout.RadialNormalRow0Offset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialNormalRow1,
                m_Layout.RadialNormalRow1Offset,
                sortedResidents);
            UploadArrayRanges(
                m_RadialNormalRow2,
                m_Layout.RadialNormalRow2Offset,
                sortedResidents);
            UploadArrayRanges(
                m_UseRigidAnchor,
                m_Layout.RadialUseRigidAnchorOffset,
                sortedResidents);
            UploadArrayRanges(
                m_LabelVisible,
                m_Layout.RadialLabelVisibleOffset,
                sortedResidents);
            return false;
        }

        /// <summary>動的削除後に参照されなくなったBRG Mesh/Material IDを解放します。</summary>
        private void PruneUnusedBatchResources(
            List<DrawReferenceBuildRecord> references)
        {
            HashSet<Mesh> usedMeshes = m_PruneUsedMeshes;
            usedMeshes.Clear();
            HashSet<Material> usedMaterials = m_PruneUsedMaterials;
            usedMaterials.Clear();
            for (int index = 0; index < references.Count; index++)
            {
                usedMeshes.Add(references[index].Mesh);
                usedMaterials.Add(references[index].Material);
            }

            List<Mesh> unusedMeshes = m_PruneUnusedMeshes;
            unusedMeshes.Clear();
            foreach (Mesh mesh in m_MeshIds.Keys)
            {
                if (!usedMeshes.Contains(mesh))
                {
                    unusedMeshes.Add(mesh);
                }
            }

            for (int index = 0; index < unusedMeshes.Count; index++)
            {
                Mesh mesh = unusedMeshes[index];
                m_Group.UnregisterMesh(m_MeshIds[mesh]);
                m_MeshIds.Remove(mesh);
            }

            List<Material> unusedMaterials = m_PruneUnusedMaterials;
            unusedMaterials.Clear();
            foreach (Material material in m_MaterialIds.Keys)
            {
                if (!usedMaterials.Contains(material))
                {
                    unusedMaterials.Add(material);
                }
            }

            for (int index = 0; index < unusedMaterials.Count; index++)
            {
                Material material = unusedMaterials[index];
                m_Group.UnregisterMaterial(m_MaterialIds[material]);
                m_MaterialIds.Remove(material);
#if UNITY_EDITOR
                m_PreparedBrgMaterials.Remove(material);
#endif
            }
            this.m_LightmapMaterialCache?.Prune(usedMaterials);
            // Lightmap用の複製は、元になったBRG用Materialの値の変更も受け取ります。
            this.m_LightmapMaterialCache?.AppendSidecars(usedMaterials);
            this.m_RuntimeMaterialCache?.Prune(usedMaterials);
        }

        private static int CompareDrawReferences(
            DrawReferenceBuildRecord left,
            DrawReferenceBuildRecord right) => left.Key.CompareTo(right.Key);

        /// <summary>IL2CPPでもComparerを確保せず、追加slotをGPU range順へ並べます。</summary>
        private static void SortSlotsAscendingWithoutAllocation(List<int> slots)
        {
            int count = slots.Count;
            for (int root = (count >> 1) - 1; root >= 0; root--)
            {
                SiftDownSlotMaxHeap(slots, root, count);
            }

            for (int endExclusive = count - 1; endExclusive > 0; endExclusive--)
            {
                int first = slots[0];
                slots[0] = slots[endExclusive];
                slots[endExclusive] = first;
                SiftDownSlotMaxHeap(slots, 0, endExclusive);
            }
        }

        private static void SiftDownSlotMaxHeap(
            List<int> slots,
            int root,
            int endExclusive)
        {
            while (true)
            {
                int child = (root << 1) + 1;
                if (child >= endExclusive)
                {
                    return;
                }

                int right = child + 1;
                if (right < endExclusive && slots[right] > slots[child])
                {
                    child = right;
                }

                if (slots[root] >= slots[child])
                {
                    return;
                }

                int value = slots[root];
                slots[root] = slots[child];
                slots[child] = value;
                root = child;
            }
        }
    }
}
