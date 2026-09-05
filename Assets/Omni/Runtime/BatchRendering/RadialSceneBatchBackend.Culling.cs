using System;
using Omni;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    internal sealed unsafe partial class RadialSceneBatchBackend
    {
        /// <summary>
        /// Native常駐AABBを一度だけ走査し、可視IDをDraw Commandへ直接まとめます。
        /// Radial/Lightで安全な除外を証明できない場合は全IDを出してfalse negativeを防ぎます。
        /// </summary>
        private JobHandle OnPerformCulling(
            BatchRendererGroup rendererGroup,
            BatchCullingContext context,
            BatchCullingOutput output,
            IntPtr userContext)
        {
            System.Threading.Interlocked.Increment(
                ref m_ActiveCullingCallbacks);
            try
            {
                return PerformCulling(
                    rendererGroup, context, output, userContext);
            }
            finally
            {
                System.Threading.Interlocked.Decrement(
                    ref m_ActiveCullingCallbacks);
            }
        }

        private JobHandle PerformCulling(
            BatchRendererGroup rendererGroup,
            BatchCullingContext context,
            BatchCullingOutput output,
            IntPtr userContext)
        {
            var outputCommands =
                (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
            if (!IsActive || m_Disposed || m_TransitionQuiesced ||
                m_State == (int)RadialBatchBackendState.Faulted)
                return default;

            try
            {
                System.Threading.Interlocked.Increment(
                    ref m_CullingInvocationCount);
                System.Threading.Volatile.Write(
                    ref m_LastCullingViewType,
                    (int)context.viewType);
                System.Threading.Volatile.Write(
                    ref m_LastDrawRangeSceneCullingMask,
                    unchecked((long)ResolveDrawRangeSceneCullingMask(
                        context.sceneCullingMask)));
                bool perInstanceCommands =
                    context.viewType == BatchCullingViewType.Picking ||
                    context.viewType == BatchCullingViewType.SelectionOutline;
                bool failOpen = context.viewType != BatchCullingViewType.Camera;
                if (context.viewType == BatchCullingViewType.Camera)
                {
                    EntityId viewId = context.viewID.GetEntityId();
                    bool hasCurrentSnapshot = RadialViewRegistry.TryGetCurrent(
                        viewId, out RadialViewSnapshot snapshot);
                    failOpen = ShouldFailOpenCameraCulling(
                        hasCurrentSnapshot,
                        snapshot.IsRadialActive,
                        snapshot.IsFailOpen);
                }

                if (!ValidateCullingInputs(
                        context.cullingPlanes,
                        out string invalidInputReason,
                        out int invalidResident))
                {
                    EnterFatalFault(invalidInputReason, invalidResident);
                    *outputCommands = default;
                    return default;
                }

                BatchID cameraBatchId = ResolveCameraBatchId(
                    context.viewID.GetEntityId());
                CountOutput(context.cullingPlanes, failOpen, perInstanceCommands,
                    out int visibleCount, out int commandCount);
                if (context.viewType == BatchCullingViewType.Camera)
                {
                    EntityId cameraViewId = context.viewID.GetEntityId();
                    var cameraViewKey = new RadialBatchViewKey(cameraViewId);
                    System.Threading.Volatile.Write(
                        ref m_LastCameraViewEntityId,
                        unchecked((long)EntityId.ToULong(cameraViewId)));
                    System.Threading.Volatile.Write(
                        ref m_LastCameraVisibleCount,
                        visibleCount);
                    System.Threading.Volatile.Write(
                        ref m_LastCameraCommandCount,
                        commandCount);
                    System.Threading.Interlocked.Increment(
                        ref m_CameraCullingInvocationCount);
                    RecordCameraCullingDiagnostics(
                        cameraViewKey, visibleCount, commandCount,
                        cameraBatchId);
                }
                System.Threading.Volatile.Write(
                    ref m_LastVisibleCount,
                    visibleCount);
                System.Threading.Volatile.Write(
                    ref m_LastCommandCount,
                    commandCount);
                if (visibleCount == 0 || commandCount == 0)
                {
                    *outputCommands = default;
                    return default;
                }

                OutputAllocation allocation = AllocateOutput(
                    visibleCount,
                    commandCount);
                if (!allocation.IsCreated)
                {
                    allocation.Dispose();
                    EnterFatalFault("Culling output allocation failed.");
                    *outputCommands = default;
                    return default;
                }

                FillOutput(in context, failOpen, perInstanceCommands, in allocation,
                    cameraBatchId,
                    out int actualVisibleCount,
                    out int actualCommandCount);
                *outputCommands = new BatchCullingOutputDrawCommands
                {
                    drawCommands = allocation.DrawCommands,
                    drawCommandCount = actualCommandCount,
                    visibleInstances = allocation.VisibleInstances,
                    visibleInstanceCount = actualVisibleCount,
                    drawRanges = allocation.DrawRanges,
                    drawRangeCount = actualCommandCount,
                    drawCommandPickingEntityIds = allocation.PickingEntityIds,
                    instanceSortingPositions = allocation.SortingPositions,
                    instanceSortingPositionFloatCount = actualCommandCount * 3
                };
                return default;
            }
            catch (Exception exception)
            {
                *outputCommands = default;
                EnterFatalFault(exception.Message);
                return default;
            }
        }

        /// <summary>
        /// 現フレームのRadial Snapshotが無いCameraへ物理Frustumを適用すると、
        /// 論理遠距離instanceをfalse negativeにするため全Residentを出します。
        /// Snapshotがある非Radial viewだけがUnity planeによる正確カリングを許可されます。
        /// </summary>
        internal static bool ShouldFailOpenCameraCulling(
            bool hasCurrentSnapshot,
            bool isRadialActive,
            bool isSnapshotFailOpen)
        {
            return !hasCurrentSnapshot || isRadialActive || isSnapshotFailOpen;
        }

        private void CountOutput(
            NativeArray<Plane> planes,
            bool failOpen,
            bool forcePerInstance,
            out int visibleCount,
            out int commandCount)
        {
            visibleCount = 0;
            commandCount = 0;
            for (int batchIndex = 0; batchIndex < m_Batches.Length; batchIndex++)
            {
                SceneBatchData batch = m_Batches[batchIndex];
                int batchVisible = 0;
                for (int offset = 0; offset < batch.InstanceCount; offset++)
                {
                    int resident = m_BatchInstanceIds[batch.InstanceStart + offset];
                    if (IsVisible(resident, planes, failOpen)) batchVisible++;
                }

                if (batchVisible == 0) continue;
                bool oneCommandPerInstance = batch.Transparent != 0 || forcePerInstance;
                commandCount += oneCommandPerInstance ? batchVisible : 1;
                visibleCount += RequiredVisibleSlotCount(
                    batchVisible, oneCommandPerInstance);
            }
        }

        private void FillOutput(
            in BatchCullingContext context,
            bool failOpen,
            bool forcePerInstance,
            in OutputAllocation allocation,
            BatchID cameraBatchId,
            out int visibleCount,
            out int commandCount)
        {
            visibleCount = 0;
            commandCount = 0;
            ushort splitMask = GetVisibleSplitMask(in context);
            for (int batchIndex = 0; batchIndex < m_Batches.Length; batchIndex++)
            {
                SceneBatchData batch = m_Batches[batchIndex];
                bool oneCommandPerInstance = batch.Transparent != 0 || forcePerInstance;
                int opaqueVisibleStart = visibleCount;
                for (int offset = 0; offset < batch.InstanceCount; offset++)
                {
                    int resident = m_BatchInstanceIds[batch.InstanceStart + offset];
                    if (!IsVisible(resident, context.cullingPlanes, failOpen)) continue;
                    allocation.VisibleInstances[visibleCount++] = resident;
                    if (!oneCommandPerInstance) continue;

                    // Unity 6のDirect commandはvisibleCountが2未満だと、
                    // DOTS metadataを持つMeshでもBRG内部のvisible-instance経路を
                    // 安定して実行しない。slot 0はzero-filled GPU sentinelであり、
                    // 行列・radial値が全てゼロなのでraster geometryへ寄与しない。
                    allocation.VisibleInstances[visibleCount++] = 0;
                    WriteCommand(in context, in batch, splitMask,
                        visibleCount - 2, 2, resident, commandCount,
                        in allocation, cameraBatchId);
                    commandCount++;
                }

                int opaqueCount = visibleCount - opaqueVisibleStart;
                if (!oneCommandPerInstance && opaqueCount > 0)
                {
                    if (opaqueCount == 1)
                    {
                        allocation.VisibleInstances[visibleCount++] = 0;
                        opaqueCount = 2;
                    }
                    int representative = allocation.VisibleInstances[opaqueVisibleStart];
                    WriteCommand(in context, in batch, splitMask,
                        opaqueVisibleStart, opaqueCount, representative,
                        commandIndex: commandCount,
                        allocation: in allocation,
                        cameraBatchId: cameraBatchId);
                    commandCount++;
                }
            }
        }

        internal static int RequiredVisibleSlotCount(
            int actualVisibleCount,
            bool oneCommandPerInstance)
        {
            if (actualVisibleCount <= 0) return 0;
            // Unity 6のDirect commandは最低2要素を要求する。最初の要素は実在する
            // resident、後続のzero sentinelはWriteCommandのvisibleOffset/countと
            // 対で予約する。sentinel自体はzero-filled slot 0で描画へ寄与しない。
            return oneCommandPerInstance
                ? checked(actualVisibleCount * 2)
                : Math.Max(actualVisibleCount, 2);
        }

        private void WriteCommand(
            in BatchCullingContext context,
            in SceneBatchData batch,
            ushort splitMask,
            int visibleOffset,
            int visibleCount,
            int representativeResident,
            int commandIndex,
            in OutputAllocation allocation,
            BatchID cameraBatchId)
        {
            bool hasSortingPosition = batch.Transparent != 0;
            int sortingOffset = hasSortingPosition
                ? ResolveSortingPositionOffset(commandIndex)
                : 0;
            allocation.DrawCommands[commandIndex] = new BatchDrawCommand
            {
                flags = hasSortingPosition
                    ? BatchDrawCommandFlags.HasSortingPosition
                    : BatchDrawCommandFlags.None,
                batchID = cameraBatchId,
                materialID = batch.MaterialId,
                meshID = batch.MeshId,
                submeshIndex = (ushort)batch.SubmeshIndex,
                splitVisibilityMask = splitMask,
                lightmapIndex = unchecked((ushort)batch.LightmapIndex),
                sortingPosition = sortingOffset,
                visibleOffset = (uint)visibleOffset,
                visibleCount = (uint)visibleCount,
                activeMeshLod = 0
            };
            allocation.DrawRanges[commandIndex] = new BatchDrawRange
            {
                drawCommandsType = BatchDrawCommandType.Direct,
                drawCommandsBegin = (uint)commandIndex,
                drawCommandsCount = 1,
                filterSettings = new BatchFilterSettings
                {
                    renderingLayerMask = batch.RenderingLayerMask,
                    layer = (byte)batch.Layer,
                    rendererPriority = batch.RendererPriority,
                    motionMode = batch.MotionMode,
                    shadowCastingMode = batch.ShadowCastingMode,
                    receiveShadows = batch.ReceiveShadows != 0,
                    staticShadowCaster = batch.StaticShadowCaster != 0,
                    // Unity's GPUDriven path uses HasSortingPosition for transparent
                    // commands, but keeps the range-level allDepthSorted contract
                    // disabled. Enabling it routes the range through a different
                    // native sort path and produces non-finite distance assertions
                    // for camera-relative Scene BRG residents.
                    allDepthSorted = false,
                    sceneCullingMask = ResolveBatchSceneCullingMask(
                        batch.SceneCullingMask,
                        context.sceneCullingMask)
                }
            };

            SceneInstanceData representative = m_Instances[representativeResident];
            allocation.PickingEntityIds[commandIndex] = representative.ObjectEntityId;
            if (context.viewType == BatchCullingViewType.Camera)
            {
                RecordDrawCommandDiagnostics(
                    new RadialBatchViewKey(context.viewID.GetEntityId()),
                    cameraBatchId,
                    batch.MaterialId,
                    batch.MeshId,
                    commandIndex,
                    representativeResident,
                    visibleOffset,
                    visibleCount,
                    allocation.VisibleInstances[visibleOffset],
                    visibleCount > 1
                        ? allocation.VisibleInstances[visibleOffset + 1]
                        : -1);
            }
            if (!hasSortingPosition) return;
            allocation.SortingPositions[sortingOffset] = representative.Center.x;
            allocation.SortingPositions[sortingOffset + 1] = representative.Center.y;
            allocation.SortingPositions[sortingOffset + 2] = representative.Center.z;
        }

        /// <summary>
        /// Unity's BRG contract indexes sorting positions by global draw-command index,
        /// regardless of whether preceding commands carry HasSortingPosition.
        /// </summary>
        internal static int ResolveSortingPositionOffset(
            int commandIndex)
        {
            return checked(commandIndex * 3);
        }

        internal static ulong ResolveDrawRangeSceneCullingMask(
            ulong contextSceneCullingMask) =>
            contextSceneCullingMask == 0UL
                ? ulong.MaxValue
                : contextSceneCullingMask;

        /// <summary>
        /// PlayerではRenderer側のScene Culling Mask APIが存在しないため、登録値は0です。
        /// 0をCamera maskとANDすると全DrawRangeが除外されるので、Playerの0は現在の
        /// culling contextへ追従させます。EditorではRenderer固有maskとの積を維持します。
        /// </summary>
        internal static ulong ResolveBatchSceneCullingMask(
            ulong batchSceneCullingMask,
            ulong contextSceneCullingMask)
        {
            ulong resolvedContext = ResolveDrawRangeSceneCullingMask(
                contextSceneCullingMask);
            return batchSceneCullingMask == 0UL
                ? resolvedContext
                : batchSceneCullingMask & resolvedContext;
        }

        /// <summary>
        /// 不正な入力を見つけた resident（0番はGPUセンチネルなので対象外）を
        /// <paramref name="invalidResident"/> として返します。<see cref="EnterFatalFault"/>の
        /// ログへそのまま渡すことで、「どのオブジェクトが原因か」を次回発生時に一度で
        /// 特定できるようにします（"Reason=ValidateCullingInputs"だけでは再現以外に
        /// 手がかりが無く、原因調査のたびに切り分けをやり直す羽目になっていました）。
        /// </summary>
        private bool ValidateCullingInputs(
            NativeArray<Plane> planes, out string reason, out int invalidResident)
        {
            invalidResident = -1;
            for (int planeIndex = 0; planeIndex < planes.Length; planeIndex++)
            {
                Plane plane = planes[planeIndex];
                if (!IsFiniteVector(plane.normal) || !IsFinite(plane.distance))
                {
                    reason = $"Culling plane {planeIndex} is non-finite " +
                        $"(normal={plane.normal}, distance={plane.distance}).";
                    return false;
                }
            }

            for (int resident = 1; resident < m_Instances.Length; resident++)
            {
                SceneInstanceData instance = m_Instances[resident];
                if (instance.Enabled == 0) continue;
                if (!IsFiniteBoundsForTests(instance.Center, instance.Extents))
                {
                    invalidResident = resident;
                    string rendererName = resident < m_RendererByResident.Length &&
                        m_RendererByResident[resident] != null
                            ? m_RendererByResident[resident].name
                            : "(unknown)";
                    reason = $"Resident {resident} ('{rendererName}') has a non-finite bounds " +
                        $"(center={instance.Center}, extents={instance.Extents}).";
                    return false;
                }
            }

            reason = null;
            return true;
        }

        internal static bool IsFiniteBoundsForTests(Vector3 center, Vector3 extents) => IsFiniteVector(center) && IsFiniteVector(extents) && extents.x >= 0f && extents.y >= 0f && extents.z >= 0f;

        private static bool IsFiniteVector(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private bool IsVisible(int resident, NativeArray<Plane> planes, bool failOpen)
        {
            SceneInstanceData instance = m_Instances[resident];
            if (instance.Enabled == 0) return false;
            if (failOpen || planes.Length == 0) return true;
            Vector3 center = instance.Center;
            Vector3 extents = instance.Extents;
            for (int planeIndex = 0; planeIndex < planes.Length; planeIndex++)
            {
                Plane plane = planes[planeIndex];
                Vector3 normal = plane.normal;
                float radius = Mathf.Abs(normal.x) * extents.x +
                    Mathf.Abs(normal.y) * extents.y + Mathf.Abs(normal.z) * extents.z;
                if (Vector3.Dot(normal, center) + plane.distance + radius < 0f) return false;
            }

            return true;
        }

        private static ushort GetVisibleSplitMask(in BatchCullingContext context)
        {
            int splitCount = Math.Min(context.cullingSplits.Length, sizeof(ushort) * 8);
            ushort result = 0;
            for (int index = 0; index < splitCount; index++)
            {
                ushort bit = (ushort)(1 << index);
                if ((context.splitExclusionMask & bit) == 0) result |= bit;
            }
            return result == 0 ? (ushort)1 : result;
        }

        private static OutputAllocation AllocateOutput(
            int visibleCount,
            int commandCount)
        {
            int* visible = (int*)UnsafeUtility.Malloc(
                sizeof(int) * visibleCount,
                UnsafeUtility.AlignOf<int>(),
                Allocator.TempJob);
            BatchDrawCommand* commands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawCommand>() * commandCount,
                UnsafeUtility.AlignOf<BatchDrawCommand>(),
                Allocator.TempJob);
            BatchDrawRange* ranges = (BatchDrawRange*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawRange>() * commandCount,
                UnsafeUtility.AlignOf<BatchDrawRange>(),
                Allocator.TempJob);
            EntityId* picking = (EntityId*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<EntityId>() * commandCount,
                UnsafeUtility.AlignOf<EntityId>(),
                Allocator.TempJob);
            float* sortingPositions = (float*)UnsafeUtility.Malloc(
                sizeof(float) * commandCount * 3,
                UnsafeUtility.AlignOf<float>(),
                Allocator.TempJob);
            // Unity may inspect the sorting-position buffer for the whole command
            // array even when an individual command does not carry
            // HasSortingPosition. Malloc is intentionally uninitialized, so a
            // non-transparent command could otherwise expose NaN/Inf to the native
            // distance-sort path and trigger IsFinite assertions.
            UnsafeUtility.MemClear(sortingPositions, sizeof(float) * commandCount * 3);
            return new OutputAllocation(
                visible,
                commands,
                ranges,
                picking,
                sortingPositions);
        }

        private readonly struct OutputAllocation
        {
            public readonly int* VisibleInstances;
            public readonly BatchDrawCommand* DrawCommands;
            public readonly BatchDrawRange* DrawRanges;
            public readonly EntityId* PickingEntityIds;
            public readonly float* SortingPositions;
            public OutputAllocation(int* visible, BatchDrawCommand* commands,
                BatchDrawRange* ranges, EntityId* picking, float* sorting)
            {
                VisibleInstances = visible; DrawCommands = commands; DrawRanges = ranges;
                PickingEntityIds = picking; SortingPositions = sorting;
            }
            public bool IsCreated => VisibleInstances != null && DrawCommands != null &&
                DrawRanges != null && PickingEntityIds != null && SortingPositions != null;
            public void Dispose()
            {
                if (VisibleInstances != null) UnsafeUtility.Free(VisibleInstances, Allocator.TempJob);
                if (DrawCommands != null) UnsafeUtility.Free(DrawCommands, Allocator.TempJob);
                if (DrawRanges != null) UnsafeUtility.Free(DrawRanges, Allocator.TempJob);
                if (PickingEntityIds != null) UnsafeUtility.Free(PickingEntityIds, Allocator.TempJob);
                if (SortingPositions != null) UnsafeUtility.Free(SortingPositions, Allocator.TempJob);
            }
        }
    }
}
