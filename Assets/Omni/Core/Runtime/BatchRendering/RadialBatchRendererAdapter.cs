using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Omni;
using Omni.Localization;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 1つのMeso粒子contentをBRGで描画するための不変設定です。
    /// Saturnシーンの <c>SaturnMesoBatchRenderer</c> がBuilderからMesh、専用Material、保守的な
    /// global boundsを渡して構築します。Meso粒子はv1で動的影を落とさないため、adapterは
    /// 常にShadowCastingMode.Offのdraw rangeを生成します。
    /// </summary>
    public struct RadialBatchRendererConfiguration
    {
        /// <summary>全粒子で共有するquadまたはlow-poly meshです。</summary>
        public Mesh Mesh;

        /// <summary>DOTS Instancing対応の専用BRG Materialです。</summary>
        public Material Material;

        /// <summary>全Resident粒子を包む有限・保守的なglobal boundsです。</summary>
        public Bounds GlobalBounds;

        /// <summary>sentinelを除く固定Resident粒子数です。</summary>
        public int ResidentInstanceCount;

        /// <summary>描画するmesh submeshの0始まりindexです。</summary>
        public int SubmeshIndex;

        /// <summary>Unity layerです。CameraのcullingLayerMaskと整合させます。</summary>
        public byte Layer;

        /// <summary>URP rendering layer maskです。0は無効値です。</summary>
        public uint RenderingLayerMask;

        /// <summary>RawBuffer 内の instance record byte 数です。既定は既存粒子互換の32です。</summary>
        public int InstanceRecordByteSize;

        /// <summary>draw range が要求する MotionVectors モードです。</summary>
        public MotionVectorGenerationMode MotionMode;

        /// <summary>draw range の shadow casting 設定です。</summary>
        public ShadowCastingMode ShadowCastingMode;

        /// <summary>draw range が shadow を受けるかです。</summary>
        public bool ReceiveShadows;

        /// <summary>
        /// 設定を作成します。
        /// </summary>
        /// <param name="mesh">共有Mesh。nullではBRGを初期化せずMacroOnlyへ縮退します。</param>
        /// <param name="material">RadialBrgParticle.shader等のDOTS対応Material。nullでは縮退します。</param>
        /// <param name="globalBounds">全粒子を包むworld bounds。非有限または退化boundsでは縮退します。</param>
        /// <param name="residentInstanceCount">sentinelを除く粒子数。Large/Residentでは100万を渡します。</param>
        /// <param name="submeshIndex">描画するsubmesh。通常は0です。</param>
        /// <param name="layer">Unity layer。通常は0です。</param>
        /// <param name="renderingLayerMask">URP rendering layer。通常は1です。</param>
        public RadialBatchRendererConfiguration(
            Mesh mesh,
            Material material,
            Bounds globalBounds,
            int residentInstanceCount,
            int submeshIndex = 0,
            byte layer = 0,
            uint renderingLayerMask = 1U,
            int instanceRecordByteSize = RadialBrgGpuLayout.ParticleRecordByteSize,
            MotionVectorGenerationMode motionMode = MotionVectorGenerationMode.ForceNoMotion,
            ShadowCastingMode shadowCastingMode = ShadowCastingMode.Off,
            bool receiveShadows = false)
        {
            Mesh = mesh;
            Material = material;
            GlobalBounds = globalBounds;
            ResidentInstanceCount = residentInstanceCount;
            SubmeshIndex = submeshIndex;
            Layer = layer;
            RenderingLayerMask = renderingLayerMask;
            InstanceRecordByteSize = instanceRecordByteSize;
            MotionMode = motionMode;
            ShadowCastingMode = shadowCastingMode;
            ReceiveShadows = receiveShadows;
        }
    }

    /// <summary>
    /// Camera viewごとのRawBuffer、BatchID、frame revisionを束ねる共通BRG adapterです。
    /// <para>
    /// BatchRendererGroupのcallbackはCamera viewだけを受け、viewID（EntityId）別にBatchIDと
    /// GPU bufferを分離します。providerは安全なNativeArrayだけへ可視IDを書き、unsafeな
    /// TempJob出力領域、BatchDrawCommand、BRG登録解除はすべて本adapterが所有します。
    /// </para>
    /// <para>
    /// Scene: Assets/Omni/Development/Legacy/Saturn/Saturn.unity の <c>SaturnMesoBatchRenderer</c>。
    /// Builder: SaturnSceneBuilder。Game/Scene/比較CameraのA→B→A描画で資源が混ざらないことを
    /// GPUテストが検証します。
    /// </para>
    /// </summary>
    public sealed unsafe class RadialBatchRendererAdapter : IDisposable
    {
        private const int MinimumDirectDrawInstanceCount = 2;

        private readonly IRadialBatchContentProvider m_ContentProvider;
        private readonly RadialBatchRendererConfiguration m_Configuration;
        private readonly Dictionary<ulong, ViewResources> m_ViewResources = new();
        private readonly ConcurrentDictionary<ulong, RadialBatchViewDrawDiagnostics> m_ViewDrawDiagnostics = new();

        private BatchRendererGroup m_Group;
        private BatchMeshID m_MeshId;
        private BatchMaterialID m_MaterialId;
        private bool m_HasRegisteredMesh;
        private bool m_HasRegisteredMaterial;
        private bool m_Disposed;
        private ulong m_ExpectedFrameRevision;
        private int m_BackendState;
        private int m_CullingCallbackCount;
        private long m_DrawCommandCount;
        private int m_FailOpenCount;
        private int m_StaleViewCount;
        private int m_UnregisteredViewCount;
        private int m_MacroOnlyCount;
        private int m_FaultCount;

        /// <summary>
        /// adapterを作成します。生成時にはGPU資源を確保しません。
        /// </summary>
        /// <param name="configuration">Mesh、Material、bounds、固定Resident数を含む設定です。</param>
        /// <param name="contentProvider">Jobで可視IDだけを生成するprovider。nullでは初期化時にMacroOnlyへ縮退します。</param>
        public RadialBatchRendererAdapter(
            in RadialBatchRendererConfiguration configuration,
            IRadialBatchContentProvider contentProvider)
        {
            m_Configuration = configuration;
            m_ContentProvider = contentProvider;
            m_BackendState = (int)RadialBatchBackendState.Disabled;
        }

        /// <summary>現在の共通BRG backend状態です。</summary>
        public RadialBatchBackendState BackendState =>
            (RadialBatchBackendState)Volatile.Read(ref m_BackendState);

        /// <summary>BRGが初期化済みでCamera callbackを受けられるかを返します。</summary>
        public bool IsReady =>
            BackendState == RadialBatchBackendState.Ready ||
            BackendState == RadialBatchBackendState.Active ||
            BackendState == RadialBatchBackendState.Rebuilding;

        /// <summary>現在のCamera Snapshotと照合するframe revisionです。</summary>
        public ulong ExpectedFrameRevision => m_ExpectedFrameRevision;

        /// <summary>fail-openおよびview分離の診断カウンターを返します。</summary>
        public RadialBatchRuntimeCounters Counters
        {
            get
            {
                return new RadialBatchRuntimeCounters(
                    Volatile.Read(ref m_CullingCallbackCount),
                    Interlocked.Read(ref m_DrawCommandCount),
                    Volatile.Read(ref m_FailOpenCount),
                    Volatile.Read(ref m_StaleViewCount),
                    Volatile.Read(ref m_UnregisteredViewCount),
                    Volatile.Read(ref m_MacroOnlyCount),
                    Volatile.Read(ref m_FaultCount));
            }
        }

        /// <summary>
        /// Camera viewごとの最後に確定したDirect draw command診断値を取得します。
        /// callback回数とは独立した、<see cref="BatchCullingOutputDrawCommands.drawCommandCount"/> の実出力です。
        /// </summary>
        /// <param name="viewKey">照合するCamera viewのEntityId由来キーです。</param>
        /// <param name="diagnostics">成功時の不変診断値です。</param>
        /// <returns>登録済みviewの診断値を取得できた場合trueです。</returns>
        public bool TryGetViewDrawDiagnostics(
            in RadialBatchViewKey viewKey,
            out RadialBatchViewDrawDiagnostics diagnostics)
        {
            diagnostics = default;
            if (!viewKey.IsValid || !this.m_ViewDrawDiagnostics.TryGetValue(viewKey.Value, out diagnostics))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// BRG、RawBuffer契約、Mesh、Materialを初期化します。
        /// </summary>
        /// <returns>Camera viewの登録を受けられる状態まで到達した場合true。falseならMacroOnlyまたはFaultedです。</returns>
        public bool Initialize()
        {
            if (m_Disposed)
            {
                return false;
            }

            if (IsReady)
            {
                return true;
            }

            SetState(RadialBatchBackendState.Initializing);
            if (!TryValidateConfiguration(out string reason))
            {
                EnterMacroOnly(reason);
                return false;
            }

            try
            {
                m_Group = new BatchRendererGroup(new BatchRendererGroupCreateInfo
                {
                    cullingCallback = OnPerformCulling,
                    userContext = IntPtr.Zero
                });
                m_Group.SetEnabledViewTypes(new[] { BatchCullingViewType.Camera });
                m_Group.SetGlobalBounds(m_Configuration.GlobalBounds);
                m_MeshId = m_Group.RegisterMesh(m_Configuration.Mesh);
                m_HasRegisteredMesh = true;
                m_MaterialId = m_Group.RegisterMaterial(m_Configuration.Material);
                m_HasRegisteredMaterial = true;
                SetState(RadialBatchBackendState.Ready);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[Omni][BRG] BatchRendererGroup initialization failed: {exception.Message}");
                DisposeGroupResources();
                Interlocked.Increment(ref m_FaultCount);
                SetState(RadialBatchBackendState.Faulted);
                return false;
            }
        }

        /// <summary>
        /// 次のCamera Snapshotに対応するrevisionを設定します。
        /// <param name="frameRevision">RadialViewRegistryと同じ単調増加revision。各Cameraのheaderはcallback前に同値へ更新します。</param>
        /// </summary>
        public void SetExpectedFrameRevision(ulong frameRevision)
        {
            m_ExpectedFrameRevision = frameRevision;
            if (BackendState == RadialBatchBackendState.Ready && m_ViewResources.Count > 0)
            {
                SetState(RadialBatchBackendState.Active);
            }
        }

        /// <summary>
        /// Camera viewの初回GPU bufferを作成し、sentinelを含む固定32 byte粒子recordをアップロードします。
        /// </summary>
        /// <param name="viewKey">対象CameraのEntityId由来キー。Game ViewとScene Viewで共有してはいけません。</param>
        /// <param name="frameRevision">headerが対応するCamera Snapshot revisionです。</param>
        /// <param name="header">Camera固有の投影・warpデータ。非有限値では更新せずMacroOnlyへ縮退します。</param>
        /// <param name="particleRecords">index 0が退化sentinel、1..NがResident粒子の32 byte blittable recordです。</param>
        /// <typeparam name="T">サイズ32 byteのunmanaged粒子record。SaturnParticleGpuRecordを渡します。</typeparam>
        /// <returns>view資源の作成または更新に成功した場合trueです。</returns>
        public bool TryCreateOrReplaceView<T>(
            in RadialBatchViewKey viewKey,
            ulong frameRevision,
            in RadialBrgViewHeader header,
            NativeArray<T> particleRecords)
            where T : unmanaged
        {
            if (!IsReady || !viewKey.IsValid || !header.IsFinite() ||
                !particleRecords.IsCreated ||
                particleRecords.Length != m_Configuration.ResidentInstanceCount + 1 ||
                UnsafeUtility.SizeOf<T>() != m_Configuration.InstanceRecordByteSize)
            {
                EnterMacroOnly("Invalid BRG view data or particle record layout.");
                return false;
            }

            if (m_ViewResources.TryGetValue(viewKey.Value, out ViewResources existing))
            {
                try
                {
                    UploadViewData(existing.Buffer, in header, particleRecords);
                    existing.FrameRevision = frameRevision;
                    m_ViewDrawDiagnostics[viewKey.Value] = new RadialBatchViewDrawDiagnostics(in viewKey, frameRevision, 0);
                    SetState(RadialBatchBackendState.Active);
                    return true;
                }
                catch (Exception exception)
                {
                    Debug.LogError($"[Omni][BRG] Existing view upload failed: {exception.Message}");
                    Interlocked.Increment(ref m_FaultCount);
                    SetState(RadialBatchBackendState.Faulted);
                    return false;
                }
            }

            SetState(RadialBatchBackendState.Rebuilding);
            ViewResources candidate = null;
            GraphicsBuffer buffer = null;
            try
            {
                int totalByteCount = checked(
                    RadialBrgGpuLayout.ParticleDataOffsetBytes +
                    (particleRecords.Length * m_Configuration.InstanceRecordByteSize));
                buffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Raw,
                    totalByteCount / sizeof(uint),
                    sizeof(uint));
                UploadViewData(buffer, in header, particleRecords);

                NativeArray<MetadataValue> metadata = new NativeArray<MetadataValue>(
                    RadialBrgGpuLayout.MetadataCount,
                    Allocator.Temp,
                    NativeArrayOptions.UninitializedMemory);
                try
                {
                    RadialBrgGpuLayout.WriteMetadata(metadata);
                    BatchID batchId = m_Group.AddBatch(metadata, buffer.bufferHandle);
                    if (batchId == BatchID.Null)
                    {
                        buffer.Dispose();
                        buffer = null;
                        EnterMacroOnly("BatchRendererGroup returned BatchID.Null.");
                        return false;
                    }

                    candidate = new ViewResources(buffer, batchId, viewKey.Value, frameRevision);
                    buffer = null;
                }
                finally
                {
                    metadata.Dispose();
                }

                if (!m_ViewDrawDiagnostics.TryAdd(viewKey.Value, new RadialBatchViewDrawDiagnostics(in viewKey, frameRevision, 0)))
                {
                    throw new InvalidOperationException("BRG view diagnostics already exists.");
                }

                m_ViewResources.Add(viewKey.Value, candidate);
                candidate = null;
                SetState(RadialBatchBackendState.Active);
                return true;
            }
            catch (Exception exception)
            {
                candidate?.Dispose();
                Debug.LogError($"[Omni][BRG] View resource creation failed: {exception.Message}");
                buffer?.Dispose();
                Interlocked.Increment(ref m_FaultCount);
                SetState(RadialBatchBackendState.Faulted);
                return false;
            }
        }

        /// <summary>
        /// 既存viewのCamera固有headerだけを更新します。
        /// </summary>
        /// <param name="viewKey">更新するCameraのキーです。</param>
        /// <param name="frameRevision">このheaderが対応するCamera Snapshot revisionです。</param>
        /// <param name="header">viewごとの投影・warpデータ。粒子recordの再アップロードは行いません。</param>
        /// <returns>登録済みviewを更新できた場合trueです。未登録・非有限値ではfalseです。</returns>
        public bool TryUpdateViewHeader(
            in RadialBatchViewKey viewKey,
            ulong frameRevision,
            in RadialBrgViewHeader header)
        {
            if (!IsReady || !viewKey.IsValid || !header.IsFinite() ||
                !m_ViewResources.TryGetValue(viewKey.Value, out ViewResources resources))
            {
                return false;
            }

            try
            {
                UploadHeader(resources.Buffer, in header);
                resources.FrameRevision = frameRevision;
                m_ViewDrawDiagnostics[viewKey.Value] = new RadialBatchViewDrawDiagnostics(in viewKey, frameRevision, 0);
                SetState(RadialBatchBackendState.Active);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[Omni][BRG] View header upload failed: {exception.Message}");
                Interlocked.Increment(ref m_FaultCount);
                SetState(RadialBatchBackendState.Faulted);
                return false;
            }
        }

        /// <summary>
        /// Camera破棄またはScene unload時にview固有のBatchIDとGPU bufferを解放します。
        /// </summary>
        /// <param name="viewKey">解放するCameraのEntityId由来キー。未登録なら何もしません。</param>
        public void RemoveView(in RadialBatchViewKey viewKey)
        {
            if (!m_ViewResources.TryGetValue(viewKey.Value, out ViewResources resources))
            {
                return;
            }

            if (m_Group != null && resources.BatchId != BatchID.Null)
            {
                m_Group.RemoveBatch(resources.BatchId);
            }

            m_ViewResources.Remove(viewKey.Value);
            m_ViewDrawDiagnostics.TryRemove(viewKey.Value, out _);
            resources.Dispose();
            if (m_ViewResources.Count == 0 && BackendState == RadialBatchBackendState.Active)
            {
                SetState(RadialBatchBackendState.Ready);
            }
        }

        /// <summary>
        /// 全BRG資源を解放します。OnDisable、Scene unload、domain reloadで呼び、
        /// GraphicsBufferやBatchIDを次のSceneへ持ち越しません。
        /// </summary>
        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;
            foreach (ViewResources resources in m_ViewResources.Values)
            {
                if (m_Group != null && resources.BatchId != BatchID.Null)
                {
                    m_Group.RemoveBatch(resources.BatchId);
                }

                resources.Dispose();
            }

            m_ViewResources.Clear();
            m_ViewDrawDiagnostics.Clear();
            DisposeGroupResources();
            SetState(RadialBatchBackendState.Disabled);
        }

        private JobHandle OnPerformCulling(
            BatchRendererGroup rendererGroup,
            BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput,
            IntPtr userContext)
        {
            Interlocked.Increment(ref m_CullingCallbackCount);
            if (m_Disposed || !IsReady)
            {
                Interlocked.Increment(ref m_MacroOnlyCount);
                return default;
            }

            if (cullingContext.viewType != BatchCullingViewType.Camera)
            {
                // Saturn v1はLightなどの非Camera viewを描画対象にしない。これは縮退ではない。
                return default;
            }

            EntityId viewId = cullingContext.viewID.GetEntityId();
            RadialBatchViewKey viewKey = new RadialBatchViewKey(viewId);
            if (!viewKey.IsValid || !m_ViewResources.TryGetValue(viewKey.Value, out ViewResources resources))
            {
                Interlocked.Increment(ref m_UnregisteredViewCount);
                return default;
            }

            bool hasCurrentSnapshot = RadialViewRegistry.TryGetCurrent(viewId, out Omni.Rendering.Radial.ViewSnapshot snapshot);
            bool hasMatchingViewData = hasCurrentSnapshot &&
                snapshot.Matches(viewId, resources.FrameRevision);
            if (!hasMatchingViewData || !snapshot.IsBatchCameraView ||
                !snapshot.IsCullingDataUsable)
            {
                // Snapshot欠損・stale header・非有限入力では、false negativeを避けて全Residentを描く。
                // BRGが未登録のviewだけは専用RawBufferを選べないため、別RendererのMacroへ委ねる。
                if (!hasMatchingViewData)
                {
                    Interlocked.Increment(ref m_StaleViewCount);
                }

                Interlocked.Increment(ref m_FailOpenCount);
                return ScheduleAllResidentVisible(in cullingContext, cullingOutput, resources);
            }

            if (!HasFiniteCullingContext(in cullingContext) || m_ContentProvider == null)
            {
                Interlocked.Increment(ref m_FailOpenCount);
                return ScheduleAllResidentVisible(in cullingContext, cullingOutput, resources);
            }

            NativeArray<int> visibleInstanceIndices = new NativeArray<int>(
                m_Configuration.ResidentInstanceCount,
                Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            NativeReference<int> visibleInstanceCount = new NativeReference<int>(Allocator.TempJob);
            visibleInstanceCount.Value = -1;
            try
            {
                RadialBatchCullingInput input = new RadialBatchCullingInput(
                    in viewKey,
                    snapshot.FrameRevision,
                    in snapshot.Frustum,
                    in snapshot.NearClip,
                    in snapshot.FarClip,
                    cullingContext.cullingPlanes,
                    cullingContext.cullingSplits,
                    cullingContext.projectionType,
                    cullingContext.localToWorldMatrix,
                    forceAllVisible: false);
                JobHandle cullingJob = m_ContentProvider.ScheduleCulling(
                    in input,
                    visibleInstanceIndices,
                    visibleInstanceCount,
                    default);
                return ScheduleDrawOutput(
                    in cullingContext,
                    cullingOutput,
                    resources,
                    visibleInstanceIndices,
                    visibleInstanceCount,
                    cullingJob);
            }
            catch (Exception exception)
            {
                visibleInstanceIndices.Dispose();
                visibleInstanceCount.Dispose();
                Debug.LogError($"[Omni][BRG] Culling provider failed open: {exception.Message}");
                Interlocked.Increment(ref m_FailOpenCount);
                return ScheduleAllResidentVisible(in cullingContext, cullingOutput, resources);
            }
        }

        private JobHandle ScheduleAllResidentVisible(
            in BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput,
            ViewResources resources)
        {
            NativeArray<int> visibleInstanceIndices = new NativeArray<int>(
                m_Configuration.ResidentInstanceCount,
                Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            NativeReference<int> visibleInstanceCount = new NativeReference<int>(Allocator.TempJob);
            JobHandle fillJob = new FillAllResidentIdsJob
            {
                VisibleInstanceIndices = visibleInstanceIndices
            }.Schedule(m_Configuration.ResidentInstanceCount, 128);
            JobHandle countJob = new SetVisibleCountJob
            {
                VisibleInstanceCount = visibleInstanceCount,
                Count = m_Configuration.ResidentInstanceCount
            }.Schedule(fillJob);
            return ScheduleDrawOutput(
                in cullingContext,
                cullingOutput,
                resources,
                visibleInstanceIndices,
                visibleInstanceCount,
                countJob);
        }

        /// <summary>
        /// 描画命令の flags。UnityはHasMotionを持つdrawだけをObject MotionVectors passで描くので、
        /// 設定がObjectならHasMotionを付けます(Scene BRGのRadialSceneBatchBackendと同じ規則)。
        /// filterSettings.motionModeだけではObjectのMotionVectors passを通りません。
        /// </summary>
        internal static BatchDrawCommandFlags DrawCommandFlags(MotionVectorGenerationMode motionMode)
        {
            return motionMode == MotionVectorGenerationMode.Object
                ? BatchDrawCommandFlags.HasMotion
                : BatchDrawCommandFlags.None;
        }

        private JobHandle ScheduleDrawOutput(
            in BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput,
            ViewResources resources,
            NativeArray<int> visibleInstanceIndices,
            NativeReference<int> visibleInstanceCount,
            JobHandle cullingDependency)
        {
            OutputAllocation allocation = AllocateOutputMemory();
            if (!allocation.IsCreated)
            {
                Interlocked.Increment(ref m_FaultCount);
                SetState(RadialBatchBackendState.Faulted);
                JobHandle disposeIndices = visibleInstanceIndices.Dispose(cullingDependency);
                return visibleInstanceCount.Dispose(disposeIndices);
            }

            try
            {
                allocation.DrawCommands[0] = new BatchDrawCommand
                {
                    flags = DrawCommandFlags(m_Configuration.MotionMode),
                    batchID = resources.BatchId,
                    materialID = m_MaterialId,
                    meshID = m_MeshId,
                    submeshIndex = (ushort)m_Configuration.SubmeshIndex,
                    splitVisibilityMask = GetVisibleSplitMask(in cullingContext),
                    lightmapIndex = 0,
                    sortingPosition = 0,
                    visibleOffset = 0U,
                    visibleCount = MinimumDirectDrawInstanceCount,
                    activeMeshLod = 0
                };
                allocation.DrawRanges[0] = new BatchDrawRange
                {
                    drawCommandsType = BatchDrawCommandType.Direct,
                    drawCommandsBegin = 0U,
                    drawCommandsCount = 1U,
                    filterSettings = new BatchFilterSettings
                    {
                        renderingLayerMask = m_Configuration.RenderingLayerMask,
                        layer = m_Configuration.Layer,
                        rendererPriority = 0,
                        motionMode = m_Configuration.MotionMode,
                        shadowCastingMode = m_Configuration.ShadowCastingMode,
                        receiveShadows = m_Configuration.ReceiveShadows,
                        staticShadowCaster = false,
                        allDepthSorted = false,
                        sceneCullingMask = cullingContext.sceneCullingMask
                    }
                };
                cullingOutput.drawCommands[0] = new BatchCullingOutputDrawCommands
                {
                    drawCommands = allocation.DrawCommands,
                    drawCommandCount = 1,
                    visibleInstances = allocation.VisibleInstances,
                    visibleInstanceCount = MinimumDirectDrawInstanceCount,
                    drawRanges = allocation.DrawRanges,
                    drawRangeCount = 1
                };
                int directDrawCommandCount = cullingOutput.drawCommands[0].drawCommandCount;
                Interlocked.Add(ref m_DrawCommandCount, directDrawCommandCount);
                RadialBatchViewKey diagnosticsViewKey = new RadialBatchViewKey(resources.ViewKey);
                m_ViewDrawDiagnostics[resources.ViewKey] = new RadialBatchViewDrawDiagnostics(
                    in diagnosticsViewKey, resources.FrameRevision, directDrawCommandCount);


                JobHandle finalizeJob = new FinalizeCullingOutputJob
                {
                    SourceVisibleInstanceIndices = visibleInstanceIndices,
                    SourceVisibleInstanceCount = visibleInstanceCount,
                    CullingOutput = cullingOutput.drawCommands,
                    Capacity = m_Configuration.ResidentInstanceCount
                }.Schedule(cullingDependency);
                JobHandle disposeIndices = visibleInstanceIndices.Dispose(finalizeJob);
                return visibleInstanceCount.Dispose(disposeIndices);
            }
            catch (Exception exception)
            {
                cullingOutput.drawCommands[0] = default;
                allocation.Dispose();
                Debug.LogError($"[Omni][BRG] Draw output allocation failed: {exception.Message}");
                Interlocked.Increment(ref m_FaultCount);
                SetState(RadialBatchBackendState.Faulted);
                JobHandle disposeIndices = visibleInstanceIndices.Dispose(cullingDependency);
                return visibleInstanceCount.Dispose(disposeIndices);
            }
        }

        private OutputAllocation AllocateOutputMemory()
        {
            int visibleCapacity = checked(m_Configuration.ResidentInstanceCount + 1);
            int* visibleInstances = (int*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<int>() * visibleCapacity,
                UnsafeUtility.AlignOf<int>(),
                Allocator.TempJob);
            BatchDrawCommand* drawCommands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawCommand>(),
                UnsafeUtility.AlignOf<BatchDrawCommand>(),
                Allocator.TempJob);
            BatchDrawRange* drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawRange>(),
                UnsafeUtility.AlignOf<BatchDrawRange>(),
                Allocator.TempJob);
            OutputAllocation allocation = new OutputAllocation(
                visibleInstances,
                drawCommands,
                drawRanges);
            if (!allocation.IsCreated)
            {
                allocation.Dispose();
            }

            return allocation;
        }

        private bool TryValidateConfiguration(out string reason)
        {
            reason = string.Empty;
            if (m_ContentProvider == null)
            {
                reason = OmniL10n.Tr("IRadialBatchContentProvider is missing.");
                return false;
            }

            if (m_Configuration.Mesh == null || m_Configuration.Material == null)
            {
                reason = OmniL10n.Tr("BRG mesh or material is missing.");
                return false;
            }

            if (m_Configuration.ResidentInstanceCount <= 0 ||
                m_ContentProvider.ResidentInstanceCount != m_Configuration.ResidentInstanceCount)
            {
                reason = OmniL10n.Tr("Resident instance count does not match the content provider.");
                return false;
            }

            if (m_Configuration.SubmeshIndex < 0 ||
                m_Configuration.SubmeshIndex >= m_Configuration.Mesh.subMeshCount)
            {
                reason = OmniL10n.Tr("The configured BRG submesh index is invalid.");
                return false;
            }

            if (m_Configuration.RenderingLayerMask == 0U || !IsFiniteBounds(m_Configuration.GlobalBounds))
            {
                reason = OmniL10n.Tr("BRG global bounds or rendering layer mask is invalid.");
                return false;
            }

            if (m_Configuration.InstanceRecordByteSize <= 0 ||
                (m_Configuration.InstanceRecordByteSize & (sizeof(uint) - 1)) != 0)
            {
                reason = OmniL10n.Tr("BRG instance record byte size must be a positive multiple of four.");
                return false;
            }

            if (!RadialBrgGpuLayout.IsHeaderLayoutValid())
            {
                reason = OmniL10n.Tr("Radial BRG C# header layout does not match the shader contract.");
                return false;
            }

            if (BatchRendererGroup.BufferTarget != BatchBufferTarget.RawBuffer)
            {
                reason = OmniL10n.Tr("The active graphics API does not expose a BRG RawBuffer target.");
                return false;
            }

            return true;
        }

        private void UploadViewData<T>(
            GraphicsBuffer buffer,
            in RadialBrgViewHeader header,
            NativeArray<T> particleRecords)
            where T : unmanaged
        {
            UploadHeader(buffer, in header);
            NativeArray<uint> particleWords = particleRecords.Reinterpret<uint>(
                m_Configuration.InstanceRecordByteSize);
            buffer.SetData(
                particleWords,
                0,
                RadialBrgGpuLayout.ParticleDataOffsetWords,
                particleWords.Length);
        }

        private static void UploadHeader(GraphicsBuffer buffer, in RadialBrgViewHeader header)
        {
            NativeArray<float> defaults = new NativeArray<float>(
                RadialBrgGpuLayout.HeaderDataOffsetBytes / sizeof(float),
                Allocator.Temp,
                NativeArrayOptions.ClearMemory);
            NativeArray<RadialBrgViewHeader> headerData = new NativeArray<RadialBrgViewHeader>(
                1,
                Allocator.Temp,
                NativeArrayOptions.UninitializedMemory);
            try
            {
                int transformFloatOffset =
                    (int)RadialBrgGpuLayout.TransformDataOffsetBytes / sizeof(float);
                defaults[transformFloatOffset] = 1f;
                defaults[transformFloatOffset + 4] = 1f;
                defaults[transformFloatOffset + 8] = 1f;
                buffer.SetData(defaults);

                headerData[0] = header;
                NativeArray<uint> headerWords = headerData.Reinterpret<uint>(
                    RadialBrgGpuLayout.HeaderByteSize);
                buffer.SetData(
                    headerWords,
                    0,
                    RadialBrgGpuLayout.HeaderDataOffsetBytes / sizeof(uint),
                    headerWords.Length);
            }
            finally
            {
                defaults.Dispose();
                headerData.Dispose();
            }
        }

        private static ushort GetVisibleSplitMask(in BatchCullingContext cullingContext)
        {
            int splitCount = Math.Min(cullingContext.cullingSplits.Length, sizeof(ushort) * 8);
            ushort result = 0;
            for (int index = 0; index < splitCount; index++)
            {
                ushort bit = (ushort)(1 << index);
                if ((cullingContext.splitExclusionMask & bit) == 0)
                {
                    result |= bit;
                }
            }

            return result == 0 ? (ushort)1 : result;
        }

        private static bool HasFiniteCullingContext(in BatchCullingContext cullingContext)
        {
            if (cullingContext.cullingPlanes.Length == 0 || !IsFiniteMatrix(cullingContext.localToWorldMatrix))
            {
                return false;
            }

            for (int index = 0; index < cullingContext.cullingPlanes.Length; index++)
            {
                Plane plane = cullingContext.cullingPlanes[index];
                if (!float.IsFinite(plane.normal.x) ||
                    !float.IsFinite(plane.normal.y) ||
                    !float.IsFinite(plane.normal.z) ||
                    !float.IsFinite(plane.distance))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsFiniteBounds(Bounds bounds)
        {
            return IsFiniteVector(bounds.center) &&
                   IsFiniteVector(bounds.size) &&
                   bounds.size.x > 0f &&
                   bounds.size.y > 0f &&
                   bounds.size.z > 0f;
        }

        private static bool IsFiniteMatrix(Matrix4x4 matrix)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!float.IsFinite(matrix[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool IsFiniteVector(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private void EnterMacroOnly(string reason)
        {
            Debug.LogWarning($"[Omni][BRG] MacroOnly: {reason}");
            Interlocked.Increment(ref m_MacroOnlyCount);
            SetState(RadialBatchBackendState.MacroOnly);
        }

        private void SetState(RadialBatchBackendState state)
        {
            Volatile.Write(ref m_BackendState, (int)state);
        }

        private void DisposeGroupResources()
        {
            if (m_Group == null)
            {
                return;
            }

            if (m_HasRegisteredMaterial)
            {
                m_Group.UnregisterMaterial(m_MaterialId);
                m_HasRegisteredMaterial = false;
            }

            if (m_HasRegisteredMesh)
            {
                m_Group.UnregisterMesh(m_MeshId);
                m_HasRegisteredMesh = false;
            }

            m_Group.Dispose();
            m_Group = null;
        }

        private sealed class ViewResources : IDisposable
        {
            public ViewResources(GraphicsBuffer buffer, BatchID batchId, ulong viewKey, ulong frameRevision)
            {
                Buffer = buffer;
                BatchId = batchId;
                FrameRevision = frameRevision;
                ViewKey = viewKey;
            }

            public GraphicsBuffer Buffer { get; }

            public BatchID BatchId { get; }

            public ulong FrameRevision { get; set; }

            public ulong ViewKey { get; }

            public void Dispose()
            {
                Buffer?.Dispose();
            }
        }

        private readonly struct OutputAllocation
        {
            public OutputAllocation(
                int* visibleInstances,
                BatchDrawCommand* drawCommands,
                BatchDrawRange* drawRanges)
            {
                VisibleInstances = visibleInstances;
                DrawCommands = drawCommands;
                DrawRanges = drawRanges;
            }

            public int* VisibleInstances { get; }

            public BatchDrawCommand* DrawCommands { get; }

            public BatchDrawRange* DrawRanges { get; }

            public bool IsCreated =>
                VisibleInstances != null &&
                DrawCommands != null &&
                DrawRanges != null;

            public void Dispose()
            {
                if (VisibleInstances != null)
                {
                    UnsafeUtility.Free(VisibleInstances, Allocator.TempJob);
                }

                if (DrawCommands != null)
                {
                    UnsafeUtility.Free(DrawCommands, Allocator.TempJob);
                }

                if (DrawRanges != null)
                {
                    UnsafeUtility.Free(DrawRanges, Allocator.TempJob);
                }
            }
        }

        private struct FillAllResidentIdsJob : IJobParallelFor
        {
            public NativeArray<int> VisibleInstanceIndices;

            public void Execute(int index)
            {
                // 0はGPU buffer先頭の退化sentinelなので、実粒子は常に1始まりです。
                VisibleInstanceIndices[index] = index + 1;
            }
        }

        private struct SetVisibleCountJob : IJob
        {
            public NativeReference<int> VisibleInstanceCount;
            public int Count;

            public void Execute()
            {
                VisibleInstanceCount.Value = Count;
            }
        }

        private unsafe struct FinalizeCullingOutputJob : IJob
        {
            [ReadOnly] public NativeArray<int> SourceVisibleInstanceIndices;
            [ReadOnly] public NativeReference<int> SourceVisibleInstanceCount;
            [NativeDisableUnsafePtrRestriction]
            public NativeArray<BatchCullingOutputDrawCommands> CullingOutput;
            public int Capacity;

            public void Execute()
            {
                BatchCullingOutputDrawCommands output = CullingOutput[0];
                int requestedCount = SourceVisibleInstanceCount.Value;
                bool invalidResult = requestedCount < 0 || requestedCount > Capacity;
                if (!invalidResult)
                {
                    for (int index = 0; index < requestedCount; index++)
                    {
                        int instanceId = SourceVisibleInstanceIndices[index];
                        if (instanceId <= 0 || instanceId > Capacity)
                        {
                            invalidResult = true;
                            break;
                        }
                    }
                }

                int drawCount;
                if (invalidResult)
                {
                    // Providerが壊れた場合に一部IDを落とす方が危険なので、全Resident可視へ倒す。
                    for (int index = 0; index < Capacity; index++)
                    {
                        output.visibleInstances[index] = index + 1;
                    }

                    drawCount = Capacity;
                }
                else
                {
                    for (int index = 0; index < requestedCount; index++)
                    {
                        output.visibleInstances[index] = SourceVisibleInstanceIndices[index];
                    }

                    drawCount = requestedCount;
                }

                // BatchDrawCommand.visibleCountは1より大きい必要があるため、0/1件は
                // size=0のindex 0 sentinelで埋める。可視の実粒子は重複描画しない。
                while (drawCount < MinimumDirectDrawInstanceCount)
                {
                    output.visibleInstances[drawCount] = 0;
                    drawCount++;
                }

                output.visibleInstanceCount = drawCount;
                output.drawCommands[0].visibleCount = (uint)drawCount;
                output.drawRanges[0].drawCommandsCount = 1U;
                CullingOutput[0] = output;
            }
        }
    }
}
