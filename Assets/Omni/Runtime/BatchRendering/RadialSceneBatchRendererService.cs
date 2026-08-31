using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.BatchRendering
{
#if UNITY_EDITOR
    /// <summary>
    /// Scene BRGのEditModeテスト前に存在したManifest登録状態を保持します。
    /// </summary>
    internal sealed class RadialSceneBatchManifestTestState
    {
        internal RadialSceneBatchManifestTestState(
            RadialBrgMaterialManifest editorManifest,
            List<RadialBrgSceneManifest> sceneManifests,
            bool missingManifestLogged)
        {
            EditorManifest = editorManifest;
            SceneManifests = sceneManifests;
            MissingManifestLogged = missingManifestLogged;
        }

        internal RadialBrgMaterialManifest EditorManifest { get; }
        internal IReadOnlyList<RadialBrgSceneManifest> SceneManifests { get; }
        internal bool MissingManifestLogged { get; }
    }
#endif

    /// <summary>
    /// Scene Mesh BRGのLifecycleを1か所で管理します。
    /// Rebuild通知はdirty flagへ集約し、Renderer収集は安全なUpdate境界で1回だけ実行します。
    /// </summary>
    public static class RadialSceneBatchRendererService
    {
        private static RadialSceneBatchBackend s_Backend;
        private static RadialSceneBatchDriver s_Driver;
        private static bool s_Subscribed;
        private static bool s_RebuildRequested = true;
        private static bool s_ShuttingDown;
        private static bool s_MissingManifestLogged;
        private static bool s_RuntimeDiagnosticsLogged;
        private static int s_BackendGeneration;
        private static readonly System.Func<bool> s_HasActiveResidents =
            HasActiveResidents;
        private static string s_LastFailureReason = string.Empty;
        private static readonly HashSet<RadialBrgSceneManifest> s_SceneManifests = new();
#if UNITY_EDITOR
        private static RadialBrgMaterialManifest s_EditorManifest;
#endif

        /// <summary>BRGが元MeshRendererの描画を所有しているかを返します。</summary>
        public static bool IsActive => s_Backend?.IsActive == true;

        /// <summary>BRGが所有するRenderer instance数です。</summary>
        public static int ResidentInstanceCount => s_Backend?.ResidentInstanceCount ?? 0;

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
        internal static int LogicalPoseResolutionCountForDiagnostics =>
            s_Backend?.LogicalPoseResolutionCount ?? 0;
        internal static int LastCameraVisibleCountForDiagnostics =>
            s_Backend?.LastCameraVisibleCount ?? 0;
        internal static int LastCameraCommandCountForDiagnostics =>
            s_Backend?.LastCameraCommandCount ?? 0;
        internal static RadialBatchViewKey LastCameraViewKeyForDiagnostics =>
            s_Backend?.LastCameraViewKey ?? default;
        internal static int BackendGenerationForDiagnostics =>
            System.Threading.Volatile.Read(ref s_BackendGeneration);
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
        internal static Vector4 FirstResidentRadialExponentsForDiagnostics =>
            s_Backend?.FirstResidentRadialExponents ?? Vector4.zero;
        internal static Vector4 FirstResidentRadialBasisRow0ForDiagnostics =>
            s_Backend?.FirstResidentRadialBasisRow0 ?? Vector4.zero;

        /// <summary>現在のbackend状態です。</summary>
        public static RadialBatchBackendState BackendState =>
            s_Backend?.State ?? RadialBatchBackendState.Disabled;

        /// <summary>直近の有効化失敗理由です。成功時は空文字列です。</summary>
        public static string LastFailureReason => s_LastFailureReason;

#if UNITY_EDITOR
        /// <summary>Editorだけで使用する全体Manifestを設定します。</summary>
        internal static void SetEditorManifest(RadialBrgMaterialManifest manifest)
        {
            if (s_EditorManifest == manifest)
            {
                return;
            }

            s_EditorManifest = manifest;
            RequestRebuild();
        }
#endif

        internal static void RegisterSceneManifest(RadialBrgSceneManifest manifest)
        {
            if (manifest != null && s_SceneManifests.Add(manifest))
            {
                s_RebuildRequested = true;
            }
        }

        internal static void UnregisterSceneManifest(RadialBrgSceneManifest manifest)
        {
            if (manifest != null && s_SceneManifests.Remove(manifest))
            {
                s_RebuildRequested = true;
            }
        }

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
                s_MissingManifestLogged);
        }

        internal static void ResetManifestStateForTests()
        {
            s_SceneManifests.Clear();
            s_EditorManifest = null;
            s_MissingManifestLogged = false;
            s_RebuildRequested = true;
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
            s_RebuildRequested = true;
        }
#endif

        /// <summary>RuntimeまたはEditorでScene BRG driverを初期化します。</summary>
        public static void EnsureInitialized()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            Subscribe();
            RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider =
                s_HasActiveResidents;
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
                Object.DontDestroyOnLoad(owner);
            }
        }

        /// <summary>次のUpdateでScene登録を原子的に再構築します。</summary>
        public static void RequestRebuild()
        {
            s_RebuildRequested = true;
            EnsureInitialized();
        }

#if UNITY_EDITOR
        /// <summary>
        /// Edit ModeのScene破棄が始まる前に、旧Scene Rendererの所有権とNative参照を解放します。
        /// sceneOpened後の遅延rebuildだけでは、その間のDriver.Updateが破棄済みRendererへ触れるため、
        /// EditorSceneManager.sceneClosingから同期的に呼ぶ必要があります。
        /// </summary>
        internal static void PrepareForEditorSceneTransition()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            ReleaseBackend();
            s_RebuildRequested = true;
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

        /// <summary>Legacy/BRGを明示的に切り替えます。</summary>
        public static void SetMode(RadialSceneBatchBackendMode mode)
        {
            if (RadialBatchRendererRegistry.Mode == mode)
            {
                return;
            }

            RadialBatchRendererRegistry.Mode = mode;
            RequestRebuild();
        }

        internal static void Tick()
        {
            if (s_ShuttingDown)
            {
                return;
            }

            if (RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy)
            {
                ReleaseBackend();
                s_LastFailureReason = string.Empty;
                s_RebuildRequested = false;
                return;
            }

            if (s_RebuildRequested)
            {
                s_RebuildRequested = false;
                TryRebuild();
            }

            s_Backend?.UpdateResidentData();
#if DEVELOPMENT_BUILD
            if (Application.isPlaying && !s_RuntimeDiagnosticsLogged &&
                s_Backend != null && s_Backend.CullingInvocationCount > 0)
            {
                s_RuntimeDiagnosticsLogged = true;
                Debug.Log(
                    $"[Omni][Scene BRG] Runtime active: state={s_Backend.State}, " +
                    $"residents={s_Backend.ResidentInstanceCount}, " +
                    $"culls={s_Backend.CullingInvocationCount}, " +
                    $"visible={s_Backend.LastVisibleCount}, " +
                    $"commands={s_Backend.LastCommandCount}, " +
                    $"view={s_Backend.LastCullingViewType}, " +
                    $"drawSceneMask={s_Backend.LastDrawRangeSceneCullingMask}, " +
                    $"radialMode={s_Backend.FirstResidentRadialMode}, " +
                    $"radialRelative={s_Backend.FirstResidentRadialRelative}, " +
                    $"radialExponents={s_Backend.FirstResidentRadialExponents}.");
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
            ReleaseBackend();
            s_SceneManifests.Clear();
#if UNITY_EDITOR
            s_EditorManifest = null;
#endif
            Unsubscribe();
            if (RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider ==
                s_HasActiveResidents)
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = null;
            }
            s_Driver = null;
            s_ShuttingDown = false;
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
            s_RuntimeDiagnosticsLogged = false;
            EnsureInitialized();
        }

        private static void TryRebuild()
        {
            if (!TryGetActiveManifest(
                    out RadialBrgMaterialManifest manifest,
                    out bool ownsManifest,
                    out string manifestReason))
            {
                s_LastFailureReason = manifestReason;
                if (!s_MissingManifestLogged)
                {
                    Debug.LogError(
                        "[Omni][Scene BRG] " + manifestReason);
                    s_MissingManifestLogged = true;
                }

                ReleaseBackend();
                return;
            }

            s_MissingManifestLogged = false;
            var candidate = new RadialSceneBatchBackend();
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
                candidate.Dispose();
                s_LastFailureReason = string.Empty;
                ReleaseBackend();
                return;
            }

            if (initializationResult ==
                RadialSceneBatchInitializationResult.Failed)
            {
                candidate.Dispose();
                s_LastFailureReason = reason;
                Debug.LogError($"[Omni][Scene BRG] Activation blocked: {reason}");
                ReleaseBackend();
                return;
            }

            RadialSceneBatchBackend previous = s_Backend;
            if (!candidate.ActivateOwnership(previous, out reason))
            {
                candidate.Dispose();
                s_LastFailureReason = reason;
                Debug.LogError($"[Omni][Scene BRG] Ownership activation failed: {reason}");
                return;
            }

            // 共通Rendererの所有情報は候補へ移されているため、旧backendは
            // 新Sceneに存在しないRendererだけを復元します。
            s_Backend = candidate;
            System.Threading.Interlocked.Increment(ref s_BackendGeneration);
            previous?.Dispose();
            s_LastFailureReason = string.Empty;
            // BRG所有が成立すると元MeshRendererはLegacy target集合から外れます。
            // 高精度Scene Viewのveto cacheをこの所有世代で再確定しないと、空のLegacy集合を
            // 「Radial対象なし」と誤認したままFフォーカスと論理移動を拒否します。
            RadialGlobalRenderSystem.MarkDirty();
        }

        /// <summary>元Rendererの所有権を返し、Edit Modeの表示を次描画へ反映します。</summary>
        private static void ReleaseBackend()
        {
            if (s_Backend == null)
            {
                return;
            }

            s_Backend.Dispose();
            s_Backend = null;
            System.Threading.Interlocked.Increment(ref s_BackendGeneration);
            // BRG residentの消滅もveto判定の入力変更です。Scene遷移・明示モード切替時だけ
            // dirtyにし、通常フレームでは再走査しません。
            RadialGlobalRenderSystem.MarkDirty();
        }

        private static bool TryGetActiveManifest(
            out RadialBrgMaterialManifest manifest,
            out bool ownsManifest,
            out string reason)
        {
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
                out reason);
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
            Application.quitting -= Shutdown;
            s_Subscribed = false;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => RequestRebuild();

        private static void OnSceneUnloaded(Scene scene) => RequestRebuild();

        private static void OnActiveSceneChanged(Scene previous, Scene next) => RequestRebuild();

        private static bool HasActiveResidents() =>
            s_Backend?.IsActive == true && s_Backend.ResidentInstanceCount > 0;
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
}
