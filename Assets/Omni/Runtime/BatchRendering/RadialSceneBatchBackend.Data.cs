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
        /// <summary>
        /// TransformをBurst比較し、変更residentの変更属性だけをCPU/GPUへcommitします。
        /// </summary>
        public bool UpdateResidentData()
        {
            if (!IsActive || m_Disposed || !m_Transforms.isCreated) return false;
            m_TransformChanged[0] = 0;
            JobHandle handle = new UpdateTransformsJob
            {
                ObjectToWorld = m_ObjectToWorld,
                WorldToObject = m_WorldToObject,
                PreviousObjectToWorld = m_PreviousObjectToWorld,
                PreviousWorldToObject = m_PreviousWorldToObject,
                LocalBoundsCenter = m_LocalBoundsCenter,
                LocalBoundsExtents = m_LocalBoundsExtents,
                Instances = m_Instances,
                StaticFlags = m_StaticFlags,
                Changed = m_TransformChanged,
                ChangedResidents = m_TransformChangedResidents,
                TransformResidentIndices = m_TransformResidentIndices,
            }.Schedule(m_Transforms);
            handle.Complete();

            bool nativeTransformChanged = m_TransformChanged[0] != 0;
            if (nativeTransformChanged && !MarkNativeTransformChangesDirty())
            {
                return false;
            }

            if (!UpdateLogicalResidents(nativeTransformChanged))
            {
                return false;
            }

            if (m_ResidentStateIndex.DrainDirty(m_DirtyResidentScratch) == 0)
            {
                return false;
            }

            m_TransformUploadResidentScratch.Clear();
            m_RadialUploadResidentScratch.Clear();
            m_LogicalUploadResidentScratch.Clear();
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
                    m_LogicalUploadResidentScratch.Add(record.Handle.Slot);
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
                    m_LogicalUploadResidentScratch,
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
            for (int index = 0; index < m_Transforms.length; index++)
            {
                int residentIndex = m_TransformResidentIndices[index];
                if (m_TransformChangedResidents[residentIndex] == 0)
                {
                    continue;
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
        private bool UpdateLogicalResidents(bool nativeTransformChanged)
        {
            if (nativeTransformChanged)
            {
                foreach (LogicalResident resident in m_LogicalResidents)
                {
                    if (m_TransformChangedResidents[resident.ResidentIndex] != 0)
                    {
                        m_DirtyLogicalResidents.Add(resident.ResidentIndex);
                    }
                }
            }

            if (m_DirtyLogicalResidents.Count == 0)
            {
                return true;
            }

            foreach (int residentIndex in m_DirtyLogicalResidents)
            {
                m_LogicalPoseResolutionCount++;
                MeshRenderer renderer =
                    residentIndex > 0 &&
                    residentIndex < m_LogicalRendererByResident.Length
                        ? m_LogicalRendererByResident[residentIndex]
                        : null;
                if (renderer == null)
                {
                    EnterFatalFault(
                        "Logical resident Renderer was destroyed after registration.",
                        residentIndex);
                    m_DirtyLogicalResidents.Clear();
                    return false;
                }

                if (!TryResolveResidentPose(
                        renderer, out LogicalRenderPose pose, out bool cameraFacingLabel))
                {
                    EnterFatalFault(
                        $"Logical pose resolution failed for {GetHierarchyPath(renderer.transform)} " +
                        $"(scene={renderer.gameObject.scene.path}, " +
                        $"localScale={renderer.transform.localScale}, " +
                        $"lossyScale={renderer.transform.lossyScale}).",
                        residentIndex);
                    m_DirtyLogicalResidents.Clear();
                    return false;
                }

                if (!pose.PrecisionGuaranteed && !cameraFacingLabel)
                {
                    EnterFatalFault(
                        $"Logical ownership was lost after registration for " +
                        $"{GetHierarchyPath(renderer.transform)} " +
                        $"(scene={renderer.gameObject.scene.path}).",
                        residentIndex);
                    m_DirtyLogicalResidents.Clear();
                    return false;
                }

                if (!RadialTransform.TryCreate(
                        LogicalPosition3.Zero, in pose, out RadialTransform radial))
                {
                    EnterFatalFault(
                        $"Logical pose encoding failed for {GetHierarchyPath(renderer.transform)} " +
                        $"(scene={renderer.gameObject.scene.path}).",
                        residentIndex);
                    m_DirtyLogicalResidents.Clear();
                    return false;
                }

                if (RadialTransformEquals(residentIndex, in radial))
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
                    m_DirtyLogicalResidents.Clear();
                    return false;
                }

                RadialSceneResidentDirtyFlags flags =
                    GetRadialDirtyFlags(residentIndex, in radial);
                WriteRadialTransform(residentIndex, in radial);
                m_ResidentStateIndex.MarkDirty(
                    residentHandle,
                    flags | RadialSceneResidentDirtyFlags.Bounds);
            }

            m_DirtyLogicalResidents.Clear();
            return true;
        }

        private RadialSceneResidentDirtyFlags GetRadialDirtyFlags(
            int index,
            in RadialTransform radial)
        {
            Vector3 relative = radial.RelativePositionMantissa;
            var nextRelative = new Vector4(relative.x, relative.y, relative.z, 0f);
            var nextExponents = new Vector4(
                radial.RelativePositionExponent,
                radial.BasisExponent,
                0f,
                radial.PrecisionGuaranteed ? 1f : 0f);
            RadialSceneResidentDirtyFlags flags = RadialSceneResidentDirtyFlags.None;
            if (m_RadialTransformRelative[index] != nextRelative ||
                m_RadialTransformExponents[index].x != nextExponents.x)
            {
                flags |= RadialSceneResidentDirtyFlags.Logical;
            }

            if (m_RadialTransformExponents[index].y != nextExponents.y ||
                m_RadialTransformExponents[index].w != nextExponents.w ||
                m_RadialBasisRow0[index] != radial.BasisRow0 ||
                m_RadialBasisRow1[index] != radial.BasisRow1 ||
                m_RadialBasisRow2[index] != radial.BasisRow2 ||
                m_RadialNormalRow0[index] != radial.NormalRow0 ||
                m_RadialNormalRow1[index] != radial.NormalRow1 ||
                m_RadialNormalRow2[index] != radial.NormalRow2)
            {
                flags |= RadialSceneResidentDirtyFlags.Basis;
            }

            return flags;
        }

        /// <summary>
        /// 位置だけでなくBasis・法線・精度フラグまで比較します。
        /// Scale/Rotationだけの変更を「同じ位置」と誤認してGPU更新を落とさないためです。
        /// </summary>
        private bool RadialTransformEquals(int index, in RadialTransform radial)
        {
            Vector3 relative = radial.RelativePositionMantissa;
            return m_RadialTransformRelative[index] ==
                    new Vector4(relative.x, relative.y, relative.z, 0f) &&
                m_RadialTransformExponents[index] ==
                    new Vector4(
                        radial.RelativePositionExponent,
                        radial.BasisExponent,
                        0f,
                        radial.PrecisionGuaranteed ? 1f : 0f) &&
                m_RadialBasisRow0[index] == radial.BasisRow0 &&
                m_RadialBasisRow1[index] == radial.BasisRow1 &&
                m_RadialBasisRow2[index] == radial.BasisRow2 &&
                m_RadialNormalRow0[index] == radial.NormalRow0 &&
                m_RadialNormalRow1[index] == radial.NormalRow1 &&
                m_RadialNormalRow2[index] == radial.NormalRow2;
        }

        private void SubscribeLogicalChangeEvents()
        {
            if (m_LogicalChangeEventsSubscribed)
            {
                return;
            }

            LogicalTransform.RenderPoseChanged += OnLogicalPoseChanged;
            LogicalTransform.RenderHierarchyChanged += OnLogicalHierarchyChanged;
            m_LogicalChangeEventsSubscribed = true;
        }

        private void UnsubscribeLogicalChangeEvents()
        {
            if (!m_LogicalChangeEventsSubscribed)
            {
                return;
            }

            LogicalTransform.RenderPoseChanged -= OnLogicalPoseChanged;
            LogicalTransform.RenderHierarchyChanged -= OnLogicalHierarchyChanged;
            m_LogicalChangeEventsSubscribed = false;
        }

        private void OnLogicalPoseChanged(LogicalTransform changed)
        {
            if (m_Disposed || changed == null)
            {
                return;
            }

            m_LogicalPoseNotificationCount++;
            ulong changedEntityId = EntityId.ToULong(changed.GetEntityId());
            m_LastLogicalPoseNotificationEntityId = unchecked((long)changedEntityId);
            if (!m_LogicalDependents.TryGetValue(
                    changedEntityId,
                    out List<RadialSceneResidentHandle> residents))
            {
                m_UnmatchedLogicalPoseNotificationCount++;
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
                    m_DirtyLogicalResidents.Add(residentHandle.Slot);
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

        private void OnLogicalHierarchyChanged()
        {
            if (m_Disposed)
            {
                return;
            }

            foreach (LogicalResident resident in m_LogicalResidents)
            {
                if (m_ResidentStateIndex.TryGetHandleBySlot(
                        resident.Handle.Slot,
                        out RadialSceneResidentHandle current) &&
                    current == resident.Handle)
                {
                    m_DirtyLogicalResidents.Add(resident.ResidentIndex);
                }
                else
                {
                    m_ResidentStateIndex.RecordDependencyLookupMiss();
                }
            }

            if (m_LogicalResidents.Count > 0)
            {
                RadialSceneBatchRendererService.RequestResidentDataUpdate();
            }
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

        private void WriteRadialTransform(int index, in RadialTransform radial)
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
            if (ShouldUseFullUpload(radialResidents.Count))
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
        }

        private void UploadArray<T>(NativeArray<T> source, int byteOffset) where T : struct
        {
            NativeArray<uint> words = source.Reinterpret<uint>(UnsafeUtility.SizeOf<T>());
            m_Buffer.SetData(words, 0, byteOffset / sizeof(uint), words.Length);
        }

        /// <summary>明示的解除時だけ元Renderer状態を復元します。</summary>
        private void DisposeResources(bool restoreRenderers)
        {
            UnsubscribeLogicalChangeEvents();
            foreach (RadialSceneBatchVisibilityRelay relay in m_VisibilityRelays)
            {
                if (relay == null) continue;
                relay.Detach();
                if (Application.isPlaying) UnityEngine.Object.Destroy(relay);
                else UnityEngine.Object.DestroyImmediate(relay);
            }
            m_VisibilityRelays.Clear();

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
            m_Buffer?.Dispose(); m_Buffer = null;
            if (m_CameraPacketUpload.IsCreated) m_CameraPacketUpload.Dispose();
            m_CameraBatchIds = Array.Empty<BatchID>();
            m_CameraPacketSlots.Clear();
            Array.Clear(m_CameraPacketSlotViewIds, 0, m_CameraPacketSlotViewIds.Length);
            m_CameraPacketOverflowCount = 0;
            if (m_Transforms.isCreated) m_Transforms.Dispose();
            DisposeArray(ref m_ObjectToWorld); DisposeArray(ref m_WorldToObject);
            DisposeArray(ref m_PreviousObjectToWorld); DisposeArray(ref m_PreviousWorldToObject);
            DisposeArray(ref m_LightmapScaleOffset); DisposeArray(ref m_SphericalHarmonics);
            DisposeArray(ref m_UseRadialTransform); DisposeArray(ref m_RadialTransformRelative);
            DisposeArray(ref m_RadialTransformExponents); DisposeArray(ref m_RadialBasisRow0);
            DisposeArray(ref m_RadialBasisRow1); DisposeArray(ref m_RadialBasisRow2);
            DisposeArray(ref m_RadialNormalRow0); DisposeArray(ref m_RadialNormalRow1);
            DisposeArray(ref m_RadialNormalRow2); DisposeArray(ref m_UseRigidAnchor);
            DisposeArray(ref m_LabelVisible); DisposeArray(ref m_LocalBoundsCenter);
            DisposeArray(ref m_LocalBoundsExtents); DisposeArray(ref m_Instances);
            DisposeArray(ref m_Batches); DisposeArray(ref m_BatchInstanceIds);
            DisposeArray(ref m_TransformChanged); DisposeArray(ref m_StaticFlags);
            DisposeArray(ref m_TransformChangedResidents);
            DisposeArray(ref m_TransformResidentIndices);
            m_LogicalResidents.Clear();
            m_LogicalDependents.Clear();
            m_DirtyLogicalResidents.Clear();
            m_DrawReferences.Clear();
            m_RendererByResident = Array.Empty<MeshRenderer>();
            m_MeshByResident = Array.Empty<Mesh>();
            m_LogicalRendererByResident = Array.Empty<MeshRenderer>();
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
            MeshRenderer renderer, Bounds localBounds, Matrix4x4 matrix)
        {
            TransformBounds(localBounds.center, localBounds.extents, matrix,
                out Vector3 center, out Vector3 extents);
            return new SceneInstanceData
            {
                Center = center,
                Extents = extents,
                ObjectEntityId = renderer.gameObject.GetEntityId(),
                Enabled = renderer.enabled && renderer.gameObject.activeInHierarchy ? (byte)1 : (byte)0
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
            [NativeDisableParallelForRestriction] public NativeArray<byte> StaticFlags;
            [NativeDisableParallelForRestriction] public NativeArray<int> Changed;
            [NativeDisableParallelForRestriction] public NativeArray<byte> ChangedResidents;
            [ReadOnly] public NativeArray<int> TransformResidentIndices;

            public void Execute(int index, TransformAccess transform)
            {
                int resident = TransformResidentIndices[index];
                Matrix4x4 matrix = transform.localToWorldMatrix;
                RadialPackedMatrix packed = RadialPackedMatrix.FromMatrix(in matrix);
                if (PackedEquals(ObjectToWorld[resident], packed))
                {
                    ChangedResidents[resident] = 0;
                    return;
                }
                ChangedResidents[resident] = 1;
                PreviousObjectToWorld[resident] = ObjectToWorld[resident];
                PreviousWorldToObject[resident] = WorldToObject[resident];
                ObjectToWorld[resident] = packed;
                Matrix4x4 inverse = matrix.inverse;
                WorldToObject[resident] = RadialPackedMatrix.FromMatrix(in inverse);
                TransformBoundsJob(LocalBoundsCenter[resident], LocalBoundsExtents[resident], matrix,
                    out Vector3 center, out Vector3 extents);
                SceneInstanceData data = Instances[resident];
                data.Center = center; data.Extents = extents;
                Instances[resident] = data;
                if (StaticFlags[resident] != 0) StaticFlags[resident] = 0;
                Changed[0] = 1;
            }

            private static bool PackedEquals(RadialPackedMatrix left, RadialPackedMatrix right) =>
                left.Packed0 == right.Packed0 && left.Packed1 == right.Packed1 &&
                left.Packed2 == right.Packed2;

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
