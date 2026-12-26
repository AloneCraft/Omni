using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    internal sealed unsafe partial class RadialSceneBatchBackend
    {
#if UNITY_EDITOR
        // Enabled only around an individual diagnostic camera render. Durations can overlap.
        internal struct RelativeCost
        {
            internal long Calculate, Gather, Upload, SetData, Complete, Cull;
            internal int SetDataCalls, CullCalls, Residents;
            internal long ResidentBytes, ScannedTransforms, ScannedFlags, ScannedRadial;
            internal int ResidentCalls;
        }
        internal RelativeCost Cost;
        internal volatile bool MeasureRelativeCost;
        internal bool ProbeContiguousRadialUpload;
        private static long CostClock() => System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        /// <summary>同一Meshのモーフ端点を含むBoundsを、所有権・描画bindingを変えず再評価します。</summary>
        internal bool RefreshResidentMeshBounds(MeshRenderer renderer)
        {
            if (!IsActive || m_Disposed) return false;
            if (!m_ResidentStateIndex.TryGetHandle(EntityId.ToULong(renderer.GetEntityId()),
                    out RadialSceneResidentHandle handle)) return true;
            int resident = handle.Slot;
            if (resident <= 0 || resident >= m_RendererByResident.Length ||
                !ReferenceEquals(m_RendererByResident[resident], renderer)) return false;
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || !ReferenceEquals(mesh, m_MeshByResident[resident])) return false;
            Bounds bounds = mesh.bounds;
            if (m_UseRigidAnchor[resident] == 2f)
            {
                bounds.Encapsulate(new Vector3(0.5f, 0.5f, 0.5f));
                bounds.Encapsulate(new Vector3(-0.5f, -0.5f, -0.5f));
            }
            m_LocalBoundsCenter[resident] = bounds.center;
            m_LocalBoundsExtents[resident] = bounds.extents;
            TransformBounds(bounds.center, bounds.extents, renderer.localToWorldMatrix,
                out Vector3 center, out Vector3 extents);
            SceneInstanceData instance = m_Instances[resident];
            instance.Center = center;
            instance.Extents = extents;
            m_Instances[resident] = instance;
            return m_ResidentStateIndex.MarkDirty(handle, RadialSceneResidentDirtyFlags.Bounds);
        }

        /// <summary>
        /// TransformをBurst比較し、変更residentの変更属性だけをCPU/GPUへcommitします。
        /// </summary>
        public bool UpdateResidentData()
        {
            using var profile = s_UpdateResidentDataMarker.Auto();
            if (!IsActive || m_Disposed || !m_Transforms.isCreated) return false;
            m_TransformChanged[0] = 0;
            int frame = Time.frameCount;
            bool newFrame = frame != m_LastTransformUpdateFrame;
            m_LastTransformUpdateFrame = frame;
            if (newFrame)
            {
                // 明示登録Rendererの実行時Materialへ後から書かれた値（強度など）をBRG複製へ写します。
                m_RuntimeMaterialCache?.SyncProperties();
            }

            RequestRemovalOfDestroyedRenderers();
            var update = new UpdateTransformsJob
            {
                NewFrame = newFrame,
                ObjectToWorld = m_ObjectToWorld,
                WorldToObject = m_WorldToObject,
                PreviousObjectToWorld = m_PreviousObjectToWorld,
                PreviousWorldToObject = m_PreviousWorldToObject,
                LocalBoundsCenter = m_LocalBoundsCenter,
                LocalBoundsExtents = m_LocalBoundsExtents,
                Instances = m_Instances,
                StaticBatchResidents = m_StaticBatchResidents.AsReadOnly(),
                Changed = m_TransformChanged,
                ChangedResidents = m_TransformChangedResidents,
                TransformResidentIndices = m_TransformResidentIndices,
            };
            // 結合済み頂点に Renderer 自身の Transform を再適用すると位置が二重にずれる。
            // 静的バッチだけは、バッチルートの移動も反映する Unity の描画行列を取得する。
            foreach (int resident in m_StaticBatchResidents)
            {
                MeshRenderer renderer = m_RendererByResident[resident];
                if (renderer != null)
                {
                    update.UpdateResident(resident, renderer.localToWorldMatrix);
                }
            }
            JobHandle handle = update.Schedule(m_Transforms);
#if UNITY_EDITOR
            long waitStart = MeasureRelativeCost ? CostClock() : 0;
#endif
            handle.Complete();
#if UNITY_EDITOR
            if (waitStart != 0)
            {
                Cost.Complete += CostClock() - waitStart;
                Cost.ScannedTransforms += m_Transforms.length;
            }
#endif

            bool nativeTransformChanged = m_TransformChanged[0] != 0;
            if (nativeTransformChanged && !MarkNativeTransformChangesDirty())
            {
                return false;
            }

            if (!UpdateResidents(nativeTransformChanged))
            {
                return false;
            }

            return UploadDirtyResidentData();
        }

        /// <summary>1回の常駐データ更新で必ず確かめるslot数の下限です。</summary>
        private const int DestroyedRendererScanMinimumPerUpdate = 256;

        /// <summary>全slotを確かめ終えるまでの更新回数の上限です。</summary>
        private const int DestroyedRendererScanSweepUpdates = 32;

        private int m_DestroyedRendererScanCursor = 1;

        /// <summary>
        /// GameObjectを残してMeshRendererの部品だけが壊されたresidentを探し、membership削除を要求します。
        /// GameObjectごとの破棄はVisibilityRelay.OnDestroyが知らせますが、部品だけの破棄には通知が無く、
        /// Editorのhierarchy差分も無いPlayerでは、壊れたRendererのMeshをBRGが描き続けます。
        /// </summary>
        /// <remarks>
        /// 毎回の更新で全slotは見ず、カーソルから一部だけを確かめます（最低256、全体の1/32）。
        /// 破棄済みの判定はUnityの管理側の参照確認だけで、全slotを最大32回の更新で確かめ終えます。
        /// </remarks>
        private void RequestRemovalOfDestroyedRenderers()
        {
            int length = m_RendererByResident.Length;
            if (length <= 1)
            {
                return;
            }

            int budget = Math.Min(
                length - 1,
                Math.Max(
                    DestroyedRendererScanMinimumPerUpdate,
                    (length + DestroyedRendererScanSweepUpdates - 1) /
                    DestroyedRendererScanSweepUpdates));
            int cursor = m_DestroyedRendererScanCursor;
            for (int step = 0; step < budget; step++)
            {
                if (cursor <= 0 || cursor >= length)
                {
                    cursor = 1;
                }

                MeshRenderer renderer = m_RendererByResident[cursor];
                if (!ReferenceEquals(renderer, null) && renderer == null)
                {
                    RequestDestroyedRendererRemoval(cursor);
                }

                cursor++;
            }

            m_DestroyedRendererScanCursor = cursor;
        }

        /// <summary>
        /// 破棄済みRendererのresidentを、次のmembership Patchで外れるまで描かないようにし、削除を要求します。
        /// </summary>
        private void RequestDestroyedRendererRemoval(int residentIndex)
        {
            SetResidentVisibility(residentIndex, null, hierarchyActive: false);
            if (m_ResidentStateIndex.TryGetEntityIdBySlot(residentIndex, out ulong entityId))
            {
                RadialSceneBatchRendererService.RequestKnownMembershipRemoval(entityId);
                return;
            }

            // Rendererが残っているのにcommit済みIDが無いのは登録の不整合です。
            // 特定の1件に頼らず、Scene全体の差分照合で正本へ戻します。
            RadialSceneBatchRendererService.RequestPatch();
        }

        /// <summary>
        /// Logical変更通知で特定済みのresidentだけを再評価し、描画直前にcommitします。
        /// Native Transform全件比較は通常のTickへ残します。
        /// </summary>
        internal bool UpdatePendingLogicalResidentData()
        {
            using var profile = s_UpdateResidentDataMarker.Auto();
            if (!IsActive || m_Disposed || !m_Transforms.isCreated) return false;
            if (!UpdateResidents(false)) return false;
            return UploadDirtyResidentData();
        }

        private void UpdateResidentWinding(int slot, bool flipWinding)
        {
            SceneInstanceData instance = m_Instances[slot];
            byte winding = flipWinding ? (byte)1 : (byte)0;
            if (instance.FlipWinding != winding)
            {
                instance.FlipWinding = winding;
                m_Instances[slot] = instance;
                m_BatchWindingChanged = true;
            }
        }

        private bool CommitBatchWinding()
        {
            var references = m_KnownPatchReferences;
            references.Clear();
            foreach (DrawReferenceBuildRecord reference in m_DrawReferences)
            {
                bool flipWinding = m_Instances[reference.ResidentIndex].FlipWinding != 0;
                RadialSceneBatchKey key = reference.Key.FlipWinding == flipWinding
                    ? reference.Key
                    : reference.Key.WithFlipWinding(flipWinding);
                references.Add(new DrawReferenceBuildRecord(in key, reference.ResidentIndex,
                    reference.Mesh, reference.Material));
            }

            // 元の所有権と GPU slot を保ち、符号が変わったフレームだけ既存の描画束を組み直します。
            NativeArray<SceneBatchData> batches = default;
            NativeArray<int> instanceIds = default;
            try
            {
                references.Sort(s_DrawReferenceComparison);
                CreateBatchArrays(references, out batches, out instanceIds);
                SwapBatchSnapshots(references, ref batches, ref instanceIds);
                m_BatchWindingChanged = false;
                return true;
            }
            catch (Exception exception)
            {
                EnterFatalFault(exception.Message);
                return false;
            }
            finally
            {
                DisposeArray(ref batches);
                DisposeArray(ref instanceIds);
                references.Clear();
            }
        }

        private bool UploadDirtyResidentData()
        {
            bool windingChanged = m_BatchWindingChanged;
            if (windingChanged && !CommitBatchWinding())
            {
                return false;
            }

            if (m_ResidentStateIndex.DrainDirty(m_DirtyResidentScratch) == 0)
            {
                return windingChanged;
            }

            m_TransformUploadResidentScratch.Clear();
            m_RadialUploadResidentScratch.Clear();
            m_UploadResidentScratch.Clear();
            m_BasisUploadResidentScratch.Clear();
            int gpuUploadResidentCount = 0;
            for (int index = 0; index < m_DirtyResidentScratch.Count; index++)
            {
                RadialSceneResidentDirtyRecord record = m_DirtyResidentScratch[index];
                RadialSceneResidentDirtyFlags flags = record.Flags;
                bool requiresGpuUpload = false;
                if ((flags & RadialSceneResidentDirtyFlags.Transform) != 0)
                {
                    m_TransformUploadResidentScratch.Add(record.Handle.Slot);
                    requiresGpuUpload = true;
                }

                if ((flags & (RadialSceneResidentDirtyFlags.Logical |
                    RadialSceneResidentDirtyFlags.Basis)) != 0)
                {
                    m_RadialUploadResidentScratch.Add(record.Handle.Slot);
                    requiresGpuUpload = true;
                }

                if ((flags & RadialSceneResidentDirtyFlags.Logical) != 0)
                {
                    m_UploadResidentScratch.Add(record.Handle.Slot);
                }

                if ((flags & RadialSceneResidentDirtyFlags.Basis) != 0)
                {
                    m_BasisUploadResidentScratch.Add(record.Handle.Slot);
                }

                if (requiresGpuUpload)
                {
                    gpuUploadResidentCount++;
                }
            }

            bool fullUpload = false;
            if (m_TransformUploadResidentScratch.Count > 0)
            {
                fullUpload |= UploadTransformData(m_TransformUploadResidentScratch);
            }

            if (m_RadialUploadResidentScratch.Count > 0)
            {
                fullUpload |= UploadRadialData(
                    m_RadialUploadResidentScratch,
                    m_UploadResidentScratch,
                    m_BasisUploadResidentScratch);
            }

            if (gpuUploadResidentCount > 0)
            {
                m_ResidentStateIndex.RecordGpuUpload(
                    gpuUploadResidentCount,
                    fullUpload);
            }

            return true;
        }

        private bool MarkNativeTransformChangesDirty()
        {
#if UNITY_EDITOR
            if (MeasureRelativeCost) Cost.ScannedFlags += m_Transforms.length;
#endif
            for (int index = 0; index < m_Transforms.length; index++)
            {
                int residentIndex = m_TransformResidentIndices[index];
                if (m_TransformChangedResidents[residentIndex] == 0)
                {
                    continue;
                }

                if (m_UseRadialTransform[residentIndex] < 0f)
                {
                    RadialPackedMatrix matrix = m_ObjectToWorld[residentIndex];
                    UpdateResidentWinding(residentIndex, HasNegativeDeterminant(
                        matrix.Packed0.x, matrix.Packed0.w, matrix.Packed1.z,
                        matrix.Packed0.y, matrix.Packed1.x, matrix.Packed1.w,
                        matrix.Packed0.z, matrix.Packed1.y, matrix.Packed2.x));
                }

                if (!m_ResidentStateIndex.TryGetHandleBySlot(
                        residentIndex,
                        out RadialSceneResidentHandle handle) ||
                    !m_ResidentStateIndex.MarkDirty(
                        handle,
                        RadialSceneResidentDirtyFlags.Transform |
                        RadialSceneResidentDirtyFlags.Bounds))
                {
                    m_ResidentStateIndex.RecordDependencyLookupMiss();
                    EnterFatalFault(
                        "A changed Transform no longer has a current resident Handle.",
                        residentIndex);
                    return false;
                }
            }

            return true;
        }

        /// <summary>Logical対象だけを既存論理姿勢キャッシュから再評価します。</summary>
        private bool UpdateResidents(bool nativeTransformChanged)
        {
            // camera破棄後に次の描画が来なくても、serviceの更新tickでslot所有権を解放します。
            ReleaseDestroyedCameraPacketSlots();
            if (nativeTransformChanged)
            {
#if UNITY_EDITOR
                if (MeasureRelativeCost) Cost.ScannedRadial += m_Residents.Count;
#endif
                foreach (Resident resident in m_Residents)
                {
                    if (m_TransformChangedResidents[resident.ResidentIndex] != 0)
                    {
                        m_DirtyResidents.Add(resident.ResidentIndex);
                    }
                }
            }

            if (m_DirtyResidents.Count == 0)
            {
                return true;
            }

            m_LogicalPoseChangedResidentScratch.Clear();
            foreach (int residentIndex in m_DirtyResidents)
            {
                m_PoseResolutionCount++;
                MeshRenderer renderer =
                    residentIndex > 0 &&
                    residentIndex < m_PreciseRendererByResident.Length
                        ? m_PreciseRendererByResident[residentIndex]
                        : null;
                if (!ReferenceEquals(renderer, null) && renderer == null)
                {
                    // GameObjectを残してMeshRendererだけが壊された場合です。Playerには
                    // Editorのhierarchy差分が無いので、ここでmembership削除を要求し、
                    // Scene BRG全体は止めません。姿勢は壊れたRendererから読みません。
                    RequestDestroyedRendererRemoval(residentIndex);
                    continue;
                }

                if (renderer == null)
                {
                    EnterFatalFault(
                        "Logical resident Renderer was destroyed after registration.",
                        residentIndex);
                    m_DirtyResidents.Clear();
                    return false;
                }

                if (!TryResolveResidentPose(
                        renderer, out Omni.Logical.RenderPose pose, out bool cameraFacingLabel))
                {
                    EnterFatalFault(
                        $"Logical pose resolution failed for {GetHierarchyPath(renderer.transform)} " +
                        $"(scene={renderer.gameObject.scene.path}, " +
                        $"localScale={renderer.transform.localScale}, " +
                        $"lossyScale={renderer.transform.lossyScale}).",
                        residentIndex);
                    m_DirtyResidents.Clear();
                    return false;
                }

                if (!pose.PrecisionGuaranteed && !cameraFacingLabel)
                {
                    EnterFatalFault(
                        $"Logical ownership was lost after registration for " +
                        $"{GetHierarchyPath(renderer.transform)} " +
                        $"(scene={renderer.gameObject.scene.path}).",
                        residentIndex);
                    m_DirtyResidents.Clear();
                    return false;
                }

                // 絶対座標をfloatへ丸める前の正本です。従来の原点基準DrawTransformが
                // 同じfloat値に丸められた場合でも、この姿勢を基にcamera相対値を更新します。
                bool basisUnchanged = pose.Basis.Equals(m_LogicalPoseByResident[residentIndex].Basis);
                if (!basisUnchanged)
                {
                    UpdateResidentWinding(residentIndex, HasNegativeScaleDeterminant(renderer, true, in pose));
                }
                m_LogicalPoseChangedResidentScratch.Add(residentIndex);

                if (m_DirtyDependencyResidents.Remove(residentIndex) && pose.PrecisionGuaranteed)
                {
                    if (!m_ResidentStateIndex.TryGetHandleBySlot(residentIndex,
                            out RadialSceneResidentHandle dependencyHandle))
                    {
                        EnterFatalFault("Hierarchy dependency lost its current resident Handle.", residentIndex);
                        m_DirtyResidents.Clear();
                        return false;
                    }

                    RemoveDependencies(dependencyHandle);
                    RegisterDependencies(renderer.transform, dependencyHandle);
                }

                // 基底が同じなら、保存済みの基底と法線をそのまま使う。基底だけから決まる値なので結果は同じになる。
                Omni.Rendering.Radial.DrawTransform radial;
                bool encoded;
                if (basisUnchanged)
                {
                    Omni.Rendering.Radial.BasisPacket basis = GetResidentBasisPacket(residentIndex);
                    encoded = Omni.Rendering.Radial.DrawTransform.TryCreate(
                        Omni.Logical.Position3.Zero, in pose, in basis, out radial);
                }
                else
                {
                    encoded = Omni.Rendering.Radial.DrawTransform.TryCreate(
                        Omni.Logical.Position3.Zero, in pose, out radial);
                }

                if (!encoded)
                {
                    EnterFatalFault(
                        $"Logical pose encoding failed for {GetHierarchyPath(renderer.transform)} " +
                        $"(scene={renderer.gameObject.scene.path}).",
                        residentIndex);
                    m_DirtyResidents.Clear();
                    return false;
                }

                // 途中で例外が出たら前の姿勢を残し、次の更新で基底を作り直せるようにする。
                m_LogicalPoseByResident[residentIndex] = pose;
                RadialSceneResidentDirtyFlags flags = GetRadialDirtyFlags(residentIndex, in radial);
                if (flags == RadialSceneResidentDirtyFlags.None)
                {
                    continue;
                }

                if (!m_ResidentStateIndex.TryGetHandleBySlot(
                        residentIndex,
                        out RadialSceneResidentHandle residentHandle))
                {
                    m_ResidentStateIndex.RecordDependencyLookupMiss();
                    EnterFatalFault(
                        "A Logical dependency no longer has a current resident Handle.",
                        residentIndex);
                    m_DirtyResidents.Clear();
                    return false;
                }

                WriteRadialTransform(residentIndex, in radial);
                m_ResidentStateIndex.MarkDirty(
                    residentHandle,
                    flags | RadialSceneResidentDirtyFlags.Bounds);
            }

            m_DirtyResidents.Clear();
            if (m_LogicalPoseChangedResidentScratch.Count > 0)
            {
                if (!RefreshActiveCameraRelativeTransformData(m_LogicalPoseChangedResidentScratch))
                {
                    return false;
                }
            }

            return true;
        }

        private Omni.Rendering.Radial.BasisPacket GetResidentBasisPacket(int index) =>
            new Omni.Rendering.Radial.BasisPacket(
                m_RadialTransformExponents[index].y,
                m_RadialBasisRow0[index], m_RadialBasisRow1[index], m_RadialBasisRow2[index],
                m_RadialNormalRow0[index], m_RadialNormalRow1[index], m_RadialNormalRow2[index]);

        // GPUへ保存する成分を厳密に比較し、位置と基底の更新判定を一度で行う。
        private RadialSceneResidentDirtyFlags GetRadialDirtyFlags(
            int index,
            in Omni.Rendering.Radial.DrawTransform radial)
        {
            Vector3 relative = radial.RelativePositionMantissa;
            var nextRelative = new Vector4(relative.x, relative.y, relative.z, 0f);
            var nextExponents = new Vector4(
                radial.RelativePositionExponent,
                radial.BasisExponent,
                0f,
                radial.PrecisionGuaranteed ? 1f : 0f);
            RadialSceneResidentDirtyFlags flags = RadialSceneResidentDirtyFlags.None;
            if (!m_RadialTransformRelative[index].Equals(nextRelative) ||
                m_RadialTransformExponents[index].x != nextExponents.x)
            {
                flags |= RadialSceneResidentDirtyFlags.Logical;
            }

            if (m_RadialTransformExponents[index].y != nextExponents.y ||
                m_RadialTransformExponents[index].w != nextExponents.w ||
                !m_RadialBasisRow0[index].Equals(radial.BasisRow0) ||
                !m_RadialBasisRow1[index].Equals(radial.BasisRow1) ||
                !m_RadialBasisRow2[index].Equals(radial.BasisRow2) ||
                !m_RadialNormalRow0[index].Equals(radial.NormalRow0) ||
                !m_RadialNormalRow1[index].Equals(radial.NormalRow1) ||
                !m_RadialNormalRow2[index].Equals(radial.NormalRow2))
            {
                flags |= RadialSceneResidentDirtyFlags.Basis;
            }

            return flags;
        }

        private void SubscribeChangeEvents()
        {
            if (m_ChangeEventsSubscribed)
            {
                return;
            }

            Omni.Logical.Transform.RenderPoseChanged += OnPoseChanged;
            Omni.Logical.Transform.RenderHierarchyChanged += OnHierarchyChanged;
            m_ChangeEventsSubscribed = true;
        }

        private void UnsubscribeChangeEvents()
        {
            if (!m_ChangeEventsSubscribed)
            {
                return;
            }

            Omni.Logical.Transform.RenderPoseChanged -= OnPoseChanged;
            Omni.Logical.Transform.RenderHierarchyChanged -= OnHierarchyChanged;
            m_ChangeEventsSubscribed = false;
        }

        private void OnPoseChanged(Omni.Logical.Transform changed)
        {
            if (m_Disposed || changed == null)
            {
                return;
            }

            m_PoseNotificationCount++;
            ulong changedEntityId = EntityId.ToULong(changed.GetEntityId());
            m_LastPoseNotificationEntityId = unchecked((long)changedEntityId);
            if (!m_Dependents.TryGetValue(
                    changedEntityId,
                    out List<RadialSceneResidentHandle> residents))
            {
                m_UnmatchedPoseNotificationCount++;
                m_ResidentStateIndex.RecordDependencyLookupMiss();
                return;
            }

            int matchedCount = 0;
            foreach (RadialSceneResidentHandle residentHandle in residents)
            {
                if (m_ResidentStateIndex.TryGetHandleBySlot(
                        residentHandle.Slot,
                        out RadialSceneResidentHandle current) &&
                    current == residentHandle)
                {
                    m_DirtyResidents.Add(residentHandle.Slot);
                    matchedCount++;
                }
                else
                {
                    m_ResidentStateIndex.RecordDependencyLookupMiss();
                }
            }

            if (matchedCount > 0)
            {
                RadialSceneBatchRendererService.RequestResidentDataUpdate();
            }
        }

        private void OnHierarchyChanged(Omni.Logical.Transform changed)
        {
            if (m_Disposed || changed == null)
            {
                return;
            }

            using var profile = s_HierarchyChangedMarker.Auto();
            Transform branch = changed.transform;
            bool affected = false;
            // 変わった枝の下にある(非activeを含む)Rendererのうち、residentのものだけを調べます。
            // 「全residentのうち枝の下にあるもの」と同じ集合で、費用は常駐数ではなく枝の大きさに比例します。
            // 処理の順は従来と同じresidentの昇順にします。
            List<int> residents = m_HierarchyResidentScratch;
            residents.Clear();
            m_HierarchyRendererScratch.Clear();
            branch.GetComponentsInChildren(true, m_HierarchyRendererScratch);
            foreach (MeshRenderer candidate in m_HierarchyRendererScratch)
            {
                if (m_ResidentByRenderer.TryGetValue(candidate, out int slot))
                {
                    residents.Add(slot);
                }
            }
            m_HierarchyRendererScratch.Clear();
            residents.Sort();
            foreach (int resident in residents)
            {
                MeshRenderer renderer = m_RendererByResident[resident];
                if (renderer == null)
                {
                    continue;
                }

                // NativeからLogicalへ分類が変わる場合は、bindingの正規の再検証が必要です。
                // 新しいLODの別枝には既存residentがないため、この経路は通りません。
                if (m_PreciseRendererByResident[resident] == null)
                {
                    RadialSceneBatchRendererService.RequestRebuild(
                        RadialSceneBatchRebuildReason.HierarchyClassificationChanged);
                    continue;
                }

                if (m_ResidentStateIndex.TryGetHandleBySlot(
                        resident, out RadialSceneResidentHandle current))
                {
                    m_DirtyResidents.Add(current.Slot);
                    m_DirtyDependencyResidents.Add(current.Slot);
                    affected = true;
                }
                else
                {
                    m_ResidentStateIndex.RecordDependencyLookupMiss();
                }
            }

            if (affected)
            {
                RadialSceneBatchRendererService.RequestResidentDataUpdate();
            }
        }

        /// <summary>residentのRendererを書き換え、逆引きも同じ内容に保ちます。</summary>
        private void SetResidentRenderer(int resident, MeshRenderer renderer)
        {
            MeshRenderer previous = m_RendererByResident[resident];
            if (!ReferenceEquals(previous, null) &&
                m_ResidentByRenderer.TryGetValue(previous, out int mapped) &&
                mapped == resident)
            {
                m_ResidentByRenderer.Remove(previous);
            }

            m_RendererByResident[resident] = renderer;
            CaptureResidentSettings(resident, renderer);
            if (!ReferenceEquals(renderer, null))
            {
                m_ResidentByRenderer[renderer] = resident;
            }
        }

        /// <summary>residentのRenderer表を作り直し、逆引きを空にします。</summary>
        private void ResetResidentRenderers(MeshRenderer[] renderers)
        {
            m_RendererByResident = renderers;
            m_SettingsByResident = renderers.Length == 0
                ? Array.Empty<ResidentSettings>()
                : new ResidentSettings[renderers.Length];
            m_SettingScanCursor = 0;
            m_DetailedSettingScanCursor = 0;
            m_ResidentByRenderer.Clear();
        }

        /// <summary>破棄済みでも同じ参照を同じキーとして扱う比較(UnityEngine.Objectの==は破棄済みをnullと等しくみなすため)。</summary>
        private sealed class RendererReferenceComparer : IEqualityComparer<MeshRenderer>
        {
            internal static readonly RendererReferenceComparer Instance = new();
            public bool Equals(MeshRenderer x, MeshRenderer y) => ReferenceEquals(x, y);
            public int GetHashCode(MeshRenderer obj) =>
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        private static string GetHierarchyPath(Transform transform)
        {
            if (transform == null) return "<destroyed>";
            string path = transform.name;
            for (Transform parent = transform.parent; parent != null; parent = parent.parent)
            {
                path = parent.name + "/" + path;
            }

            return path;
        }

        private void WriteRadialTransform(int index, in Omni.Rendering.Radial.DrawTransform radial)
        {
            Vector3 relative = radial.RelativePositionMantissa;
            m_RadialTransformRelative[index] = new Vector4(relative.x, relative.y, relative.z, 0f);
            m_RadialTransformExponents[index] = new Vector4(
                radial.RelativePositionExponent, radial.BasisExponent, 0f,
                radial.PrecisionGuaranteed ? 1f : 0f);
            m_RadialBasisRow0[index] = radial.BasisRow0;
            m_RadialBasisRow1[index] = radial.BasisRow1;
            m_RadialBasisRow2[index] = radial.BasisRow2;
            m_RadialNormalRow0[index] = radial.NormalRow0;
            m_RadialNormalRow1[index] = radial.NormalRow1;
            m_RadialNormalRow2[index] = radial.NormalRow2;
        }

        /// <summary>
        /// 指定camera slotへ、Logical中心との差分を先に計算した位置・指数を保存します。
        /// Basisと法線は共有配列を使うため、ここでは同じpropertyの位置成分だけをcamera別化します。
        /// </summary>
        private void WriteCameraRelativeTransform(
            int cameraPacketSlot,
            int resident,
            in Omni.Rendering.Radial.DrawTransform radial)
        {
            int index = checked(cameraPacketSlot * m_Layout.InstanceCapacity + resident);
            Vector3 relative = radial.RelativePositionMantissa;
            m_CameraRelativeTransformRelative[index] = new Vector4(
                relative.x, relative.y, relative.z, 0f);
            m_CameraRelativeTransformExponents[index] = new Vector4(
                radial.RelativePositionExponent,
                radial.BasisExponent,
                0f,
                radial.PrecisionGuaranteed ? 1f : 0f);
            m_CameraRelativeFacePlaneEyeHigh[index] = default;
            m_CameraRelativeFacePlaneEyeLow[index] = default;
        }

        /// <summary>
        /// camera packetを公開する直前に、そのslot専用の位置データを準備します。
        /// packetが無効な間はBRGの論理経路を使わないため、古いslot値を描画へ公開しません。
        /// </summary>
        private bool PrepareCameraRelativeTransformData(
            int cameraPacketSlot,
            in RadialGlobalRenderSystem.SharedCameraPacket packet)
        {
            if (!packet.Enabled)
            {
                m_CameraRelativeTransformModes[cameraPacketSlot] =
                    RadialCameraRelativeTransformMode.None;
                return true;
            }

            if (packet.UsesCameraRelativeInstanceData)
            {
                if (!packet.HasLogicalCenter)
                {
                    return false;
                }

                if (m_CameraRelativeTransformModes[cameraPacketSlot] ==
                        RadialCameraRelativeTransformMode.CameraRelative &&
                    m_CameraRelativeTransformVersions[cameraPacketSlot] ==
                        m_LogicalPoseVersion &&
                    m_CameraPacketLogicalCenters[cameraPacketSlot].Equals(
                        packet.LogicalCenter))
                {
                    return true;
                }

                return TryUploadCameraRelativeTransforms(
                    cameraPacketSlot,
                    in packet.LogicalCenter);
            }

            if (m_CameraRelativeTransformModes[cameraPacketSlot] ==
                    RadialCameraRelativeTransformMode.Absolute &&
                m_CameraRelativeTransformVersions[cameraPacketSlot] ==
                    m_LogicalPoseVersion)
            {
                return true;
            }

            return TryUploadAbsoluteTransforms(cameraPacketSlot);
        }

        /// <summary>
        /// 公開中cameraのうち直前の世代と一致するものは、変更対象だけを同期します。
        /// 世代が古いcameraは全更新し、次のbeginCameraRenderingを待たず位置を反映します。
        /// </summary>
        private bool RefreshActiveCameraRelativeTransformData(List<int> changedResidents)
        {
            int previousVersion = m_LogicalPoseVersion;
            InvalidateCameraRelativeTransformData();
            for (int slot = 1; slot < m_CameraRelativeTransformModes.Length; slot++)
            {
                if (System.Threading.Volatile.Read(
                        ref m_CameraPacketSlotViewIds[slot]) == 0L)
                {
                    continue;
                }

                RadialCameraRelativeTransformMode mode = m_CameraRelativeTransformModes[slot];
                if (mode != RadialCameraRelativeTransformMode.None &&
                    m_CameraRelativeTransformVersions[slot] == previousVersion)
                {
                    if (!TryUploadChangedCameraTransforms(slot, changedResidents, mode))
                    {
                        return false;
                    }
                    continue;
                }

                switch (mode)
                {
                    case RadialCameraRelativeTransformMode.CameraRelative:
                        if (!TryUploadCameraRelativeTransforms(
                                slot,
                                in m_CameraPacketLogicalCenters[slot]))
                        {
                            return false;
                        }

                        break;
                    case RadialCameraRelativeTransformMode.Absolute:
                        if (!TryUploadAbsoluteTransforms(slot))
                        {
                            return false;
                        }

                        break;
                }
            }

            return true;
        }

        /// <summary>位置原点が同じ公開済みcameraへ、追加/変更したLogical対象だけを送ります。</summary>
        private bool TryUploadChangedCameraTransforms(int cameraPacketSlot, List<int> changedResidents,
            RadialCameraRelativeTransformMode mode)
        {
            using var profile = s_CameraRelativeUploadMarker.Auto();
            m_CameraRelativeUploadResidentScratch.Clear();
            for (int index = 0; index < changedResidents.Count; index++)
            {
                int resident = changedResidents[index];
                if (resident <= 0 || resident >= m_Layout.InstanceCapacity)
                {
                    return false;
                }
                // Native対象・削除済みslotはLogical用領域を参照しません。
                if (m_UseRadialTransform[resident] <= 0f)
                {
                    continue;
                }
                if (mode == RadialCameraRelativeTransformMode.CameraRelative)
                {
                    m_CameraRelativeJobResidents[m_CameraRelativeUploadResidentScratch.Count] = resident;
                }
                else
                {
                    int destination = checked(cameraPacketSlot * m_Layout.InstanceCapacity + resident);
                    m_CameraRelativeTransformRelative[destination] = m_RadialTransformRelative[resident];
                    m_CameraRelativeTransformExponents[destination] = m_RadialTransformExponents[resident];
                    m_CameraRelativeFacePlaneEyeHigh[destination] = default;
                    m_CameraRelativeFacePlaneEyeLow[destination] = default;
                }
                m_CameraRelativeUploadResidentScratch.Add(resident);
            }
            if (mode == RadialCameraRelativeTransformMode.CameraRelative &&
                !TryWriteCameraRelativePositions(cameraPacketSlot,
                    in m_CameraPacketLogicalCenters[cameraPacketSlot],
                    m_CameraRelativeUploadResidentScratch.Count, false, out _))
            {
                return false;
            }
            UploadCameraRelativeTransformRanges(cameraPacketSlot);
            m_CameraRelativeTransformVersions[cameraPacketSlot] = m_LogicalPoseVersion;
            return true;
        }

        private bool TryUploadCameraRelativeTransforms(
            int cameraPacketSlot,
            in Omni.Logical.Position3 logicalCenter)
        {
            using var profile = s_CameraRelativeUploadMarker.Auto();
            m_CameraRelativeUploadResidentScratch.Clear();
            int residentCount = m_Residents.Count;
            // Compare only against a complete upload of this slot and pose generation.
            // A failed calculation or partial SetData must force the next upload to include every array.
            bool uploadExponents = m_CameraRelativeTransformModes[cameraPacketSlot] !=
                RadialCameraRelativeTransformMode.CameraRelative ||
                m_CameraRelativeTransformVersions[cameraPacketSlot] != m_LogicalPoseVersion;
            m_CameraRelativeTransformVersions[cameraPacketSlot] = -1;
#if UNITY_EDITOR
            long relativeStart = MeasureRelativeCost ? CostClock() : 0;
#endif
            if (!TryWriteAllCameraRelativePositions(
                    cameraPacketSlot, in logicalCenter, ref uploadExponents, out bool ascending))
            {
                return false;
            }

#if UNITY_EDITOR
            if (relativeStart != 0)
            {
                Cost.Calculate += CostClock() - relativeStart;
                Cost.Residents += residentCount;
            }
#endif
            UploadCameraRelativeTransformRanges(cameraPacketSlot, uploadExponents, ascending);
            m_CameraPacketLogicalCenters[cameraPacketSlot] = logicalCenter;
            m_CameraRelativeTransformVersions[cameraPacketSlot] = m_LogicalPoseVersion;
            m_CameraRelativeTransformModes[cameraPacketSlot] =
                RadialCameraRelativeTransformMode.CameraRelative;
            return true;
        }

        /// <summary>これ以上の対象があるとき、camera 相対の位置をワーカーへ分けて計算します。</summary>
        private const int ParallelCameraRelativeMinimum = 256;

        /// <summary>ワーカーが一度に受け持つ件数です。</summary>
        private const int CameraRelativeJobBatchSize = 64;

        /// <summary>最後の計算を Burst が実行したか。試験と診断だけが読みます。</summary>
        internal bool LastCameraRelativeJobUsedBurst { get; private set; }

        /// <summary>
        /// 全部のLogical対象を計算し、転送する番号を集めます。
        /// 多くのslotがLogicalなら全slotを走査し(番号は昇順になる)、標準の物体が大半なら常駐一覧の番号だけを使います。
        /// </summary>
        private bool TryWriteAllCameraRelativePositions(int cameraPacketSlot,
            in Omni.Logical.Position3 logicalCenter, ref bool uploadExponents, out bool ascending)
        {
            int capacity = m_UseRadialTransform.Length;
            ascending = m_Residents.Count >= capacity / 4;
            if (!ascending)
            {
                for (int index = 0; index < m_Residents.Count; index++)
                    m_CameraRelativeJobResidents[index] = m_Residents[index].ResidentIndex;
            }

            if (!TryWriteCameraRelativePositions(cameraPacketSlot, in logicalCenter,
                    ascending ? capacity : m_Residents.Count, ascending, out bool exponentsChanged))
            {
                return false;
            }

            uploadExponents |= exponentsChanged;
#if UNITY_EDITOR
            long gatherStart = MeasureRelativeCost ? CostClock() : 0;
#endif
            if (ascending)
            {
                for (int resident = 1; resident < capacity; resident++)
                {
                    if (m_UseRadialTransform[resident] > 0f)
                        m_CameraRelativeUploadResidentScratch.Add(resident);
                }
            }
            else
            {
                foreach (Resident resident in m_Residents)
                    m_CameraRelativeUploadResidentScratch.Add(resident.ResidentIndex);
            }
#if UNITY_EDITOR
            if (gatherStart != 0) Cost.Gather += CostClock() - gatherStart;
#endif
            return true;
        }

        /// <summary>
        /// Logical減算後の位置と、交点方式のための視点を、camera slotの配列へ書きます。
        /// allSlotsが真なら先頭count個のslotを、偽ならm_CameraRelativeJobResidentsの先頭count件を処理します。
        /// どちらも同じCameraRelativeJobを使うので、値は1件ずつ計算したときと同じです。
        /// </summary>
        private bool TryWriteCameraRelativePositions(int cameraPacketSlot,
            in Omni.Logical.Position3 logicalCenter, int count, bool allSlots, out bool exponentsChanged)
        {
            exponentsChanged = false;
            if (count == 0) return true;
            var job = new CameraRelativeJob
            {
                AllSlots = allSlots,
                Center = logicalCenter,
                Offset = checked(cameraPacketSlot * m_Layout.InstanceCapacity),
                Residents = m_CameraRelativeJobResidents,
                UseRadial = m_UseRadialTransform,
                Poses = m_LogicalPoseByResident,
                Bases = m_FacePlaneBasisByResident,
                SharedExponents = m_RadialTransformExponents,
                Relative = m_CameraRelativeTransformRelative,
                Exponents = m_CameraRelativeTransformExponents,
                EyeHigh = m_CameraRelativeFacePlaneEyeHigh,
                EyeLow = m_CameraRelativeFacePlaneEyeLow,
                Statuses = m_CameraRelativeJobStatuses,
            };
            if ((allSlots ? m_Residents.Count : count) >= ParallelCameraRelativeMinimum)
                job.Schedule(count, CameraRelativeJobBatchSize).Complete();
            else
                job.Run(count);

            LastCameraRelativeJobUsedBurst =
                (m_CameraRelativeJobStatuses[0] & CameraRelativeJob.ManagedExecution) == 0;
            int unprepared = 0;
            for (int index = 0; index < count; index++)
            {
                int status = m_CameraRelativeJobStatuses[index] & ~CameraRelativeJob.ManagedExecution;
                if (status == CameraRelativeJob.Failed) return false;
                exponentsChanged |= (status & CameraRelativeJob.ExponentChanged) != 0;
                if ((status & CameraRelativeJob.BasisUnprepared) != 0)
                {
                    m_CameraRelativeJobResidents[unprepared++] =
                        allSlots ? index : m_CameraRelativeJobResidents[index];
                }
            }

            if (unprepared == 0) return true;
            // 逆行列を作るのは基底が変わったときだけ。準備してから、その対象の視点だけを計算し直す。
            PrepareFacePlaneBases(unprepared);
            job.AllSlots = false;
            if (unprepared >= ParallelCameraRelativeMinimum)
                job.Schedule(unprepared, CameraRelativeJobBatchSize).Complete();
            else
                job.Run(unprepared);
            for (int index = 0; index < unprepared; index++)
            {
                int status = m_CameraRelativeJobStatuses[index] & ~CameraRelativeJob.ManagedExecution;
                if (status == CameraRelativeJob.Failed ||
                    (status & CameraRelativeJob.BasisUnprepared) != 0) return false;
            }

            return true;
        }

        /// <summary>
        /// 基底だけで決まる逆行列を作ります。基底が変わらない間は使い回します(カメラが動いても基底は変わらない)。
        /// 対数と平方根を含むため、機種による丸めの差を入れないようBurstの外で計算します。
        /// </summary>
        private void PrepareFacePlaneBases(int count)
        {
            if (count >= ParallelCameraRelativeMinimum)
            {
                System.Threading.Tasks.Parallel.For(0, count, PrepareFacePlaneBasis);
                return;
            }

            for (int index = 0; index < count; index++) PrepareFacePlaneBasis(index);
        }

        private void PrepareFacePlaneBasis(int index)
        {
            int resident = m_CameraRelativeJobResidents[index];
            m_FacePlaneBasisByResident[resident] =
                Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(m_LogicalPoseByResident[resident].Basis);
        }

        /// <summary>
        /// camera中心との差をLogicalのまま求め、位置の仮数・指数と、物体座標で表した視点の上位・下位を書きます。
        /// 対象ごとに書き込む場所が別で、互いの値を読まないため、並行に実行できます。
        /// </summary>
        [BurstCompile(FloatMode = FloatMode.Strict)]
        private struct CameraRelativeJob : IJobParallelFor
        {
            internal const byte Failed = 0;
            internal const byte Written = 1;
            internal const byte ExponentChanged = 2;
            internal const byte BasisUnprepared = 4;
            internal const byte ManagedExecution = 128;

            public bool AllSlots;
            public Omni.Logical.Position3 Center;
            public int Offset;
            [ReadOnly] public NativeArray<int> Residents;
            [ReadOnly] public NativeArray<float> UseRadial;
            [ReadOnly] public NativeArray<Omni.Logical.RenderPose> Poses;
            [ReadOnly] public NativeArray<Omni.Rendering.Radial.FacePlaneEyeObject.PreparedBasis> Bases;
            [ReadOnly] public NativeArray<Vector4> SharedExponents;
            [NativeDisableParallelForRestriction] public NativeArray<Vector4> Relative;
            [NativeDisableParallelForRestriction] public NativeArray<Vector4> Exponents;
            [NativeDisableParallelForRestriction] public NativeArray<Vector4> EyeHigh;
            [NativeDisableParallelForRestriction] public NativeArray<Vector4> EyeLow;
            [WriteOnly] public NativeArray<byte> Statuses;

            public void Execute(int index)
            {
                byte status = Write(AllSlots ? index : Residents[index]);
                if (index == 0) MarkManagedExecution(ref status);
                Statuses[index] = status;
            }

            [BurstDiscard]
            private static void MarkManagedExecution(ref byte status) => status |= ManagedExecution;

            private byte Write(int resident)
            {
                // 予約番号0、空き、標準の物体は、Logical用の領域を使いません。
                if (resident <= 0 || !(UseRadial[resident] > 0f)) return Written;
                Omni.Logical.RenderPose pose = Poses[resident];
                if (!pose.TryGetRelative(Center, out Omni.Logical.Vector3 relative) ||
                    !Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(
                        relative, out Vector3 mantissa, out float exponent))
                {
                    return Failed;
                }

                // 基底・法線の検証済み指数を保持し、位置成分だけをcamera原点へ変換します。
                int destination = Offset + resident;
                Vector4 exponents = SharedExponents[resident];
                exponents.x = exponent;
                byte status = Written;
                if (!Exponents[destination].Equals(exponents)) status |= ExponentChanged;
                Relative[destination] = new Vector4(mantissa.x, mantissa.y, mantissa.z, 0f);
                Exponents[destination] = exponents;

                // 交点方式が面までの距離を物体座標で測るための値。作れない物(退化した基底、範囲外)は 0 にして、
                // GPU は最も近い頂点から測る交点方式(最も近い頂点の相対位置)へ戻る。
                Omni.Rendering.Radial.FacePlaneEyeObject.PreparedBasis prepared = Bases[resident];
                if (!prepared.Matches(in pose.Basis)) return (byte)(status | BasisUnprepared);
                Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                    in prepared, in relative, out Vector4 eyeHigh, out Vector4 eyeLow);
                EyeHigh[destination] = eyeHigh;
                EyeLow[destination] = eyeLow;
                return status;
            }
        }

        private bool TryUploadAbsoluteTransforms(int cameraPacketSlot)
        {
            m_CameraRelativeTransformVersions[cameraPacketSlot] = -1;
            m_CameraRelativeUploadResidentScratch.Clear();
            foreach (Resident resident in m_Residents)
            {
                int residentIndex = resident.ResidentIndex;
                if (residentIndex <= 0 || residentIndex >= m_Layout.InstanceCapacity)
                {
                    return false;
                }

                int destination = checked(
                    cameraPacketSlot * m_Layout.InstanceCapacity + residentIndex);
                m_CameraRelativeTransformRelative[destination] =
                    m_RadialTransformRelative[residentIndex];
                m_CameraRelativeTransformExponents[destination] =
                    m_RadialTransformExponents[residentIndex];
                m_CameraRelativeFacePlaneEyeHigh[destination] = default;
                m_CameraRelativeFacePlaneEyeLow[destination] = default;
                m_CameraRelativeUploadResidentScratch.Add(residentIndex);
            }

            UploadCameraRelativeTransformRanges(cameraPacketSlot);
            m_CameraRelativeTransformVersions[cameraPacketSlot] = m_LogicalPoseVersion;
            m_CameraRelativeTransformModes[cameraPacketSlot] =
                RadialCameraRelativeTransformMode.Absolute;
            return true;
        }

        private void UploadCameraRelativeTransformRanges(
            int cameraPacketSlot, bool uploadExponents = true, bool ascending = false)
        {
            if (m_CameraRelativeUploadResidentScratch.Count == 0)
            {
                return;
            }

#if UNITY_EDITOR
            long uploadStart = MeasureRelativeCost ? CostClock() : 0;
#endif
            if (!ascending) m_CameraRelativeUploadResidentScratch.Sort();
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeTransformRelative,
                m_Layout.GetCameraRelativeTransformRelativeOffset(cameraPacketSlot),
                cameraPacketSlot,
                m_CameraRelativeUploadResidentScratch);
            if (uploadExponents)
            {
                UploadCameraRelativeArrayRanges(
                    m_CameraRelativeTransformExponents,
                    m_Layout.GetCameraRelativeTransformExponentsOffset(cameraPacketSlot),
                    cameraPacketSlot,
                    m_CameraRelativeUploadResidentScratch);
            }
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeFacePlaneEyeHigh,
                m_Layout.GetFacePlaneEyeObjectHighOffset(cameraPacketSlot),
                cameraPacketSlot,
                m_CameraRelativeUploadResidentScratch);
            UploadCameraRelativeArrayRanges(
                m_CameraRelativeFacePlaneEyeLow,
                m_Layout.GetFacePlaneEyeObjectLowOffset(cameraPacketSlot),
                cameraPacketSlot,
                m_CameraRelativeUploadResidentScratch);
            System.Threading.Interlocked.Increment(
                ref m_CameraRelativeTransformUploadCount);
            System.Threading.Interlocked.Add(
                ref m_CameraRelativeTransformUploadBytes,
                checked((long)m_CameraRelativeUploadResidentScratch.Count *
                    sizeof(float) * 4 * (uploadExponents ? 4 : 3)));
#if UNITY_EDITOR
            if (uploadStart != 0) Cost.Upload += CostClock() - uploadStart;
#endif
        }

        private void InvalidateCameraRelativeTransformData()
        {
            m_LogicalPoseVersion = m_LogicalPoseVersion == int.MaxValue
                ? 1
                : m_LogicalPoseVersion + 1;
        }

        /// <summary>camera破棄または転送失敗後にslotのCPU側所有権を破棄します。</summary>
        private void ClearCameraRelativeTransformSlot(int cameraPacketSlot)
        {
            if (m_CameraRelativeTransformRelative.IsCreated)
            {
                int offset = checked(cameraPacketSlot * m_Layout.InstanceCapacity);
                for (int resident = 0; resident < m_Layout.InstanceCapacity; resident++)
                {
                    m_CameraRelativeTransformRelative[offset + resident] = default;
                    m_CameraRelativeTransformExponents[offset + resident] = default;
                    m_CameraRelativeFacePlaneEyeHigh[offset + resident] = default;
                    m_CameraRelativeFacePlaneEyeLow[offset + resident] = default;
                }
            }

            m_CameraPacketLogicalCenters[cameraPacketSlot] = default;
            m_CameraRelativeTransformVersions[cameraPacketSlot] = 0;
            m_CameraRelativeTransformModes[cameraPacketSlot] =
                RadialCameraRelativeTransformMode.None;
        }

        private void UploadAllResidentData()
        {
            var zero = new NativeArray<uint>(
                RadialSceneBatchGpuLayout.HeaderByteCount / sizeof(uint), Allocator.Temp);
            try { m_Buffer.SetData(zero); } finally { zero.Dispose(); }
            var cameraPacketZero = new NativeArray<Vector4>(
                RadialSceneBatchGpuLayout.CameraPacketCapacity *
                    RadialSceneBatchGpuLayout.CameraPacketVectorCount,
                Allocator.Temp);
            try
            {
                UploadArray(cameraPacketZero, m_Layout.CameraPacketOffset);
            }
            finally
            {
                cameraPacketZero.Dispose();
            }
            UploadTransformData();
            UploadArray(m_LightmapScaleOffset, m_Layout.LightmapScaleOffsetOffset);
            UploadArray(m_SphericalHarmonics, m_Layout.SphericalHarmonicsOffset);
            UploadRadialData();
        }

        private void UploadTransformData()
        {
            UploadArray(m_ObjectToWorld, m_Layout.ObjectToWorldOffset);
            UploadArray(m_WorldToObject, m_Layout.WorldToObjectOffset);
            UploadArray(m_PreviousObjectToWorld, m_Layout.PreviousObjectToWorldOffset);
            UploadArray(m_PreviousWorldToObject, m_Layout.PreviousWorldToObjectOffset);
        }

        private bool UploadTransformData(List<int> residents)
        {
            if (ShouldUseFullUpload(residents.Count))
            {
                UploadTransformData();
                return true;
            }

            UploadArrayRanges(m_ObjectToWorld, m_Layout.ObjectToWorldOffset, residents);
            UploadArrayRanges(m_WorldToObject, m_Layout.WorldToObjectOffset, residents);
            UploadArrayRanges(
                m_PreviousObjectToWorld,
                m_Layout.PreviousObjectToWorldOffset,
                residents);
            UploadArrayRanges(
                m_PreviousWorldToObject,
                m_Layout.PreviousWorldToObjectOffset,
                residents);
            return false;
        }

        private void UploadRadialData()
        {
            UploadArray(m_UseRadialTransform, m_Layout.RadialUseTransformOffset);
            UploadArray(m_RadialTransformRelative, m_Layout.RadialTransformRelativeOffset);
            UploadArray(m_RadialTransformExponents, m_Layout.RadialTransformExponentsOffset);
            UploadArray(
                m_CameraRelativeTransformRelative,
                m_Layout.CameraRelativeTransformRelativeOffset);
            UploadArray(
                m_CameraRelativeTransformExponents,
                m_Layout.CameraRelativeTransformExponentsOffset);
            UploadArray(
                m_CameraRelativeFacePlaneEyeHigh,
                m_Layout.FacePlaneEyeObjectHighOffset);
            UploadArray(
                m_CameraRelativeFacePlaneEyeLow,
                m_Layout.FacePlaneEyeObjectLowOffset);
            UploadArray(m_RadialBasisRow0, m_Layout.RadialBasisRow0Offset);
            UploadArray(m_RadialBasisRow1, m_Layout.RadialBasisRow1Offset);
            UploadArray(m_RadialBasisRow2, m_Layout.RadialBasisRow2Offset);
            UploadArray(m_RadialNormalRow0, m_Layout.RadialNormalRow0Offset);
            UploadArray(m_RadialNormalRow1, m_Layout.RadialNormalRow1Offset);
            UploadArray(m_RadialNormalRow2, m_Layout.RadialNormalRow2Offset);
            UploadArray(m_UseRigidAnchor, m_Layout.RadialUseRigidAnchorOffset);
            UploadArray(m_LabelVisible, m_Layout.RadialLabelVisibleOffset);
        }

        private bool UploadRadialData(
            List<int> radialResidents,
            List<int> logicalResidents,
            List<int> basisResidents)
        {
            bool full = ShouldUseFullUpload(radialResidents.Count);
#if UNITY_EDITOR
            // 計測試作。連続範囲は各配列を1回で送れる。カメラ差分は姿勢更新時に送信済み。
            if (full && ProbeContiguousRadialUpload && HasSingleRange(radialResidents) &&
                HasSingleRange(logicalResidents) && HasSingleRange(basisResidents))
                full = false;
#endif
            if (full)
            {
                UploadRadialData();
                return true;
            }

            // exponent vectorは位置指数とbasis指数を共有するため、Radial変更の和集合へ1回送ります。
            UploadArrayRanges(
                m_RadialTransformExponents,
                m_Layout.RadialTransformExponentsOffset,
                radialResidents);
            if (logicalResidents.Count > 0)
            {
                UploadArrayRanges(
                    m_RadialTransformRelative,
                    m_Layout.RadialTransformRelativeOffset,
                    logicalResidents);
            }

            if (basisResidents.Count > 0)
            {
                UploadArrayRanges(m_RadialBasisRow0, m_Layout.RadialBasisRow0Offset, basisResidents);
                UploadArrayRanges(m_RadialBasisRow1, m_Layout.RadialBasisRow1Offset, basisResidents);
                UploadArrayRanges(m_RadialBasisRow2, m_Layout.RadialBasisRow2Offset, basisResidents);
                UploadArrayRanges(m_RadialNormalRow0, m_Layout.RadialNormalRow0Offset, basisResidents);
                UploadArrayRanges(m_RadialNormalRow1, m_Layout.RadialNormalRow1Offset, basisResidents);
                UploadArrayRanges(m_RadialNormalRow2, m_Layout.RadialNormalRow2Offset, basisResidents);
            }

            return false;
        }

#if UNITY_EDITOR
        // DrainDirty がスロット順に重複を除いて返す集合と、その部分列だけを渡す。
        private static bool HasSingleRange(List<int> slots) =>
            slots.Count < 2 || slots[slots.Count - 1] - slots[0] == slots.Count - 1;
#endif

        private bool ShouldUseFullUpload(int changedResidentCount) =>
            changedResidentCount > 0 &&
            changedResidentCount * 2 >= m_Layout.InstanceCapacity;

        private void UploadArrayRanges<T>(
            NativeArray<T> source,
            int byteOffset,
            List<int> sortedResidents)
            where T : struct
        {
            int rangeStart = sortedResidents[0];
            int rangeLength = 1;
            for (int index = 1; index < sortedResidents.Count; index++)
            {
                int resident = sortedResidents[index];
                if (resident == rangeStart + rangeLength)
                {
                    rangeLength++;
                    continue;
                }

                UploadArrayRange(source, byteOffset, rangeStart, rangeLength);
                rangeStart = resident;
                rangeLength = 1;
            }

            UploadArrayRange(source, byteOffset, rangeStart, rangeLength);
        }

        private void UploadArrayRange<T>(
            NativeArray<T> source,
            int byteOffset,
            int residentStart,
            int residentCount)
            where T : struct
        {
            int elementByteCount = UnsafeUtility.SizeOf<T>();
            int wordsPerElement = elementByteCount / sizeof(uint);
            NativeArray<uint> words = source.Reinterpret<uint>(elementByteCount);
            int sourceWordStart = residentStart * wordsPerElement;
            int destinationWordStart =
                (byteOffset / sizeof(uint)) + sourceWordStart;
            m_Buffer.SetData(
                words,
                sourceWordStart,
                destinationWordStart,
                residentCount * wordsPerElement);
#if UNITY_EDITOR
            if (MeasureRelativeCost)
            {
                Cost.ResidentBytes += (long)residentCount * elementByteCount;
                Cost.ResidentCalls++;
            }
#endif
        }

        /// <summary>
        /// camera slot内の連続resident範囲だけを転送します。sourceは全camera分を平坦化した
        /// 配列なので、source offsetとGPU destination offsetを独立して計算します。
        /// </summary>
        private void UploadCameraRelativeArrayRanges(
            NativeArray<Vector4> source,
            int byteOffset,
            int cameraPacketSlot,
            List<int> sortedResidents)
        {
            int rangeStart = sortedResidents[0];
            int rangeLength = 1;
            for (int index = 1; index < sortedResidents.Count; index++)
            {
                int resident = sortedResidents[index];
                if (resident == rangeStart + rangeLength)
                {
                    rangeLength++;
                    continue;
                }

                UploadCameraRelativeArrayRange(
                    source, byteOffset, cameraPacketSlot, rangeStart, rangeLength);
                rangeStart = resident;
                rangeLength = 1;
            }

            UploadCameraRelativeArrayRange(
                source, byteOffset, cameraPacketSlot, rangeStart, rangeLength);
        }

        private void UploadCameraRelativeArrayRange(
            NativeArray<Vector4> source,
            int byteOffset,
            int cameraPacketSlot,
            int residentStart,
            int residentCount)
        {
            const int elementByteCount = sizeof(float) * 4;
            const int wordsPerElement = elementByteCount / sizeof(uint);
            NativeArray<uint> words = source.Reinterpret<uint>(elementByteCount);
            int sourceWordStart = checked(
                (cameraPacketSlot * m_Layout.InstanceCapacity + residentStart) *
                wordsPerElement);
            int destinationWordStart = checked(
                byteOffset / sizeof(uint) + residentStart * wordsPerElement);
#if UNITY_EDITOR
            long setStart = MeasureRelativeCost ? CostClock() : 0;
#endif
            m_Buffer.SetData(
                words,
                sourceWordStart,
                destinationWordStart,
                residentCount * wordsPerElement);
#if UNITY_EDITOR
            if (setStart != 0)
            {
                Cost.SetData += CostClock() - setStart;
                Cost.SetDataCalls++;
            }
#endif
        }

        private void UploadArray<T>(NativeArray<T> source, int byteOffset) where T : struct
        {
            NativeArray<uint> words = source.Reinterpret<uint>(UnsafeUtility.SizeOf<T>());
            m_Buffer.SetData(words, 0, byteOffset / sizeof(uint), words.Length);
#if UNITY_EDITOR
            if (MeasureRelativeCost)
            {
                Cost.ResidentBytes += (long)words.Length * sizeof(uint);
                Cost.ResidentCalls++;
            }
#endif
        }

        /// <summary>明示的解除時だけ元Renderer状態を復元します。</summary>
        private void DisposeResources(bool restoreRenderers)
        {
            UnsubscribeChangeEvents();
            foreach (RadialSceneBatchVisibilityRelay relay in m_VisibilityRelays)
            {
                if (relay == null) continue;
                relay.Detach();
                if (Application.isPlaying) UnityEngine.Object.Destroy(relay);
                else UnityEngine.Object.DestroyImmediate(relay);
            }
            m_VisibilityRelays.Clear();
            m_VisibilityRelayIndex.Clear();

            if (restoreRenderers)
            {
                RestoreRendererOwnership();
            }
            else
            {
                m_Ownership.Clear();
                m_PendingOwnership.Clear();
            }
            if (m_Group != null)
            {
                for (int index = 0; index < m_CameraBatchIds.Length; index++)
                {
                    if (m_CameraBatchIds[index] != BatchID.Null)
                    {
                        m_Group.RemoveBatch(m_CameraBatchIds[index]);
                    }
                }
            }

            foreach (var id in m_MaterialIds.Values) m_Group?.UnregisterMaterial(id);
            foreach (var id in m_MeshIds.Values) m_Group?.UnregisterMesh(id);
            m_MaterialIds.Clear(); m_MeshIds.Clear();
            m_Group?.Dispose(); m_Group = null;
            this.m_RuntimeMaterialCache?.Dispose(); this.m_RuntimeMaterialCache = null;
            this.m_LightmapMaterialCache?.Dispose(); this.m_LightmapMaterialCache = null;
            m_Buffer?.Dispose(); m_Buffer = null;
            if (m_CameraPacketUpload.IsCreated) m_CameraPacketUpload.Dispose();
            m_CameraBatchIds = Array.Empty<BatchID>();
            System.Threading.Volatile.Write(ref m_CurrentRenderingCameraPacketSlot, 0);
            m_CameraPacketSlots.Clear();
            Array.Clear(m_CameraPacketSlotViewIds, 0, m_CameraPacketSlotViewIds.Length);
            Array.Clear(m_CameraPacketSlotCameras, 0, m_CameraPacketSlotCameras.Length);
            Array.Clear(
                m_CameraPacketSlotSuppressComparisonTargets,
                0,
                m_CameraPacketSlotSuppressComparisonTargets.Length);
            Array.Clear(
                m_CameraPacketLogicalCenters,
                0,
                m_CameraPacketLogicalCenters.Length);
            Array.Clear(
                m_CameraRelativeTransformVersions,
                0,
                m_CameraRelativeTransformVersions.Length);
            Array.Clear(
                m_CameraRelativeTransformModes,
                0,
                m_CameraRelativeTransformModes.Length);
            m_CameraPacketOverflowCount = 0;
            m_CameraRelativeTransferFailureLogged = false;
            m_CameraRelativeTransformUploadCount = 0;
            m_CameraRelativeTransformUploadBytes = 0;
            m_LogicalPoseVersion = 0;
            if (m_Transforms.isCreated) m_Transforms.Dispose();
            DisposeArray(ref m_ObjectToWorld); DisposeArray(ref m_WorldToObject);
            DisposeArray(ref m_PreviousObjectToWorld); DisposeArray(ref m_PreviousWorldToObject);
            DisposeArray(ref m_LightmapScaleOffset); DisposeArray(ref m_SphericalHarmonics);
            DisposeArray(ref m_UseRadialTransform); DisposeArray(ref m_RadialTransformRelative);
            DisposeArray(ref m_RadialTransformExponents); DisposeArray(ref m_RadialBasisRow0);
            DisposeArray(ref m_CameraRelativeTransformRelative);
            DisposeArray(ref m_CameraRelativeTransformExponents);
            DisposeArray(ref m_CameraRelativeFacePlaneEyeHigh);
            DisposeArray(ref m_CameraRelativeFacePlaneEyeLow);
            DisposeArray(ref m_RadialBasisRow1); DisposeArray(ref m_RadialBasisRow2);
            DisposeArray(ref m_RadialNormalRow0); DisposeArray(ref m_RadialNormalRow1);
            DisposeArray(ref m_RadialNormalRow2); DisposeArray(ref m_UseRigidAnchor);
            DisposeArray(ref m_LabelVisible); DisposeArray(ref m_LocalBoundsCenter);
            DisposeArray(ref m_LocalBoundsExtents); DisposeArray(ref m_Instances);
            DisposeArray(ref m_Batches); DisposeArray(ref m_BatchInstanceIds); DisposeCullingScratch();
            DisposeArray(ref m_TransformChanged);
            if (m_StaticBatchResidents.IsCreated) m_StaticBatchResidents.Dispose();
            m_StaticBatchResidents = default;
            DisposeArray(ref m_TransformChangedResidents);
            DisposeArray(ref m_TransformResidentIndices);
            m_Residents.Clear();
            m_ResidentListIndex.Clear();
            m_Dependents.Clear();
            foreach (List<ulong> keys in m_DependencyKeysByResident.Values)
            {
                keys.Clear();
                m_DependencyKeyListPool.Push(keys);
            }

            m_DependencyKeysByResident.Clear();
            m_DirtyResidents.Clear();
            m_DirtyDependencyResidents.Clear();
            m_LogicalPoseChangedResidentScratch.Clear();
            m_DrawReferences.Clear();
            ResetResidentRenderers(Array.Empty<MeshRenderer>());
            m_MeshByResident = Array.Empty<Mesh>();
            m_PreciseRendererByResident = Array.Empty<MeshRenderer>();
            DisposeArray(ref m_LogicalPoseByResident);
            DisposeArray(ref m_FacePlaneBasisByResident);
            DisposeArray(ref m_CameraRelativeJobResidents);
            DisposeArray(ref m_CameraRelativeJobStatuses);
            m_VisibilityRelayByResident =
                Array.Empty<RadialSceneBatchVisibilityRelay>();
            m_TransformIndexByResident = Array.Empty<int>();
        }

        /// <summary>
        /// Rendererの抑止(persistent suppression lease・warp除外)を解放し、
        /// forceRenderingOffを含めて即座に通常描画へ戻します。Native BRGリソースの
        /// 解放とは独立して、QuiesceForEditorSceneTransitionから同期的に呼べるよう
        /// DisposeResourcesから切り出しています。Scene破棄前にRendererの見た目を
        /// 戻す契約は、culling callbackが空になるまで待つ必要がありません。
        /// </summary>
        private void RestoreRendererOwnership()
        {
            foreach (RendererOwnership ownership in m_Ownership)
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(ownership.Lease);
                if (ownership.Renderer != null)
                {
                    RadialGlobalRenderSystem.SetWarpExcluded(ownership.Renderer, false);
                }
            }

            m_Ownership.Clear();
            m_PendingOwnership.Clear();
        }

        /// <summary>
        /// 自動Fallbackせず描画停止状態へ遷移し、診断を一度だけ出します。
        /// </summary>
        /// <remarks>
        /// BRGは自身を止めますが、抑止していた元Renderer（forceRenderingOff）は必ず解放予約します。
        /// 解放しないと「BRGも元Rendererも描かない」＝完全に見えなくなる状態が、次のリビルドまで
        /// 固定化してしまいます。ただしこのメソッドはネイティブculling callback（PerformCulling、
        /// main threadとは限らない）から呼ばれ得るため、<see cref="RestoreRendererOwnership"/>
        /// （Renderer.forceRenderingOffを書くUnity Object API、main thread専用）を直接は呼ばず、
        /// フラグだけを立てます。実際の解放は<see cref="FlushPendingFaultRecovery"/>が
        /// main thread保証のある<c>RadialSceneBatchRendererService.Tick()</c>から行います。
        /// </remarks>
        private void EnterFatalFault(string reason, int instanceIndex = -1, int batchIndex = -1)
        {
            m_State = (int)RadialBatchBackendState.Faulted;
            System.Threading.Volatile.Write(ref m_PendingFaultRecovery, true);
            if (m_FaultLogged) return;
            m_FaultLogged = true;
            Debug.LogError(
                $"[Omni][Scene BRG] Fatal fault; drawing remains stopped. " +
                $"Scene={SceneManager.GetActiveScene().name}, Batch={batchIndex}, " +
                $"Instance={instanceIndex}, Reason={reason}");
        }

        /// <summary>
        /// <see cref="EnterFatalFault"/>が予約したRenderer所有権解放を、main thread側で実行します。
        /// 予約が無ければ何もしません（毎frame呼んでも安価です）。
        /// </summary>
        internal void FlushPendingFaultRecovery()
        {
            if (m_Disposed)
            {
                return;
            }

            if (!System.Threading.Volatile.Read(ref m_PendingFaultRecovery))
            {
                return;
            }

            System.Threading.Volatile.Write(ref m_PendingFaultRecovery, false);
            RestoreRendererOwnership();
        }

        private static SceneInstanceData CreateInstanceData(
            MeshRenderer renderer, Bounds localBounds, Matrix4x4 matrix, bool flipWinding)
        {
            TransformBounds(localBounds.center, localBounds.extents, matrix,
                out Vector3 center, out Vector3 extents);
            return new SceneInstanceData
            {
                Center = center,
                Extents = extents,
                ObjectEntityId = renderer.gameObject.GetEntityId(),
                Enabled = renderer.enabled && renderer.gameObject.activeInHierarchy ? (byte)1 : (byte)0,
                FlipWinding = flipWinding ? (byte)1 : (byte)0
            };
        }

        private static void TransformBounds(
            Vector3 center, Vector3 extents, Matrix4x4 matrix,
            out Vector3 worldCenter, out Vector3 worldExtents)
        {
            worldCenter = matrix.MultiplyPoint3x4(center);
            worldExtents = new Vector3(
                Mathf.Abs(matrix.m00) * extents.x + Mathf.Abs(matrix.m01) * extents.y + Mathf.Abs(matrix.m02) * extents.z,
                Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y + Mathf.Abs(matrix.m12) * extents.z,
                Mathf.Abs(matrix.m20) * extents.x + Mathf.Abs(matrix.m21) * extents.y + Mathf.Abs(matrix.m22) * extents.z);
        }

        private static NativeArray<T> NewArray<T>(int length) where T : struct =>
            new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.ClearMemory);

        private static void DisposeArray<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
            array = default;
        }

        [BurstCompile]
        private struct UpdateTransformsJob : IJobParallelForTransform
        {
            [NativeDisableParallelForRestriction] public NativeArray<RadialPackedMatrix> ObjectToWorld;
            [NativeDisableParallelForRestriction] public NativeArray<RadialPackedMatrix> WorldToObject;
            [NativeDisableParallelForRestriction] public NativeArray<RadialPackedMatrix> PreviousObjectToWorld;
            [NativeDisableParallelForRestriction] public NativeArray<RadialPackedMatrix> PreviousWorldToObject;
            [ReadOnly] public NativeArray<Vector3> LocalBoundsCenter;
            [ReadOnly] public NativeArray<Vector3> LocalBoundsExtents;
            [NativeDisableParallelForRestriction] public NativeArray<SceneInstanceData> Instances;
            [ReadOnly] public NativeParallelHashSet<int>.ReadOnly StaticBatchResidents;
            [NativeDisableParallelForRestriction] public NativeArray<int> Changed;
            [NativeDisableParallelForRestriction] public NativeArray<byte> ChangedResidents;
            [ReadOnly] public NativeArray<int> TransformResidentIndices;

            /// <summary>前回の更新からTime.frameCountが進んだかどうかです。</summary>
            public bool NewFrame;

            public void Execute(int index, TransformAccess transform)
            {
                int resident = TransformResidentIndices[index];
                if (!StaticBatchResidents.Contains(resident))
                {
                    UpdateResident(resident, transform.localToWorldMatrix);
                }
            }

            public void UpdateResident(int resident, Matrix4x4 matrix)
            {
                RadialPackedMatrix packed = RadialPackedMatrix.FromMatrix(in matrix);
                if (PackedEquals(ObjectToWorld[resident], packed))
                {
                    // 前フレームに動いて止まったresidentは、フレームが進んだ最初の更新で
                    // 前フレーム行列を現在へ揃えます。揃えないと、HasMotionのdrawが止まった
                    // 物体へ移動時の速度を書き続けます（RENDER-BRG-MV-001）。
                    if (NewFrame && !PackedEquals(PreviousObjectToWorld[resident], packed))
                    {
                        PreviousObjectToWorld[resident] = ObjectToWorld[resident];
                        PreviousWorldToObject[resident] = WorldToObject[resident];
                        ChangedResidents[resident] = 1;
                        Changed[0] = 1;
                        return;
                    }

                    ChangedResidents[resident] = 0;
                    return;
                }
                ChangedResidents[resident] = 1;
                // 同じフレーム内で再び動いた場合は、前フレーム行列をフレーム開始時のまま保ちます。
                if (NewFrame)
                {
                    PreviousObjectToWorld[resident] = ObjectToWorld[resident];
                    PreviousWorldToObject[resident] = WorldToObject[resident];
                }
                ObjectToWorld[resident] = packed;
                Matrix4x4 inverse = matrix.inverse;
                WorldToObject[resident] = RadialPackedMatrix.FromMatrix(in inverse);
                TransformBoundsJob(LocalBoundsCenter[resident], LocalBoundsExtents[resident], matrix,
                    out Vector3 center, out Vector3 extents);
                SceneInstanceData data = Instances[resident];
                data.Center = center; data.Extents = extents;
                Instances[resident] = data;
                Changed[0] = 1;
            }

            // Vector4.operator == の近似比較では微小な移動を GPU と境界へ反映できない。
            private static bool PackedEquals(RadialPackedMatrix left, RadialPackedMatrix right) =>
                left.Packed0.Equals(right.Packed0) && left.Packed1.Equals(right.Packed1) &&
                left.Packed2.Equals(right.Packed2);

            private static void TransformBoundsJob(
                Vector3 center, Vector3 extents, Matrix4x4 matrix,
                out Vector3 worldCenter, out Vector3 worldExtents)
            {
                worldCenter = matrix.MultiplyPoint3x4(center);
                worldExtents = new Vector3(
                    Mathf.Abs(matrix.m00) * extents.x + Mathf.Abs(matrix.m01) * extents.y + Mathf.Abs(matrix.m02) * extents.z,
                    Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y + Mathf.Abs(matrix.m12) * extents.z,
                    Mathf.Abs(matrix.m20) * extents.x + Mathf.Abs(matrix.m21) * extents.y + Mathf.Abs(matrix.m22) * extents.z);
            }
        }
    }
}
