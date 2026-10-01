using System;
using System.Threading;
using Omni;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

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
                bool failOpen = ShouldFailOpenCullingView(context.viewType);
                bool[] reflectionStaticMask = ResolveReflectionCaptureStaticMask(in context);
                if (context.viewType == BatchCullingViewType.Camera)
                {
                    EntityId viewId = context.viewID.GetEntityId();
                    bool hasCurrentSnapshot = RadialViewRegistry.TryGetCurrent(
                        viewId, out Omni.Rendering.Radial.ViewSnapshot snapshot);
                    failOpen = ShouldFailOpenCameraCulling(
                        hasCurrentSnapshot,
                        snapshot.IsRadialActive,
                        snapshot.IsFailOpen);
                }

                // 常駐データ（自分がPatch/UpdateResidentDataで書いたbounds）の破損は、
                // このバックエンド自身が壊れている証拠なのでFatal Faultのままにします。
                if (!ValidateResidentData(
                        out string invalidResidentReason,
                        out int invalidResident))
                {
                    EnterFatalFault(invalidResidentReason, invalidResident);
                    *outputCommands = default;
                    return default;
                }

                // context.cullingPlanesは外部（Unity）が渡すview requestの入力です。failOpenの
                // ときIsVisible()はplanesを一切読まない（下のfailOpen || planes.Length==0参照）
                // ため、使わない入力を検証してもバックエンドを守れません。Picking/SelectionOutline
                // や、Radial有効なCamera（fail-open）でUnityが退化した錐台（例:
                // near/far比がfloat32のMatrix4x4.Perspectiveで表現できずFar平面法線がゼロベクトルに
                // 丸まるケース）を渡しても、使わない値でバックエンド全体を恒久停止させません。
                if (!failOpen &&
                    !ValidateCullingPlanes(context.cullingPlanes, out string invalidPlaneReason))
                {
                    // これは常駐データの破損ではなく、1回のview requestの不正です。バックエンドは
                    // Faultedへ倒さず、このリクエストだけを空出力にして次のリクエストへ進みます。
                    NoteRecoverableCullingInputRejection(context.viewType, invalidPlaneReason);
                    *outputCommands = default;
                    return default;
                }

                BatchID cameraBatchId = ResolveCullingBatchId(
                    context.viewType,
                    context.viewID.GetEntityId(),
                    out int cameraPacketSlot);
                if (context.viewType == BatchCullingViewType.Light)
                {
                    System.Threading.Interlocked.Increment(
                        ref m_LightCullingInvocationCount);
                    System.Threading.Volatile.Write(
                        ref m_LastLightCameraPacketSlot,
                        cameraPacketSlot);
                    System.Threading.Volatile.Write(
                        ref m_LastLightBatchId,
                        unchecked((int)cameraBatchId.value));
                }
                if (IsComparisonTargetSuppressed(cameraPacketSlot))
                {
                    RecordSuppressedCullingDiagnostics(
                        context.viewType,
                        context.viewID.GetEntityId(),
                        cameraBatchId);
                    *outputCommands = default;
                    return default;
                }
                CountOutput(context.cullingPlanes, failOpen, perInstanceCommands,
                    reflectionStaticMask, context.cullingLayerMask,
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

                FillOutput(in context, failOpen, perInstanceCommands, reflectionStaticMask,
                    in allocation,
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
                    instanceSortingPositionFloatCount = actualVisibleCount * 3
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

        private void RecordSuppressedCullingDiagnostics(
            BatchCullingViewType viewType,
            EntityId viewId,
            BatchID cameraBatchId)
        {
            Volatile.Write(ref m_LastVisibleCount, 0);
            Volatile.Write(ref m_LastCommandCount, 0);
            if (viewType != BatchCullingViewType.Camera)
            {
                return;
            }

            Volatile.Write(
                ref m_LastCameraViewEntityId,
                unchecked((long)EntityId.ToULong(viewId)));
            Volatile.Write(ref m_LastCameraVisibleCount, 0);
            Volatile.Write(ref m_LastCameraCommandCount, 0);
            Interlocked.Increment(ref m_CameraCullingInvocationCount);
            RecordCameraCullingDiagnostics(
                new RadialBatchViewKey(viewId),
                visibleCount: 0,
                commandCount: 0,
                cameraBatchId);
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

        internal static bool ShouldFailOpenCullingView(BatchCullingViewType viewType)
        {
            return viewType != BatchCullingViewType.Camera;
        }

        private void CountOutput(
            NativeArray<Plane> planes,
            bool failOpen,
            bool forcePerInstance,
            bool[] reflectionStaticMask,
            uint cullingLayerMask,
            out int visibleCount,
            out int commandCount)
        {
            visibleCount = 0;
            commandCount = 0;
            for (int batchIndex = 0; batchIndex < m_Batches.Length; batchIndex++)
            {
                SceneBatchData batch = m_Batches[batchIndex];
                if (IsLayerExcluded(batch.Layer, cullingLayerMask)) continue;
                int batchVisible = 0;
                for (int offset = 0; offset < batch.InstanceCount; offset++)
                {
                    int resident = m_BatchInstanceIds[batch.InstanceStart + offset];
                    if (IsVisible(resident, planes, failOpen, reflectionStaticMask)) batchVisible++;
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
            bool[] reflectionStaticMask,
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
                if (IsLayerExcluded(batch.Layer, context.cullingLayerMask)) continue;
                bool oneCommandPerInstance = batch.Transparent != 0 || forcePerInstance;
                int opaqueVisibleStart = visibleCount;
                for (int offset = 0; offset < batch.InstanceCount; offset++)
                {
                    int resident = m_BatchInstanceIds[batch.InstanceStart + offset];
                    if (!IsVisible(resident, context.cullingPlanes, failOpen, reflectionStaticMask)) continue;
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

        /// <summary>
        /// 描画束の Unity layer が view の culling layer mask（Camera の Culling Mask）に含まれないなら true です。
        /// BRG では Unity が draw command を layer で選別しないので、culling callback 側で除外します
        /// （Entities Graphics の DrawCommandGeneration と同じ）。除外しないと、別の Camera 用の layer
        /// （Camera Stacking のミニチュアなど）まで全 Camera に描かれます。
        /// </summary>
        internal static bool IsLayerExcluded(int layer, uint cullingLayerMask)
        {
            if (layer < 0 || layer > 31) return false;
            return ((1u << layer) & cullingLayerMask) == 0u;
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

        internal static int ResolveCullingCameraPacketSlot(
            BatchCullingViewType viewType,
            int directViewSlot,
            int renderingCameraSlot,
            int capacity)
        {
            int candidate = viewType == BatchCullingViewType.Light
                ? renderingCameraSlot
                : directViewSlot;
            return candidate > 0 && candidate < capacity ? candidate : 0;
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
                ? ResolveSortingPositionOffset(visibleOffset)
                : 0;
            BatchDrawCommandFlags flags = BatchDrawCommandFlags.None;
            if (hasSortingPosition)
            {
                flags |= BatchDrawCommandFlags.HasSortingPosition;
            }

            // UnityはHasMotionを持つdrawだけをObject MotionVectors passで描きます。
            // Object指定のRendererは、Radial写像を織り込んだMotionVectors passを必ず通します。
            if (batch.MotionMode == MotionVectorGenerationMode.Object)
            {
                flags |= BatchDrawCommandFlags.HasMotion;
            }

            allocation.DrawCommands[commandIndex] = new BatchDrawCommand
            {
                flags = flags,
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
            // 半透明のcommandは対象と番兵（slot 0）の2インスタンスを持ちます。Unityは並べ替え位置を
            // インスタンスごとに読むため、番兵にも対象と同じ位置を書きます（書かないと確保外や未設定の
            // 値を読み、IsFinite(distanceForSort)のアサーションが出ていました）。
            for (int instance = 0; instance < visibleCount; instance++)
            {
                int offset = sortingOffset + instance * 3;
                allocation.SortingPositions[offset] = representative.Center.x;
                allocation.SortingPositions[offset + 1] = representative.Center.y;
                allocation.SortingPositions[offset + 2] = representative.Center.z;
            }
        }

        /// <summary>
        /// 並べ替え位置は表示インスタンスごとに1つ（float3）で、commandの <c>sortingPosition</c> は
        /// そのcommandの最初の表示インスタンスのfloatオフセットです（Entities Graphicsと同じ規約）。
        /// 1 commandに複数インスタンスを入れても、全インスタンス分の位置が確保内に揃います。
        /// </summary>
        internal static int ResolveSortingPositionOffset(
            int visibleOffset)
        {
            return checked(visibleOffset * 3);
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
        /// 常駐データ（このバックエンド自身がPatch/UpdateResidentDataで書いたbounds）が
        /// 破損していないかを検証します。不正な resident（0番はGPUセンチネルなので対象外）を
        /// <paramref name="invalidResident"/> として返します。<see cref="EnterFatalFault"/>の
        /// ログへそのまま渡すことで、「どのオブジェクトが原因か」を次回発生時に一度で
        /// 特定できるようにします（"Reason=..."だけでは再現以外に手がかりが無く、原因調査の
        /// たびに切り分けをやり直す羽目になっていました）。破損は自分のデータの問題なので、
        /// 検出したらFatal Fault（描画の恒久停止）で構いません。
        /// </summary>
        private bool ValidateResidentData(out string reason, out int invalidResident)
        {
            invalidResident = -1;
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

        /// <summary>
        /// Unityから渡されたculling planesが有限かを検証します。<b>呼び出し側はfailOpenの
        /// ときにこれを呼んではいけません</b>——<see cref="IsVisible"/>はfailOpen中planesを
        /// 一切読まないため、検証しても実際には使われない値を理由にバックエンドを止めるだけです。
        /// 失敗はこの1回のview requestの不正であり、常駐データの破損ではありません
        /// （<see cref="EnterFatalFault"/>を呼ばないでください）。
        /// </summary>
        private static bool ValidateCullingPlanes(
            NativeArray<Plane> planes, out string reason)
        {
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

            reason = null;
            return true;
        }

        /// <summary>
        /// 使用しないculling planesが不正だった1回のview requestを記録します。バックエンドの
        /// 状態は変更しません（次のリクエストから通常どおり動作を継続します）。インスタンスの
        /// 生存期間中、Consoleへは種類を問わず最初の1件だけ出します（大量発生時にフレームが
        /// 詰まらないようにするため。頻度は<see cref="RecoverableCullingRejectionCount"/>で見れます）。
        /// </summary>
        private void NoteRecoverableCullingInputRejection(
            BatchCullingViewType viewType, string reason)
        {
            System.Threading.Interlocked.Increment(
                ref m_RecoverableCullingRejectionCount);
            if (m_RecoverableCullingRejectionLogged)
            {
                return;
            }

            m_RecoverableCullingRejectionLogged = true;
            Debug.LogWarning(
                $"[Omni][Scene BRG] Recoverable culling input rejected for this request " +
                $"only; backend keeps running. Scene={SceneManager.GetActiveScene().name}, " +
                $"ViewType={viewType}, Reason={reason}");
        }

        internal static bool IsFiniteBoundsForTests(Vector3 center, Vector3 extents) => IsFiniteVector(center) && IsFiniteVector(extents) && extents.x >= 0f && extents.y >= 0f && extents.z >= 0f;

        private static bool IsFiniteVector(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private bool IsVisible(
            int resident,
            NativeArray<Plane> planes,
            bool failOpen,
            bool[] reflectionStaticMask)
        {
            SceneInstanceData instance = m_Instances[resident];
            if (instance.Enabled == 0) return false;
            if (reflectionStaticMask != null &&
                (resident >= reflectionStaticMask.Length || !reflectionStaticMask[resident]))
                return false;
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

#if UNITY_EDITOR
        // Shadow用のLight viewはCameraを持たないため、同じCamera描画の中で要求された
        // ことをbegin/endCameraRenderingで追跡します。
        private static Camera s_RenderingCamera;

        [InitializeOnLoadMethod]
        private static void TrackRenderingCamera()
        {
            RenderPipelineManager.beginCameraRendering += (_, camera) => s_RenderingCamera = camera;
            RenderPipelineManager.endCameraRendering += (_, camera) =>
            {
                if (s_RenderingCamera == camera) s_RenderingCamera = null;
            };
        }
#endif

        /// <summary>
        /// Unityの焼成Reflection ProbeはReflection Probe StaticのRendererだけを写し、
        /// その影もstaticなcasterだけから作ります。BRGが所有するRendererは通常Rendererの
        /// 描画から外れるため、焼成用CameraのCamera viewと、その描画中のLight viewでは
        /// 同じ集合だけを出し、Legacy経路と焼成結果を一致させます。
        /// 焼成用でないviewではnullを返し、従来どおり全residentを判定します。
        /// </summary>
        private bool[] ResolveReflectionCaptureStaticMask(in BatchCullingContext context)
        {
#if UNITY_EDITOR
            Camera camera = null;
            if (context.viewType == BatchCullingViewType.Camera)
            {
                camera = Resources.EntityIdToObject(context.viewID.GetEntityId()) as Camera;
            }
            else if (context.viewType == BatchCullingViewType.Light)
            {
                camera = s_RenderingCamera;
            }

            if (Application.isPlaying ||
                camera == null ||
                camera.cameraType != CameraType.Reflection ||
                !IsStaticOnlyReflectionCapture(
                    camera.transform.position,
                    UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include)))
                return null;

            var mask = new bool[m_RendererByResident.Length];
            for (int resident = 1; resident < mask.Length; resident++)
            {
                MeshRenderer renderer = m_RendererByResident[resident];
                mask[resident] = renderer != null &&
                    (GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) &
                        StaticEditorFlags.ReflectionProbeStatic) != 0;
            }
            return mask;
#else
            return null;
#endif
        }

        /// <summary>
        /// 焼成用Cameraは焼成するProbeの位置に置かれます。その位置のProbeが焼成型だけなら
        /// static限定とし、RealtimeやDynamic Objectsを含むCustom Probeでは全instanceを写します。
        /// 一致するProbeが無いCaptureは判定できないため限定しません。
        /// </summary>
        internal static bool IsStaticOnlyReflectionCapture(
            Vector3 capturePosition,
            ReflectionProbe[] probes)
        {
            const float MatchDistanceSquared = 1.0e-6f;
            bool matched = false;
            foreach (ReflectionProbe probe in probes)
            {
                if (probe == null ||
                    (probe.transform.position - capturePosition).sqrMagnitude > MatchDistanceSquared)
                    continue;
                if (probe.mode == ReflectionProbeMode.Realtime ||
                    (probe.mode == ReflectionProbeMode.Custom && probe.renderDynamicObjects))
                    return false;
                matched = true;
            }
            return matched;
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
                sizeof(float) * visibleCount * 3,
                UnsafeUtility.AlignOf<float>(),
                Allocator.TempJob);
            // Unity may inspect the sorting-position buffer for the whole command
            // array even when an individual command does not carry
            // HasSortingPosition. Malloc is intentionally uninitialized, so a
            // non-transparent command could otherwise expose NaN/Inf to the native
            // distance-sort path and trigger IsFinite assertions.
            UnsafeUtility.MemClear(sortingPositions, sizeof(float) * visibleCount * 3);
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
