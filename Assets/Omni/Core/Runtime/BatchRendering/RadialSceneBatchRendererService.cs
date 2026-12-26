using System.Collections.Generic;
using Omni.Lighting;
using Omni.Localization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.BatchRendering
{
    /// <summary>Scene BRG backend全再構築を要求した原因です。複数通知は同じUpdateまで合成します。</summary>
    [System.Flags]
    public enum RadialSceneBatchRebuildReason : ushort
    {
        None = 0,
        Startup = 1 << 0,
        ExplicitRequest = 1 << 1,
        EditorManifestChanged = 1 << 2,
        SceneManifestChanged = 1 << 3,
        RegisteredRendererContractChanged = 1 << 4,
        RendererBindingChanged = 1 << 5,
        StableCacheDisabled = 1 << 6,
        BackendModeChanged = 1 << 7,
        SceneLifecycleChanged = 1 << 8,
        HierarchyClassificationChanged = 1 << 9,
        PatchEscalation = 1 << 10,
        BackendUnavailable = 1 << 11,
        MeshBoundsInvariantRecovery = 1 << 12,
        LightProbeSpaceChanged = 1 << 13,
        CameraRenderingPathChanged = 1 << 14,
    }

#if UNITY_EDITOR
    /// <summary>
    /// Scene BRGのEditModeテスト前に存在したManifest登録状態を保持します。
    /// </summary>
    internal sealed class RadialSceneBatchManifestTestState
    {
        internal RadialSceneBatchManifestTestState(
            RadialBrgMaterialManifest editorManifest,
            List<RadialBrgSceneManifest> sceneManifests,
            bool missingManifestLogged,
            bool editorManifestPreparationPending)
        {
            EditorManifest = editorManifest;
            SceneManifests = sceneManifests;
            MissingManifestLogged = missingManifestLogged;
            EditorManifestPreparationPending = editorManifestPreparationPending;
        }

        internal RadialBrgMaterialManifest EditorManifest { get; }
        internal IReadOnlyList<RadialBrgSceneManifest> SceneManifests { get; }
        internal bool MissingManifestLogged { get; }
        internal bool EditorManifestPreparationPending { get; }
    }
#endif

    /// <summary>
    /// Scene Mesh BRGのLifecycleを1か所で管理します。
    /// Rebuild通知はdirty flagへ集約し、Renderer収集は安全なUpdate境界で1回だけ実行します。
    /// </summary>
    public static class RadialSceneBatchRendererService
    {
        private const int ResidentPageSize = 256;
        private static RadialSceneBatchBackend s_Backend;
        private static RadialSceneBatchDriver s_Driver;
        private static bool s_Subscribed;
        private static bool s_RebuildRequested = true;
        private static RadialSceneBatchRebuildReason s_PendingRebuildReasons =
            RadialSceneBatchRebuildReason.Startup;
        private static RadialSceneBatchRebuildReason s_LastRebuildReasons;
        private static string s_LastRebuildDetail = string.Empty;
        private static int s_RebuildAttemptCount;
        private static bool s_PatchRequested;
        private static bool s_ShuttingDown;
        private static bool s_MissingManifestLogged;

        // この実行で RadialCamera が一度でも有効になったか。標準のPlayer（manifestを埋め込まない）で
        // manifest が無いのは正常で、Radial が使われたときだけ「manifest が無い」を構成の不備として報告する。
        private static bool s_RadialCameraEnabledSeen;
#if UNITY_EDITOR
        private static bool s_SimulatePlayerRuntimeForTests;
#endif
#if UNITY_INCLUDE_INSTRUMENTATION
        // 読み手はTick()のUNITY_INCLUDE_INSTRUMENTATIONブロックだけです。宣言・両方の書き手をこの
        // ガードでも囲まないと、Editor/製品ビルドで代入だけが残りCS0414になります。
        private static bool s_RuntimeDiagnosticsLogged;
#endif
        private static bool s_ResidentDataUpdateRequested;
        private static bool s_StableResidentCacheEnabledForDebug = true;
        private static int s_BackendGeneration;
        private static readonly RadialSceneResidentStateIndex s_ResidentStateIndex =
            new(ResidentPageSize);
        private static readonly System.Func<bool> s_HasActiveResidents =
            HasActiveResidents;
        private static readonly Omni.Diagnostics.OmniBenchmarkSceneBrgStatusProvider
            s_BenchmarkStatusProvider = GetBenchmarkStatus;
        private static string s_LastFailureReason = string.Empty;

        /// <summary>
        /// URP Forward の Camera が描くため Scene BRG を使わず Legacy で描いている間 true です。
        /// Forward の追加ライトは物体ごとの一覧で渡され、BRG（DOTS instancing）の物体には当たらないためです。
        /// </summary>
        private static bool s_ForwardRenderingBlocked;
        private static bool s_ForwardRenderingLogged;
        private static Camera[] s_CameraScratch = new Camera[8];
        private static readonly HashSet<RadialBrgSceneManifest> s_SceneManifests = new();
        private static readonly HashSet<MeshRenderer> s_VisibilityUpdateRequests =
            new();
        private static readonly HashSet<MeshRenderer> s_MeshBoundsUpdateRequests = new();
        private static readonly Dictionary<ulong, MeshRenderer>
            s_KnownMembershipAdditions = new();
        private static readonly HashSet<ulong> s_KnownMembershipRemovals = new();
        private static readonly Dictionary<ulong, MeshRenderer>
            s_KnownMembershipRebinds = new();
        private static readonly List<MeshRenderer>
            s_KnownMembershipAdditionScratch = new();
        private static readonly List<ulong>
            s_KnownMembershipRemovalScratch = new();
        private static readonly List<MeshRenderer>
            s_KnownMembershipRebindScratch = new();
        private static bool s_FullDiscoveryPatchRequested;
#if UNITY_EDITOR
        private static RadialBrgMaterialManifest s_EditorManifest;
        // Scene open/domain reload中は、Editor側のsidecar準備が完了するまでBRGの
        // 空Manifest判定を保留します。準備失敗時の一次原因へ二次エラーを重ねないための境界です。
        private static bool s_EditorManifestPreparationPending;
        private static bool s_EditorResidentDataUpdateScheduled;
        private static int s_EditorResidentDataUpdateScheduleCount;
        private static int s_EditorResidentDataCommitCount;
        private static bool s_EditorSceneTransitionReleaseScheduled;
        private static int s_EditorSceneTransitionReleaseFramesRemaining;
        private static RadialSceneBatchBackend s_EditorSceneTransitionBackend;
#endif

        /// <summary>BRGが元MeshRendererの描画を所有しているかを返します。</summary>
        public static bool IsActive => s_Backend?.IsActive == true;

        /// <summary>BRGが所有するRenderer instance数です。</summary>
        public static int ResidentInstanceCount => s_Backend?.ResidentInstanceCount ?? 0;

        /// <summary>backendの有効化・交換・解放を含む現在世代です。</summary>
        public static int BackendGeneration =>
            System.Threading.Volatile.Read(ref s_BackendGeneration);

        /// <summary>直近に全再構築を試みた原因です。差分Patchだけでは変化しません。</summary>
        public static RadialSceneBatchRebuildReason LastRebuildReasons =>
            s_LastRebuildReasons;

        /// <summary>Patch昇格など、列挙値を補足する直近の詳細です。</summary>
        public static string LastRebuildDetail => s_LastRebuildDetail;

        /// <summary>このDomainで全再構築を試みた累計回数です。</summary>
        public static int RebuildAttemptCount =>
            System.Threading.Volatile.Read(ref s_RebuildAttemptCount);

        internal static int OwnedRendererCountForDiagnostics =>
            s_Backend?.OwnedRendererCount ?? 0;
        internal static bool DriverPresentForDiagnostics => s_Driver != null;
        internal static bool RebuildRequestedForDiagnostics => s_RebuildRequested;
        internal static bool ShuttingDownForDiagnostics => s_ShuttingDown;
#if UNITY_EDITOR
        internal static bool EditorManifestPresentForDiagnostics => s_EditorManifest != null;
#endif

        internal static int CullingInvocationCountForDiagnostics =>
            s_Backend?.CullingInvocationCount ?? 0;
        internal static int LastVisibleCountForDiagnostics =>
            s_Backend?.LastVisibleCount ?? 0;
        internal static int LastCommandCountForDiagnostics =>
            s_Backend?.LastCommandCount ?? 0;
        internal static BatchCullingViewType LastCullingViewTypeForDiagnostics =>
            s_Backend?.LastCullingViewType ?? default;
        internal static int CameraCullingInvocationCountForDiagnostics =>
            s_Backend?.CameraCullingInvocationCount ?? 0;
        internal static int PoseResolutionCountForDiagnostics =>
            s_Backend?.PoseResolutionCount ?? 0;
        internal static int BuildPoseResolutionCountForDiagnostics =>
            s_Backend?.BuildPoseResolutionCount ?? 0;
        internal static int PoseNotificationCountForDiagnostics =>
            s_Backend?.PoseNotificationCount ?? 0;
        internal static int UnmatchedPoseNotificationCountForDiagnostics =>
            s_Backend?.UnmatchedPoseNotificationCount ?? 0;
        internal static ulong LastPoseNotificationEntityIdForDiagnostics =>
            s_Backend?.LastPoseNotificationEntityId ?? 0UL;
        internal static int ResidentCountForDiagnostics =>
            s_Backend?.ResidentCount ?? 0;
        internal static int DependencyKeyCountForDiagnostics =>
            s_Backend?.DependencyKeyCount ?? 0;
        internal static bool ChangeEventsSubscribedForDiagnostics =>
            s_Backend?.ChangeEventsSubscribed == true;
        internal static int LastCameraVisibleCountForDiagnostics =>
            s_Backend?.LastCameraVisibleCount ?? 0;
        internal static int LastCameraCommandCountForDiagnostics =>
            s_Backend?.LastCameraCommandCount ?? 0;
        internal static RadialBatchViewKey LastCameraViewKeyForDiagnostics =>
            s_Backend?.LastCameraViewKey ?? default;
        internal static bool TryGetResidentDiagnostics(
            MeshRenderer renderer,
            Omni.Logical.Transform logical,
            out int residentIndex,
            out int dependencyResidentCount,
            out bool dependencyContainsResident)
        {
            if (s_Backend != null)
            {
                return s_Backend.TryGetResidentDiagnostics(
                    renderer,
                    logical,
                    out residentIndex,
                    out dependencyResidentCount,
                    out dependencyContainsResident);
            }

            residentIndex = 0;
            dependencyResidentCount = 0;
            dependencyContainsResident = false;
            return false;
        }
        internal static int BackendGenerationForDiagnostics =>
            System.Threading.Volatile.Read(ref s_BackendGeneration);
        internal static RadialSceneResidentDiagnostics ResidentDiagnosticsForDiagnostics =>
            s_ResidentStateIndex.Diagnostics;
        internal static RadialSceneResidentVersionSnapshot ResidentVersionsForDiagnostics =>
            s_ResidentStateIndex.Versions;
        internal static bool TryGetResidentHandleForDiagnostics(
            MeshRenderer renderer,
            out RadialSceneResidentHandle handle)
        {
            if (renderer != null)
            {
                return s_ResidentStateIndex.TryGetHandle(
                    EntityId.ToULong(renderer.GetEntityId()),
                    out handle);
            }

            handle = default;
            return false;
        }

        internal static bool TryGetResidentHandleForEntityDiagnostics(
            ulong rendererEntityId,
            out RadialSceneResidentHandle handle) =>
            s_ResidentStateIndex.TryGetHandle(rendererEntityId, out handle);

        internal static bool TryGetResidentEnabledForDiagnostics(
            RadialSceneResidentHandle handle,
            out bool enabled)
        {
            if (s_Backend != null)
            {
                return s_Backend.TryGetResidentEnabledForDiagnostics(
                    handle,
                    out enabled);
            }

            enabled = false;
            return false;
        }

        /// <summary>
        /// Debug比較用のStable Resident増分更新設定です。製品既定値は有効です。
        /// falseでは構造通知を従来の全Backend Rebuildへ送ります。
        /// </summary>
        internal static bool StableResidentCacheEnabledForDebug =>
            s_StableResidentCacheEnabledForDebug;

        internal static void ResetResidentDiagnosticsForTests() =>
            s_ResidentStateIndex.ResetDiagnostics();

        /// <summary>
        /// 別SceneのBRG履歴が残るEditorテストを、Resident page容量に依存せず
        /// 独立実行できるように初期化します。Player/runtimeからは呼び出しません。
        /// </summary>
        internal static void ResetResidentStateForTests()
        {
            if (s_Backend != null)
            {
                ReleaseBackend();
            }

            s_ResidentStateIndex.ResetForTests();
            s_RebuildRequested = true;
            s_PendingRebuildReasons = RadialSceneBatchRebuildReason.Startup;
            s_PatchRequested = false;
            ClearPendingMembershipRequests();
            s_LastFailureReason = string.Empty;
        }
        internal static bool TryGetCameraCullingDiagnosticsForView(
            RadialBatchViewKey viewKey,
            out int sequence,
            out int visibleCount,
            out int commandCount)
        {
            if (s_Backend != null)
            {
                return s_Backend.TryGetCameraCullingDiagnostics(
                    viewKey, out sequence, out visibleCount, out commandCount);
            }

            sequence = 0;
            visibleCount = 0;
            commandCount = 0;
            return false;
        }
        internal static bool TryGetCameraCullingBatchIdForView(
            RadialBatchViewKey viewKey, out uint batchId)
        {
            if (s_Backend != null)
            {
                return s_Backend.TryGetCameraCullingBatchIdForDiagnostics(
                    viewKey, out batchId);
            }

            batchId = 0U;
            return false;
        }
        internal static uint DefaultCameraBatchIdForDiagnostics =>
            s_Backend?.DefaultCameraBatchIdForDiagnostics ?? 0U;
        internal static string ResidentDiagnosticsForBackend =>
            s_Backend?.ResidentDiagnostics ?? "None";
        internal static string FirstBatchRegistrationDiagnosticsForBackend =>
            s_Backend?.FirstBatchRegistrationDiagnostics ?? "None";
        internal static string BatchRegistrationDiagnosticsForBackend =>
            s_Backend?.BatchRegistrationDiagnostics ?? "None";
        internal static string DrawCommandDiagnosticsForBackend(
            RadialBatchViewKey viewKey) =>
            s_Backend?.DrawCommandDiagnosticsForView(viewKey) ?? "None";
        internal static string CameraPacketDiagnosticsForBackend =>
            s_Backend?.CameraPacketDiagnostics ?? "None";
        internal static string CameraPacketBufferDiagnosticsForBackend(
            RadialBatchViewKey viewKey) =>
            s_Backend?.CameraPacketBufferDiagnosticsForView(viewKey) ?? "None";
        internal static string ResidentBufferDiagnosticsForBackend(string rendererName) =>
            s_Backend?.ResidentBufferDiagnosticsForRenderer(rendererName) ?? "None";
        internal static Vector4 FirstResidentRadialExponentsForDiagnostics =>
            s_Backend?.FirstResidentRadialExponents ?? Vector4.zero;
        internal static Vector4 FirstResidentRadialBasisRow0ForDiagnostics =>
            s_Backend?.FirstResidentRadialBasisRow0 ?? Vector4.zero;
#if UNITY_EDITOR
        internal static bool EditorResidentDataUpdateScheduledForDiagnostics =>
            s_EditorResidentDataUpdateScheduled;
        internal static int EditorResidentDataUpdateScheduleCountForDiagnostics =>
            s_EditorResidentDataUpdateScheduleCount;
        internal static int EditorResidentDataCommitCountForDiagnostics =>
            s_EditorResidentDataCommitCount;
#endif

        /// <summary>現在のbackend状態です。</summary>
        public static RadialBatchBackendState BackendState =>
            s_Backend?.State ?? RadialBatchBackendState.Disabled;

        /// <summary>直近の有効化失敗理由です。成功時は空文字列です。</summary>
        public static string LastFailureReason => s_LastFailureReason;

        /// <summary>起動後にURP Light viewがScene BRGをカリングした回数です。</summary>
        public static int LightCullingInvocationCount =>
            s_Backend?.LightCullingInvocationCount ?? 0;

        /// <summary>直近のLight viewが参照した描画中Camera packet slotです。</summary>
        public static int LastLightCameraPacketSlot =>
            s_Backend?.LastLightCameraPacketSlot ?? 0;

        /// <summary>直近のLight viewへ渡したcamera-specific BatchIDです。</summary>
        public static uint LastLightBatchId =>
            s_Backend?.LastLightBatchId ?? 0U;

#if UNITY_EDITOR
        /// <summary>Editorだけで使用する全体Manifestを設定します。</summary>
        internal static void SetEditorManifest(RadialBrgMaterialManifest manifest)
        {
            bool changed = s_EditorManifest != manifest;
            s_EditorManifest = manifest;
            if (manifest != null)
            {
                s_EditorManifestPreparationPending = false;
            }

            if (!changed)
            {
                return;
            }

            RequestRebuild(RadialSceneBatchRebuildReason.EditorManifestChanged);
        }

        /// <summary>
        /// Editor側のScene BRG自動準備が完了するまで、Serviceの再構築を保留します。
        /// manifestが本当に欠落している通常のPlayer/runtime判定には影響しません。
        /// </summary>
        internal static void SetEditorManifestPreparationPending(bool pending)
        {
            s_EditorManifestPreparationPending = pending;
            if (pending)
            {
                s_MissingManifestLogged = false;
            }
        }

        /// <summary>
        /// Editor の Render Objects 互換性検査が失敗したとき、旧 backend の所有権も解放して
        /// Native renderer へ戻し、不正な BatchDrawCommand を送出し続けないようにします。
        /// </summary>
        internal static void BlockEditorActivation(string reason)
        {
            s_LastFailureReason = reason ?? string.Empty;
            s_EditorManifestPreparationPending = true;
            s_RebuildRequested = false;
            s_PatchRequested = false;
            ClearPendingMembershipRequests();
            s_VisibilityUpdateRequests.Clear();
            ReleaseBackend();
        }

        internal static bool EditorManifestPreparationPendingForDiagnostics =>
            s_EditorManifestPreparationPending;
#endif

        internal static void RegisterSceneManifest(RadialBrgSceneManifest manifest)
        {
            if (manifest != null && s_SceneManifests.Add(manifest))
            {
                RequestRebuild(RadialSceneBatchRebuildReason.SceneManifestChanged);
            }
        }

        internal static void UnregisterSceneManifest(RadialBrgSceneManifest manifest)
        {
            if (manifest != null && s_SceneManifests.Remove(manifest))
            {
                RequestRebuild(RadialSceneBatchRebuildReason.SceneManifestChanged);
            }
        }

#if !UNITY_EDITOR
        internal static int GetStaticBatchSubmeshCount(MeshRenderer renderer, Mesh mesh, int firstSubmesh)
        {
            foreach (RadialBrgSceneManifest manifest in s_SceneManifests)
            {
                if (manifest != null && manifest.gameObject.scene == renderer.gameObject.scene &&
                    manifest.TryGetStaticBatchSubmeshCount(renderer, mesh, firstSubmesh, out int count))
                    return count;
            }
            return 0;
        }
#endif

#if UNITY_EDITOR
        internal static int RegisteredSceneManifestCountForTests => s_SceneManifests.Count;

        internal static bool IsRendererWarpExcludedForTests(Renderer renderer) =>
            RadialGlobalRenderSystem.IsWarpExcluded(renderer);

        /// <summary>現在のEditor用Manifest登録状態をテスト退避用に複製します。</summary>
        internal static RadialSceneBatchManifestTestState CaptureManifestStateForTests()
        {
            return new RadialSceneBatchManifestTestState(
                s_EditorManifest,
                new List<RadialBrgSceneManifest>(s_SceneManifests),
                s_MissingManifestLogged,
                s_EditorManifestPreparationPending);
        }

        /// <summary>
        /// Player相当の動作を模擬します（Editorでは manifest の欠落を常にErrorにするため、Playerの標準構成を試すのに使う）。
        /// <see cref="ResetManifestStateForTests"/> で戻ります。
        /// </summary>
        internal static void SetPlayerRuntimeSimulationForTests(bool simulate)
        {
            s_SimulatePlayerRuntimeForTests = simulate;
        }

        /// <summary>
        /// <see cref="RadialCamera.Enabled"/> を受けたときの処理を直接呼びます。RadialCamera は ExecuteAlways ではなく、
        /// 編集モードのテストでは OnEnable が走らないためです（配線は Subscribe／Unsubscribe の1行ずつ）。
        /// </summary>
        internal static void NotifyRadialCameraEnabledForTests()
        {
            OnRadialCameraEnabled();
        }

        internal static void ResetManifestStateForTests()
        {
            ResetEditorResidentDataUpdateDiagnosticsForTests();
            s_SimulatePlayerRuntimeForTests = false;
            s_RadialCameraEnabledSeen = false;
            s_SceneManifests.Clear();
            s_EditorManifest = null;
            s_EditorManifestPreparationPending = false;
            s_MissingManifestLogged = false;
            s_RebuildRequested = true;
            s_PendingRebuildReasons = RadialSceneBatchRebuildReason.Startup;
        }

        internal static void ResetEditorResidentDataUpdateDiagnosticsForTests()
        {
            CancelScheduledEditorResidentDataUpdate();
            s_ResidentDataUpdateRequested = false;
            s_EditorResidentDataUpdateScheduleCount = 0;
            s_EditorResidentDataCommitCount = 0;
        }

        /// <summary>
        /// テスト前のEditor用Manifest登録を復元し、次の安全なUpdateで再構築します。
        /// </summary>
        internal static void RestoreManifestStateForTests(
            RadialSceneBatchManifestTestState state)
        {
            if (state == null)
            {
                throw new System.ArgumentNullException(nameof(state));
            }

            s_EditorManifest = state.EditorManifest;
            foreach (RadialBrgSceneManifest manifest in state.SceneManifests)
            {
                // Scene再ロード後はOnEnableで新しいComponentが登録済みです。
                // 破棄されていない退避Componentだけを統合し、現在の登録を失いません。
                if (manifest != null && manifest.isActiveAndEnabled)
                {
                    s_SceneManifests.Add(manifest);
                }
            }

            s_MissingManifestLogged = state.MissingManifestLogged;
            s_EditorManifestPreparationPending = state.EditorManifestPreparationPending;
            s_RebuildRequested = true;
            s_PendingRebuildReasons |=
                RadialSceneBatchRebuildReason.EditorManifestChanged;
        }
#endif

        /// <summary>RuntimeまたはEditorでScene BRG driverを初期化します。</summary>
        public static void EnsureInitialized()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            Omni.Diagnostics.OmniBenchmarkSceneBrgStatusBridge.Register(
                s_BenchmarkStatusProvider);
            Subscribe();
            RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider =
                s_HasActiveResidents;
            RadialGlobalRenderSystem.SharedCameraPacketSink = ForwardSharedCameraPacket;
            RadialIdentityWarp.BatchRebuildRequest = RequestRebuild;
            if (s_Driver != null)
            {
                return;
            }

            var owner = new GameObject("Omni Scene BRG Driver")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            s_Driver = owner.AddComponent<RadialSceneBatchDriver>();
            if (Application.isPlaying)
            {
                owner.AddComponent<RadialSceneBatchChangeWatcher>();
                Object.DontDestroyOnLoad(owner);
            }
        }

        /// <summary>次のUpdateでScene登録を原子的に再構築します。</summary>
        public static void RequestRebuild()
        {
            RequestRebuild(RadialSceneBatchRebuildReason.ExplicitRequest);
        }

        /// <summary>原因を保持して、次のUpdateでScene登録を原子的に再構築します。</summary>
        internal static void RequestRebuild(
            RadialSceneBatchRebuildReason reason)
        {
            s_RebuildRequested = true;
            s_PendingRebuildReasons |= reason == RadialSceneBatchRebuildReason.None
                ? RadialSceneBatchRebuildReason.ExplicitRequest
                : reason;
            EnsureInitialized();
        }

        /// <summary>
        /// 次の安全な更新境界でScene membership差分だけを反映します。
        /// Debug比較でcache無効時は同じ通知を全Rebuildへ昇格します。
        /// </summary>
        internal static void RequestPatch()
        {
            if (!s_StableResidentCacheEnabledForDebug)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
                return;
            }

            if (s_ShuttingDown)
            {
                return;
            }

            s_FullDiscoveryPatchRequested = true;
            RequestPatchCore();
        }

        /// <summary>
        /// 公開Registryが特定した新規Rendererだけを次の安全境界で追加します。
        /// 既にresidentならProvider・材質契約が変わり得るため、厳格な全Rebuildへ昇格します。
        /// </summary>
        internal static void RequestKnownMembershipAddition(
            MeshRenderer renderer)
        {
            if (renderer == null || s_ShuttingDown)
            {
                return;
            }

            if (!s_StableResidentCacheEnabledForDebug)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
                return;
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (s_ResidentStateIndex.TryGetHandle(entityId, out _))
            {
                s_KnownMembershipAdditions.Remove(entityId);
                s_KnownMembershipRemovals.Remove(entityId);
                s_KnownMembershipRebinds.Remove(entityId);
                RequestRebuild(
                    RadialSceneBatchRebuildReason.RegisteredRendererContractChanged);
                return;
            }

            s_KnownMembershipRemovals.Remove(entityId);
            s_KnownMembershipRebinds.Remove(entityId);
            s_KnownMembershipAdditions[entityId] = renderer;
            RequestPatchCore();
        }

        /// <summary>
        /// Registryまたはresident relayが特定したRenderer IDだけを次の安全境界で削除します。
        /// Object破棄後もUnityのfake-null参照へ依存しないよう、Entity IDを正本にします。
        /// </summary>
        internal static void RequestKnownMembershipRemoval(
            ulong rendererEntityId)
        {
            if (rendererEntityId == 0UL || s_ShuttingDown)
            {
                return;
            }

            if (!s_StableResidentCacheEnabledForDebug)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
                return;
            }

            s_KnownMembershipAdditions.Remove(rendererEntityId);
            s_KnownMembershipRebinds.Remove(rendererEntityId);
            s_KnownMembershipRemovals.Add(rendererEntityId);
            RequestPatchCore();
        }

        /// <summary>
        /// 同じresidentのMesh参照だけを次の安全境界で差し替えます。
        /// 二重バッファMeshを公開する月面岩が、全Scene再構築へ昇格しないための入口です。
        /// </summary>
        internal static void RequestKnownMembershipRebind(
            MeshRenderer renderer)
        {
            if (renderer == null || s_ShuttingDown)
            {
                return;
            }

            if (!s_StableResidentCacheEnabledForDebug)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
                return;
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (entityId == 0UL ||
                s_KnownMembershipRemovals.Contains(entityId))
            {
                return;
            }

            if (s_KnownMembershipAdditions.ContainsKey(entityId))
            {
                // 未commitの追加は、その時点の最新MeshからBuildRecordsを作ります。
                return;
            }

            if (!s_ResidentStateIndex.TryGetHandle(entityId, out _))
            {
                // resident正本と公開Registryが食い違う場合だけ厳格な再検証へ倒します。
                RequestRebuild(
                    RadialSceneBatchRebuildReason.RegisteredRendererContractChanged);
                return;
            }

            s_KnownMembershipRebinds[entityId] = renderer;
            RequestPatchCore();
        }

        private static void RequestPatchCore()
        {
            s_PatchRequested = true;
            s_ResidentDataUpdateRequested = true;
            EnsureInitialized();
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                ScheduleEditorResidentDataUpdate();
            }
#endif
        }

        /// <summary>Scene自動収集されたRendererのenabled変更を、次の安全な更新境界でresidentへ反映します。</summary>
        public static void NotifyRendererVisibilityChanged(MeshRenderer renderer)
        {
            RequestResidentVisibilityUpdate(renderer);
        }

        /// <summary>
        /// Renderer.enabledの変更を対象residentだけへ通知します。
        /// Runtime生成物ではRegisterから得たHandleのMarkDirty(Visibility)がこの入口を使います。
        /// </summary>
        internal static void RequestResidentVisibilityUpdate(
            MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return;
            }

            if (!s_StableResidentCacheEnabledForDebug)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
                return;
            }

            s_VisibilityUpdateRequests.Add(renderer);
            RequestResidentDataUpdate();
        }

        /// <summary>Editor自動化とテストからA/B比較設定を切り替えます。</summary>
        internal static void SetStableResidentCacheEnabledForDebug(bool enabled)
        {
            if (s_StableResidentCacheEnabledForDebug == enabled)
            {
                return;
            }

            s_StableResidentCacheEnabledForDebug = enabled;
            s_PatchRequested = false;
            ClearPendingMembershipRequests();
            s_VisibilityUpdateRequests.Clear();
            RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Edit ModeのScene破棄が始まる前に、旧Scene Rendererの所有権とNative参照を解放します。
        /// sceneOpened後の遅延rebuildだけでは、その間のDriver.Updateが破棄済みRendererへ触れるため、
        /// EditorSceneManager.sceneClosingから同期的に呼ぶ必要があります。
        /// </summary>
        public static void PrepareForEditorSceneTransition()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            s_EditorSceneTransitionBackend = s_Backend;
            s_Backend?.QuiesceForEditorSceneTransition();
            s_EditorManifestPreparationPending = true;
            s_RebuildRequested = true;
            s_PendingRebuildReasons |=
                RadialSceneBatchRebuildReason.SceneLifecycleChanged;
            ScheduleEditorSceneTransitionRelease();
        }
#endif

        /// <summary>
        /// Editor自動検証など、既に安全な更新境界にいる呼び出し元が
        /// 保留中の再構築と常駐データ更新を明示的に消化します。
        /// </summary>
        public static void ProcessPendingChanges()
        {
            EnsureInitialized();
            Tick();
        }

        /// <summary>
        /// Logical residentの姿勢変更を、次のEditor更新で一度だけGPUへcommitします。
        /// Play中は既存driverの次Tickが同じ要求を消化します。
        /// </summary>
        internal static void RequestResidentDataUpdate()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            s_ResidentDataUpdateRequested = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                ScheduleEditorResidentDataUpdate();
            }
#endif
        }

        /// <summary>月面LOD等の同一Mesh変更を次の安全境界でBoundsだけへ反映します。</summary>
        internal static void RequestResidentMeshBoundsUpdate(MeshRenderer renderer)
        {
            if (renderer == null || s_ShuttingDown) return;
            if (!s_StableResidentCacheEnabledForDebug)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.StableCacheDisabled);
                return;
            }
            s_MeshBoundsUpdateRequests.Add(renderer);
            RequestResidentDataUpdate();
        }

        /// <summary>Legacy/BRGを明示的に切り替えます。</summary>
        public static void SetMode(RadialSceneBatchBackendMode mode)
        {
            if (RadialBatchRendererRegistry.Mode == mode)
            {
                return;
            }

            RadialBatchRendererRegistry.Mode = mode;
            RequestRebuild(RadialSceneBatchRebuildReason.BackendModeChanged);
        }

        internal static void Tick()
        {
            if (s_ShuttingDown)
            {
                return;
            }

#if UNITY_EDITOR
            if (s_EditorManifestPreparationPending &&
                RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.Legacy)
            {
                // Scene transition/domain reload中は、Editor integrationが新しい
                // manifestとsidecarを確定するまで、空Manifestをエラーにしません。
                return;
            }
#endif

            if (RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.Legacy)
            {
#if !UNITY_EDITOR
                if (s_Backend != null && s_Backend.StandardPipelineChanged)
                    RequestRebuild(RadialSceneBatchRebuildReason.CameraRenderingPathChanged);
#endif
                // 描画より前に、Forward の Camera があれば Legacy へ戻し、無くなったら作り直します。
                Camera forwardCamera = FindForwardPerObjectLightCamera();
                if (forwardCamera != null)
                {
                    BlockForForwardRendering(forwardCamera);
                    return;
                }

                if (s_ForwardRenderingBlocked)
                {
                    s_ForwardRenderingBlocked = false;
                    s_ForwardRenderingLogged = false;
                    s_LastFailureReason = string.Empty;
                    RequestRebuild(RadialSceneBatchRebuildReason.CameraRenderingPathChanged);
                }
            }

            if (RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy)
            {
                ReleaseBackend();
                s_LastFailureReason = string.Empty;
                s_RebuildRequested = false;
                s_PendingRebuildReasons = RadialSceneBatchRebuildReason.None;
                s_PatchRequested = false;
                ClearPendingMembershipRequests();
                s_VisibilityUpdateRequests.Clear();
                return;
            }

            // EnterFatalFaultはネイティブculling callbackから予約するだけで、Renderer所有権の
            // 解放（forceRenderingOff）はここ（main thread保証のあるTick）でしか行えません。
            // これを呼ばないと、Fault後にBRGも元Rendererも描かない状態が固定化します。
            s_Backend?.FlushPendingFaultRecovery();

            bool structuralPresentationChanged = false;
            if (s_RebuildRequested)
            {
                s_RebuildRequested = false;
                RadialSceneBatchRebuildReason rebuildReasons =
                    s_PendingRebuildReasons;
                s_PendingRebuildReasons = RadialSceneBatchRebuildReason.None;
                s_PatchRequested = false;
                ClearPendingMembershipRequests();
                s_VisibilityUpdateRequests.Clear();
                TryRebuild(rebuildReasons);
                structuralPresentationChanged = true;
            }
            else if (s_PatchRequested)
            {
                s_PatchRequested = false;
                structuralPresentationChanged = ProcessPatch();
            }

            ProcessMeshBoundsUpdates();
            ProcessVisibilityUpdates();
            bool residentDataChanged = s_Backend?.UpdateResidentData() == true;
            CompleteResidentDataUpdateRequest(
                structuralPresentationChanged || residentDataChanged);
#if UNITY_INCLUDE_INSTRUMENTATION
            if (Application.isPlaying && !s_RuntimeDiagnosticsLogged &&
                s_Backend != null && s_Backend.CullingInvocationCount > 0)
            {
                s_RuntimeDiagnosticsLogged = true;
                Debug.Log(FormatTimestampedLog(
                    $"[Omni][Scene BRG] Runtime active: state={s_Backend.State}, " +
                    $"residents={s_Backend.ResidentInstanceCount}, " +
                    $"culls={s_Backend.CullingInvocationCount}, " +
                    $"visible={s_Backend.LastVisibleCount}, " +
                    $"commands={s_Backend.LastCommandCount}, " +
                    $"view={s_Backend.LastCullingViewType}, " +
                    $"drawSceneMask={s_Backend.LastDrawRangeSceneCullingMask}, " +
                    $"radialMode={s_Backend.FirstResidentRadialMode}, " +
                    $"radialRelative={s_Backend.FirstResidentRadialRelative}, " +
                    $"radialExponents={s_Backend.FirstResidentRadialExponents}."));
            }
#endif
        }

        internal static void Shutdown()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            s_ShuttingDown = true;
#if UNITY_EDITOR
            CancelScheduledEditorSceneTransitionRelease();
            CancelScheduledEditorResidentDataUpdate();
#endif
            s_ResidentDataUpdateRequested = false;
            s_RebuildRequested = false;
            s_PendingRebuildReasons = RadialSceneBatchRebuildReason.None;
            s_PatchRequested = false;
            ClearPendingMembershipRequests();
            s_VisibilityUpdateRequests.Clear();
            ReleaseBackend();
            s_SceneManifests.Clear();
            s_RadialCameraEnabledSeen = false;
#if UNITY_EDITOR
            s_EditorManifest = null;
            s_EditorManifestPreparationPending = false;
#endif
            Unsubscribe();
            if (RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider ==
                s_HasActiveResidents)
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = null;
            }
            if (RadialGlobalRenderSystem.SharedCameraPacketSink == ForwardSharedCameraPacket)
            {
                RadialGlobalRenderSystem.SharedCameraPacketSink = null;
            }
            s_Driver = null;
            s_ShuttingDown = false;
        }

        /// <summary>Scene BRG が URP Forward の Camera のために Legacy で描いている間 true です。</summary>
        internal static bool ForwardRenderingBlockedForDiagnostics => s_ForwardRenderingBlocked;

        /// <summary>
        /// Scene BRG が URP Forward の Camera のために止まり、Legacy（通常の Renderer）で描いている間 true です。
        /// デモの HUD や Omni Manager が、理由を利用者へ説明するために読みます（<see cref="OmniForwardLightingNotice"/>）。
        /// </summary>
        public static bool IsForwardRenderingBlocked => s_ForwardRenderingBlocked;

        /// <summary>
        /// 描画対象の Game Camera と Scene View の Camera のうち、URP Forward の Renderer を使うものを返します。
        /// 無ければ null です。
        /// </summary>
        private static Camera FindForwardPerObjectLightCamera()
        {
            int count = Camera.allCamerasCount;
            if (s_CameraScratch.Length < count)
            {
                s_CameraScratch = new Camera[Mathf.NextPowerOfTwo(count)];
            }

            count = Camera.GetAllCameras(s_CameraScratch);
            Camera found = null;
            for (int index = 0; index < count; index++)
            {
                Camera camera = s_CameraScratch[index];
                s_CameraScratch[index] = null;
                if (found == null && camera != null &&
                    camera.cameraType == CameraType.Game &&
                    OmniCameraRenderingPath.UsesForwardPerObjectLights(camera))
                {
                    found = camera;
                }
            }

#if UNITY_EDITOR
            if (found == null)
            {
                foreach (UnityEditor.SceneView sceneView in UnityEditor.SceneView.sceneViews)
                {
                    if (sceneView != null && sceneView.camera != null &&
                        OmniCameraRenderingPath.UsesForwardPerObjectLights(sceneView.camera))
                    {
                        found = sceneView.camera;
                        break;
                    }
                }
            }
#endif
            return found;
        }

        /// <summary>
        /// Scene BRG を解放して Legacy（元の Renderer）へ戻します。Fail Closed: 追加ライトを渡せない経路で
        /// もっともらしいが誤った照明を描きません。Forward の Camera が無くなると Tick で作り直します。
        /// </summary>
        private static void BlockForForwardRendering(Camera camera)
        {
            s_ForwardRenderingBlocked = true;
            s_LastFailureReason =
                "Scene BRG is not used while camera '" + camera.name + "' renders with URP Forward. " +
                "Forward passes additional lights per object, which BatchRendererGroup instances cannot " +
                "read. Use Forward+ to draw with Scene BRG.";
            ReleaseBackend();
            s_RebuildRequested = false;
            s_PendingRebuildReasons = RadialSceneBatchRebuildReason.None;
            s_PatchRequested = false;
            ClearPendingMembershipRequests();
            s_VisibilityUpdateRequests.Clear();
            if (!s_ForwardRenderingLogged)
            {
                s_ForwardRenderingLogged = true;
                Debug.Log(FormatTimestampedLog("[Omni][Scene BRG] " + s_LastFailureReason));
            }
        }

        /// <summary>
        /// Tick と描画の間に Camera の Renderer が Forward へ替わった場合（同じ更新内で切り替えて撮る等）も、
        /// その Camera の culling より前に Legacy へ戻します。
        /// </summary>
        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (s_Backend != null && camera != null && !s_Backend.TryRefreshStandardOverrides(out string reason))
            {
                ReleaseBackend();
                s_LastFailureReason = reason;
                Debug.LogError(FormatTimestampedLog(OmniL10n.Tr("[Omni][Scene BRG] Activation blocked: {0}", reason)));
                return;
            }
            if (s_Backend == null || camera == null ||
                (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) ||
                !OmniCameraRenderingPath.UsesForwardPerObjectLights(camera))
            {
                return;
            }

            BlockForForwardRendering(camera);
        }

        private static void ForwardSharedCameraPacket(
            Camera camera,
            RadialGlobalRenderSystem.SharedCameraPacket packet)
        {
            FlushPendingResidentDataBeforeCameraPacket();
            s_Backend?.SetSharedCameraPacket(camera, in packet);
        }

        /// <summary>
        /// Update後にTimelineやLateUpdateが変更したLogical姿勢を、同じフレームの
        /// camera-relative packet生成より先にcommitします。
        /// </summary>
        /// <remarks>
        /// 再構築、membership patch、可視性、Mesh Boundsは従来どおりTickの安全境界へ
        /// 残します。ここでは既存residentの姿勢だけを先行反映し、高速移動時にcameraと
        /// 描画物が1フレームずれることを防ぎます。
        /// </remarks>
        private static void FlushPendingResidentDataBeforeCameraPacket()
        {
            if (!s_ResidentDataUpdateRequested || s_ShuttingDown ||
                s_Backend == null || !s_Backend.IsActive)
            {
                return;
            }

            bool residentDataChanged = s_Backend.UpdatePendingLogicalResidentData();
            bool hasDeferredTickWork = s_RebuildRequested || s_PatchRequested ||
                s_VisibilityUpdateRequests.Count > 0 ||
                s_MeshBoundsUpdateRequests.Count > 0;
            if (!hasDeferredTickWork)
            {
                CompleteResidentDataUpdateRequest(residentDataChanged);
            }
        }

        /// <summary>
        /// 現在世代のdriverだけがServiceを停止できます。Domain Reload前世代の
        /// 遅延OnDestroyは、新しく登録済みのManifestとbackendへ触れません。
        /// </summary>
        internal static void NotifyDriverDestroyed(
            RadialSceneBatchDriver destroyedDriver)
        {
            if (destroyedDriver == null || s_Driver != destroyedDriver)
            {
                return;
            }

            Shutdown();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RuntimeInitialize()
        {
            s_ShuttingDown = false;
#if UNITY_INCLUDE_INSTRUMENTATION
            s_RuntimeDiagnosticsLogged = false;
#endif
            RadialBrgRuntimeMaterialCache.ResetReplacedShaders();
            EnsureInitialized();
            // Domain Reloadを切ったPlayでは、編集中に作ったdriverをそのまま使います。
            if (s_Driver != null && !s_Driver.TryGetComponent(out RadialSceneBatchChangeWatcher _))
            {
                s_Driver.gameObject.AddComponent<RadialSceneBatchChangeWatcher>();
            }
        }

        private static void TryRebuild(
            RadialSceneBatchRebuildReason reasons,
            string detail = null)
        {
            s_LastRebuildReasons = reasons == RadialSceneBatchRebuildReason.None
                ? RadialSceneBatchRebuildReason.ExplicitRequest
                : reasons;
            s_LastRebuildDetail = detail ?? string.Empty;
            System.Threading.Interlocked.Increment(ref s_RebuildAttemptCount);
            if (!TryGetActiveManifest(
                    out RadialBrgMaterialManifest manifest,
                    out bool ownsManifest,
                    out string manifestReason,
                    out bool noManifestEntries))
            {
                bool editor = IsEditorRuntime;
                bool verifiedEmpty = !editor && noManifestEntries && AllLoadedScenesHaveBuildManifests();
                if (verifiedEmpty || !ShouldReportMissingManifest(noManifestEntries, editor, s_RadialCameraEnabledSeen))
                {
                    // 準備済み0件のPlayerや標準Playerは、通常の描画を使います。
                    if (verifiedEmpty)
                    {
                        s_MissingManifestLogged = false;
                    }
                    s_LastFailureReason = string.Empty;
                    ReleaseBackend();
                    return;
                }

                s_LastFailureReason = manifestReason;
                if (!s_MissingManifestLogged)
                {
                    Debug.LogError(FormatTimestampedLog(
                        OmniL10n.Tr("[Omni][Scene BRG] {0}", manifestReason)));
                    s_MissingManifestLogged = true;
                }

                ReleaseBackend();
                return;
            }

            s_MissingManifestLogged = false;
            var overrides = manifest.StandardOverrides;
            var candidate = new RadialSceneBatchBackend(s_ResidentStateIndex);
            RadialSceneBatchInitializationResult initializationResult;
            string reason;
            try
            {
                initializationResult =
                    candidate.TryInitialize(manifest, out reason);
            }
            finally
            {
                if (ownsManifest)
                {
                    if (Application.isPlaying)
                    {
                        Object.Destroy(manifest);
                    }
                    else
                    {
                        Object.DestroyImmediate(manifest);
                    }
                }
            }

            if (initializationResult ==
                RadialSceneBatchInitializationResult.Empty)
            {
                // 空SceneやMesh生成前のTMPは正常な待機状態です。旧backendが所有していた
                // Rendererを通常描画へ戻し、次の再構築通知までConsoleを汚しません。
                candidate.CommitResidentRegistration();
                candidate.Dispose();
                s_ResidentStateIndex.RecordRebuild();
                s_LastFailureReason = string.Empty;
                ReleaseBackend();
                return;
            }

            if (initializationResult ==
                RadialSceneBatchInitializationResult.Failed)
            {
                candidate.Dispose();
                s_LastFailureReason = reason;
                Debug.LogError(FormatTimestampedLog(
                    OmniL10n.Tr(
                        "[Omni][Scene BRG] Activation blocked: {0}",
                        reason)));
                ReleaseBackend();
                return;
            }

            RadialSceneBatchBackend previous = s_Backend;
            // 旧 backend の複製を外してから候補を束縛する。失敗時は通常描画へ所有権を返す。
            bool releasedOverrides = previous?.ReleaseStandardOverrides() == true;
            if (!candidate.TryApplyStandardOverrides(overrides, out reason))
            {
                candidate.Dispose();
                ReleaseBackend();
                s_LastFailureReason = reason;
                Debug.LogError(FormatTimestampedLog(OmniL10n.Tr("[Omni][Scene BRG] Activation blocked: {0}", reason)));
                return;
            }
            if (!candidate.ActivateOwnership(previous, out reason))
            {
                candidate.Dispose();
                if (releasedOverrides) ReleaseBackend();
                s_LastFailureReason = reason;
                Debug.LogError(FormatTimestampedLog(
                    OmniL10n.Tr(
                        "[Omni][Scene BRG] Ownership activation failed: {0}",
                        reason)));
                return;
            }

            candidate.CommitResidentRegistration();

            // 共通Rendererの所有情報は候補へ移されているため、旧backendは
            // 新Sceneに存在しないRendererだけを復元します。
            s_Backend = candidate;
            s_ResidentStateIndex.RecordRebuild();
            s_ResidentStateIndex.RecordGpuUpload(
                candidate.ResidentInstanceCount,
                fullUpload: true);
            AdvanceBackendGeneration(OmniRenderCacheChangeReason.BackendActivated);
            previous?.Dispose();
            s_LastFailureReason = string.Empty;
            // BRG所有が成立すると元MeshRendererはLegacy target集合から外れます。
            // 高精度Scene Viewのveto cacheをこの所有世代で再確定しないと、空のLegacy集合を
            // 「Radial対象なし」と誤認したままFフォーカスと論理移動を拒否します。
            RadialGlobalRenderSystem.MarkDirty();
        }

        /// <summary>保留されたmembership差分を稼働backendへ1回だけ反映します。</summary>
        private static bool ProcessPatch()
        {
            bool fullDiscovery = PrepareMembershipPatchScratch();
            if (s_Backend == null || !s_Backend.IsActive)
            {
                TryRebuild(RadialSceneBatchRebuildReason.BackendUnavailable);
                ClearMembershipPatchScratch();
                return true;
            }

            if (!TryGetActiveManifest(
                    out RadialBrgMaterialManifest manifest,
                    out bool ownsManifest,
                    out string manifestReason,
                    out _))
            {
                s_LastFailureReason = manifestReason;
                Debug.LogError(FormatTimestampedLog(
                    OmniL10n.Tr(
                        "[Omni][Scene BRG] Patch blocked: {0}",
                        manifestReason)));
                ClearMembershipPatchScratch();
                return false;
            }

            RadialSceneBatchPatchResult result;
            string reason;
            try
            {
                result = fullDiscovery
                    ? s_Backend.TryPatchMembership(manifest, out reason)
                    : s_Backend.TryPatchKnownMembership(
                        manifest,
                        s_KnownMembershipAdditionScratch,
                        s_KnownMembershipRemovalScratch,
                        s_KnownMembershipRebindScratch,
                        out reason);
            }
            finally
            {
                if (ownsManifest)
                {
                    if (Application.isPlaying)
                    {
                        Object.Destroy(manifest);
                    }
                    else
                    {
                        Object.DestroyImmediate(manifest);
                    }
                }

                ClearMembershipPatchScratch();
            }

            switch (result)
            {
                case RadialSceneBatchPatchResult.NoChanges:
                    s_LastFailureReason = string.Empty;
                    return false;

                case RadialSceneBatchPatchResult.Applied:
                    s_LastFailureReason = string.Empty;
                    RadialGlobalRenderSystem.MarkDirty();
                    return true;

                case RadialSceneBatchPatchResult.RequiresLayoutRebuild:
                    // transaction rollback後も旧backendは描画中です。新容量の候補が
                    // 完全成功したときだけ所有権を原子的に移します。
                    TryRebuild(
                        RadialSceneBatchRebuildReason.PatchEscalation,
                        reason);
                    return true;

                case RadialSceneBatchPatchResult.Failed:
                    s_LastFailureReason = reason;
                    if (s_Backend.State != RadialBatchBackendState.Faulted)
                    {
                        Debug.LogError(FormatTimestampedLog(
                            OmniL10n.Tr(
                                "[Omni][Scene BRG] Patch blocked: {0}",
                                reason)));
                    }
                    return false;
            }

            return false;
        }

        /// <summary>
        /// 実行中の決まりを使うかを返します。元のMaterialの値の変更を追い、BRG用のMaterialが無いRendererは
        /// 1つだけ外します。編集中は、Editorの準備がMaterialの変更と不足を扱います。
        /// </summary>
        internal static bool UsesPlayRules => Application.isPlaying || !IsEditorRuntime;

        /// <summary>
        /// 元のRendererと共有Materialへの変更を、同じフレームの描画に反映します。
        /// 再構築が決まっているときは、再構築がいまの設定を読むので何もしません。
        /// </summary>
        internal static void ApplySourceChanges()
        {
            // 通常の描画の後でBRGへ戻ったRendererは、Omniの複製を元Materialとして使います。先に複製へ写します。
            RadialGlobalRenderSystem.SyncRuntimeMaterialInstances();
            if (s_ShuttingDown || s_RebuildRequested || s_Backend == null ||
                !s_Backend.DetectSourceChanges() || !s_PatchRequested)
            {
                return;
            }

            s_PatchRequested = false;
            ProcessPatch();
        }

        /// <summary>
        /// 保留要求を処理専用Listへ移し、この処理中に届く次世代要求と分離します。
        /// </summary>
        private static bool PrepareMembershipPatchScratch()
        {
            bool fullDiscovery = s_FullDiscoveryPatchRequested;
            s_KnownMembershipAdditionScratch.Clear();
            s_KnownMembershipRemovalScratch.Clear();
            s_KnownMembershipRebindScratch.Clear();
            if (!fullDiscovery)
            {
                foreach (MeshRenderer renderer
                         in s_KnownMembershipAdditions.Values)
                {
                    s_KnownMembershipAdditionScratch.Add(renderer);
                }

                foreach (ulong entityId in s_KnownMembershipRemovals)
                {
                    s_KnownMembershipRemovalScratch.Add(entityId);
                }

                foreach (MeshRenderer renderer
                         in s_KnownMembershipRebinds.Values)
                {
                    s_KnownMembershipRebindScratch.Add(renderer);
                }
            }

            s_FullDiscoveryPatchRequested = false;
            s_KnownMembershipAdditions.Clear();
            s_KnownMembershipRemovals.Clear();
            s_KnownMembershipRebinds.Clear();
            return fullDiscovery;
        }

        private static void ClearMembershipPatchScratch()
        {
            s_KnownMembershipAdditionScratch.Clear();
            s_KnownMembershipRemovalScratch.Clear();
            s_KnownMembershipRebindScratch.Clear();
        }

        private static void ClearPendingMembershipRequests()
        {
            s_FullDiscoveryPatchRequested = false;
            s_KnownMembershipAdditions.Clear();
            s_KnownMembershipRemovals.Clear();
            s_KnownMembershipRebinds.Clear();
            ClearMembershipPatchScratch();
        }

        /// <summary>Renderer.enabled通知を重複除去し、対象residentだけへ反映します。</summary>
        private static void ProcessVisibilityUpdates()
        {
            if (s_VisibilityUpdateRequests.Count == 0)
            {
                return;
            }

            if (s_Backend == null || !s_Backend.IsActive)
            {
                s_VisibilityUpdateRequests.Clear();
                return;
            }

            foreach (MeshRenderer renderer in s_VisibilityUpdateRequests)
            {
                if (renderer != null)
                {
                    s_Backend.RefreshResidentVisibility(renderer);
                }
            }

            s_VisibilityUpdateRequests.Clear();
        }

        /// <summary>元Rendererの所有権を返し、Edit Modeの表示を次描画へ反映します。</summary>
        private static void ReleaseBackend()
        {
            s_MeshBoundsUpdateRequests.Clear();
            if (s_Backend == null)
            {
                return;
            }

            s_Backend.Dispose();
            s_Backend = null;
            s_ResidentStateIndex.ReleaseAll();
            AdvanceBackendGeneration(OmniRenderCacheChangeReason.BackendReleased);
            // BRG residentの消滅もveto判定の入力変更です。Scene遷移・明示モード切替時だけ
            // dirtyにし、通常フレームでは再走査しません。
            RadialGlobalRenderSystem.MarkDirty();
        }

        /// <summary>Mesh差し替えを誤って局所更新として通知した場合も、旧bindingを残しません。</summary>
        private static void ProcessMeshBoundsUpdates()
        {
            bool rebuild = false;
            if (s_Backend != null && s_Backend.IsActive)
            {
                foreach (MeshRenderer renderer in s_MeshBoundsUpdateRequests)
                {
                    if (renderer != null && !s_Backend.RefreshResidentMeshBounds(renderer)) rebuild = true;
                }
            }
            s_MeshBoundsUpdateRequests.Clear();
            if (rebuild)
            {
                TryRebuild(
                    RadialSceneBatchRebuildReason.MeshBoundsInvariantRecovery);
            }
        }

        /// <summary>診断世代と全描画キャッシュのbackend所有世代を同じ境界で進めます。</summary>
        private static void AdvanceBackendGeneration(OmniRenderCacheChangeReason reason)
        {
            System.Threading.Interlocked.Increment(ref s_BackendGeneration);
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.BackendOwnership,
                reason);
        }

        private static bool TryGetActiveManifest(
            out RadialBrgMaterialManifest manifest,
            out bool ownsManifest,
            out string reason,
            out bool noEntries)
        {
            noEntries = false;
#if UNITY_EDITOR
            if (s_EditorManifest != null)
            {
                manifest = s_EditorManifest;
                ownsManifest = false;
                reason = string.Empty;
                return true;
            }
#endif

            ownsManifest = true;
            return RadialBrgMaterialManifest.TryCreateMerged(
                s_SceneManifests,
                out manifest,
                out reason,
                out noEntries);
        }

        private static bool AllLoadedScenesHaveBuildManifests()
        {
            bool hasLoadedScene = false;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.isLoaded)
                {
                    continue;
                }

                hasLoadedScene = true;
                bool hasManifest = false;
                foreach (RadialBrgSceneManifest candidate in s_SceneManifests)
                {
                    if (candidate != null && candidate.isActiveAndEnabled && candidate.PreparedForBuild &&
                        candidate.gameObject.scene == scene)
                    {
                        hasManifest = true;
                        break;
                    }
                }

                if (!hasManifest)
                {
                    return false;
                }
            }

            return hasLoadedScene;
        }

        /// <summary>
        /// manifestが無いことを構成の不備（Error）として報告するか。
        /// 標準のPlayer（manifestのentryが0件で、RadialCameraが一度も有効になっていない）では、manifestが無いのは正常なので報告しない。
        /// Editorでは、Standardでも Scene BRG が物体を描く設計なので、manifestの欠落は本物の不備として常に報告する。
        /// 無効なentryや衝突（<paramref name="noEntries"/> が false）も常に報告する。
        /// </summary>
        internal static bool ShouldReportMissingManifest(bool noEntries, bool isEditor, bool radialCameraEnabledSeen) =>
            !noEntries || isEditor || radialCameraEnabledSeen;

        private static bool IsEditorRuntime
        {
            get
            {
#if UNITY_EDITOR
                return !s_SimulatePlayerRuntimeForTests;
#else
                return false;
#endif
            }
        }

        private static void OnRadialCameraEnabled()
        {
            if (s_RadialCameraEnabledSeen)
            {
                return;
            }

            s_RadialCameraEnabledSeen = true;
            // 標準のPlayerとして静かにLegacyで描いていたところへ、あとからRadialが有効になった。
            // manifestが無ければ、ここからは構成の不備としてErrorにするので、再構築を要求する。
            if (s_Backend == null)
            {
                RequestRebuild(RadialSceneBatchRebuildReason.CameraRenderingPathChanged);
            }
        }

        private static void Subscribe()
        {
            if (s_Subscribed)
            {
                return;
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            OmniLightProbeSpace.LightProbeSpaceChanged += OnLightProbeSpaceChanged;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RadialCamera.Enabled += OnRadialCameraEnabled;
            Application.quitting += Shutdown;
            s_Subscribed = true;
        }

        private static void Unsubscribe()
        {
            if (!s_Subscribed)
            {
                return;
            }

            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            OmniLightProbeSpace.LightProbeSpaceChanged -= OnLightProbeSpaceChanged;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RadialCamera.Enabled -= OnRadialCameraEnabled;
            Application.quitting -= Shutdown;
            s_Subscribed = false;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) =>
            RequestRebuild(RadialSceneBatchRebuildReason.SceneLifecycleChanged);

        private static void OnSceneUnloaded(Scene scene) =>
            RequestRebuild(RadialSceneBatchRebuildReason.SceneLifecycleChanged);

        private static void OnActiveSceneChanged(Scene previous, Scene next) =>
            RequestRebuild(RadialSceneBatchRebuildReason.SceneLifecycleChanged);

        private static void OnLightProbeSpaceChanged() =>
            RequestRebuild(RadialSceneBatchRebuildReason.LightProbeSpaceChanged);

        private static void CompleteResidentDataUpdateRequest(bool residentDataChanged)
        {
            if (!s_ResidentDataUpdateRequested)
            {
                return;
            }

            s_ResidentDataUpdateRequested = false;
#if UNITY_EDITOR
            CancelScheduledEditorResidentDataUpdate();
            if (!residentDataChanged)
            {
                return;
            }

            System.Threading.Interlocked.Increment(
                ref s_EditorResidentDataCommitCount);
            if (!Application.isPlaying)
            {
                // GPU resident dataを先にcommitし、その結果を提示するRepaintを1回だけ要求します。
                UnityEditor.SceneView.RepaintAll();
            }
#endif
        }

#if UNITY_EDITOR
        private const int EditorSceneTransitionReleaseFrameDelay = 2;

        private static void ScheduleEditorSceneTransitionRelease()
        {
            if (s_EditorSceneTransitionReleaseScheduled)
            {
                return;
            }

            s_EditorSceneTransitionReleaseScheduled = true;
            s_EditorSceneTransitionReleaseFramesRemaining =
                EditorSceneTransitionReleaseFrameDelay;
            UnityEditor.EditorApplication.update -= FlushEditorSceneTransitionRelease;
            UnityEditor.EditorApplication.update += FlushEditorSceneTransitionRelease;
        }

        private static void FlushEditorSceneTransitionRelease()
        {
            if (!s_EditorSceneTransitionReleaseScheduled)
            {
                UnityEditor.EditorApplication.update -= FlushEditorSceneTransitionRelease;
                return;
            }

            if (s_ShuttingDown || s_EditorSceneTransitionBackend == null ||
                !ReferenceEquals(s_Backend, s_EditorSceneTransitionBackend))
            {
                CancelScheduledEditorSceneTransitionRelease();
                return;
            }

            if (s_EditorSceneTransitionReleaseFramesRemaining > 0)
            {
                s_EditorSceneTransitionReleaseFramesRemaining--;
                return;
            }

            if (!s_EditorSceneTransitionBackend.IsCullingIdleForEditorTransition)
            {
                return;
            }

            CancelScheduledEditorSceneTransitionRelease();
            ReleaseBackend();
        }

        private static void CancelScheduledEditorSceneTransitionRelease()
        {
            UnityEditor.EditorApplication.update -= FlushEditorSceneTransitionRelease;
            s_EditorSceneTransitionReleaseScheduled = false;
            s_EditorSceneTransitionReleaseFramesRemaining = 0;
            s_EditorSceneTransitionBackend = null;
        }

        private static void ScheduleEditorResidentDataUpdate()
        {
            if (s_EditorResidentDataUpdateScheduled)
            {
                return;
            }

            s_EditorResidentDataUpdateScheduled = true;
            System.Threading.Interlocked.Increment(
                ref s_EditorResidentDataUpdateScheduleCount);
            UnityEditor.EditorApplication.update -= FlushEditorResidentDataUpdate;
            UnityEditor.EditorApplication.update += FlushEditorResidentDataUpdate;
        }

        private static void FlushEditorResidentDataUpdate()
        {
            if (!s_EditorResidentDataUpdateScheduled)
            {
                UnityEditor.EditorApplication.update -= FlushEditorResidentDataUpdate;
                return;
            }

            if (s_ShuttingDown)
            {
                CancelScheduledEditorResidentDataUpdate();
                s_ResidentDataUpdateRequested = false;
                return;
            }

            // Tickが要求を消化すると、callback解除と単発Repaintまで同じcommit境界で行います。
            Tick();
        }

        private static void CancelScheduledEditorResidentDataUpdate()
        {
            UnityEditor.EditorApplication.update -= FlushEditorResidentDataUpdate;
            s_EditorResidentDataUpdateScheduled = false;
        }
#endif

        private static bool HasActiveResidents() =>
            s_Backend?.IsActive == true && s_Backend.ResidentInstanceCount > 0;

        private static void GetBenchmarkStatus(
            bool processPendingChanges,
            out bool active,
            out int residentInstanceCount,
            out string failureReason)
        {
            if (processPendingChanges)
            {
                ProcessPendingChanges();
            }

            active = IsActive;
            residentInstanceCount = ResidentInstanceCount;
            failureReason = s_LastFailureReason;
        }

        /// <summary>Scene BRGから出すUnityログへ、端末設定に依存しないJST時刻を付けます。</summary>
        private static string FormatTimestampedLog(string message)
        {
            System.DateTimeOffset jst = System.DateTimeOffset.UtcNow.ToOffset(
                System.TimeSpan.FromHours(9));
            return System.FormattableString.Invariant(
                $"[{jst:yyyy-MM-dd HH:mm:ss.fff} JST] {message}");
        }
    }

    /// <summary>PlayとEditの両方でNative Transform更新を駆動します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    internal sealed class RadialSceneBatchDriver : MonoBehaviour
    {
        private void Update() => RadialSceneBatchRendererService.Tick();

        private void OnDestroy()
        {
            if (!Application.isPlaying)
            {
                RadialSceneBatchRendererService.NotifyDriverDestroyed(this);
            }
        }
    }

    /// <summary>
    /// Play中だけ、スクリプトとアニメーションの変更が終わった後に、元のRendererの変更を反映します。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    [DefaultExecutionOrder(31000)]
    internal sealed class RadialSceneBatchChangeWatcher : MonoBehaviour
    {
        private void LateUpdate() => RadialSceneBatchRendererService.ApplySourceChanges();
    }
}
