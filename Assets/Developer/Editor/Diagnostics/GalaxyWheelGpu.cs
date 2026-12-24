#if UNITY_EDITOR
using System;
using System.IO;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// GalaxyのMoon選択＋ホイール接近を、生きているScene Viewと実GPU画像で検証します。
    /// 論理座標だけが変わって元Rendererがraw位置のまま描かれる回帰を成功扱いしません。
    /// </summary>
    internal static class GalaxyWheelGpu
    {
        // WindowsのWHEEL_DELTA 120はUnity側でScene View用deltaへ換算されます。
        // ここでさらに複数step分を乗算すると製品側の段数換算と二重になり、1イベントで
        // 対象が画面を覆うまで接近します。実ユーザーの1ノッチを正逆に1回ずつ送ります。
        private const int ApproachSteps = 1;
        private const int SettleUpdates = 4;
        private const double MinimumChangedPixelRatio = 0.0001;
        private const double MinimumTargetContrastRatio = 0.08;
        private const int TargetBackgroundChannelDelta = 12;
        private const float MinimumApparentSizePixels = 4.0f;
        private const float MinimumApparentGrowthRatio = 1.02f;
        private const int WindowsWheelDeltaPerStep = 120;
        private const double OverallTimeoutSeconds = 120.0;

        private enum PendingCapture
        {
            None,
            KeyboardOwnership,
            InitialFocus,
            BeforeClick,
            ClickMouseUp,
            ClickVerify,
            AfterApproach,
            AfterRestore,
        }

        private static Action<bool, string> s_Completion;
        private static SceneView s_SceneView;
        private static GameObject s_RestoreSelection;
        private static bool s_RestoreComparisonMode;
        private static Camera s_RestoreWarpCameraOverride;
        private static SceneViewWarpMode s_RestoreSceneViewMode;
        private static OmniMeshDisplayMode s_RestoreStandardDisplayMode;
        private static OmniMeshDisplayMode s_RestoreRadialDisplayMode;
        private static bool s_RestoreConnectionWireEnabled;
        private static bool s_RestoreNavigatorOverlayVisible;
        private static GameObject s_Moon;
        private static MeshRenderer[] s_MoonRenderers;
        private static Omni.Logical.Position3 s_RestoreCameraPosition;
        private static Quaternion s_RestoreCameraRotation;
        private static Omni.Logical.Position3 s_BeforeCameraPosition;
        private static Omni.Logical.Position3 s_AfterCameraPosition;
        private static Omni.Logical.Position3 s_TargetPosition;
        private static Omni.Logical.Scalar s_TargetRadius;
        private static float s_RestoreSceneViewSize;
        private static float s_BeforeApparentSize;
        private static float s_AfterApparentSize;
        private static float s_BackoffApparentSize;
        private static int s_InitialSceneViewCullSequence;
        private static int s_InitialBackendGeneration;
        private static bool s_RequireBrgOwnership;
        private static string s_ActualClickSelectionPath;
        private static double s_PreClickTargetPixelRatio;
        private static double s_BeforeTargetPixelRatio;
        private static double s_AfterTargetPixelRatio;
        private static double s_RestoredTargetPixelRatio;
        private static Vector2 s_PendingClickPosition;
        private static int s_PendingClickRevisionBefore;
        private static bool s_PendingMouseDownDelivered;
        private static bool s_PendingMouseUpDelivered;
        private static int s_RemainingUpdates;
        private static PendingCapture s_PendingCapture;
        private static string s_PreClickPath;
        private static string s_BeforePath;
        private static string s_AfterPath;
        private static string s_RestoredPath;
        private static bool s_Running;
        private static double s_Deadline;
        private static EditorApplication.CallbackFunction s_PointerPrimeUpdate;
        private static string s_ExternalClickEvidence;
        private static string s_ExternalForwardWheelEvidence;
        private static string s_ExternalReverseWheelEvidence;

        /// <summary>専用シナリオを開始し、完了時に画像根拠を含む診断を返します。</summary>
        internal static void Run(Action<bool, string> completion)
        {
            Run(completion, requireBrgOwnership: true);
        }

        /// <summary>
        /// 実Galaxyの共通GPU・入力契約を検証します。Legacy時だけBRG固有の所有権と
        /// packet検査を外し、代わりにAuthoring Rendererが描画可能であることを確認します。
        /// </summary>
        internal static void Run(
            Action<bool, string> completion,
            bool requireBrgOwnership)
        {
            if (s_Running)
            {
                throw new InvalidOperationException("Galaxy wheel GPU verification is already running.");
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException(
                    "No active Scene View. Open one and give it focus once.");
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded ||
                !string.Equals(scene.name, "Galaxy", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Galaxy scene must be the active loaded scene for this verification.");
            }

            GameObject moon = FindMoon(scene);
            if (moon == null)
            {
                throw new InvalidOperationException(
                    "No active visible Moon was found in Galaxy/Universe.");
            }

            MeshRenderer[] renderers = moon.GetComponentsInChildren<MeshRenderer>(false);
            bool hasFocus = OmniApproachDriver.TryResolveApproachFocus(
                moon, out Omni.Logical.Position3 target, out Omni.Logical.Scalar radius);
            // Domain Reload直後の最初のEditor updateでも、検証開始前に保留再構築を消化します。
            RadialSceneBatchRendererService.ProcessPendingChanges();
            bool brgActive = RadialSceneBatchRendererService.IsActive;
            if (renderers.Length == 0 || !hasFocus ||
                (requireBrgOwnership && !brgActive))
            {
                throw new InvalidOperationException(
                    $"Moon focus or requested render backend is unavailable: " +
                    $"path={GetHierarchyPath(moon.transform)}, renderers={renderers.Length}, " +
                    $"hasFocus={hasFocus}, requireBrg={requireBrgOwnership}, " +
                    $"brgActive={brgActive}.");
            }

            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 restorePosition))
            {
                throw new InvalidOperationException(
                    "Could not read the current logical Scene View camera position.");
            }

            s_Running = true;
            s_RequireBrgOwnership = requireBrgOwnership;
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
            EditorApplication.update -= Watchdog;
            EditorApplication.update += Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForAssemblyReload;
            EditorApplication.quitting -= AbortForEditorQuit;
            EditorApplication.quitting += AbortForEditorQuit;
            s_Completion = completion;
            s_SceneView = sceneView;
            s_MoonRenderers = renderers;
            s_TargetPosition = target;
            s_TargetRadius = radius;
            s_RestoreSelection = Selection.activeGameObject;
            s_RestoreCameraPosition = restorePosition;
            s_RestoreCameraRotation = sceneView.rotation;
            s_RestoreSceneViewSize = sceneView.size;
            if (!Omni.Logical.SceneViewViewportController.ResetFocusFrameCycleForTesting(sceneView))
            {
                ClearState();
                throw new InvalidOperationException(
                    "Could not reset the deterministic Galaxy wheel framing cycle.");
            }
            RadialBatchViewKey initialView = RadialBatchViewKey.FromCamera(sceneView.camera);
            RadialSceneBatchRendererService.TryGetCameraCullingDiagnosticsForView(
                initialView,
                out s_InitialSceneViewCullSequence,
                out int _,
                out int _);
            s_InitialBackendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null)
            {
                ClearState();
                throw new InvalidOperationException("Could not create deterministic Scene View state.");
            }

            s_RestoreComparisonMode = state.ComparisonMode;
            s_RestoreWarpCameraOverride = state.WarpCameraOverride;
            s_RestoreSceneViewMode = state.SceneViewMode;
            s_RestoreStandardDisplayMode = state.StandardDisplayMode;
            s_RestoreRadialDisplayMode = state.RadialDisplayMode;
            s_RestoreConnectionWireEnabled = state.ConnectionWireEnabled;
            s_RestoreNavigatorOverlayVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            Camera settingsSource = Omni.Logical.ActiveCameraResolver.Resolve();
            if (settingsSource == null)
            {
                ClearState();
                throw new InvalidOperationException(
                    "The Galaxy fixture has no scene RadialCamera to supply Scene View settings.");
            }
            state.ComparisonMode = false;
            state.WarpCameraOverride = settingsSource;
            state.SceneViewMode = SceneViewWarpMode.Radial;
            state.StandardDisplayMode = OmniMeshDisplayMode.None;
            state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
            state.ConnectionWireEnabled = false;
            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(sceneView, true);
            // Fは回転を維持するため、直前のユーザー姿勢を残すと別Showの天体がMoonを
            // 完全遮蔽し、実ホイールへ到達する前にIDマスクが0になります。F検証と同じ
            // 共通視線へ正規化し、その姿勢をFが維持する実経路を検証します。
            sceneView.rotation =
                OmniSceneViewVerification.DeterministicTargetFocusRotation;
            OmniInvariantMonitor.NotifyCameraDiscontinuity(
                sceneView, "Galaxy wheel verification setup pose");

            string outputDirectory = Path.GetFullPath(
                Path.Combine("Temp", "GalaxyVerification"));
            s_PreClickPath = Path.Combine(outputDirectory, "galaxy_wheel_preclick.png");
            s_BeforePath = Path.Combine(outputDirectory, "galaxy_wheel_before.png");
            s_AfterPath = Path.Combine(outputDirectory, "galaxy_wheel_after.png");
            s_RestoredPath = Path.Combine(outputDirectory, "galaxy_wheel_restored.png");

            s_Moon = moon;
            // 検証開始時のユーザーのScene View姿勢には依存しません。対象を一時選択し、
            // Radial状態がScene Viewへ同期した後に実KeyDown(F)を送ります。
            Selection.activeGameObject = moon;
            BeginSettle(PendingCapture.KeyboardOwnership);
        }

        private static void OnPreClickCaptured(bool succeeded, string message)
        {
            if (!succeeded)
            {
                Finish(false, message);
                return;
            }

            string failure = null;
            if (!TryMeasureApparentSize(out float apparentSize, out Vector2 centre) ||
                !TryValidateTargetPixels(
                    s_PreClickPath,
                    centre,
                    apparentSize,
                    out s_PreClickTargetPixelRatio,
                    out failure))
            {
                Finish(false, failure ?? "Moon target pixels were not measurable before click.");
                return;
            }

            PerformMoonClickSelection();
        }

        /// <summary>
        /// 表示と同じ論理投影位置へ左クリックを送り、UnityのSelectionまで確定したことを確認します。
        /// Galaxy SceneのBRG所有Moonに対する実操作回帰ゲートです。
        /// </summary>
        private static void PerformMoonClickSelection()
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
            if (state == null || !OmniNavigationProjection.TryProject(
                    s_SceneView,
                    state,
                    s_TargetPosition,
                    out Vector3 _,
                    out Vector2 guiPosition,
                    out float mappedDepth) || mappedDepth <= 0.0f ||
                !IsInsideViewport(guiPosition))
            {
                Finish(false, "Moon could not be projected to a clickable Scene View GUI position.");
                return;
            }

            s_PendingClickPosition = guiPosition;
            s_PendingClickRevisionBefore = OmniInvariantMonitor.SelectionClickAppliedRevision;
            RequestExternalPointerGesture(
                guiPosition,
                OmniExternalInputKind.MouseClick,
                wheelDelta: 0,
                GuardExternalCallback("Moon click", (succeeded, evidence) =>
                {
                    s_PendingMouseDownDelivered = succeeded;
                    s_PendingMouseUpDelivered = succeeded;
                    s_ExternalClickEvidence = evidence;
                    if (!succeeded)
                    {
                        Finish(false, "External Moon click failed: " + evidence);
                        return;
                    }

                    BeginSettle(PendingCapture.ClickVerify);
                }));
        }

        private static void CompleteMoonClickSelection()
        {
            Vector2 guiPosition = s_PendingClickPosition;
            int clickRevisionBefore = s_PendingClickRevisionBefore;
            bool mouseDownUsed = s_PendingMouseDownDelivered;
            bool mouseUpUsed = s_PendingMouseUpDelivered;
            int clickRevisionAfter = OmniInvariantMonitor.SelectionClickAppliedRevision;
            GameObject selected = Selection.activeGameObject;
            GameObject clickedMoon = FindNamedAncestor(selected, "Moon");
            if (clickRevisionAfter <= clickRevisionBefore ||
                !ReferenceEquals(clickedMoon, s_Moon))
            {
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(s_SceneView.camera);
                OmniSelfCenteredRadialGpuPicker.PickResult picker =
                    OmniSelfCenteredRadialGpuPicker.TryPickDetailed(
                        s_SceneView, in context, guiPosition);
                var wideHits = new System.Collections.Generic.List<GameObject>();
                OmniSelfCenteredRadialGpuPicker.PickStatus wideStatus =
                    OmniSelfCenteredRadialGpuPicker.TryPickRect(
                        s_SceneView,
                        in context,
                        new Rect(guiPosition - Vector2.one * 128.0f, Vector2.one * 256.0f),
                        wideHits);
                string wideNames = string.Join(",", wideHits.ConvertAll(
                    candidate => candidate != null
                        ? GetHierarchyPath(candidate.transform)
                        : "<null>"));
                var fullHits = new System.Collections.Generic.List<GameObject>();
                OmniSelfCenteredRadialGpuPicker.PickStatus fullStatus =
                    OmniSelfCenteredRadialGpuPicker.TryPickRect(
                        s_SceneView,
                        in context,
                        new Rect(
                            0.0f, 0.0f,
                            s_SceneView.camera.pixelWidth,
                            s_SceneView.camera.pixelHeight),
                        fullHits);
                string pickerVisualizationPath = Path.Combine(
                    Path.GetDirectoryName(s_PreClickPath) ?? "Temp/GalaxyVerification",
                    "galaxy_gpu_picker_ids.png");
                bool pickerVisualizationSaved =
                    OmniSelfCenteredRadialGpuPicker.SaveLastReadbackVisualization(
                        pickerVisualizationPath);
                string fullNames = string.Join(",", fullHits.ConvertAll(
                    candidate => candidate != null
                        ? GetHierarchyPath(candidate.transform)
                        : "<null>"));
                Finish(
                    false,
                    $"Actual Scene View click did not select Moon: " +
                    $"position={guiPosition}, mouseDownUsed={mouseDownUsed}, " +
                    $"mouseUpUsed={mouseUpUsed}, " +
                    $"clickRevision={clickRevisionBefore}->{clickRevisionAfter}, " +
                    $"selected={selected?.name ?? "<none>"}, " +
                    $"control={(Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic)}, " +
                    $"selectedPath={GetHierarchyPath(selected?.transform)}, " +
                    $"projectedPath={GetHierarchyPath(s_Moon?.transform)}, " +
                    $"pickerStatus={picker.Status}, stage={picker.FailureStage}, " +
                    $"candidates={picker.CandidateCount}, draws={picker.DrawCount}, " +
                    $"decodedId={picker.DecodedId}, hit={picker.Hit?.name ?? "<none>"}, " +
                    $"wideStatus={wideStatus}, wideHits=[{wideNames}], " +
                    $"fullStatus={fullStatus}, fullHits=[{fullNames}], " +
                    $"pickerVisualization={pickerVisualizationSaved}:{pickerVisualizationPath}.");
                return;
            }

            // 実クリックで選ばれた対象を、検証途中の直接Selection代入で差し替えてはいけません。
            // 投影したPair_MoonEarth/Moonと別のMoonが前面なら、fixture配置かPicking深度が不正です。
            s_ActualClickSelectionPath = GetHierarchyPath(clickedMoon.transform);
            StartCapture(s_BeforePath, OnBeforeCaptured);
        }

        private static GameObject FindNamedAncestor(GameObject selected, string expectedName)
        {
            Transform current = selected != null ? selected.transform : null;
            Scene activeScene = SceneManager.GetActiveScene();
            while (current != null)
            {
                if (current.gameObject.scene == activeScene &&
                    string.Equals(current.name, expectedName, StringComparison.Ordinal))
                {
                    return current.gameObject;
                }

                current = current.parent;
            }

            return null;
        }

        private static bool SendMouse(EventType type, Vector2 position)
        {
            if (s_SceneView == null)
            {
                return false;
            }

            return s_SceneView.SendEvent(new Event
            {
                type = type,
                button = 0,
                mousePosition = position,
                delta = Vector2.zero,
                modifiers = EventModifiers.None,
            });
        }

        private static bool SendKey(KeyCode keyCode)
        {
            return s_SceneView != null && s_SceneView.SendEvent(new Event
            {
                type = EventType.KeyDown,
                keyCode = keyCode,
                modifiers = EventModifiers.None,
            });
        }

        /// <summary>実クリック後の選択・輪郭・GUI所有権がホイール往復後も維持されたか検証します。</summary>
        private static bool TryValidateInteractionPostconditions(out string failure)
        {
            failure = null;
            if (!OmniInvariantMonitor.TryGetLastResult(
                    OmniInvariantId.SelectionOutlinePresented,
                    out OmniInvariantResult outline) ||
                !outline.Ok || outline.Skipped)
            {
                failure = "Moon selection outline was not presented after the actual click.";
                return false;
            }

            if (!ReferenceEquals(
                    FindNamedAncestor(Selection.activeGameObject, "Moon"), s_Moon) ||
                GUIUtility.hotControl != 0)
            {
                failure =
                    $"External click ownership was not preserved through wheel input: " +
                    $"selection={Selection.activeGameObject?.name ?? "<none>"}, " +
                    $"hotControl={GUIUtility.hotControl}.";
                return false;
            }

            return true;
        }

        private static GameObject FindMoon(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null)
                {
                    continue;
                }

                Transform universe = null;
                if (string.Equals(root.name, "Universe", StringComparison.Ordinal))
                {
                    universe = root.transform;
                }
                else if (string.Equals(root.name, "Galaxy", StringComparison.Ordinal))
                {
                    universe = root.transform.Find("Universe");
                }

                if (universe == null)
                {
                    continue;
                }

                // GalaxyDirectorはShowごとに島をactive切替します。固定Pathの非表示Moonを
                // 選ぶと、別天体の画素をMoonと誤認して実クリック検証を偽装するため、
                // ユーザーが現在見ているactiveなMoonだけを対象にします。
                string[] paths = { "Lineup/Moon", "Pair_MoonEarth/Moon" };
                for (int path = 0; path < paths.Length; path++)
                {
                    Transform moon = universe.Find(paths[path]);
                    if (moon == null || !moon.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    MeshRenderer[] renderers =
                        moon.GetComponentsInChildren<MeshRenderer>(false);
                    for (int renderer = 0; renderer < renderers.Length; renderer++)
                    {
                        if (renderers[renderer] != null && renderers[renderer].enabled)
                        {
                            return moon.gameObject;
                        }
                    }
                }
            }

            return null;
        }

        private static string GetHierarchyPath(Transform target)
        {
            string path = target != null ? target.name : "null";
            while (target != null && target.parent != null)
            {
                target = target.parent;
                path = target.name + "/" + path;
            }

            return path;
        }

        private static void OnBeforeCaptured(bool succeeded, string message)
        {
            if (!succeeded)
            {
                Finish(false, message);
                return;
            }

            try
            {
                Vector2 beforeCentre = Vector2.zero;
                bool cameraValid =
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        s_SceneView, out s_BeforeCameraPosition) &&
                    TryMeasureApparentSize(out s_BeforeApparentSize, out beforeCentre) &&
                    IsInsideViewport(beforeCentre);
                bool ownershipValid = ValidateOwnership(out string ownershipFailure);
                string pixelFailure = null;
                bool pixelsValid = cameraValid && TryValidateTargetPixels(
                    s_BeforePath,
                    beforeCentre,
                    s_BeforeApparentSize,
                    out s_BeforeTargetPixelRatio,
                    out pixelFailure);
                if (!cameraValid || !ownershipValid || !pixelsValid)
                {
                    Finish(
                        false,
                        ownershipFailure ??
                        pixelFailure ??
                        "Moon was not measurably visible or BRG ownership was invalid before wheel input.");
                    return;
                }

                RequestExternalPointerGesture(
                    beforeCentre,
                    OmniExternalInputKind.MouseWheel,
                    WindowsWheelDeltaPerStep * ApproachSteps,
                    GuardExternalCallback("forward wheel", (wheelSucceeded, evidence) =>
                    {
                        s_ExternalForwardWheelEvidence = evidence;
                        if (!wheelSucceeded)
                        {
                            Finish(false, "External forward wheel failed: " + evidence);
                            return;
                        }

                        BeginSettle(PendingCapture.AfterApproach);
                    }));
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
        }

        private static void OnAfterCaptured(bool succeeded, string message)
        {
            if (!succeeded)
            {
                Finish(false, message);
                return;
            }

            try
            {
                Vector2 afterCentre = Vector2.zero;
                bool cameraValid =
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        s_SceneView, out s_AfterCameraPosition) &&
                    TryMeasureApparentSize(out s_AfterApparentSize, out afterCentre) &&
                    IsInsideViewport(afterCentre);
                bool ownershipValid = ValidateOwnership(out string ownershipFailure);
                string pixelFailure = null;
                bool pixelsValid = cameraValid && TryValidateTargetPixels(
                    s_AfterPath,
                    afterCentre,
                    s_AfterApparentSize,
                    out s_AfterTargetPixelRatio,
                    out pixelFailure);
                if (!cameraValid || !ownershipValid || !pixelsValid)
                {
                    Finish(
                        false,
                        ownershipFailure ??
                        pixelFailure ??
                        "Moon was not measurably visible or BRG ownership was invalid after wheel input.");
                    return;
                }

                if (!TryImageDifferenceRatio(
                        s_BeforePath, s_AfterPath,
                        out double changedRatio, out string imageFailure) ||
                    changedRatio <= MinimumChangedPixelRatio)
                {
                    RadialGlobalRenderSystem.SharedCameraPacket packet =
                        RadialGlobalRenderSystem.LastSharedCameraPacket;
                    Finish(
                        false,
                        imageFailure ??
                        $"GPU image did not change after wheel input. ratio={changedRatio:R}, " +
                        $"logical={s_BeforeCameraPosition}->{s_AfterCameraPosition}, " +
                        $"apparentSize={s_BeforeApparentSize:G6}px->{s_AfterApparentSize:G6}px, " +
                        $"packetEnabled={packet.Enabled}, packetState={packet.State}, " +
                        $"packetOrigin={packet.OriginRelative}, " +
                        $"view={RadialSceneBatchRendererService.LastCameraViewKeyForDiagnostics.Value}, " +
                        $"visible={RadialSceneBatchRendererService.LastCameraVisibleCountForDiagnostics}, " +
                        $"commands={RadialSceneBatchRendererService.LastCameraCommandCountForDiagnostics}");
                    return;
                }

                if (!Omni.Logical.Position3.TryDifference(
                        s_BeforeCameraPosition,
                        s_AfterCameraPosition,
                        out Omni.Logical.Vector3 movement) ||
                    !Omni.Logical.Vector3.TryLength(movement, out Omni.Logical.Scalar movementLength) ||
                    movementLength.IsZero ||
                    s_BeforeApparentSize < MinimumApparentSizePixels ||
                    s_AfterApparentSize <
                        s_BeforeApparentSize * MinimumApparentGrowthRatio)
                {
                    Finish(
                        false,
                        $"Wheel changed logical state but did not enlarge Moon. " +
                        $"before={s_BeforeApparentSize:G6}px after={s_AfterApparentSize:G6}px");
                    return;
                }

                if (!ValidateSceneViewBrgPacket(out string packetFailure))
                {
                    Finish(false, packetFailure);
                    return;
                }

                RequestExternalPointerGesture(
                    afterCentre,
                    OmniExternalInputKind.MouseWheel,
                    -WindowsWheelDeltaPerStep * ApproachSteps,
                    GuardExternalCallback("reverse wheel", (wheelSucceeded, evidence) =>
                    {
                        s_ExternalReverseWheelEvidence = evidence;
                        if (!wheelSucceeded)
                        {
                            Finish(false, "External reverse wheel failed: " + evidence);
                            return;
                        }

                        BeginSettle(PendingCapture.AfterRestore);
                    }));
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
        }

        private static void OnRestoredCaptured(bool succeeded, string message)
        {
            if (!succeeded)
            {
                Finish(false, message);
                return;
            }

            try
            {
                Vector2 backoffCentre = Vector2.zero;
                bool backoffValid =
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        s_SceneView, out Omni.Logical.Position3 backoffPosition) &&
                    Omni.Logical.Position3.TryDifference(
                        s_AfterCameraPosition,
                        backoffPosition,
                        out Omni.Logical.Vector3 backoffMovement) &&
                    Omni.Logical.Vector3.TryLength(
                        backoffMovement, out Omni.Logical.Scalar backoffMovementLength) &&
                    !backoffMovementLength.IsZero &&
                    TryMeasureApparentSize(
                        out s_BackoffApparentSize, out backoffCentre) &&
                    IsInsideViewport(backoffCentre) &&
                    s_BackoffApparentSize <
                        s_AfterApparentSize / MinimumApparentGrowthRatio;
                if (!backoffValid)
                {
                    Finish(
                        false,
                        $"Reverse wheel did not move away from Moon. " +
                        $"after={s_AfterApparentSize:G6}px " +
                        $"backoff={s_BackoffApparentSize:G6}px");
                    return;
                }

                if (!TryValidateTargetPixels(
                        s_RestoredPath,
                        backoffCentre,
                        s_BackoffApparentSize,
                        out s_RestoredTargetPixelRatio,
                        out string targetPixelFailure))
                {
                    Finish(false, targetPixelFailure);
                    return;
                }

                if (!TryImageDifferenceRatio(
                        s_BeforePath, s_AfterPath,
                        out double changedRatio, out string imageFailure))
                {
                    Finish(false, imageFailure);
                    return;
                }

                if (!TryImageDifferenceRatio(
                        s_BeforePath, s_RestoredPath,
                        out double restoredRatio, out imageFailure))
                {
                    Finish(false, imageFailure);
                    return;
                }

                if (!ValidateOwnership(out string ownershipFailure))
                {
                    Finish(false, ownershipFailure);
                    return;
                }

                if (!TryValidateInteractionPostconditions(out string interactionFailure))
                {
                    Finish(false, interactionFailure);
                    return;
                }

                string report =
                    "Galaxy Moon wheel GPU verification: PASS\n" +
                    $"  actualClickSelection={s_ActualClickSelectionPath}\n" +
                    $"  externalClick={s_ExternalClickEvidence}\n" +
                    $"  externalForwardWheel={s_ExternalForwardWheelEvidence}\n" +
                    $"  externalReverseWheel={s_ExternalReverseWheelEvidence}\n" +
                    $"  logical before={s_BeforeCameraPosition}\n" +
                    $"  logical after={s_AfterCameraPosition}\n" +
                    $"  logical backoff={backoffPosition}\n" +
                    $"  apparentSize={s_BeforeApparentSize:G6}px -> " +
                    $"{s_AfterApparentSize:G6}px -> {s_BackoffApparentSize:G6}px\n" +
                    $"  targetPixelRatio={s_PreClickTargetPixelRatio:R} -> " +
                    $"{s_BeforeTargetPixelRatio:R} -> {s_AfterTargetPixelRatio:R} -> " +
                    $"{s_RestoredTargetPixelRatio:R}\n" +
                    $"  changedPixelRatio={changedRatio:R}\n" +
                    $"  backoffPixelRatio={restoredRatio:R}\n" +
                    $"  BRG cameraCulls={RadialSceneBatchRendererService.CameraCullingInvocationCountForDiagnostics}, " +
                    $"visible={RadialSceneBatchRendererService.LastCameraVisibleCountForDiagnostics}, " +
                    $"commands={RadialSceneBatchRendererService.LastCameraCommandCountForDiagnostics}\n" +
                    $"  before={s_BeforePath}\n" +
                    $"  after={s_AfterPath}\n" +
                    $"  restored={s_RestoredPath}";
                Finish(true, report);
            }
            catch (Exception exception)
            {
                Finish(false, exception.ToString());
            }
        }

        private static void BeginSettle(PendingCapture capture)
        {
            s_PendingCapture = capture;
            s_RemainingUpdates = SettleUpdates;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            s_SceneView.Repaint();
        }

        private static void RequestExternalPointerGesture(
            Vector2 position,
            OmniExternalInputKind kind,
            int wheelDelta,
            Action<bool, string> completion)
        {
            OmniExternalInputBridge.Request(
                s_SceneView,
                position,
                OmniExternalInputKind.MouseMove,
                virtualKey: 0,
                wheelDelta: 0,
                GuardExternalCallback("pointer prime", (moveSucceeded, moveEvidence) =>
                {
                    if (!moveSucceeded)
                    {
                        completion(false, "move={" + moveEvidence + "}");
                        return;
                    }

                    int remainingUpdates = 2;
                    void SendGestureAfterHover()
                    {
                        if (remainingUpdates-- > 0)
                        {
                            return;
                        }

                        EditorApplication.update -= s_PointerPrimeUpdate;
                        s_PointerPrimeUpdate = null;
                        OmniExternalInputBridge.Request(
                            s_SceneView,
                            position,
                            kind,
                            virtualKey: 0,
                            wheelDelta,
                            GuardExternalCallback("pointer gesture", (succeeded, evidence) =>
                                completion(
                                    succeeded,
                                    "move={" + moveEvidence + "}, gesture={" + evidence + "}")));
                    }

                    s_PointerPrimeUpdate = SendGestureAfterHover;
                    EditorApplication.update += s_PointerPrimeUpdate;
                    s_SceneView.Repaint();
                }));
        }

        private static Action<bool, string> GuardExternalCallback(
            string operation,
            Action<bool, string> callback)
        {
            return (succeeded, evidence) =>
            {
                if (!s_Running)
                {
                    return;
                }

                try
                {
                    callback(succeeded, evidence);
                }
                catch (Exception exception)
                {
                    Finish(
                        false,
                        $"External input callback '{operation}' failed: {exception}");
                }
            };
        }

        private static void Watchdog()
        {
            if (!s_Running)
            {
                EditorApplication.update -= Watchdog;
                return;
            }
            if (OmniExternalInputBridge.PumpPendingResponse())
            {
                if (s_Running)
                {
                    s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
                }
                return;
            }
            if (EditorApplication.timeSinceStartup < s_Deadline)
            {
                return;
            }

            Finish(
                false,
                $"Galaxy wheel verification timed out in {s_PendingCapture}; " +
                $"externalPending={OmniExternalInputBridge.IsPending}.");
        }

        private static void AbortForAssemblyReload() =>
            Finish(false, "Galaxy wheel verification was interrupted by assembly reload.");

        private static void AbortForEditorQuit() =>
            Finish(false, "Galaxy wheel verification was interrupted by Editor quit.");

        private static void Tick()
        {
            if (!s_Running || s_SceneView == null)
            {
                Finish(false, "Scene View was closed during Galaxy wheel verification.");
                return;
            }

            s_SceneView.Repaint();
            if (s_RemainingUpdates-- > 0)
            {
                return;
            }

            EditorApplication.update -= Tick;
            PendingCapture capture = s_PendingCapture;
            s_PendingCapture = PendingCapture.None;
            if (capture == PendingCapture.KeyboardOwnership)
            {
                // Focus()の反映はEditor update境界をまたぐため、F送信とは別フェーズにします。
                s_SceneView.Focus();
                BeginSettle(PendingCapture.InitialFocus);
            }
            else if (capture == PendingCapture.InitialFocus)
            {
                // Scene Viewをキーボード所有者にして、ユーザーがビューポートを一度クリックした
                // 状態を再現します。テキスト入力や別GUIのControlを横取りする製品経路は使いません。
                s_SceneView.Focus();
                GUIUtility.keyboardControl = 0;
                int focusRevisionBefore = OmniInvariantMonitor.FocusFrameAppliedRevision;
                bool delivered = SendKey(KeyCode.F);
                bool applied = OmniInvariantMonitor.FocusFrameAppliedRevision > focusRevisionBefore;
                if (!applied)
                {
                    string focused = EditorWindow.focusedWindow != null
                        ? EditorWindow.focusedWindow.GetType().Name
                        : "<null>";
                    string invariant = OmniInvariantMonitor.TryGetLastResult(
                            OmniInvariantId.FocusFrameApplied, out OmniInvariantResult focusResult)
                        ? $"ok={focusResult.Ok}, skipped={focusResult.Skipped}, detail={focusResult.Detail}"
                        : "not-recorded";
                    Finish(
                        false,
                        $"Could not establish deterministic Moon framing with KeyDown(F): " +
                        $"sendEventResult={delivered}, " +
                        $"keyboardControl={GUIUtility.keyboardControl}, hotControl={GUIUtility.hotControl}, " +
                        $"editingText={EditorGUIUtility.editingTextField}, focused={focused}, " +
                        $"focusInvariant={invariant}, " +
                        $"event={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}.");
                    return;
                }

                // Selectionを直接設定すると実クリック経路が壊れていても検証が通るため、
                // 準備用の選択と監視記録をここで必ず消します。以降の合否は実クリックだけです。
                Selection.activeGameObject = null;
                OmniInvariantMonitor.Clear();
                BeginSettle(PendingCapture.BeforeClick);
            }
            else if (capture == PendingCapture.AfterApproach)
            {
                StartCapture(s_AfterPath, OnAfterCaptured);
            }
            else if (capture == PendingCapture.BeforeClick)
            {
                StartCapture(s_PreClickPath, OnPreClickCaptured);
            }
            else if (capture == PendingCapture.ClickMouseUp)
            {
                s_PendingMouseUpDelivered =
                    SendMouse(EventType.MouseUp, s_PendingClickPosition);
                BeginSettle(PendingCapture.ClickVerify);
            }
            else if (capture == PendingCapture.ClickVerify)
            {
                CompleteMoonClickSelection();
            }
            else if (capture == PendingCapture.AfterRestore)
            {
                StartCapture(s_RestoredPath, OnRestoredCaptured);
            }
        }

        private static void StartCapture(
            string path,
            Action<bool, string> completion)
        {
            OmniSceneViewCapture.Begin(path, completion);
            s_SceneView.Repaint();
        }

        private static bool ValidateOwnership(out string failure)
        {
            failure = null;
            if (!s_RequireBrgOwnership)
            {
                for (int i = 0; i < s_MoonRenderers.Length; i++)
                {
                    MeshRenderer renderer = s_MoonRenderers[i];
                    if (renderer == null || !renderer.enabled ||
                        !renderer.gameObject.activeInHierarchy ||
                        renderer.forceRenderingOff ||
                        RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer))
                    {
                        failure =
                            $"Moon Legacy Renderer ownership is invalid: " +
                            $"renderer={renderer?.name ?? "null"}, " +
                            $"enabled={renderer?.enabled}, " +
                            $"active={renderer?.gameObject.activeInHierarchy}, " +
                            $"forceRenderingOff={renderer?.forceRenderingOff}, " +
                            $"persistent=" +
                            $"{RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer)}";
                        return false;
                    }
                }

                return true;
            }

            if (!RadialSceneBatchRendererService.IsActive)
            {
                failure = "Scene BRG backend became inactive during wheel verification.";
                return false;
            }

            for (int i = 0; i < s_MoonRenderers.Length; i++)
            {
                MeshRenderer renderer = s_MoonRenderers[i];
                if (renderer == null || !renderer.forceRenderingOff ||
                    !RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                    !RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer))
                {
                    failure =
                        $"Moon source Renderer ownership is invalid: " +
                        $"renderer={renderer?.name ?? "null"}, " +
                        $"forceRenderingOff={renderer?.forceRenderingOff}, " +
                        $"warpExcluded={RadialGlobalRenderSystem.IsWarpExcluded(renderer)}, " +
                        $"persistent={RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer)}";
                    return false;
                }
            }

            return true;
        }

        private static bool ValidateSceneViewBrgPacket(out string failure)
        {
            failure = null;
            if (!s_RequireBrgOwnership)
            {
                return true;
            }

            RadialBatchViewKey expected = RadialBatchViewKey.FromCamera(s_SceneView.camera);
            bool found = RadialSceneBatchRendererService
                .TryGetCameraCullingDiagnosticsForView(
                    expected,
                    out int sceneViewCullSequence,
                    out int visible,
                    out int commands);
            int currentGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            bool advanced = currentGeneration == s_InitialBackendGeneration
                ? sceneViewCullSequence > s_InitialSceneViewCullSequence
                : currentGeneration > s_InitialBackendGeneration &&
                  sceneViewCullSequence > 0;
            if (!found || !advanced ||
                visible <= 0 || commands <= 0)
            {
                failure =
                    $"Scene View BRG packet is invalid: expectedView={expected.Value}, " +
                    $"found={found}, sequence={sceneViewCullSequence}, " +
                    $"initialSequence={s_InitialSceneViewCullSequence}, " +
                    $"generation={s_InitialBackendGeneration}->{currentGeneration}, " +
                    $"lastAnyView=" +
                    $"{RadialSceneBatchRendererService.LastCameraViewKeyForDiagnostics.Value}, " +
                    $"visible={visible}, commands={commands}";
                return false;
            }

            return true;
        }

        private static bool TryMeasureApparentSize(
            out float apparentSize,
            out Vector2 centre)
        {
            apparentSize = 0.0f;
            centre = Vector2.zero;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
            if (state == null || s_TargetRadius.IsZero || s_TargetRadius.IsNegative ||
                !OmniNavigationProjection.TryProject(
                    s_SceneView, state, s_TargetPosition,
                    out Vector3 _, out centre, out float depth) || depth <= 0.0f ||
                !Omni.Logical.Scalar.TryNegate(s_TargetRadius, out Omni.Logical.Scalar negativeRadius))
            {
                return false;
            }

            Omni.Logical.Vector3[] offsets =
            {
                new(s_TargetRadius, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                new(negativeRadius, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                new(Omni.Logical.Scalar.Zero, s_TargetRadius, Omni.Logical.Scalar.Zero),
                new(Omni.Logical.Scalar.Zero, negativeRadius, Omni.Logical.Scalar.Zero),
                new(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, s_TargetRadius),
                new(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, negativeRadius),
            };
            Vector2[] projected = new Vector2[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
            {
                if (!Omni.Logical.Position3.TryAdd(
                        s_TargetPosition, offsets[i], out Omni.Logical.Position3 point) ||
                    !OmniNavigationProjection.TryProject(
                        s_SceneView, state, point,
                        out Vector3 _, out projected[i], out float pointDepth) ||
                    pointDepth <= 0.0f)
                {
                    return false;
                }
            }

            float maxPairDistance = 0.0f;
            for (int i = 0; i < projected.Length; i += 2)
            {
                maxPairDistance = Mathf.Max(
                    maxPairDistance,
                    Vector2.Distance(projected[i], projected[i + 1]));
            }

            apparentSize = maxPairDistance;
            return float.IsFinite(apparentSize) && apparentSize > 0.0f;
        }

        private static bool IsInsideViewport(Vector2 point)
        {
            Camera camera = s_SceneView?.camera;
            return camera != null && float.IsFinite(point.x) && float.IsFinite(point.y) &&
                point.x >= 0.0f && point.x <= camera.pixelWidth &&
                point.y >= 0.0f && point.y <= camera.pixelHeight;
        }

        private static bool TryImageDifferenceRatio(
            string firstPath,
            string secondPath,
            out double ratio,
            out string failure)
        {
            ratio = 0.0;
            failure = null;
            var first = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            var second = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!ImageConversion.LoadImage(first, File.ReadAllBytes(firstPath), false) ||
                    !ImageConversion.LoadImage(second, File.ReadAllBytes(secondPath), false) ||
                    first.width != second.width || first.height != second.height)
                {
                    failure = "GPU capture images could not be loaded with matching sizes.";
                    return false;
                }

                Color32[] firstPixels = first.GetPixels32();
                Color32[] secondPixels = second.GetPixels32();
                int changed = 0;
                for (int i = 0; i < firstPixels.Length; i++)
                {
                    Color32 left = firstPixels[i];
                    Color32 right = secondPixels[i];
                    if (Math.Abs(left.r - right.r) > 2 ||
                        Math.Abs(left.g - right.g) > 2 ||
                        Math.Abs(left.b - right.b) > 2 ||
                        Math.Abs(left.a - right.a) > 2)
                    {
                        changed++;
                    }
                }

                ratio = firstPixels.Length > 0
                    ? changed / (double)firstPixels.Length
                    : 0.0;
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        private static bool TryValidateTargetPixels(
            string path,
            Vector2 guiCentre,
            float apparentSize,
            out double ratio,
            out string failure)
        {
            ratio = 0.0;
            failure = null;
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(s_SceneView.camera);
            var hits = new System.Collections.Generic.List<GameObject>();
            OmniSelfCenteredRadialGpuPicker.PickStatus pickStatus =
                OmniSelfCenteredRadialGpuPicker.TryPickRect(
                    s_SceneView,
                    in context,
                    new Rect(
                        0.0f,
                        0.0f,
                        s_SceneView.camera.pixelWidth,
                        s_SceneView.camera.pixelHeight),
                    hits);
            byte[] targetMask = null;
            int maskWidth = 0;
            int maskHeight = 0;
            if (pickStatus != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !OmniSelfCenteredRadialGpuPicker.TryCopyLastTargetMask(
                    s_Moon,
                    out targetMask,
                    out maskWidth,
                    out maskHeight))
            {
                string hitPaths = string.Join(",", hits.ConvertAll(
                    candidate => GetHierarchyPath(candidate?.transform)));
                string pickerVisualizationPath = Path.Combine(
                    Path.GetDirectoryName(path) ?? string.Empty,
                    "galaxy_gpu_target_mask_ids.png");
                bool pickerVisualizationSaved =
                    OmniSelfCenteredRadialGpuPicker.SaveLastReadbackVisualization(
                        pickerVisualizationPath);
                failure =
                    $"Moon GPU target mask was unavailable: status={pickStatus}, " +
                    $"hits={hits.Count}[{hitPaths}], " +
                    $"target={GetHierarchyPath(s_Moon?.transform)}, " +
                    $"mask={maskWidth}x{maskHeight}, " +
                    $"pickerVisualization={pickerVisualizationSaved}:" +
                    pickerVisualizationPath + ".";
                return false;
            }

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!ImageConversion.LoadImage(image, File.ReadAllBytes(path), false) ||
                    image.width != maskWidth || image.height != maskHeight ||
                    targetMask.Length != image.width * image.height)
                {
                    failure =
                        $"Target GPU capture/mask size mismatch: path={path}, " +
                        $"image={image.width}x{image.height}, mask={maskWidth}x{maskHeight}.";
                    return false;
                }

                bool visible = HasMaskedTargetPixelEvidenceForTests(
                    image.GetPixels32(),
                    targetMask,
                    image.width,
                    image.height,
                    out ratio,
                    out float targetP90,
                    out int targetPixelCount,
                    out int outsidePixelCount);
                if (!visible)
                {
                    failure =
                        $"Moon ID mask did not correspond to visible color pixels: " +
                        $"path={path}, centre={guiCentre}, apparentSize={apparentSize:G6}px, " +
                        $"targetPixels={targetPixelCount}, outsidePixels={outsidePixelCount}, " +
                        $"coverage={ratio:R}, " +
                        $"targetP90Delta={targetP90:G6}, required=" +
                        $"{TargetBackgroundChannelDelta / 255.0f:G6}.";
                }

                return visible;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// GPU ID maskで特定した対象画素が、同じカラーcapture上で背景と区別できるか判定します。
        /// 対象が大きく周囲annulusまで覆う場合にも、幾何学的な円推定へ戻りません。
        /// </summary>
        internal static bool HasMaskedTargetPixelEvidenceForTests(
            Color32[] pixels,
            byte[] targetMask,
            int width,
            int height,
            out double coverage,
            out float targetP90,
            out int targetPixelCount,
            out int outsidePixelCount)
        {
            coverage = 0.0;
            targetP90 = 0.0f;
            targetPixelCount = 0;
            outsidePixelCount = 0;
            if (pixels == null || targetMask == null || width <= 0 || height <= 0 ||
                pixels.Length != width * height || targetMask.Length != pixels.Length)
            {
                return false;
            }

            Vector3 outsideSum = Vector3.zero;
            for (int index = 0; index < pixels.Length; index++)
            {
                if (targetMask[index] != 0) continue;
                Color32 value = pixels[index];
                outsideSum += new Vector3(value.r, value.g, value.b) / 255.0f;
                outsidePixelCount++;
            }
            if (outsidePixelCount < 8)
            {
                return false;
            }

            Vector3 background = outsideSum / outsidePixelCount;
            var targetDeltas = new System.Collections.Generic.List<float>();
            for (int index = 0; index < pixels.Length; index++)
            {
                if (targetMask[index] == 0) continue;
                Color32 value = pixels[index];
                targetDeltas.Add(Mathf.Max(
                    Mathf.Abs(value.r / 255.0f - background.x),
                    Mathf.Abs(value.g / 255.0f - background.y),
                    Mathf.Abs(value.b / 255.0f - background.z)));
            }

            targetDeltas.Sort();
            targetPixelCount = targetDeltas.Count;
            if (targetPixelCount > 0)
            {
                int percentileIndex = Mathf.Clamp(
                    Mathf.CeilToInt(targetPixelCount * 0.90f) - 1,
                    0,
                    targetPixelCount - 1);
                targetP90 = targetDeltas[percentileIndex];
            }
            coverage = targetPixelCount / (double)pixels.Length;
            return targetPixelCount >= 64 &&
                targetP90 >= TargetBackgroundChannelDelta / 255.0f;
        }

        /// <summary>
        /// 投影中心の円内に、周囲背景と異なる十分な画素があるかを判定します。
        /// BRG command数ではなく、対象が占めるべき既知ROIの実GPUカラーを根拠にします。
        /// </summary>
        internal static bool HasTargetPixelEvidenceForTests(
            Color32[] pixels,
            int width,
            int height,
            Vector2 guiCentre,
            float apparentSize,
            out double ratio)
        {
            ratio = 0.0;
            if (pixels == null || width <= 0 || height <= 0 ||
                pixels.Length != width * height || !float.IsFinite(apparentSize) ||
                apparentSize < MinimumApparentSizePixels)
            {
                return false;
            }

            int centreX = Mathf.RoundToInt(guiCentre.x);
            int centreY = height - 1 - Mathf.RoundToInt(guiCentre.y);
            float targetRadius = Mathf.Clamp(apparentSize * 0.4f, 2.0f, 128.0f);
            float annulusInner = Mathf.Clamp(apparentSize * 0.65f, targetRadius + 2.0f, 160.0f);
            float annulusOuter = Mathf.Clamp(apparentSize * 0.9f, annulusInner + 2.0f, 192.0f);
            int extent = Mathf.CeilToInt(annulusOuter);
            long backgroundR = 0;
            long backgroundG = 0;
            long backgroundB = 0;
            int backgroundCount = 0;
            float annulusInnerSquared = annulusInner * annulusInner;
            float annulusOuterSquared = annulusOuter * annulusOuter;
            for (int y = centreY - extent; y <= centreY + extent; y++)
            {
                if (y < 0 || y >= height) continue;
                for (int x = centreX - extent; x <= centreX + extent; x++)
                {
                    if (x < 0 || x >= width) continue;
                    float dx = x - centreX;
                    float dy = y - centreY;
                    float distanceSquared = dx * dx + dy * dy;
                    if (distanceSquared < annulusInnerSquared ||
                        distanceSquared > annulusOuterSquared) continue;
                    Color32 pixel = pixels[y * width + x];
                    backgroundR += pixel.r;
                    backgroundG += pixel.g;
                    backgroundB += pixel.b;
                    backgroundCount++;
                }
            }

            if (backgroundCount < 8)
            {
                return false;
            }

            int averageR = (int)(backgroundR / backgroundCount);
            int averageG = (int)(backgroundG / backgroundCount);
            int averageB = (int)(backgroundB / backgroundCount);
            int targetCount = 0;
            int contrastingCount = 0;
            float targetRadiusSquared = targetRadius * targetRadius;
            int targetExtent = Mathf.CeilToInt(targetRadius);
            for (int y = centreY - targetExtent; y <= centreY + targetExtent; y++)
            {
                if (y < 0 || y >= height) continue;
                for (int x = centreX - targetExtent; x <= centreX + targetExtent; x++)
                {
                    if (x < 0 || x >= width) continue;
                    float dx = x - centreX;
                    float dy = y - centreY;
                    if (dx * dx + dy * dy > targetRadiusSquared) continue;
                    Color32 pixel = pixels[y * width + x];
                    int channelDelta = Math.Max(
                        Math.Abs(pixel.r - averageR),
                        Math.Max(
                            Math.Abs(pixel.g - averageG),
                            Math.Abs(pixel.b - averageB)));
                    if (channelDelta >= TargetBackgroundChannelDelta)
                    {
                        contrastingCount++;
                    }

                    targetCount++;
                }
            }

            ratio = targetCount > 0 ? contrastingCount / (double)targetCount : 0.0;
            return contrastingCount >= 4 && ratio >= MinimumTargetContrastRatio;
        }

        private static void Finish(bool succeeded, string report)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            EditorApplication.update -= Tick;
            EditorApplication.update -= Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForAssemblyReload;
            EditorApplication.quitting -= AbortForEditorQuit;
            if (s_PointerPrimeUpdate != null)
            {
                EditorApplication.update -= s_PointerPrimeUpdate;
                s_PointerPrimeUpdate = null;
            }
            OmniExternalInputBridge.CancelWithoutCallback();
            if (s_SceneView != null)
            {
                Selection.activeGameObject = s_RestoreSelection;
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                if (state != null)
                {
                    state.ComparisonMode = s_RestoreComparisonMode;
                    state.WarpCameraOverride = s_RestoreWarpCameraOverride;
                    state.SceneViewMode = s_RestoreSceneViewMode;
                    state.StandardDisplayMode = s_RestoreStandardDisplayMode;
                    state.RadialDisplayMode = s_RestoreRadialDisplayMode;
                    state.ConnectionWireEnabled = s_RestoreConnectionWireEnabled;
                }
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                    s_SceneView, s_RestoreNavigatorOverlayVisible);
                s_SceneView.size = s_RestoreSceneViewSize;
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    s_SceneView,
                    s_RestoreCameraPosition,
                    s_RestoreCameraRotation);
                OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    s_SceneView, "Galaxy wheel verification restored user pose");
                s_SceneView.Repaint();
            }

            Action<bool, string> completion = s_Completion;
            ClearState();
            completion?.Invoke(succeeded, report);
        }

        private static void ClearState()
        {
            s_Running = false;
            s_Completion = null;
            s_SceneView = null;
            s_RestoreSelection = null;
            s_Moon = null;
            s_MoonRenderers = null;
            s_ActualClickSelectionPath = null;
            s_PreClickTargetPixelRatio = 0.0;
            s_BeforeTargetPixelRatio = 0.0;
            s_AfterTargetPixelRatio = 0.0;
            s_RestoredTargetPixelRatio = 0.0;
            s_PendingCapture = PendingCapture.None;
            s_RemainingUpdates = 0;
            s_PreClickPath = null;
            s_BeforePath = null;
            s_AfterPath = null;
            s_RestoredPath = null;
            s_Deadline = 0.0;
            s_ExternalClickEvidence = null;
            s_ExternalForwardWheelEvidence = null;
            s_ExternalReverseWheelEvidence = null;
            s_InitialBackendGeneration = 0;
            s_RequireBrgOwnership = true;
        }
    }
}
#endif
