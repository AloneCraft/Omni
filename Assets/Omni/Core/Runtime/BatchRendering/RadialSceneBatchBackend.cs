using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using Omni;
using Omni.Localization;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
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

    /// <summary>稼働中backendへScene membership差分を反映した結果です。</summary>
    internal enum RadialSceneBatchPatchResult : byte
    {
        NoChanges = 0,
        Applied = 1,
        RequiresLayoutRebuild = 2,
        Failed = 3,
    }

    /// <summary>camera slotに入っている位置データの座標系です。</summary>
    internal enum RadialCameraRelativeTransformMode : byte
    {
        /// <summary>描画へ公開されていないslotです。</summary>
        None = 0,

        /// <summary>従来互換の原点基準Logical位置です。</summary>
        Absolute = 1,

        /// <summary>cameraのLogical描画中心を引いた位置です。</summary>
        CameraRelative = 2,
    }

    /// <summary>通常Scene内のMeshRendererを所有するScene専用BRG backendです。</summary>
    internal sealed unsafe partial class RadialSceneBatchBackend : IDisposable
    {
        // 動的LODが誘発した描画コストも、地形の更新時間と分けて実測します。
        private static readonly Unity.Profiling.ProfilerMarker s_MembershipPatchMarker = new("Omni.BRG.MembershipPatch");
        private static readonly Unity.Profiling.ProfilerMarker s_BuildRecordsMarker = new("Omni.BRG.BuildRecords");
        // 差分の反映(MembershipPatch)と記録づくり(BuildRecords)の内訳(2026-11-22、森の近くで 1 フレーム約 12 ms。どこが重いかを分けるため)
        private static readonly Unity.Profiling.ProfilerMarker s_PatchRetainMarker = new("Omni.BRG.Patch.Retain");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchReferencesMarker = new("Omni.BRG.Patch.References");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchBatchesMarker = new("Omni.BRG.Patch.Batches");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchApplyMarker = new("Omni.BRG.Patch.Apply");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchCommitMarker = new("Omni.BRG.Patch.Commit");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchUploadMarker = new("Omni.BRG.Patch.Upload");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchRefreshMarker = new("Omni.BRG.Patch.Refresh");
        private static readonly Unity.Profiling.ProfilerMarker s_PatchPruneMarker = new("Omni.BRG.Patch.Prune");
        private static readonly Unity.Profiling.ProfilerMarker s_BuildDirectMarker = new("Omni.BRG.Build.Direct");
        private static readonly Unity.Profiling.ProfilerMarker s_BuildMaterialsMarker = new("Omni.BRG.Build.Materials");
        private static readonly Unity.Profiling.ProfilerMarker s_BuildPoseMarker = new("Omni.BRG.Build.Pose");
        private static readonly Unity.Profiling.ProfilerMarker s_UpdateResidentDataMarker = new("Omni.BRG.UpdateResidentData");
        private static readonly Unity.Profiling.ProfilerMarker s_CameraRelativeUploadMarker = new("Omni.BRG.CameraRelativeUpload");
        private static readonly Unity.Profiling.ProfilerMarker s_HierarchyChangedMarker = new("Omni.BRG.HierarchyChanged");        private static readonly Comparison<DrawReferenceBuildRecord>
            s_DrawReferenceComparison = CompareDrawReferences;
        private readonly List<RendererOwnership> m_Ownership = new();
        private readonly HashSet<int> m_RemovedOwnershipSlots = new();
        private readonly List<Resident> m_Residents = new();
        // m_Residents の中の位置(常駐物を外すとき、一覧の全体を探さずに最後の要素と入れ替えて消すため。並び順に意味は無い)。
        private readonly Dictionary<RadialSceneResidentHandle, int> m_ResidentListIndex = new();
        private readonly Dictionary<ulong, List<RadialSceneResidentHandle>>
            m_Dependents = new();
        // 常駐物ごとに、m_Dependents のどの鍵へ登録したか(外すとき、表の全部の鍵を見ずに済ませるため。
        // 木が数千本ある森では、1 本外すたびに全部の鍵を見ていて、まとめて外すと本数の 2 乗の処理になった。2026-11-22)。
        private readonly Dictionary<RadialSceneResidentHandle, List<ulong>> m_DependencyKeysByResident = new();
        private readonly Stack<List<ulong>> m_DependencyKeyListPool = new();
        private readonly List<PendingRendererOwnership> m_PendingOwnership = new();
        private readonly List<RadialSceneBatchVisibilityRelay> m_VisibilityRelays = new();
        // m_VisibilityRelays の中の位置(外すとき、一覧の全体を null の判定をしながら探さずに、最後の要素と入れ替えて消すため。
        // 森の木は数千本あり、1 本外すたびに全部を見ていた。2026-11-22)。並び順に意味は無い(片付けで全部を回すだけ)。
        private readonly Dictionary<RadialSceneBatchVisibilityRelay, int> m_VisibilityRelayIndex = new();
        private readonly List<DrawReferenceBuildRecord> m_DrawReferences = new();
        // LODの既知差分は毎フレームではないものの、数千resident分の一時配列を都度GCへ
        // 渡さないようbackend寿命で再利用します。内容は各処理境界で必ずClearします。
        private readonly HashSet<ulong> m_KnownPatchRemovalEntityIds = new();
        private readonly HashSet<int> m_KnownPatchRemovalSlots = new();
        private readonly List<RadialSceneResidentHandle> m_KnownPatchRemovals = new();
        private readonly HashSet<ulong> m_KnownPatchAdditionEntityIds = new();
        private readonly List<MeshRenderer> m_KnownPatchAdditionCandidates = new();
        private readonly HashSet<ulong> m_KnownPatchRebindEntityIds = new();
        private readonly HashSet<int> m_KnownPatchRebindSlots = new();
        private readonly List<MeshRenderer> m_KnownPatchRebindCandidates = new();
        private readonly List<InstanceBuildRecord> m_KnownPatchInstances = new();
        private readonly List<InstanceBuildRecord> m_KnownPatchRebindInstances = new();
        private readonly List<DrawReferenceBuildRecord> m_KnownPatchReferences = new();
        private readonly List<int> m_KnownPatchAddedSlots = new();
        // 差分更新で追加する物のSHを、変更前に追加順で検証・計算して置く作業領域です。
        private readonly List<SHCoefficients> m_AddedResidentSHScratch = new();
        private readonly HashSet<MeshRenderer> m_BuildRendererSeen = new();
        private readonly Dictionary<Material, Material> m_BuildManifestMaterials = new();
        // 構築 1 回の中で、同じ元の材質から作った実行時の BRG 材質(失敗は null)。元の材質は構築の途中で変わらないので、
        // 写し直しは 1 回でよい。森の木は数種類の材質を数千本で共有し、1 本ずつ一覧の走査と値の写しをやり直して、
        // 足すフレームで約 6 ms かかっていた(2026-11-22)。次の構築へは持ち越さない(毎回、元の材質の今の値を写す)。
        private readonly Dictionary<Material, Material> m_BuildRuntimeMaterials = new();
        private readonly List<Material> m_BuildMaterials = new(4);
        private readonly List<Material> m_BuildSidecars = new(4);
        private readonly List<SceneBatchData> m_BatchBuildScratch = new();
        private readonly List<int> m_BatchInstanceIdBuildScratch = new();
        private readonly HashSet<Mesh> m_PruneUsedMeshes = new();
        private readonly HashSet<Material> m_PruneUsedMaterials = new();
        private readonly List<Mesh> m_PruneUnusedMeshes = new();
        private readonly List<Material> m_PruneUnusedMaterials = new();
        private readonly List<ulong> m_EmptyDependencyScratch = new();
        private readonly Dictionary<Mesh, BatchMeshID> m_MeshIds = new();
        private readonly Dictionary<Material, BatchMaterialID> m_MaterialIds = new();
        private readonly RadialSceneResidentStateIndex m_ResidentStateIndex;
        private readonly List<RadialSceneResidentDirtyRecord> m_DirtyResidentScratch = new();
        private readonly List<int> m_TransformUploadResidentScratch = new();
        private readonly List<int> m_RadialUploadResidentScratch = new();
        private readonly List<int> m_UploadResidentScratch = new();
        private readonly List<int> m_BasisUploadResidentScratch = new();
        private readonly List<int> m_CameraRelativeUploadResidentScratch = new();
        // float符号化が同じでも、Logical正本が変わった対象をcamera相対位置へ反映します。
        private readonly List<int> m_LogicalPoseChangedResidentScratch = new();

        private BatchRendererGroup m_Group;
        private BatchID m_BatchId;
        // BatchRendererGroupのculling callbackはCameraごとに異なるBatchIDを選びます。
        // viewIDはworker callbackから読むため、managed Dictionaryを直接参照せず、
        // 固定配列の公開値だけを参照します。
        private readonly Dictionary<ulong, int> m_CameraPacketSlots = new();
        private readonly long[] m_CameraPacketSlotViewIds =
            new long[RadialSceneBatchGpuLayout.CameraPacketCapacity];
        private readonly Camera[] m_CameraPacketSlotCameras =
            new Camera[RadialSceneBatchGpuLayout.CameraPacketCapacity];
        // GPUへ送らないcamera packet固有状態です。culling callbackから読むため、
        // view IDと同じ公開順序・clear順序を守ります。
        private readonly int[] m_CameraPacketSlotSuppressComparisonTargets =
            new int[RadialSceneBatchGpuLayout.CameraPacketCapacity];
        private readonly Omni.Logical.Position3[] m_CameraPacketLogicalCenters =
            new Omni.Logical.Position3[RadialSceneBatchGpuLayout.CameraPacketCapacity];
        private readonly int[] m_CameraRelativeTransformVersions =
            new int[RadialSceneBatchGpuLayout.CameraPacketCapacity];
        private readonly RadialCameraRelativeTransformMode[] m_CameraRelativeTransformModes =
            new RadialCameraRelativeTransformMode[RadialSceneBatchGpuLayout.CameraPacketCapacity];
        private BatchID[] m_CameraBatchIds = Array.Empty<BatchID>();
        // URPのLight culling viewには親Cameraのview IDが渡らないため、
        // beginCameraRenderingで最後に公開したcamera packet slotを別途保持します。
        private int m_CurrentRenderingCameraPacketSlot;
        private NativeArray<Vector4> m_CameraPacketUpload;
        private int m_CameraPacketOverflowCount;
        private bool m_CameraRelativeTransferFailureLogged;
        private int m_CameraRelativeTransformUploadCount;
        private long m_CameraRelativeTransformUploadBytes;
        // Logical poseが変わるたびに増やし、camera slotが古い相対位置を公開しないようにします。
        private int m_LogicalPoseVersion;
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
        // metadataはcameraごとにこの配列の別slotを参照します。巨大な絶対座標を
        // GPUで差し引かず、Logical空間で確定した相対位置だけをここへ入れます。
        private NativeArray<Vector4> m_CameraRelativeTransformRelative;
        private NativeArray<Vector4> m_CameraRelativeTransformExponents;
        // 交点方式(面と視線の交点)用に、描画の中心を物体座標で表した値の上位・下位 float(camera slot ごと)。
        private NativeArray<Vector4> m_CameraRelativeFacePlaneEyeHigh;
        private NativeArray<Vector4> m_CameraRelativeFacePlaneEyeLow;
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
        private bool m_BatchWindingChanged;
        private NativeArray<int> m_BatchInstanceIds;
        private NativeArray<int> m_TransformChanged;
        private NativeArray<byte> m_TransformChangedResidents;
        // 前フレーム行列を進めた最後のTime.frameCountです。同じフレーム内の再更新では進めません。
        private int m_LastTransformUpdateFrame = -1;
        private NativeParallelHashSet<int> m_StaticBatchResidents;
        private NativeArray<int> m_TransformResidentIndices;
        private HashSet<int> m_DirtyResidents = new();
        // 親替え後の再解決時に、旧Logical親への依存を新しい親へ付け替えます。
        private readonly HashSet<int> m_DirtyDependencyResidents = new();
        private MeshRenderer[] m_RendererByResident = Array.Empty<MeshRenderer>();
        // m_RendererByResident の逆引き(Renderer → resident)。常に同じ内容に保つため、書き換えは SetResidentRenderer / ResetResidentRenderers だけで行います。
        // 論理親子の変更通知で、全residentを IsChildOf で調べる代わりに、変わった枝の下のRendererだけを引くために使います
        // (全residentを調べると、1回の通知が常駐数に比例し、地球の森で木を作るたびに約2,000件を調べていた。2026-11-21)。
        private readonly Dictionary<MeshRenderer, int> m_ResidentByRenderer = new(RendererReferenceComparer.Instance);
        private readonly List<MeshRenderer> m_HierarchyRendererScratch = new();
        private readonly List<int> m_HierarchyResidentScratch = new();
        private Mesh[] m_MeshByResident = Array.Empty<Mesh>();
        // residentごとの、交点方式の値を作るための基底の準備(逆行列)。基底と照合して使うので、古い値が残っても誤った値は出ません。
        private NativeArray<Omni.Rendering.Radial.FacePlaneEyeObject.PreparedBasis> m_FacePlaneBasisByResident;
        private MeshRenderer[] m_PreciseRendererByResident = Array.Empty<MeshRenderer>();
        // カメラ相対の計算(CameraRelativeJob)が直接読むため、姿勢の正本をそのままNativeArrayで持つ。
        private NativeArray<Omni.Logical.RenderPose> m_LogicalPoseByResident;
        private NativeArray<int> m_CameraRelativeJobResidents;
        private NativeArray<byte> m_CameraRelativeJobStatuses;
        private RadialSceneBatchVisibilityRelay[] m_VisibilityRelayByResident =
            Array.Empty<RadialSceneBatchVisibilityRelay>();
        private int[] m_TransformIndexByResident = Array.Empty<int>();
        private bool m_ChangeEventsSubscribed;
        private bool m_ResidentRegistrationActive;
        private bool m_Disposed;
        private bool m_TransitionQuiesced;
        private int m_ActiveCullingCallbacks;
        private bool m_FaultLogged;
        // EnterFatalFaultはネイティブculling callback（main threadとは限らない）から呼ばれ得るため、
        // Renderer.forceRenderingOffを触るRestoreRendererOwnershipを直接は呼べません。予約フラグに
        // 留め、main thread保証があるRadialSceneBatchRendererService.Tick()側でFlushPendingFaultRecovery
        // として拾います。
        private bool m_PendingFaultRecovery;
        private bool m_RecoverableCullingRejectionLogged;
        private int m_RecoverableCullingRejectionCount;
        private int m_State = (int)RadialBatchBackendState.Disabled;
        private int m_CullingInvocationCount;
        private int m_LightCullingInvocationCount;
        private int m_LastLightCameraPacketSlot;
        private int m_LastLightBatchId;
        private int m_LastVisibleCount;
        private int m_LastCommandCount;
        private int m_LastCullingViewType;
        private int m_CameraCullingInvocationCount;
        private int m_PoseResolutionCount;
        private int m_PoseNotificationCount;
        private int m_UnmatchedPoseNotificationCount;
        private long m_LastPoseNotificationEntityId;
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
        private readonly int[] m_CameraDiagnosticInstanceCounts =
            new int[CameraDiagnosticCapacity];
        private readonly int[] m_CameraDiagnosticCommandCounts =
            new int[CameraDiagnosticCapacity];
        private readonly long[] m_CameraDiagnosticBatchIds =
            new long[CameraDiagnosticCapacity];
        private readonly int[] m_CameraDiagnosticVersions =
            new int[CameraDiagnosticCapacity];
        private int m_CameraDiagnosticSequence;
        // Culling callbackが実際に出したDraw Commandを、診断専用の固定ringへ残します。
        // managed collectionをcallback内で作らず、Scene View cameraだけを記録します。
        private const int CommandDiagnosticCapacity = 64;
        private readonly long[] m_CommandDiagnosticViewIds =
            new long[CommandDiagnosticCapacity];
        private readonly long[] m_CommandDiagnosticBatchIds =
            new long[CommandDiagnosticCapacity];
        private readonly long[] m_CommandDiagnosticMaterialIds =
            new long[CommandDiagnosticCapacity];
        private readonly long[] m_CommandDiagnosticMeshIds =
            new long[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticCommandIndices =
            new int[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticResidents =
            new int[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticVisibleOffsets =
            new int[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticVisibleCounts =
            new int[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticFirstVisible =
            new int[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticSecondVisible =
            new int[CommandDiagnosticCapacity];
        private readonly int[] m_CommandDiagnosticVersions =
            new int[CommandDiagnosticCapacity];
        private int m_CommandDiagnosticSequence;
        private int m_ResidentCount;

        internal RadialSceneBatchBackend()
            : this(new RadialSceneResidentStateIndex(pageSize: 256))
        {
        }

        internal RadialSceneBatchBackend(
            RadialSceneResidentStateIndex residentStateIndex)
        {
            m_ResidentStateIndex = residentStateIndex ??
                throw new ArgumentNullException(nameof(residentStateIndex));
        }

        /// <summary>Renderer抑止まで完了したかを返します。</summary>
        public bool IsActive => State == RadialBatchBackendState.Active;

        private StandardBrgOverridePlan m_StandardPlan;
        private StandardBrgOverrideScope m_StandardOverrides;

        internal bool TryApplyStandardOverrides(StandardBrgOverridePlan plan, out string reason)
        {
            reason = string.Empty;
            if (plan == null) return true;
            m_StandardPlan = plan;
            if (plan.Count == 0) return true;
            m_StandardOverrides = new StandardBrgOverrideScope();
            return plan.TryApply(m_StandardOverrides, true, out reason);
        }

        internal bool StandardPipelineChanged => m_StandardPlan != null && !m_StandardPlan.IsCurrentPipeline;

        internal bool TryRefreshStandardOverrides(out string reason)
        {
            reason = string.Empty;
            return m_StandardPlan == null || m_StandardPlan.TryApply(m_StandardOverrides, false, out reason);
        }

        internal bool ReleaseStandardOverrides()
        {
            bool hadOverrides = m_StandardOverrides != null;
            m_StandardOverrides?.Dispose();
            m_StandardOverrides = null;
            m_StandardPlan = null;
            return hadOverrides;
        }

        internal bool IsCullingIdleForEditorTransition =>
            Volatile.Read(ref m_ActiveCullingCallbacks) == 0;

        /// <summary>
        /// Stops new native culling requests before an Editor Scene transition.
        /// Resource disposal is intentionally deferred until the native callback
        /// boundary has gone idle.
        /// </summary>
        internal void QuiesceForEditorSceneTransition()
        {
            if (m_Disposed || m_TransitionQuiesced)
            {
                return;
            }

            m_TransitionQuiesced = true;
            Volatile.Write(ref m_State, (int)RadialBatchBackendState.Disabled);
            // Renderer抑止の解放はNativeリソース解放を待つ必要がない。旧Scene
            // Rendererが破棄される前に、forceRenderingOffを含めて同期的に戻す。
            RestoreRendererOwnership();
            if (m_Group == null)
            {
                return;
            }

            try
            {
                m_Group.SetEnabledViewTypes(Array.Empty<BatchCullingViewType>());
            }
            catch (Exception)
            {
                // The state guard above still prevents callback work if Unity
                // rejects the view-type update during an active transition.
            }
        }

        /// <summary>backend状態です。</summary>
        public RadialBatchBackendState State => (RadialBatchBackendState)m_State;

        /// <summary>sentinelを除くresident数です。</summary>
        public int ResidentInstanceCount => m_ResidentCount;

        /// <summary>元MeshRendererの描画抑止を所有する一意Renderer数です。</summary>
        internal int OwnedRendererCount => m_Ownership.Count;

        internal int CullingInvocationCount =>
            Volatile.Read(ref m_CullingInvocationCount);
        internal int LightCullingInvocationCount =>
            Volatile.Read(ref m_LightCullingInvocationCount);
        internal int LastLightCameraPacketSlot =>
            Volatile.Read(ref m_LastLightCameraPacketSlot);
        internal uint LastLightBatchId =>
            unchecked((uint)Volatile.Read(ref m_LastLightBatchId));
        /// <summary>
        /// バックエンドを止めずに1回のview requestだけを空出力へ倒した回数です
        /// （failOpen中の不正なculling planesなど）。Fatal Faultとは独立したカウンタです。
        /// </summary>
        internal int RecoverableCullingRejectionCount =>
            Volatile.Read(ref m_RecoverableCullingRejectionCount);
        internal int LastVisibleCount => Volatile.Read(ref m_LastVisibleCount);
        internal int LastCommandCount => Volatile.Read(ref m_LastCommandCount);
        internal BatchCullingViewType LastCullingViewType =>
            (BatchCullingViewType)Volatile.Read(ref m_LastCullingViewType);
        internal int CameraCullingInvocationCount =>
            Volatile.Read(ref m_CameraCullingInvocationCount);
        internal int PoseResolutionCount =>
            Volatile.Read(ref m_PoseResolutionCount);
        internal int PoseNotificationCount =>
            Volatile.Read(ref m_PoseNotificationCount);
        internal int UnmatchedPoseNotificationCount =>
            Volatile.Read(ref m_UnmatchedPoseNotificationCount);
        internal ulong LastPoseNotificationEntityId =>
            unchecked((ulong)Volatile.Read(ref m_LastPoseNotificationEntityId));
        internal int ResidentCount => m_Residents.Count;
        internal int DependencyKeyCount => m_Dependents.Count;
        internal bool ChangeEventsSubscribed => m_ChangeEventsSubscribed;
        internal int LastCameraVisibleCount => Volatile.Read(ref m_LastCameraVisibleCount);
        internal int LastCameraCommandCount => Volatile.Read(ref m_LastCameraCommandCount);
        internal RadialBatchViewKey LastCameraViewKey => new(
            unchecked((ulong)Volatile.Read(ref m_LastCameraViewEntityId)));
        internal int CameraPacketSlotCount => m_CameraPacketSlots.Count;
        internal int CameraBatchCount
        {
            get
            {
                int count = 0;
                for (int index = 0; index < m_CameraBatchIds.Length; index++)
                {
                    if (m_CameraBatchIds[index] != BatchID.Null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
        internal int CameraPacketOverflowCount =>
            Volatile.Read(ref m_CameraPacketOverflowCount);
        /// <summary>camera別相対位置をGPUへ送った回数です。</summary>
        internal int CameraRelativeTransformUploadCount =>
            Volatile.Read(ref m_CameraRelativeTransformUploadCount);
        /// <summary>camera別相対位置・指数をGPUへ送った累積byte数です。</summary>
        internal long CameraRelativeTransformUploadBytes =>
            Interlocked.Read(ref m_CameraRelativeTransformUploadBytes);

        /// <summary>
        /// camera slotごとにCPUへ保持している相対位置と、実際にGraphicsBufferへ送られた値を返します。
        /// 通常描画では呼び出さない、巨大座標の位置不連続を切り分けるための診断専用APIです。
        /// </summary>
        internal string CameraRelativeTransformDiagnostics
        {
            get
            {
                if (m_Buffer == null || !m_CameraRelativeTransformRelative.IsCreated ||
                    !m_CameraRelativeTransformExponents.IsCreated)
                {
                    return "Unavailable";
                }

                var result = new StringBuilder();
                for (int slot = 1; slot < m_CameraPacketSlotViewIds.Length; slot++)
                {
                    long viewId = Volatile.Read(ref m_CameraPacketSlotViewIds[slot]);
                    if (viewId == 0L)
                    {
                        continue;
                    }

                    int resident = FindNearestCameraRelativeDiagnosticResident(slot);
                    if (resident <= 0)
                    {
                        continue;
                    }

                    int sourceIndex = checked(slot * m_Layout.InstanceCapacity + resident);
                    Vector4 cpuRelative = m_CameraRelativeTransformRelative[sourceIndex];
                    Vector4 cpuExponents = m_CameraRelativeTransformExponents[sourceIndex];
                    string rendererName = resident < m_RendererByResident.Length &&
                        m_RendererByResident[resident] != null
                        ? m_RendererByResident[resident].name
                        : "<destroyed>";
                    if (result.Length > 0)
                    {
                        result.Append('|');
                    }

                    result.Append("slot=").Append(slot)
                        .Append("/view=").Append(unchecked((ulong)viewId))
                        .Append("/mode=").Append(m_CameraRelativeTransformModes[slot])
                        .Append("/version=").Append(m_CameraRelativeTransformVersions[slot])
                        .Append("/resident=").Append(resident)
                        .Append("/renderer=").Append(rendererName)
                        .Append("/cpuRelative=").Append(cpuRelative)
                        .Append("/cpuExponents=").Append(cpuExponents);
                    try
                    {
                        Vector4 gpuRelative = ReadBufferVector4(
                            m_Layout.GetCameraRelativeTransformRelativeOffset(slot) +
                            resident * sizeof(float) * 4);
                        Vector4 gpuExponents = ReadBufferVector4(
                            m_Layout.GetCameraRelativeTransformExponentsOffset(slot) +
                            resident * sizeof(float) * 4);
                        result.Append("/gpuRelative=").Append(gpuRelative)
                            .Append("/gpuExponents=").Append(gpuExponents);
                    }
                    catch (Exception exception)
                    {
                        result.Append("/readbackFailed=")
                            .Append(exception.GetType().Name);
                    }
                }

                return result.Length == 0 ? "None" : result.ToString();
            }
        }

        /// <summary>
        /// camera packet slotとBRG BatchIDの対応を、culling診断と同じ更新境界で
        /// 確認できるようにします。最終共有packetだけでは別Cameraの描画後に上書き
        /// されるため、実際にBatchIDへ結び付いたslotを記録します。
        /// </summary>
        internal string CameraPacketDiagnostics
        {
            get
            {
                if (m_CameraBatchIds.Length == 0) return "None";

                var result = new StringBuilder();
                result.Append("slot=0/view=0/batch=")
                    .Append(m_CameraBatchIds[0].value)
                    .Append("/relativeUploads=")
                    .Append(CameraRelativeTransformUploadCount)
                    .Append("/relativeBytes=")
                    .Append(CameraRelativeTransformUploadBytes);
                for (int slot = 1; slot < m_CameraPacketSlotViewIds.Length; slot++)
                {
                    long viewId = Volatile.Read(ref m_CameraPacketSlotViewIds[slot]);
                    if (viewId == 0L) continue;
                    result.Append('|')
                        .Append("slot=").Append(slot)
                        .Append("/view=").Append(unchecked((ulong)viewId))
                        .Append("/batch=").Append(m_CameraBatchIds[slot].value);
                }

                return result.ToString();
            }
        }

        /// <summary>
        /// 指定viewへ割り当てたcamera packetをRaw GraphicsBufferから読み戻します。
        /// Scene ViewのBRG投影失敗時だけ呼び出す診断用APIで、通常の描画経路では
        /// GPU同期を発生させません。
        /// </summary>
        internal string CameraPacketBufferDiagnosticsForView(RadialBatchViewKey viewKey)
        {
            if (m_Buffer == null)
            {
                return "Unavailable";
            }

            ulong viewId = viewKey.Value;
            if (viewId == 0UL)
            {
                return "view=0";
            }

            if (!m_CameraPacketSlots.TryGetValue(viewId, out int slot))
            {
                return "view=" + viewId + "/slot=<missing>";
            }

            uint[] words = new uint[
                RadialSceneBatchGpuLayout.CameraPacketVectorCount * 4];
            try
            {
                int sourceWordOffset =
                    m_Layout.GetCameraPacketOffset(slot) / sizeof(uint);
                m_Buffer.GetData(words, 0, sourceWordOffset, words.Length);
                return "view=" + viewId + "/slot=" + slot + "/byteOffset=" +
                    m_Layout.GetCameraPacketOffset(slot) +
                    "/state=" + ReadVector4(words, 0) +
                    "/curve=" + ReadVector4(words, 4) +
                    "/eye=" + ReadVector4(words, 8) +
                    "/origin=" + ReadVector4(words, 12) +
                    "/row0=" + ReadVector4(words, 16) +
                    "/row1=" + ReadVector4(words, 20) +
                    "/row2=" + ReadVector4(words, 24);
            }
            catch (Exception exception)
            {
                string message = exception.Message
                    .Replace("\r", " ")
                    .Replace("\n", " ");
                return "view=" + viewId + "/slot=" + slot + "/readbackFailed=" +
                    exception.GetType().Name + ":" + message;
            }
        }

        private static Vector4 ReadVector4(uint[] words, int index)
        {
            return new Vector4(
                BitConverter.ToSingle(BitConverter.GetBytes(words[index]), 0),
                BitConverter.ToSingle(BitConverter.GetBytes(words[index + 1]), 0),
                BitConverter.ToSingle(BitConverter.GetBytes(words[index + 2]), 0),
                BitConverter.ToSingle(BitConverter.GetBytes(words[index + 3]), 0));
        }

        /// <summary>
        /// 指定Rendererのradial per-instance値をRaw GraphicsBufferから読み戻します。
        /// BRGの特定residentだけが投影から外れる場合の診断用です。
        /// </summary>
        internal string ResidentBufferDiagnosticsForRenderer(string rendererName)
        {
            if (m_Buffer == null || string.IsNullOrEmpty(rendererName))
            {
                return "Unavailable";
            }

            int resident = -1;
            for (int index = 1; index < m_RendererByResident.Length; index++)
            {
                MeshRenderer renderer = m_RendererByResident[index];
                if (renderer != null && renderer.name == rendererName)
                {
                    resident = index;
                    break;
                }
            }

            if (resident < 0)
            {
                return "renderer=" + rendererName + "/resident=<missing>";
            }

            try
            {
                float use = ReadBufferFloat(
                    m_Layout.RadialUseTransformOffset + resident * sizeof(float));
                Vector4 relative = ReadBufferVector4(
                    m_Layout.RadialTransformRelativeOffset +
                    resident * sizeof(float) * 4);
                Vector4 exponents = ReadBufferVector4(
                    m_Layout.RadialTransformExponentsOffset +
                    resident * sizeof(float) * 4);
                Vector4 basisRow0 = ReadBufferVector4(
                    m_Layout.RadialBasisRow0Offset + resident * sizeof(float) * 4);
                Vector4 basisRow1 = ReadBufferVector4(
                    m_Layout.RadialBasisRow1Offset + resident * sizeof(float) * 4);
                Vector4 basisRow2 = ReadBufferVector4(
                    m_Layout.RadialBasisRow2Offset + resident * sizeof(float) * 4);
                // BRGだけが黒く映る(=シェーディング欠落)障害の切り分け用。位置用basisと
                // 別のnormal変換行列が壊れている(ゼロ/符号反転)と、法線がnormalize()で
                // NaN化するかlightと逆向きになり、albedoが正しくても真っ黒になり得る。
                Vector4 normalRow0 = ReadBufferVector4(
                    m_Layout.RadialNormalRow0Offset + resident * sizeof(float) * 4);
                Vector4 normalRow1 = ReadBufferVector4(
                    m_Layout.RadialNormalRow1Offset + resident * sizeof(float) * 4);
                Vector4 normalRow2 = ReadBufferVector4(
                    m_Layout.RadialNormalRow2Offset + resident * sizeof(float) * 4);
                // unity_SHCoefficientsが実際にゼロでないかの直接確認用(SHAr/SHAg/SHAbのみ)。
                Vector4 shAr = ReadBufferVector4(
                    m_Layout.SphericalHarmonicsOffset +
                    resident * Marshal.SizeOf<SHCoefficients>());
                Vector4 shAg = ReadBufferVector4(
                    m_Layout.SphericalHarmonicsOffset +
                    resident * Marshal.SizeOf<SHCoefficients>() + sizeof(float) * 4);
                Vector4 shAb = ReadBufferVector4(
                    m_Layout.SphericalHarmonicsOffset +
                    resident * Marshal.SizeOf<SHCoefficients>() + sizeof(float) * 8);
                Vector4 lightmapScaleOffset = ReadBufferVector4(
                    m_Layout.LightmapScaleOffsetOffset +
                    resident * sizeof(float) * 4);
                float rigidAnchor = ReadBufferFloat(
                    m_Layout.RadialUseRigidAnchorOffset + resident * sizeof(float));
                float labelVisible = ReadBufferFloat(
                    m_Layout.RadialLabelVisibleOffset + resident * sizeof(float));
                Vector4 objectToWorld0 = ReadBufferVector4(
                    m_Layout.ObjectToWorldOffset +
                    resident * Marshal.SizeOf<RadialPackedMatrix>());
                Vector4 objectToWorld1 = ReadBufferVector4(
                    m_Layout.ObjectToWorldOffset +
                    resident * Marshal.SizeOf<RadialPackedMatrix>() +
                    sizeof(float) * 4);
                Vector4 objectToWorld2 = ReadBufferVector4(
                    m_Layout.ObjectToWorldOffset +
                    resident * Marshal.SizeOf<RadialPackedMatrix>() +
                    sizeof(float) * 8);
                SceneInstanceData instance = m_Instances[resident];
                MeshRenderer sourceRenderer = m_RendererByResident[resident];
                // GPUバッファ読み戻し(objectToWorld0-2)と、CPU側が実際にBRGへ投入した
                // Renderer.localToWorldMatrixを併記します。両者が一致していれば
                // upload契約は健全で、投影ズレの原因はshader側の読み出し・分岐にあります。
                Matrix4x4 cpuLocalToWorld = sourceRenderer != null
                    ? sourceRenderer.localToWorldMatrix
                    : Matrix4x4.zero;
                return "renderer=" + rendererName + "/resident=" + resident +
                    "/use=" + use + "/relative=" + relative +
                    "/exponents=" + exponents + "/basis0=" + basisRow0 +
                    "/basis1=" + basisRow1 + "/basis2=" + basisRow2 +
                    "/normalRow0=" + normalRow0 + "/normalRow1=" + normalRow1 +
                    "/normalRow2=" + normalRow2 +
                    "/shAr=" + shAr + "/shAg=" + shAg + "/shAb=" + shAb +
                    "/lightmapST=" + lightmapScaleOffset +
                    "/lightmapIndex=" + (sourceRenderer != null ? sourceRenderer.lightmapIndex : -1) +
                    "/lightProbeUsage=" + (sourceRenderer != null ? sourceRenderer.lightProbeUsage : 0) +
                    "/reflectionProbeUsage=" + (sourceRenderer != null ? sourceRenderer.reflectionProbeUsage : 0) +
                    "/rigid=" + rigidAnchor + "/label=" + labelVisible +
                    "/objectToWorld0=" + objectToWorld0 +
                    "/objectToWorld1=" + objectToWorld1 +
                    "/objectToWorld2=" + objectToWorld2 +
                    "/cpuLocalToWorldRow0=" + cpuLocalToWorld.GetRow(0) +
                    "/cpuLocalToWorldRow1=" + cpuLocalToWorld.GetRow(1) +
                    "/cpuLocalToWorldRow2=" + cpuLocalToWorld.GetRow(2) +
                    "/managedCenter=" + instance.Center +
                    "/managedExtents=" + instance.Extents;
            }
            catch (Exception exception)
            {
                string message = exception.Message
                    .Replace("\r", " ")
                    .Replace("\n", " ");
                return "renderer=" + rendererName + "/resident=" + resident +
                    "/readbackFailed=" + exception.GetType().Name + ":" + message;
            }
        }

        private float ReadBufferFloat(int byteOffset)
        {
            uint[] words = new uint[1];
            m_Buffer.GetData(words, 0, byteOffset / sizeof(uint), words.Length);
            return BitConverter.ToSingle(BitConverter.GetBytes(words[0]), 0);
        }

        private Vector4 ReadBufferVector4(int byteOffset)
        {
            uint[] words = new uint[4];
            m_Buffer.GetData(words, 0, byteOffset / sizeof(uint), words.Length);
            return ReadVector4(words, 0);
        }

        internal void RecordDrawCommandDiagnostics(
            RadialBatchViewKey viewKey,
            BatchID batchId,
            BatchMaterialID materialId,
            BatchMeshID meshId,
            int commandIndex,
            int representativeResident,
            int visibleOffset,
            int visibleCount,
            int firstVisible,
            int secondVisible)
        {
            int sequence = Interlocked.Increment(ref m_CommandDiagnosticSequence);
            int slot = sequence & (CommandDiagnosticCapacity - 1);
            Volatile.Write(ref m_CommandDiagnosticVersions[slot], 0);
            Volatile.Write(
                ref m_CommandDiagnosticViewIds[slot],
                unchecked((long)viewKey.Value));
            Volatile.Write(
                ref m_CommandDiagnosticBatchIds[slot],
                batchId.value);
            Volatile.Write(
                ref m_CommandDiagnosticMaterialIds[slot],
                materialId.value);
            Volatile.Write(
                ref m_CommandDiagnosticMeshIds[slot],
                meshId.value);
            Volatile.Write(ref m_CommandDiagnosticCommandIndices[slot], commandIndex);
            Volatile.Write(ref m_CommandDiagnosticResidents[slot], representativeResident);
            Volatile.Write(ref m_CommandDiagnosticVisibleOffsets[slot], visibleOffset);
            Volatile.Write(ref m_CommandDiagnosticVisibleCounts[slot], visibleCount);
            Volatile.Write(ref m_CommandDiagnosticFirstVisible[slot], firstVisible);
            Volatile.Write(ref m_CommandDiagnosticSecondVisible[slot], secondVisible);
            Volatile.Write(ref m_CommandDiagnosticVersions[slot], sequence);
        }

        internal string DrawCommandDiagnosticsForView(RadialBatchViewKey viewKey)
        {
            long expectedViewId = unchecked((long)viewKey.Value);
            var result = new StringBuilder();
            for (int slot = 0; slot < CommandDiagnosticCapacity; slot++)
            {
                int before = Volatile.Read(ref m_CommandDiagnosticVersions[slot]);
                if (before == 0 ||
                    Volatile.Read(ref m_CommandDiagnosticViewIds[slot]) != expectedViewId)
                {
                    continue;
                }

                long batchId = Volatile.Read(ref m_CommandDiagnosticBatchIds[slot]);
                long materialId = Volatile.Read(ref m_CommandDiagnosticMaterialIds[slot]);
                long meshId = Volatile.Read(ref m_CommandDiagnosticMeshIds[slot]);
                int commandIndex =
                    Volatile.Read(ref m_CommandDiagnosticCommandIndices[slot]);
                int resident = Volatile.Read(ref m_CommandDiagnosticResidents[slot]);
                int visibleOffset =
                    Volatile.Read(ref m_CommandDiagnosticVisibleOffsets[slot]);
                int visibleCount =
                    Volatile.Read(ref m_CommandDiagnosticVisibleCounts[slot]);
                int firstVisible =
                    Volatile.Read(ref m_CommandDiagnosticFirstVisible[slot]);
                int secondVisible =
                    Volatile.Read(ref m_CommandDiagnosticSecondVisible[slot]);
                if (before != Volatile.Read(ref m_CommandDiagnosticVersions[slot]))
                {
                    continue;
                }

                if (result.Length > 0) result.Append('|');
                result.Append("seq=").Append(before)
                    .Append("/command=").Append(commandIndex)
                    .Append("/resident=").Append(resident)
                    .Append("/batch=").Append(batchId)
                    .Append("/material=").Append(materialId)
                    .Append("/mesh=").Append(meshId)
                    .Append("/visible=").Append(visibleOffset)
                    .Append('+').Append(visibleCount)
                    .Append("/ids=").Append(firstVisible)
                    .Append(',').Append(secondVisible);
            }

            return result.Length == 0 ? "None" : result.ToString();
        }

        /// <summary>
        /// RadialGlobalのbeginCameraRenderingで確定したpacketを、このbackendの
        /// camera専用RawBuffer slotへ公開します。公開順はpacket upload→slot ownerです。
        /// </summary>
        internal bool SetSharedCameraPacket(
            Camera camera,
            in RadialGlobalRenderSystem.SharedCameraPacket packet)
        {
            // 影（Light view）はこの値で描画中Cameraの枠を選びます。準備が途中で終わったとき
            // （早期return・枠不足・例外）に直前のCameraの枠が残ると、このCameraの影を別Cameraの
            // camera相対データで描きます。入口で変換しない枠0へ戻し、成功したときだけ設定します。
            Volatile.Write(ref m_CurrentRenderingCameraPacketSlot, 0);
            if (camera == null || m_Disposed || m_Buffer == null ||
                !m_CameraPacketUpload.IsCreated || m_CameraBatchIds.Length == 0)
            {
                return false;
            }

            ReleaseDestroyedCameraPacketSlots();

            EntityId cameraId = camera.GetEntityId();
            ulong cameraKey = EntityId.ToULong(cameraId);
            if (cameraKey == 0UL)
            {
                return false;
            }

            // beginCameraRenderingで、そのviewの近傍へgroup-level culling proxyを移します。
            // 1e18の固定BoundsはDirectional Shadowの投影範囲を汚染し、native/BRG双方の
            // 影を消すため、Camera非依存の巨大Boundsへ戻してはいけません。
            Bounds globalBounds = ResolveGlobalCullingProxyBounds(
                camera.transform.position,
                camera.nearClipPlane);
            RadialGlobalRenderSystem.EncapsulateShadowedAdditionalLights(ref globalBounds, camera);
            m_Group.SetGlobalBounds(globalBounds);

            BatchID createdBatchId = BatchID.Null;
            int slot;
            if (!m_CameraPacketSlots.TryGetValue(cameraKey, out slot))
            {
                slot = FindFreeCameraPacketSlot();
                if (slot < 0)
                {
                    Interlocked.Increment(ref m_CameraPacketOverflowCount);
                    return false;
                }

                m_CameraPacketSlots.Add(cameraKey, slot);
            }

            try
            {
                // view IDを公開する前に、同じcamera slotが読むper-instance位置を
                // Logical精度で更新します。失敗時はcatchでslotを非公開へ戻すため、
                // 前回の座標を正しいデータとして描画し続けません。
                if (!PrepareCameraRelativeTransformData(slot, in packet))
                {
                    throw new InvalidOperationException(
                        "Failed to prepare camera-relative BRG transform data.");
                }

                m_CameraPacketUpload[0] = packet.State;
                m_CameraPacketUpload[1] = packet.Curve;
                m_CameraPacketUpload[2] = packet.EyeRelative;
                m_CameraPacketUpload[3] = packet.OriginRelative;
                m_CameraPacketUpload[4] = packet.ViewRow0;
                m_CameraPacketUpload[5] = packet.ViewRow1;
                m_CameraPacketUpload[6] = packet.ViewRow2;
                m_CameraPacketUpload[7] = packet.PreviousState;
                m_CameraPacketUpload[8] = packet.PreviousCurve;
                m_CameraPacketUpload[9] = packet.PreviousEyeRelative;
                m_CameraPacketUpload[10] = packet.PreviousCenterShift;
                m_CameraPacketUpload[11] = packet.PreviousViewRow0;
                m_CameraPacketUpload[12] = packet.PreviousViewRow1;
                m_CameraPacketUpload[13] = packet.PreviousViewRow2;
                NativeArray<uint> words = m_CameraPacketUpload.Reinterpret<uint>(
                    UnsafeUtility.SizeOf<Vector4>());
                m_Buffer.SetData(
                    words,
                    0,
                    m_Layout.GetCameraPacketOffset(slot) / sizeof(uint),
                    words.Length);

                if (m_CameraBatchIds[slot] == BatchID.Null)
                {
                    createdBatchId = CreateCameraBatch(slot);
                    if (createdBatchId == BatchID.Null)
                    {
                        throw new InvalidOperationException(
                            "BatchRendererGroup returned BatchID.Null for a camera packet.");
                    }

                    m_CameraBatchIds[slot] = createdBatchId;
                }

                // culling callbackがこのcameraのBatchIDを選ぶのは、GPU値のuploadと
                // metadata登録が完了した後だけです。既存slotの更新時も同じ順序を保ちます。
                m_CameraPacketSlotCameras[slot] = camera;
                Volatile.Write(
                    ref m_CameraPacketSlotSuppressComparisonTargets[slot],
                    packet.SuppressRadialComparisonTargets ? 1 : 0);
                Volatile.Write(
                    ref m_CameraPacketSlotViewIds[slot],
                    unchecked((long)cameraKey));
                Volatile.Write(ref m_CurrentRenderingCameraPacketSlot, slot);
                m_CameraRelativeTransferFailureLogged = false;
                return true;
            }
            catch (Exception exception)
            {
                if (createdBatchId != BatchID.Null)
                {
                    m_Group?.RemoveBatch(createdBatchId);
                    m_CameraBatchIds[slot] = BatchID.Null;
                }

                // 既存slotの失敗も含めてview IDを取り下げます。これにより古い
                // camera-relative領域を継続描画することはありません。
                m_CameraPacketSlots.Remove(cameraKey);
                ClearCameraRelativeTransformSlot(slot);
                m_CameraPacketSlotCameras[slot] = null;
                Volatile.Write(
                    ref m_CameraPacketSlotSuppressComparisonTargets[slot], 0);
                Volatile.Write(ref m_CameraPacketSlotViewIds[slot], 0L);
                if (!m_CameraRelativeTransferFailureLogged)
                {
                    m_CameraRelativeTransferFailureLogged = true;
                    Debug.LogError(
                        "[Omni][Scene BRG] Camera-relative transform transfer failed; " +
                        "the camera batch was unpublished. " + exception.Message);
                }

                return false;
            }
        }

        private int FindNearestCameraRelativeDiagnosticResident(int cameraPacketSlot)
        {
            int nearest = -1;
            float nearestExponent = float.PositiveInfinity;
            foreach (Resident resident in m_Residents)
            {
                int residentIndex = resident.ResidentIndex;
                if (residentIndex <= 0 || residentIndex >= m_Layout.InstanceCapacity)
                {
                    continue;
                }

                int sourceIndex = checked(
                    cameraPacketSlot * m_Layout.InstanceCapacity + residentIndex);
                float exponent = m_CameraRelativeTransformExponents[sourceIndex].x;
                if (float.IsFinite(exponent) && exponent < nearestExponent)
                {
                    nearestExponent = exponent;
                    nearest = residentIndex;
                }
            }

            return nearest;
        }

        /// <summary>
        /// 破棄済みcameraが保持していたslotを回収します。BatchIDはslotごとのmetadataを
        /// 再利用できるので保持し、次のcameraがGPU領域を完全に更新してから公開します。
        /// </summary>
        private void ReleaseDestroyedCameraPacketSlots()
        {
            for (int slot = 1; slot < m_CameraPacketSlotCameras.Length; slot++)
            {
                if (Volatile.Read(ref m_CameraPacketSlotViewIds[slot]) == 0L ||
                    m_CameraPacketSlotCameras[slot] != null)
                {
                    continue;
                }

                long cameraKey = Volatile.Read(ref m_CameraPacketSlotViewIds[slot]);
                m_CameraPacketSlots.Remove(unchecked((ulong)cameraKey));
                ClearCameraRelativeTransformSlot(slot);
                Volatile.Write(
                    ref m_CameraPacketSlotSuppressComparisonTargets[slot], 0);
                Volatile.Write(ref m_CameraPacketSlotViewIds[slot], 0L);
                if (Volatile.Read(ref m_CurrentRenderingCameraPacketSlot) == slot)
                {
                    Volatile.Write(ref m_CurrentRenderingCameraPacketSlot, 0);
                }
            }
        }

        private int FindFreeCameraPacketSlot()
        {
            for (int slot = 1; slot < m_CameraPacketSlotViewIds.Length; slot++)
            {
                if (Volatile.Read(ref m_CameraPacketSlotViewIds[slot]) == 0L)
                {
                    return slot;
                }
            }

            return -1;
        }

        private BatchID ResolveCameraBatchId(EntityId viewId)
        {
            ulong cameraKey = EntityId.ToULong(viewId);
            if (cameraKey != 0UL)
            {
                long expected = unchecked((long)cameraKey);
                for (int slot = 1; slot < m_CameraPacketSlotViewIds.Length; slot++)
                {
                    if (Volatile.Read(ref m_CameraPacketSlotViewIds[slot]) != expected)
                    {
                        continue;
                    }

                    BatchID cameraBatchId = m_CameraBatchIds[slot];
                    if (cameraBatchId != BatchID.Null)
                    {
                        return cameraBatchId;
                    }
                }
            }

            // beginCameraRendering前、または未知のviewではslot 0のidentity packetへ
            // 安全に縮退します。通常のScene View描画は上のcamera-specific BatchIDを使います。
            return m_BatchId;
        }

        private bool IsComparisonTargetSuppressed(int packetSlot)
        {
            return (uint)packetSlot <
                    (uint)m_CameraPacketSlotSuppressComparisonTargets.Length &&
                Volatile.Read(
                    ref m_CameraPacketSlotSuppressComparisonTargets[packetSlot]) != 0;
        }

        internal bool IsComparisonTargetSuppressedForTesting(int packetSlot) =>
            IsComparisonTargetSuppressed(packetSlot);

        private int ResolveCameraPacketSlot(EntityId viewId)
        {
            ulong cameraKey = EntityId.ToULong(viewId);
            if (cameraKey == 0UL) return 0;
            long expected = unchecked((long)cameraKey);
            for (int slot = 1; slot < m_CameraPacketSlotViewIds.Length; slot++)
            {
                if (Volatile.Read(ref m_CameraPacketSlotViewIds[slot]) == expected)
                {
                    return slot;
                }
            }

            return 0;
        }

        private BatchID ResolveCullingBatchId(
            BatchCullingViewType viewType,
            EntityId viewId,
            out int packetSlot)
        {
            int directViewSlot = ResolveCameraPacketSlot(viewId);
            packetSlot = ResolveCullingCameraPacketSlot(
                viewType,
                directViewSlot,
                Volatile.Read(ref m_CurrentRenderingCameraPacketSlot),
                m_CameraBatchIds.Length);
            if (packetSlot > 0)
            {
                BatchID cameraBatchId = m_CameraBatchIds[packetSlot];
                if (cameraBatchId != BatchID.Null) return cameraBatchId;
            }

            return m_BatchId;
        }

        internal int RecordCameraCullingDiagnostics(
            RadialBatchViewKey viewKey, int visibleCount, int commandCount)
        {
            return RecordCameraCullingDiagnostics(
                viewKey, visibleCount, commandCount, BatchID.Null);
        }

        internal int RecordCameraCullingDiagnostics(
            RadialBatchViewKey viewKey, int visibleCount, int commandCount,
            BatchID batchId, int visibleInstances = -1)
        {
            int sequence = Interlocked.Increment(ref m_CameraDiagnosticSequence);
            int slot = sequence & (CameraDiagnosticCapacity - 1);
            Volatile.Write(ref m_CameraDiagnosticVersions[slot], 0);
            Volatile.Write(
                ref m_CameraDiagnosticViewIds[slot],
                unchecked((long)viewKey.Value));
            Volatile.Write(ref m_CameraDiagnosticVisibleCounts[slot], visibleCount);
            Volatile.Write(ref m_CameraDiagnosticInstanceCounts[slot], visibleInstances);
            Volatile.Write(ref m_CameraDiagnosticCommandCounts[slot], commandCount);
            Volatile.Write(ref m_CameraDiagnosticBatchIds[slot], batchId.value);
            // versionを最後に公開し、main threadが半端なpacketを読まないようにします。
            Volatile.Write(ref m_CameraDiagnosticVersions[slot], sequence);
            return sequence;
        }

        internal bool TryGetCameraCullingDiagnostics(
            RadialBatchViewKey viewKey,
            out int sequence,
            out int visibleCount,
            out int commandCount)
            => TryGetCameraCullingCounts(viewKey, out sequence, out visibleCount, out commandCount, out _);

        internal bool TryGetCameraCullingCounts(
            RadialBatchViewKey viewKey, out int sequence, out int visibleCount,
            out int commandCount, out int visibleInstances)
        {
            visibleInstances = -1;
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
                int candidateInstances = Volatile.Read(ref m_CameraDiagnosticInstanceCounts[slot]);
                int candidateCommands =
                    Volatile.Read(ref m_CameraDiagnosticCommandCounts[slot]);
                int after = Volatile.Read(ref m_CameraDiagnosticVersions[slot]);
                if (before != after)
                {
                    continue;
                }

                sequence = before;
                visibleCount = candidateVisible;
                visibleInstances = candidateInstances;
                commandCount = candidateCommands;
            }

            return sequence != 0;
        }

        internal bool TryGetCameraCullingBatchIdForDiagnostics(
            RadialBatchViewKey viewKey, out uint batchId)
        {
            batchId = 0U;
            int sequence = 0;
            long expected = unchecked((long)viewKey.Value);
            for (int slot = 0; slot < CameraDiagnosticCapacity; slot++)
            {
                int before = Volatile.Read(ref m_CameraDiagnosticVersions[slot]);
                if (before <= sequence || before == 0 ||
                    Volatile.Read(ref m_CameraDiagnosticViewIds[slot]) != expected)
                {
                    continue;
                }

                long candidate = Volatile.Read(ref m_CameraDiagnosticBatchIds[slot]);
                if (before != Volatile.Read(ref m_CameraDiagnosticVersions[slot]))
                {
                    continue;
                }

                sequence = before;
                batchId = unchecked((uint)candidate);
            }

            return sequence != 0;
        }

        internal uint DefaultCameraBatchIdForDiagnostics =>
            m_CameraBatchIds.Length > 0 ? m_CameraBatchIds[0].value : m_BatchId.value;
        internal ulong LastDrawRangeSceneCullingMask =>
            unchecked((ulong)Volatile.Read(ref m_LastDrawRangeSceneCullingMask));

        /// <summary>
        /// 指定RendererがLogical residentとして登録され、指定LogicalTransformの依存先に
        /// 同じresidentが含まれるかを返します。物理入力の受入診断専用で、描画経路からは呼びません。
        /// </summary>
        internal bool TryGetResidentDiagnostics(
            MeshRenderer renderer,
            Omni.Logical.Transform logical,
            out int residentIndex,
            out int dependencyResidentCount,
            out bool dependencyContainsResident)
        {
            residentIndex = 0;
            dependencyResidentCount = 0;
            dependencyContainsResident = false;
            if (renderer == null || logical == null)
            {
                return false;
            }

            for (int index = 1; index < m_PreciseRendererByResident.Length; index++)
            {
                if (m_PreciseRendererByResident[index] == renderer)
                {
                    residentIndex = index;
                    break;
                }
            }

            ulong logicalEntityId = EntityId.ToULong(logical.GetEntityId());
            if (m_Dependents.TryGetValue(
                    logicalEntityId,
                    out List<RadialSceneResidentHandle> residents))
            {
                dependencyResidentCount = residents.Count;
                for (int index = 0; index < residents.Count; index++)
                {
                    if (residents[index].Slot == residentIndex)
                    {
                        dependencyContainsResident = true;
                        break;
                    }
                }
            }

            return residentIndex > 0;
        }

        /// <summary>指定世代のresidentが現在可視IDへ出せる状態かを返します。</summary>
        internal bool TryGetResidentEnabledForDiagnostics(
            RadialSceneResidentHandle handle,
            out bool enabled)
        {
            enabled = false;
            if (!handle.IsValid || !m_Instances.IsCreated ||
                handle.Slot >= m_Instances.Length ||
                !m_ResidentStateIndex.TryGetHandleBySlot(
                    handle.Slot,
                    out RadialSceneResidentHandle current) ||
                current != handle)
            {
                return false;
            }

            enabled = m_Instances[handle.Slot].Enabled != 0;
            return true;
        }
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
        internal string ResidentDiagnostics
        {
            get
            {
                if (!m_Instances.IsCreated || m_RendererByResident.Length == 0)
                {
                    return "None";
                }

                var result = new StringBuilder();
                int count = Math.Min(m_RendererByResident.Length, m_Instances.Length);
                for (int resident = 1; resident < count; resident++)
                {
                    MeshRenderer renderer = m_RendererByResident[resident];
                    if (renderer == null)
                    {
                        continue;
                    }

                    if (result.Length > 0)
                    {
                        result.Append('|');
                    }

                    result.Append(resident)
                        .Append(':')
                        .Append(renderer.name)
                        .Append("/enabled:")
                        .Append(m_Instances[resident].Enabled)
                        .Append("/use:")
                        .Append(m_UseRadialTransform.IsCreated
                            ? m_UseRadialTransform[resident]
                            : 0f)
                        .Append("/relative:")
                        .Append(m_RadialTransformRelative.IsCreated
                            ? m_RadialTransformRelative[resident]
                            : Vector4.zero)
                        .Append("/exponents:")
                        .Append(m_RadialTransformExponents.IsCreated
                            ? m_RadialTransformExponents[resident]
                            : Vector4.zero)
                        .Append("/world:")
                        .Append(renderer.transform.position);
                }

                return result.ToString();
            }
        }
        internal Vector4 FirstResidentRadialBasisRow0 =>
            m_RadialBasisRow0.IsCreated && m_RadialBasisRow0.Length > 1
                ? m_RadialBasisRow0[1]
                : Vector4.zero;
        internal string LightmapMaterialDiagnostics =>
            m_LightmapMaterialCache?.Diagnostics ?? "None";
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

        internal string BatchRegistrationDiagnostics
        {
            get
            {
                if (!m_Batches.IsCreated || m_Batches.Length == 0) return "None";
                var result = new StringBuilder();
                for (int index = 0; index < m_Batches.Length; index++)
                {
                    SceneBatchData batch = m_Batches[index];
                    string mesh = "<unresolved>";
                    foreach (KeyValuePair<Mesh, BatchMeshID> pair in m_MeshIds)
                    {
                        if (pair.Value != batch.MeshId) continue;
                        mesh = pair.Key?.name ?? "<null>";
                        break;
                    }

                    string material = "<unresolved>";
                    foreach (KeyValuePair<Material, BatchMaterialID> pair in m_MaterialIds)
                    {
                        if (pair.Value != batch.MaterialId) continue;
                        Material value = pair.Key;
                        Shader shader = value?.shader;
                        material = (value?.name ?? "<null>") + "/" +
                            (shader?.name ?? "<null shader>") +
                            "/dots=" + (value?.IsKeywordEnabled("DOTS_INSTANCING_ON") ?? false) +
                            "/supported=" + (shader?.isSupported ?? false) +
                            "/instancing=" + (value?.enableInstancing ?? false) +
                            "/passes=" + (value?.passCount ?? -1) +
                            "/forward=" + (value != null ? value.FindPass("ForwardLit") : -1);
                        break;
                    }

                    if (result.Length > 0) result.Append('|');
                    result.Append("index=").Append(index)
                        .Append("/meshId=").Append(batch.MeshId.value)
                        .Append("/materialId=").Append(batch.MaterialId.value)
                        .Append("/mesh=").Append(mesh)
                        .Append("/material=").Append(material)
                        .Append("/submesh=").Append(batch.SubmeshIndex)
                        .Append("/layer=").Append(batch.Layer)
                        .Append("/sceneMask=0x").Append(batch.SceneCullingMask.ToString("X16"))
                        .Append("/instances=").Append(batch.InstanceStart)
                        .Append('+').Append(batch.InstanceCount)
                        .Append("/transparent=").Append(batch.Transparent != 0);
                }

                return result.ToString();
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
                reason = OmniL10n.Tr("Manifest or RawBuffer support is unavailable.");
                return RadialSceneBatchInitializationResult.Failed;
            }

            // Domain Reload後もnative Renderer上のOmni MPBは残るため、登録時だけ
            // Radial target registryを同期して外部MPBと誤判定しないようにします。
            RadialGlobalRenderSystem.RefreshTargets();
            m_ResidentStateIndex.BeginRegistration();
            m_ResidentRegistrationActive = true;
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
                if (buildResult == RadialSceneBatchInitializationResult.Failed)
                {
                    RollbackResidentRegistration();
                }
                return buildResult;
            }

            references.Sort((left, right) => left.Key.CompareTo(right.Key));
            try
            {
                m_DrawReferences.Clear();
                m_DrawReferences.AddRange(references);
                AllocateResidentData(instances, references);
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
                RollbackResidentRegistration();
                DisposeResources(restoreRenderers: true);
                m_State = (int)RadialBatchBackendState.Faulted;
                return RadialSceneBatchInitializationResult.Failed;
            }
        }

        /// <summary>候補backendの全検証・所有権移譲後にStable Handle対応を公開します。</summary>
        internal void CommitResidentRegistration()
        {
            if (!m_ResidentRegistrationActive)
            {
                return;
            }

            m_ResidentStateIndex.CommitRegistration();
            m_ResidentRegistrationActive = false;
        }

        private void RollbackResidentRegistration()
        {
            if (!m_ResidentRegistrationActive)
            {
                return;
            }

            m_ResidentStateIndex.RollbackRegistration();
            m_ResidentRegistrationActive = false;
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
                AddVisibilityRelay(relay);
                m_VisibilityRelayByResident[source.ResidentIndex] = relay;
            }
        }

        /// <summary>
        /// Renderer.enabledの明示通知を同じresident可視状態へ集約します。
        /// GameObject activeはVisibilityRelayから同じ入口へ到達します。
        /// </summary>
        internal bool RefreshResidentVisibility(MeshRenderer renderer)
        {
            if (renderer == null ||
                !m_ResidentStateIndex.TryGetHandle(
                    EntityId.ToULong(renderer.GetEntityId()),
                    out RadialSceneResidentHandle handle) ||
                handle.Slot >= m_RendererByResident.Length ||
                !ReferenceEquals(m_RendererByResident[handle.Slot], renderer))
            {
                m_ResidentStateIndex.RecordDependencyLookupMiss();
                return false;
            }

            SetResidentVisibility(
                handle.Slot,
                renderer,
                renderer.gameObject.activeInHierarchy);
            return true;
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
            if (IsActive &&
                m_ResidentStateIndex.TryGetHandleBySlot(
                    residentIndex,
                    out RadialSceneResidentHandle handle) &&
                m_ResidentStateIndex.MarkDirty(
                    handle,
                    RadialSceneResidentDirtyFlags.Visibility))
            {
                RadialSceneBatchRendererService.RequestResidentDataUpdate();
            }
        }

        /// <summary>
        /// テスト専用: 所有権の受け渡しで 1 つの Renderer を候補へ加えた直後に呼ばれます。
        /// 例外を投げると、途中で失敗したときの巻き戻しを確かめられます。製品コードからは設定しません。
        /// </summary>
        internal static Action<MeshRenderer> OwnershipActivationStepHookForTests;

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
                reason = OmniL10n.Tr("Scene BRG backend is not ready for ownership activation.");
                return false;
            }

            foreach (PendingRendererOwnership pending in m_PendingOwnership)
            {
                MeshRenderer renderer = pending.Renderer;
                if (renderer == null)
                {
                    reason = OmniL10n.Tr("A pending MeshRenderer was destroyed.");
                    return false;
                }
            }

            // 候補へ加えた順に、旧backendから移した物ならその元の記録を、新しく抑止した物ならnullを持ちます。
            // 途中で失敗したとき、これを逆順にたどって所有を元へ戻します。
            int ownershipStart = m_Ownership.Count;
            var activationOrigins =
                new List<RendererOwnership?>(m_PendingOwnership.Count);
            MeshRenderer warpExcludedWithoutLease = null;
            try
            {
                foreach (PendingRendererOwnership pending in m_PendingOwnership)
                {
                    MeshRenderer renderer = pending.Renderer;
                    if (previous != null &&
                        previous.TryTransferOwnership(
                            renderer,
                            out RadialRendererSuppressionLease transferredLease,
                            out RendererOwnership previousOwnership))
                    {
                        m_Ownership.Add(new RendererOwnership(
                            pending.Handle,
                            renderer,
                            transferredLease));
                        activationOrigins.Add(previousOwnership);
                        OwnershipActivationStepHookForTests?.Invoke(renderer);
                        continue;
                    }

                    warpExcludedWithoutLease = renderer;
                    RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);
                    RadialRendererSuppressionLease lease =
                        RadialRendererSuppressionRegistry.AcquirePersistent(renderer);
                    m_Ownership.Add(new RendererOwnership(
                        pending.Handle,
                        renderer,
                        lease));
                    activationOrigins.Add(null);
                    warpExcludedWithoutLease = null;
                    OwnershipActivationStepHookForTests?.Invoke(renderer);
                }

                m_PendingOwnership.Clear();
                SubscribeChangeEvents();
                m_State = (int)RadialBatchBackendState.Active;
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                // serviceは失敗時に旧backendを稼働させたまま候補をDisposeします。移した所有を
                // 戻さないと、候補のDisposeが元Rendererの抑止を解き、旧backendもBRGで描く二重描画になります。
                RollbackOwnershipActivation(
                    previous,
                    ownershipStart,
                    activationOrigins,
                    warpExcludedWithoutLease);
                EnterFatalFault(reason);
                return false;
            }
        }

        /// <summary>
        /// 途中で失敗した所有権の受け渡しを巻き戻します。旧backendから移した物は旧backendへ戻し、
        /// 新しく抑止した物は通常描画へ戻します。1つのRendererはちょうど1つの所有者に抑止される、
        /// という不変条件を失敗後も保ちます。
        /// </summary>
        /// <remarks>
        /// 戻す処理自体が失敗したら、どの所有者が正しいかを確定できません。その場合は旧backendも
        /// Faultedにして所有を手放させ（次のTickで通常描画へ戻る）、残りは候補のDisposeが解放します。
        /// 二重描画より、通常描画へ倒すFail Closedを選びます。
        /// </remarks>
        private void RollbackOwnershipActivation(
            RadialSceneBatchBackend previous,
            int ownershipStart,
            List<RendererOwnership?> activationOrigins,
            MeshRenderer warpExcludedWithoutLease)
        {
            try
            {
                if (warpExcludedWithoutLease != null)
                {
                    RadialGlobalRenderSystem.SetWarpExcluded(warpExcludedWithoutLease, false);
                }

                for (int index = activationOrigins.Count - 1; index >= 0; index--)
                {
                    int ownershipIndex = ownershipStart + index;
                    RendererOwnership current = m_Ownership[ownershipIndex];
                    RendererOwnership? origin = activationOrigins[index];
                    if (origin.HasValue && previous != null)
                    {
                        RadialRendererSuppressionLease returnedLease =
                            RadialRendererSuppressionRegistry.TransferPersistent(
                                current.Lease,
                                current.Renderer);
                        previous.m_Ownership.Add(new RendererOwnership(
                            origin.Value.Handle,
                            current.Renderer,
                            returnedLease));
                    }
                    else
                    {
                        RadialRendererSuppressionRegistry.ReleasePersistent(current.Lease);
                        if (current.Renderer != null)
                        {
                            RadialGlobalRenderSystem.SetWarpExcluded(current.Renderer, false);
                        }
                    }

                    m_Ownership.RemoveAt(ownershipIndex);
                    activationOrigins.RemoveAt(index);
                }
            }
            catch (Exception exception)
            {
                previous?.EnterFatalFault(
                    "Ownership rollback after a failed backend activation failed: " +
                    exception.Message);
            }
        }

        private bool TryTransferOwnership(
            MeshRenderer renderer,
            out RadialRendererSuppressionLease transferredLease,
            out RendererOwnership previousOwnership)
        {
            transferredLease = default;
            previousOwnership = default;
            for (int index = 0; index < m_Ownership.Count; index++)
            {
                RendererOwnership ownership = m_Ownership[index];
                if (!ReferenceEquals(ownership.Renderer, renderer)) continue;
                transferredLease = RadialRendererSuppressionRegistry.TransferPersistent(
                    ownership.Lease,
                    renderer);
                m_Ownership.RemoveAt(index);
                previousOwnership = ownership;
                return true;
            }
            return false;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            ReleaseStandardOverrides();
            RollbackResidentRegistration();
            DisposeResources(restoreRenderers: true);
            m_State = (int)RadialBatchBackendState.Disabled;
        }

        private readonly struct InstanceBuildRecord
        {
            public readonly MeshRenderer Renderer;
            public readonly Mesh Mesh;
            public readonly RadialSceneResidentHandle ResidentHandle;
            public int ResidentIndex => ResidentHandle.Slot;
            public readonly bool Precise;
            public readonly bool CameraFacingLabel;
            public readonly bool FlipWinding;
            public bool UsesRadialPose => Precise || CameraFacingLabel;
            public readonly Omni.Logical.RenderPose LogicalPose;
            public readonly Omni.Rendering.Radial.DrawTransform RadialTransform;
            public InstanceBuildRecord(
                MeshRenderer renderer,
                Mesh mesh,
                RadialSceneResidentHandle residentHandle,
                bool precise, bool cameraFacingLabel, bool flipWinding,
                in Omni.Logical.RenderPose logicalPose,
                in Omni.Rendering.Radial.DrawTransform radialTransform)
            {
                Renderer = renderer; Mesh = mesh; ResidentHandle = residentHandle;
                Precise = precise; CameraFacingLabel = cameraFacingLabel;
                FlipWinding = flipWinding;
                LogicalPose = logicalPose;
                RadialTransform = radialTransform;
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
            public readonly RadialSceneResidentHandle Handle;
            public int ResidentIndex => Handle.Slot;
            public readonly MeshRenderer Renderer;
            public readonly RadialRendererSuppressionLease Lease;

            public RendererOwnership(
                RadialSceneResidentHandle handle,
                MeshRenderer renderer,
                in RadialRendererSuppressionLease lease)
            {
                Handle = handle;
                Renderer = renderer;
                Lease = lease;
            }
        }

        private readonly struct PendingRendererOwnership
        {
            public readonly RadialSceneResidentHandle Handle;
            public readonly MeshRenderer Renderer;

            public PendingRendererOwnership(
                RadialSceneResidentHandle handle,
                MeshRenderer renderer)
            {
                Handle = handle;
                Renderer = renderer;
            }
        }

        private readonly struct Resident
        {
            public readonly RadialSceneResidentHandle Handle;
            public int ResidentIndex => Handle.Slot;
            public readonly MeshRenderer Renderer;
            public Resident(
                RadialSceneResidentHandle handle,
                MeshRenderer renderer)
            { Handle = handle; Renderer = renderer; }
        }

        private struct SceneInstanceData
        {
            public Vector3 Center;
            public Vector3 Extents;
            public EntityId ObjectEntityId;
            public byte Enabled;
            public byte FlipWinding;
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
            public byte FlipWinding;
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
                FlipWinding = source.Key.FlipWinding ? (byte)1 : (byte)0;
            }
        }
    }
}
