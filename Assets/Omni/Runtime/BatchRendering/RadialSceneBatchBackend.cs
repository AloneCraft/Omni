using System;
using System.Collections.Generic;
using System.Threading;
using Omni;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>Scene BRG初期化が描画可能・空待機・実失敗のどれで終わったかを表します。</summary>
    internal enum RadialSceneBatchInitializationResult : byte
    {
        /// <summary>描画可能instanceを構築できました。</summary>
        Ready = 0,

        /// <summary>描画可能instanceがなく、次の再構築要求を待ちます。</summary>
        Empty = 1,

        /// <summary>ManifestやMaterial等の契約違反で初期化できませんでした。</summary>
        Failed = 2,
    }

    /// <summary>通常Scene内のMeshRendererを所有するScene専用BRG backendです。</summary>
    internal sealed unsafe partial class RadialSceneBatchBackend : IDisposable
    {
        private readonly List<RendererOwnership> m_Ownership = new();
        private readonly List<LogicalResident> m_LogicalResidents = new();
        private readonly Dictionary<LogicalTransform, List<int>> m_LogicalDependents = new();
        private readonly List<MeshRenderer> m_PendingOwnership = new();
        private readonly List<RadialSceneBatchVisibilityRelay> m_VisibilityRelays = new();
        private readonly Dictionary<Mesh, BatchMeshID> m_MeshIds = new();
        private readonly Dictionary<Material, BatchMaterialID> m_MaterialIds = new();

        private BatchRendererGroup m_Group;
        private BatchID m_BatchId;
        private GraphicsBuffer m_Buffer;
        private TransformAccessArray m_Transforms;
        private RadialSceneBatchGpuLayout m_Layout;
        private NativeArray<RadialPackedMatrix> m_ObjectToWorld;
        private NativeArray<RadialPackedMatrix> m_WorldToObject;
        private NativeArray<RadialPackedMatrix> m_PreviousObjectToWorld;
        private NativeArray<RadialPackedMatrix> m_PreviousWorldToObject;
        private NativeArray<Vector4> m_LightmapScaleOffset;
        private NativeArray<SHCoefficients> m_SphericalHarmonics;
        private NativeArray<float> m_UseRadialTransform;
        private NativeArray<Vector4> m_RadialTransformRelative;
        private NativeArray<Vector4> m_RadialTransformExponents;
        private NativeArray<Vector4> m_RadialBasisRow0;
        private NativeArray<Vector4> m_RadialBasisRow1;
        private NativeArray<Vector4> m_RadialBasisRow2;
        private NativeArray<Vector4> m_RadialNormalRow0;
        private NativeArray<Vector4> m_RadialNormalRow1;
        private NativeArray<Vector4> m_RadialNormalRow2;
        private NativeArray<float> m_UseRigidAnchor;
        private NativeArray<float> m_LabelVisible;
        private NativeArray<Vector3> m_LocalBoundsCenter;
        private NativeArray<Vector3> m_LocalBoundsExtents;
        private NativeArray<SceneInstanceData> m_Instances;
        private NativeArray<SceneBatchData> m_Batches;
        private NativeArray<int> m_BatchInstanceIds;
        private NativeArray<int> m_TransformChanged;
        private NativeArray<byte> m_TransformChangedResidents;
        private NativeArray<byte> m_StaticFlags;
        private HashSet<int> m_DirtyLogicalResidents = new();
        private MeshRenderer[] m_LogicalRendererByResident = Array.Empty<MeshRenderer>();
        private bool m_LogicalChangeEventsSubscribed;
        private bool m_Disposed;
        private bool m_FaultLogged;
        private int m_State = (int)RadialBatchBackendState.Disabled;
        private int m_CullingInvocationCount;
        private int m_LastVisibleCount;
        private int m_LastCommandCount;
        private int m_LastCullingViewType;
        private int m_CameraCullingInvocationCount;
        private int m_LogicalPoseResolutionCount;
        private int m_LastCameraVisibleCount;
        private int m_LastCameraCommandCount;
        private long m_LastCameraViewEntityId;
        private long m_LastDrawRangeSceneCullingMask;
        // 複数Cameraが同じEditor frameでカリングされるため、単一の"last camera"だけでは
        // Scene View packetをGame/Preview Cameraが上書きします。診断専用の固定ringへ
        // view別の最新packetを残します（カリングcallback内でmanaged allocationしません）。
        private const int CameraDiagnosticCapacity = 32;
        private readonly long[] m_CameraDiagnosticViewIds =
            new long[CameraDiagnosticCapacity];
        private readonly int[] m_CameraDiagnosticVisibleCounts =
            new int[CameraDiagnosticCapacity];
        private readonly int[] m_CameraDiagnosticCommandCounts =
            new int[CameraDiagnosticCapacity];
        private readonly int[] m_CameraDiagnosticVersions =
            new int[CameraDiagnosticCapacity];
        private int m_CameraDiagnosticSequence;

        /// <summary>Renderer抑止まで完了したかを返します。</summary>
        public bool IsActive => State == RadialBatchBackendState.Active;

        /// <summary>backend状態です。</summary>
        public RadialBatchBackendState State => (RadialBatchBackendState)m_State;

        /// <summary>sentinelを除くresident数です。</summary>
        public int ResidentInstanceCount => m_Instances.IsCreated ? m_Instances.Length - 1 : 0;

        internal int CullingInvocationCount =>
            Volatile.Read(ref m_CullingInvocationCount);
        internal int LastVisibleCount => Volatile.Read(ref m_LastVisibleCount);
        internal int LastCommandCount => Volatile.Read(ref m_LastCommandCount);
        internal BatchCullingViewType LastCullingViewType =>
            (BatchCullingViewType)Volatile.Read(ref m_LastCullingViewType);
        internal int CameraCullingInvocationCount =>
            Volatile.Read(ref m_CameraCullingInvocationCount);
        internal int LogicalPoseResolutionCount =>
            Volatile.Read(ref m_LogicalPoseResolutionCount);
        internal int LastCameraVisibleCount => Volatile.Read(ref m_LastCameraVisibleCount);
        internal int LastCameraCommandCount => Volatile.Read(ref m_LastCameraCommandCount);
        internal RadialBatchViewKey LastCameraViewKey => new(
            unchecked((ulong)Volatile.Read(ref m_LastCameraViewEntityId)));

        internal int RecordCameraCullingDiagnostics(
            RadialBatchViewKey viewKey, int visibleCount, int commandCount)
        {
            int sequence = Interlocked.Increment(ref m_CameraDiagnosticSequence);
            int slot = sequence & (CameraDiagnosticCapacity - 1);
            Volatile.Write(ref m_CameraDiagnosticVersions[slot], 0);
            Volatile.Write(
                ref m_CameraDiagnosticViewIds[slot],
                unchecked((long)viewKey.Value));
            Volatile.Write(ref m_CameraDiagnosticVisibleCounts[slot], visibleCount);
            Volatile.Write(ref m_CameraDiagnosticCommandCounts[slot], commandCount);
            // versionを最後に公開し、main threadが半端なpacketを読まないようにします。
            Volatile.Write(ref m_CameraDiagnosticVersions[slot], sequence);
            return sequence;
        }

        internal bool TryGetCameraCullingDiagnostics(
            RadialBatchViewKey viewKey,
            out int sequence,
            out int visibleCount,
            out int commandCount)
        {
            sequence = 0;
            visibleCount = 0;
            commandCount = 0;
            long expected = unchecked((long)viewKey.Value);
            for (int slot = 0; slot < CameraDiagnosticCapacity; slot++)
            {
                int before = Volatile.Read(ref m_CameraDiagnosticVersions[slot]);
                if (before <= sequence || before == 0 ||
                    Volatile.Read(ref m_CameraDiagnosticViewIds[slot]) != expected)
                {
                    continue;
                }

                int candidateVisible =
                    Volatile.Read(ref m_CameraDiagnosticVisibleCounts[slot]);
                int candidateCommands =
                    Volatile.Read(ref m_CameraDiagnosticCommandCounts[slot]);
                int after = Volatile.Read(ref m_CameraDiagnosticVersions[slot]);
                if (before != after)
                {
                    continue;
                }

                sequence = before;
                visibleCount = candidateVisible;
                commandCount = candidateCommands;
            }

            return sequence != 0;
        }
        internal ulong LastDrawRangeSceneCullingMask =>
            unchecked((ulong)Volatile.Read(ref m_LastDrawRangeSceneCullingMask));
        internal ulong FirstBatchSceneCullingMask =>
            m_Batches.IsCreated && m_Batches.Length > 0
                ? m_Batches[0].SceneCullingMask
                : 0UL;
        internal float FirstResidentRadialMode =>
            m_UseRadialTransform.IsCreated && m_UseRadialTransform.Length > 1
                ? m_UseRadialTransform[1]
                : 0f;
        internal Vector4 FirstResidentRadialRelative =>
            m_RadialTransformRelative.IsCreated && m_RadialTransformRelative.Length > 1
                ? m_RadialTransformRelative[1]
                : Vector4.zero;
        internal Vector4 FirstResidentRadialExponents =>
            m_RadialTransformExponents.IsCreated && m_RadialTransformExponents.Length > 1
                ? m_RadialTransformExponents[1]
                : Vector4.zero;
        internal Vector4 FirstResidentRadialBasisRow0 =>
            m_RadialBasisRow0.IsCreated && m_RadialBasisRow0.Length > 1
                ? m_RadialBasisRow0[1]
                : Vector4.zero;
        internal string FirstBatchRegistrationDiagnostics
        {
            get
            {
                if (!m_Batches.IsCreated || m_Batches.Length == 0) return "None";
                SceneBatchData batch = m_Batches[0];
                string mesh = "<unresolved>";
                foreach (KeyValuePair<Mesh, BatchMeshID> pair in m_MeshIds)
                    if (pair.Value == batch.MeshId) { mesh = pair.Key?.name ?? "<null>"; break; }
                string material = "<unresolved>";
                foreach (KeyValuePair<Material, BatchMaterialID> pair in m_MaterialIds)
                    if (pair.Value == batch.MaterialId)
                    {
                        material = (pair.Key?.name ?? "<null>") + "/" +
                            (pair.Key?.shader?.name ?? "<null shader>") +
                            "/passes=" + (pair.Key?.passCount ?? -1) +
                            "/instancing=" + (pair.Key?.enableInstancing ?? false);
                        break;
                    }
                return "batch=" + m_BatchId.value + ", meshId=" + batch.MeshId.value +
                    ", materialId=" + batch.MaterialId.value + ", mesh=" + mesh +
                    ", material=" + material + ", submesh=" + batch.SubmeshIndex;
            }
        }

        /// <summary>Sceneを収集し、全検証成功後にRenderer所有権を移します。</summary>
        public RadialSceneBatchInitializationResult TryInitialize(
            RadialBrgMaterialManifest manifest,
            out string reason)
        {
            reason = string.Empty;
            m_State = (int)RadialBatchBackendState.Initializing;
            if (manifest == null || BatchRendererGroup.BufferTarget != BatchBufferTarget.RawBuffer)
            {
                reason = "Manifest or RawBuffer support is unavailable.";
                return RadialSceneBatchInitializationResult.Failed;
            }

            // Domain Reload後もnative Renderer上のOmni MPBは残るため、登録時だけ
            // Radial target registryを同期して外部MPBと誤判定しないようにします。
            RadialGlobalRenderSystem.RefreshTargets();
            var renderers = new List<MeshRenderer>(4096);
            CollectSceneRenderers(renderers);
            RadialBatchRendererRegistry.AppendRegisteredRenderers(renderers);
            var instances = new List<InstanceBuildRecord>(renderers.Count);
            var references = new List<DrawReferenceBuildRecord>(renderers.Count * 2);
            RadialSceneBatchInitializationResult buildResult =
                TryBuildRecords(
                    renderers, manifest, instances, references, out reason);
            if (buildResult != RadialSceneBatchInitializationResult.Ready)
            {
                return buildResult;
            }

            references.Sort((left, right) => left.Key.CompareTo(right.Key));
            try
            {
                AllocateResidentData(instances, references);
                SubscribeLogicalChangeEvents();
                AttachVisibilityRelays(instances);
                CreateBatchRendererGroup(references);
                UploadAllResidentData();
                PrepareRendererOwnership(instances);
                m_State = (int)RadialBatchBackendState.Ready;
                return RadialSceneBatchInitializationResult.Ready;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                DisposeResources(restoreRenderers: true);
                m_State = (int)RadialBatchBackendState.Faulted;
                return RadialSceneBatchInitializationResult.Failed;
            }
        }

        /// <summary>
        /// GameObject階層のactive切替をイベントでNative residentへ反映します。
        /// Renderer全体を毎フレーム走査せず、状態が変わったinstanceだけを書き換えます。
        /// </summary>
        private void AttachVisibilityRelays(List<InstanceBuildRecord> instances)
        {
            for (int index = 0; index < instances.Count; index++)
            {
                InstanceBuildRecord source = instances[index];
                var relay = source.Renderer.gameObject
                    .AddComponent<RadialSceneBatchVisibilityRelay>();
                relay.hideFlags = HideFlags.HideAndDontSave;
                relay.Configure(this, source.ResidentIndex, source.Renderer);
                m_VisibilityRelays.Add(relay);
            }
        }

        internal void SetResidentVisibility(
            int residentIndex,
            MeshRenderer renderer,
            bool hierarchyActive)
        {
            if (m_Disposed || !m_Instances.IsCreated ||
                residentIndex <= 0 || residentIndex >= m_Instances.Length)
            {
                return;
            }

            byte enabled = renderer != null && renderer.enabled && hierarchyActive
                ? (byte)1
                : (byte)0;
            SceneInstanceData instance = m_Instances[residentIndex];
            if (instance.Enabled == enabled) return;
            instance.Enabled = enabled;
            m_Instances[residentIndex] = instance;
        }

        /// <summary>
        /// 旧backendのRenderer所有権を描画状態を戻さず候補へ移します。
        /// 新規Rendererは全参照を事前検証してから抑止するため、構築失敗では既存描画を維持します。
        /// </summary>
        public bool ActivateOwnership(
            RadialSceneBatchBackend previous,
            out string reason)
        {
            reason = string.Empty;
            if (m_Disposed || State != RadialBatchBackendState.Ready)
            {
                reason = "Scene BRG backend is not ready for ownership activation.";
                return false;
            }

            foreach (MeshRenderer renderer in m_PendingOwnership)
            {
                if (renderer == null)
                {
                    reason = "A pending MeshRenderer was destroyed.";
                    return false;
                }
            }

            try
            {
                foreach (MeshRenderer renderer in m_PendingOwnership)
                {
                    if (previous != null &&
                        previous.TryTransferOwnership(
                            renderer,
                            out RadialRendererSuppressionLease transferredLease))
                    {
                        m_Ownership.Add(new RendererOwnership(renderer, transferredLease));
                        continue;
                    }

                    RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);
                    RadialRendererSuppressionLease lease =
                        RadialRendererSuppressionRegistry.AcquirePersistent(renderer);
                    m_Ownership.Add(new RendererOwnership(renderer, lease));
                }

                m_PendingOwnership.Clear();
                m_State = (int)RadialBatchBackendState.Active;
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                EnterFatalFault(reason);
                return false;
            }
        }

        private bool TryTransferOwnership(
            MeshRenderer renderer,
            out RadialRendererSuppressionLease transferredLease)
        {
            transferredLease = default;
            for (int index = 0; index < m_Ownership.Count; index++)
            {
                RendererOwnership ownership = m_Ownership[index];
                if (ownership.Renderer != renderer) continue;
                transferredLease = RadialRendererSuppressionRegistry.TransferPersistent(
                    ownership.Lease,
                    renderer);
                m_Ownership.RemoveAt(index);
                return true;
            }
            return false;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            DisposeResources(restoreRenderers: true);
            m_State = (int)RadialBatchBackendState.Disabled;
        }

        private readonly struct InstanceBuildRecord
        {
            public readonly MeshRenderer Renderer;
            public readonly Mesh Mesh;
            public readonly int ResidentIndex;
            public readonly bool Precise;
            public readonly RadialTransform RadialTransform;
            public InstanceBuildRecord(MeshRenderer renderer, Mesh mesh, int residentIndex,
                bool precise, in RadialTransform radialTransform)
            {
                Renderer = renderer; Mesh = mesh; ResidentIndex = residentIndex;
                Precise = precise; RadialTransform = radialTransform;
            }
        }

        private readonly struct DrawReferenceBuildRecord
        {
            public readonly RadialSceneBatchKey Key;
            public readonly int ResidentIndex;
            public readonly Mesh Mesh;
            public readonly Material Material;
            public DrawReferenceBuildRecord(in RadialSceneBatchKey key, int residentIndex,
                Mesh mesh, Material material)
            {
                Key = key; ResidentIndex = residentIndex; Mesh = mesh; Material = material;
            }
        }

        private readonly struct RendererOwnership
        {
            public readonly MeshRenderer Renderer;
            public readonly RadialRendererSuppressionLease Lease;

            public RendererOwnership(
                MeshRenderer renderer,
                in RadialRendererSuppressionLease lease)
            {
                Renderer = renderer;
                Lease = lease;
            }
        }

        private readonly struct LogicalResident
        {
            public readonly int ResidentIndex;
            public readonly MeshRenderer Renderer;
            public LogicalResident(int index, MeshRenderer renderer)
            { ResidentIndex = index; Renderer = renderer; }
        }

        private struct SceneInstanceData
        {
            public Vector3 Center;
            public Vector3 Extents;
            public EntityId ObjectEntityId;
            public byte Enabled;
        }

        private struct SceneBatchData
        {
            public BatchMeshID MeshId;
            public BatchMaterialID MaterialId;
            public int InstanceStart;
            public int InstanceCount;
            public int SubmeshIndex;
            public int LightmapIndex;
            public uint RenderingLayerMask;
            public ulong SceneCullingMask;
            public int Layer;
            public int RendererPriority;
            public MotionVectorGenerationMode MotionMode;
            public ShadowCastingMode ShadowCastingMode;
            public byte ReceiveShadows;
            public byte StaticShadowCaster;
            public byte Transparent;
            public SceneBatchData(
                in DrawReferenceBuildRecord source, int start, int count,
                BatchMeshID meshId, BatchMaterialID materialId)
            {
                MeshId = meshId; MaterialId = materialId;
                InstanceStart = start; InstanceCount = count;
                SubmeshIndex = source.Key.SubmeshIndex;
                LightmapIndex = source.Key.LightmapIndex;
                RenderingLayerMask = source.Key.RenderingLayerMask;
                SceneCullingMask = source.Key.SceneCullingMask;
                Layer = source.Key.Layer; RendererPriority = source.Key.RendererPriority;
                MotionMode = source.Key.MotionMode;
                ShadowCastingMode = source.Key.ShadowCastingMode;
                ReceiveShadows = source.Key.ReceiveShadows ? (byte)1 : (byte)0;
                StaticShadowCaster = source.Key.StaticShadowCaster ? (byte)1 : (byte)0;
                Transparent = source.Key.Transparent ? (byte)1 : (byte)0;
            }
        }
    }
}
