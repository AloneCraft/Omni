#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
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
    /// 段階Scene／Galaxyで実Windows RMBドラッグから論理カメラ姿勢とGPU表示までU-08を検証します。
    /// </summary>
    internal static class InteractionStageSpaceLookGpu
    {
        private const int PreCaptureSettleUpdates = 8;
        private const int PostGestureStabilityUpdates = 10;
        private const int PostGestureConfirmationUpdates = 3;
        private const double OverallTimeoutSeconds = 120.0;
        private const float MinimumRotationDegrees = 5.0f;
        private const float MaximumRotationErrorDegrees = 1.0f;
        private const float MaximumAxisDriftDegrees = 1.0f;
        private const float MinimumGpuShiftPixels = 12.0f;
        private const int MinimumTargetPixels = 100;
        private const string DefaultScenarioId = "roll-horizontal";
        private const int ForwardVirtualKey = 0x57;

        private static readonly string[] ScenarioIds =
        {
            "upright-horizontal",
            "upright-vertical",
            "upright-diagonal",
            "top-horizontal",
            "top-vertical",
            "top-diagonal",
            "bottom-horizontal",
            "bottom-vertical",
            "bottom-diagonal",
            "roll-horizontal",
            "roll-vertical",
            "roll-diagonal",
            "roll-horizontal-world",
            "top-horizontal-world",
            "bottom-horizontal-world",
        };

        private static readonly string[] ModeScenarioIds =
        {
            "orthographic-roll-horizontal",
            "orthographic-roll-vertical",
            "orthographic-roll-diagonal",
            "2d-horizontal",
            "2d-vertical",
            "2d-diagonal",
            "locked-horizontal",
            "locked-vertical",
            "locked-diagonal",
        };

        private enum RmbCameraMode
        {
            Perspective,
            Orthographic,
            TwoD,
            RotationLocked,
        }

        internal enum TargetMaskProjection
        {
            Unity,
            Radial,
        }

        private enum Phase
        {
            None,
            SettleProjection,
            SettleBeforeCapture,
            WaitBeforeCapture,
            FocusAway,
            SendRightDrag,
            WaitExternalInput,
            SettleAfterInput,
            ConfirmAfterInput,
            WaitAfterCapture,
            Verify,
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            internal int X;
            internal int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        private readonly struct SpaceLookScenario
        {
            internal SpaceLookScenario(
                string id,
                Quaternion startRotation,
                Vector2 requestedDrag,
                RmbCameraMode cameraMode,
                OmniLookRotationBasis rotationBasis,
                int preDragVirtualKey = 0,
                bool requiresForeignFocusBeforeDrag = false)
            {
                Id = id;
                StartRotation = startRotation;
                RequestedDrag = requestedDrag;
                CameraMode = cameraMode;
                RotationBasis = rotationBasis;
                PreDragVirtualKey = preDragVirtualKey;
                RequiresForeignFocusBeforeDrag = requiresForeignFocusBeforeDrag;
            }

            internal string Id { get; }

            internal Quaternion StartRotation { get; }

            internal Vector2 RequestedDrag { get; }

            internal RmbCameraMode CameraMode { get; }

            internal OmniLookRotationBasis RotationBasis { get; }

            internal int PreDragVirtualKey { get; }

            internal bool RequiresForeignFocusBeforeDrag { get; }

            internal bool UsesNativePan =>
                CameraMode == RmbCameraMode.TwoD ||
                CameraMode == RmbCameraMode.RotationLocked;
        }

        private static Action<bool, string> s_Completion;
        private static SceneView s_SceneView;
        private static OmniViewState s_ViewState;
        private static GameObject s_Target;
        private static bool s_RadialFixture;
        private static Phase s_Phase;
        private static int s_RemainingUpdates;
        private static double s_Deadline;
        private static bool s_Running;
        private static string s_BeforePath;
        private static string s_AfterPath;
        private static Vector2 s_BeforeTargetCentre;
        private static Vector2 s_AfterTargetCentre;
        private static int s_BeforeTargetPixels;
        private static int s_AfterTargetPixels;
        private static bool s_ExternalInputSucceeded;
        private static string s_ExternalInputEvidence;
        private static Omni.Logical.Position3 s_StartEye;
        private static Quaternion s_StartRotation;
        private static Omni.Logical.SceneViewViewportController.ViewportStateSnapshot s_StartSnapshot;
        private static Quaternion s_PostInputRotation;
        private static Omni.Logical.Position3 s_PostInputEye;
        private static Omni.Logical.SceneViewViewportController.ViewportStateSnapshot s_PostInputSnapshot;
        private static bool s_HasPostInputState;
        private static string s_SceneName;
        private static SpaceLookScenario s_Scenario;
        private static string s_SetupTrace;

        private static GameObject s_RestoreSelection;
        private static Omni.Logical.Position3 s_RestoreEye;
        private static bool s_HasRestoreEye;
        private static Quaternion s_RestoreRotation;
        private static float s_RestoreSize;
        private static bool s_RestoreOrthographic;
        private static bool s_RestoreIn2DMode;
        private static bool s_RestoreRotationLocked;
        private static bool s_RestoreNavigatorVisible;
        private static bool s_RestoreComparisonMode;
        private static Camera s_RestoreWarpCameraOverride;
        private static SceneViewWarpMode s_RestoreSceneViewMode;
        private static OmniMeshDisplayMode s_RestoreStandardDisplayMode;
        private static OmniMeshDisplayMode s_RestoreRadialDisplayMode;
        private static bool s_RestoreConnectionWireEnabled;
        private static RadialSceneBatchBackendMode s_RestoreBackendMode;
        private static OmniLookRotationBasis s_RestoreLookRotationBasis;
        private static bool s_RestoreInvertHorizontal;
        private static bool s_RestoreInvertVertical;
        private static NativePoint s_RestoreCursor;
        private static bool s_HasRestoreCursor;
        private static Renderer s_TargetEvidenceRenderer;
        private static Material[] s_RestoreTargetMaterials;
        private static Material s_TargetEvidenceMaterial;

        internal static void Run(Action<bool, string> completion) =>
            Run(DefaultScenarioId, completion);

        internal static string[] GetScenarioIdsForTesting() =>
            (string[])ScenarioIds.Clone();

        internal static string[] GetModeScenarioIdsForTesting() =>
            (string[])ModeScenarioIds.Clone();

        internal static bool TryResolveScenarioForTesting(
            string scenarioId,
            out Quaternion startRotation,
            out Vector2 requestedDrag)
        {
            if (TryResolveScenario(scenarioId, out SpaceLookScenario scenario))
            {
                startRotation = scenario.StartRotation;
                requestedDrag = scenario.RequestedDrag;
                return true;
            }

            startRotation = Quaternion.identity;
            requestedDrag = Vector2.zero;
            return false;
        }

        internal static bool TryResolveLookRotationBasisForTesting(
            string scenarioId,
            out OmniLookRotationBasis rotationBasis)
        {
            if (TryResolveScenario(scenarioId, out SpaceLookScenario scenario))
            {
                rotationBasis = scenario.RotationBasis;
                return true;
            }

            rotationBasis = OmniLookRotationBasis.World;
            return false;
        }

        internal static bool TryResolveModeScenarioForTesting(
            string scenarioId,
            out string cameraMode,
            out Vector2 requestedDrag)
        {
            if (TryResolveScenario(scenarioId, out SpaceLookScenario scenario) &&
                scenario.CameraMode != RmbCameraMode.Perspective)
            {
                cameraMode = scenario.CameraMode.ToString();
                requestedDrag = scenario.RequestedDrag;
                return true;
            }

            cameraMode = string.Empty;
            requestedDrag = Vector2.zero;
            return false;
        }

        /// <summary>RMBドラッグ前に押して離すWindows仮想キーをテストへ公開します。</summary>
        internal static bool TryResolvePreDragVirtualKeyForTesting(
            string scenarioId,
            out int preDragVirtualKey)
        {
            if (TryResolveScenario(scenarioId, out SpaceLookScenario scenario))
            {
                preDragVirtualKey = scenario.PreDragVirtualKey;
                return true;
            }

            preDragVirtualKey = 0;
            return false;
        }

        /// <summary>
        /// 投影方式や陰影に依存しないGPU Instance ID maskを、全モードの対象形状の
        /// 正本として使います。色だけで対象を抽出すると、Litの明暗境界がRMB回転で
        /// 動いただけでも輪郭中心が移動したと誤判定します。また検証用Materialの一時
        /// 差し替えはRenderer/BRG双方のcache無効化を検証そのものへ混入させます。
        /// </summary>
        internal static TargetMaskProjection ResolveTargetMaskProjectionForTesting(
            bool radialFixture,
            bool orthographic)
        {
            return radialFixture && !orthographic
                ? TargetMaskProjection.Radial
                : TargetMaskProjection.Unity;
        }

        /// <summary>
        /// U-08検証はAuthoring Materialを変更しません。対象同定はGPU Instance ID maskへ
        /// 統一し、Material参照cacheの状態を操作結果へ混入させません。
        /// </summary>
        internal static bool RequiresDedicatedTargetColourForTesting(string scenarioId)
        {
            return false;
        }

        internal static void Run(string scenarioId, Action<bool, string> completion)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "Interaction Stage space-look verification is already running.");
            }

            if (!TryResolveScenario(scenarioId, out SpaceLookScenario scenario))
            {
                throw new ArgumentException(
                    $"Unknown U-08 space-look scenario: {scenarioId}",
                    nameof(scenarioId));
            }

            Scene scene = SceneManager.GetActiveScene();
            bool standardFixture =
                scene.IsValid() && scene.isLoaded &&
                string.Equals(scene.name, "S00_StandardPrimitive", StringComparison.Ordinal);
            bool cameraCombinationFixture =
                scene.IsValid() && scene.isLoaded &&
                string.Equals(
                    scene.name,
                    "CameraCombinationVerification",
                    StringComparison.Ordinal);
            bool radialFixture =
                !standardFixture && scene.IsValid() && scene.isLoaded &&
                (InteractionStageFocusGpu.IsSupportedScene(scene) ||
                 cameraCombinationFixture);
            if (!standardFixture && !radialFixture)
            {
                throw new InvalidOperationException(
                    "Open S00, S02, S05, CameraCombinationVerification, a Galaxy " +
                    "bisection Scene, or Galaxy before U-08 RMB verification.");
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            bool simpleStage =
                standardFixture ||
                string.Equals(scene.name, "S02_LogicalFarRadial", StringComparison.Ordinal) ||
                string.Equals(
                    scene.name, "S05_GalaxyRepresentativeBrg", StringComparison.Ordinal);
            // The deterministic 90-degree roll observes Galaxy's Moon from its unlit side.
            // A valid GPU ID mask is not sufficient evidence when the object is effectively
            // black on the black sky, so the space-look presentation check uses the emissive Sun.
            // Moon selection/focus/outline remain covered by their dedicated invariants.
            GameObject target = string.Equals(scene.name, "Galaxy", StringComparison.Ordinal)
                ? GameObject.Find("Universe/Lineup/Sun")
                : cameraCombinationFixture
                    ? ResolveCameraCombinationTarget(scene)
                : simpleStage
                    ? GameObject.Find("Moon")
                    : InteractionStageFocusGpu.ResolveVerificationTarget(scene);
            OmniViewState viewState = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            if (sceneView?.camera == null || viewState == null || target == null)
            {
                throw new InvalidOperationException(
                    "The live Scene View, Omni state, or U-08 target is unavailable.");
            }

            s_Running = true;
            s_SceneName = scene.name;
            s_Scenario = scenario;
            s_Completion = completion;
            OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting =
                scenario.RequiresForeignFocusBeforeDrag;
            s_SceneView = sceneView;
            s_ViewState = viewState;
            s_Target = target;
            s_RadialFixture = radialFixture;
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
            s_ExternalInputSucceeded = false;
            s_ExternalInputEvidence = string.Empty;
            s_BeforeTargetCentre = Vector2.zero;
            s_AfterTargetCentre = Vector2.zero;
            s_BeforeTargetPixels = 0;
            s_AfterTargetPixels = 0;
            s_StartRotation = Quaternion.identity;
            s_StartSnapshot = default;
            s_PostInputRotation = Quaternion.identity;
            s_PostInputEye = Omni.Logical.Position3.Zero;
            s_PostInputSnapshot = default;
            s_HasPostInputState = false;
            s_SetupTrace = string.Empty;
            s_RestoreSelection = Selection.activeGameObject;
            s_HasRestoreEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                sceneView, out s_RestoreEye);
            s_RestoreRotation = sceneView.rotation;
            s_RestoreSize = sceneView.size;
            s_RestoreOrthographic = sceneView.orthographic;
            s_RestoreIn2DMode = sceneView.in2DMode;
            s_RestoreRotationLocked = sceneView.isRotationLocked;
            s_RestoreNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            s_RestoreComparisonMode = viewState.ComparisonMode;
            s_RestoreWarpCameraOverride = viewState.WarpCameraOverride;
            s_RestoreSceneViewMode = viewState.SceneViewMode;
            s_RestoreStandardDisplayMode = viewState.StandardDisplayMode;
            s_RestoreRadialDisplayMode = viewState.RadialDisplayMode;
            s_RestoreConnectionWireEnabled = viewState.ConnectionWireEnabled;
            s_RestoreBackendMode = RadialBatchRendererRegistry.Mode;
            OmniEditorSettings settings = OmniEditorSettings.instance;
            s_RestoreLookRotationBasis = settings.LookRotationBasis;
            s_RestoreInvertHorizontal = settings.LookInvertHorizontal;
            s_RestoreInvertVertical = settings.LookInvertVertical;
            s_HasRestoreCursor = GetCursorPos(out s_RestoreCursor);
            s_TargetEvidenceRenderer = null;
            s_RestoreTargetMaterials = null;
            s_TargetEvidenceMaterial = null;

            string runId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
            string outputDirectory = Path.GetFullPath(Path.Combine(
                "TestResults", "GalaxyFull",
                runId + "-U08-" + s_SceneName + "-" + s_Scenario.Id));
            Directory.CreateDirectory(outputDirectory);
            s_BeforePath = Path.Combine(outputDirectory, "before.png");
            s_AfterPath = Path.Combine(outputDirectory, "after.png");

            try
            {
                AppendSetupTrace("initial");
                if (standardFixture &&
                    RequiresDedicatedTargetColourForTesting(s_Scenario.Id))
                {
                    PrepareStandardTargetEvidence(target);
                }
                Selection.activeGameObject = null;
                settings.LookRotationBasis = s_Scenario.RotationBasis;
                settings.LookInvertHorizontal = false;
                settings.LookInvertVertical = false;
                RadialBatchRendererRegistry.Mode =
                    radialFixture &&
                    !string.Equals(
                        scene.name, "S02_LogicalFarRadial", StringComparison.Ordinal) &&
                    !cameraCombinationFixture
                        ? RadialSceneBatchBackendMode.BatchRendererGroup
                        : RadialSceneBatchBackendMode.Legacy;
                viewState.ComparisonMode = false;
                viewState.WarpCameraOverride = radialFixture
                    ? Omni.Logical.ActiveCameraResolver.Resolve()
                    : null;
                if (radialFixture && viewState.WarpCameraOverride == null)
                {
                    throw new InvalidOperationException(
                        "The radial fixture has no scene RadialCamera to supply Scene View settings.");
                }
                viewState.SceneViewMode = radialFixture
                    ? SceneViewWarpMode.Radial
                    : SceneViewWarpMode.Unity;
                viewState.StandardDisplayMode = radialFixture
                    ? OmniMeshDisplayMode.None
                    : OmniMeshDisplayMode.Shading;
                viewState.RadialDisplayMode = radialFixture
                    ? OmniMeshDisplayMode.Shading
                    : OmniMeshDisplayMode.None;
                viewState.ConnectionWireEnabled = false;
                sceneView.in2DMode = false;
                sceneView.isRotationLocked = false;
                sceneView.orthographic = false;
                sceneView.size = 6.0f;
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(sceneView, true);
                if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out Omni.Logical.Position3 initialEye) ||
                    !Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, initialEye, s_Scenario.StartRotation) ||
                    !Omni.Logical.SceneViewViewportController.ResetFocusFrameCycleForTesting(
                        sceneView))
                {
                    throw new InvalidOperationException(
                        $"Could not establish U-08 camera orientation {s_Scenario.Id}.");
                }
                AppendSetupTrace("oriented");

                switch (s_Scenario.CameraMode)
                {
                    case RmbCameraMode.Orthographic:
                        sceneView.orthographic = true;
                        SettleOrthographicProjection(sceneView, s_Scenario.StartRotation);
                        break;
                    case RmbCameraMode.TwoD:
                        sceneView.orthographic = true;
                        sceneView.in2DMode = true;
                        SettleOrthographicProjection(sceneView, sceneView.rotation);
                        break;
                    case RmbCameraMode.RotationLocked:
                        sceneView.isRotationLocked = true;
                        break;
                }
                AppendSetupTrace("mode-applied");

                sceneView.Focus();
                sceneView.Repaint();
                bool projectionNeedsSettle =
                    s_Scenario.CameraMode == RmbCameraMode.Orthographic ||
                    s_Scenario.CameraMode == RmbCameraMode.TwoD;
                if (projectionNeedsSettle)
                {
                    Begin(Phase.SettleProjection, 2);
                }
                else if (!TryFocusTarget(out string focusError))
                {
                    throw new InvalidOperationException(focusError);
                }
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
                AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
                AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
                EditorApplication.quitting -= AbortForQuit;
                EditorApplication.quitting += AbortForQuit;
            }
            catch (Exception exception)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 setup failed: {exception}");
            }
        }

        private static void Tick()
        {
            if (!s_Running)
            {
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
            if (EditorApplication.timeSinceStartup >= s_Deadline)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 verification timed out in phase " +
                    s_Phase +
                    "; capture=" + OmniSceneViewCapture.DescribeStateForTesting() +
                    "; setup=" + s_SetupTrace +
                    "; current=" + DescribeSceneViewState() + ".");
                return;
            }
            if (s_RemainingUpdates > 0)
            {
                s_RemainingUpdates--;
                s_SceneView?.Repaint();
                return;
            }

            try
            {
                switch (s_Phase)
                {
                    case Phase.SettleProjection:
                        AppendSetupTrace("mode-settled");
                        if (s_SceneView.camera == null ||
                            !s_SceneView.orthographic ||
                            !s_SceneView.camera.orthographic)
                        {
                            Finish(
                                false,
                                $"{s_SceneName}/{s_Scenario.Id} projection did not settle: " +
                                $"setup={s_SetupTrace}; current={DescribeSceneViewState()}.");
                            break;
                        }
                        if (!TryFocusTarget(out string focusError))
                        {
                            Finish(false, focusError);
                        }
                        break;
                    case Phase.SettleBeforeCapture:
                        BeginCapture(before: true);
                        break;
                    case Phase.FocusAway:
                        if (!TryFocusWindowAwayFromSceneView(out string focusAwayDiagnostic))
                        {
                            Finish(
                                false,
                                $"{s_SceneName}/{s_Scenario.Id} could not move focus away " +
                                $"from Scene View before U-08 RMB input: {focusAwayDiagnostic}");
                            break;
                        }
                        AppendSetupTrace(focusAwayDiagnostic);
                        if (OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting)
                        {
                            Debug.Log(
                                $"[InteractionStageSpaceLookGpu][DIAG] {focusAwayDiagnostic}, " +
                                "focusedWindow=" +
                                (EditorWindow.focusedWindow != null
                                    ? EditorWindow.focusedWindow.GetType().Name
                                    : "<none>"));
                        }
                        Begin(Phase.SendRightDrag, 2);
                        break;
                    case Phase.SendRightDrag:
                        RequestRightDrag();
                        break;
                    case Phase.SettleAfterInput:
                        RecordPostInputState();
                        break;
                    case Phase.ConfirmAfterInput:
                        BeginCapture(before: false);
                        break;
                    case Phase.Verify:
                        Verify();
                        break;
                }
            }
            catch (Exception exception)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 verification exception: {exception}");
            }
        }

        private static void BeginCapture(bool before)
        {
            s_Phase = before ? Phase.WaitBeforeCapture : Phase.WaitAfterCapture;
            string path = before ? s_BeforePath : s_AfterPath;
            OmniSceneViewCapture.Begin(
                path,
                (succeeded, message) =>
                {
                    if (!s_Running)
                    {
                        return;
                    }
                    try
                    {
                        string diagnostic = "capture-not-run";
                        if (!succeeded ||
                            !TryMeasureTarget(
                                path, out Vector2 centre, out int pixelCount, out diagnostic))
                        {
                            Finish(
                                false,
                                $"{s_SceneName}/{s_Scenario.Id} " +
                                $"{(before ? "before" : "after")} GPU capture failed: " +
                                $"{message}; {diagnostic}; setup={s_SetupTrace}; " +
                                $"{DescribeSceneViewState()}; " +
                                $"path={path}");
                            return;
                        }

                        if (before)
                        {
                            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                                    s_SceneView, out s_StartEye) ||
                                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                                    s_SceneView, out s_StartSnapshot))
                            {
                                Finish(
                                    false,
                                    $"{s_SceneName}/{s_Scenario.Id} could not read the settled " +
                                    "pre-input logical eye and pivot.");
                                return;
                            }
                            s_StartRotation = s_SceneView.rotation;
                            OmniSpaceLookDriver.ResetDiagnosticsForTesting(s_SceneView);
                            s_BeforeTargetCentre = centre;
                            s_BeforeTargetPixels = pixelCount;
                            if (s_Scenario.RequiresForeignFocusBeforeDrag)
                            {
                                Begin(Phase.FocusAway, 1);
                            }
                            else
                            {
                                Begin(Phase.SendRightDrag, 2);
                            }
                        }
                        else
                        {
                            s_AfterTargetCentre = centre;
                            s_AfterTargetPixels = pixelCount;
                            Begin(Phase.Verify, 1);
                        }
                    }
                    catch (Exception exception)
                    {
                        Finish(
                            false,
                            $"{s_SceneName}/{s_Scenario.Id} GPU capture completion failed: " +
                            exception);
                    }
                });
        }

        private static string DescribeSceneViewState()
        {
            Camera camera = s_SceneView?.camera;
            if (s_SceneView == null || camera == null)
            {
                return "scene-view-state=unavailable";
            }

            return
                $"scene-view-state=mode={s_Scenario.CameraMode}, " +
                $"in2D={s_SceneView.in2DMode}, lock={s_SceneView.isRotationLocked}, " +
                $"ortho={s_SceneView.orthographic}/{camera.orthographic}, " +
                $"navigator={OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView)}, " +
                $"focused={ReferenceEquals(EditorWindow.focusedWindow, s_SceneView)}, " +
                $"size={s_SceneView.size:G9}/{camera.orthographicSize:G9}, " +
                $"distance={s_SceneView.cameraDistance:G9}, pivot={s_SceneView.pivot}, " +
                $"position={camera.transform.position}, rotation={s_SceneView.rotation.eulerAngles}, " +
                $"clip={camera.nearClipPlane:G9}/{camera.farClipPlane:G9}, " +
                $"mask=0x{camera.cullingMask:X8}, pixels={camera.pixelWidth}x{camera.pixelHeight}";
        }

        private static void AppendSetupTrace(string stage)
        {
            if (!string.IsNullOrEmpty(s_SetupTrace))
            {
                s_SetupTrace += " | ";
            }

            s_SetupTrace += $"{stage}[{DescribeSceneViewState()}]";
        }

        private static void SettleOrthographicProjection(
            SceneView sceneView,
            Quaternion rotation)
        {
            // SceneView.orthographic setter直後はSceneView側だけtrue、Camera側はまだfalseの
            // 過渡状態になり、cameraDistanceが3.2e34まで跳ねることがあります。その値を
            // FocusSelectionへ渡すと、検証セットアップ自身が論理Pivotを遠方へ押し出します。
            // LookAtのinstant経路で投影・size・rotationを同時に確定してから実入力を検証します。
            sceneView.LookAt(
                sceneView.pivot,
                rotation,
                6.0f,
                true,
                true);
        }

        /// <summary>
        /// U-08のRefocusシナリオ用に、Scene View以外の実在するEditorWindow（Inspector
        /// 優先）へフォーカスを移します。報告されたバグの前提（別ウィンドウにフォーカスが
        /// ある状態からRMBドラッグを開始する）を実機で再現するためのものです。
        /// </summary>
        private static bool TryFocusWindowAwayFromSceneView(out string diagnostic)
        {
            EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            EditorWindow inspector = null;
            EditorWindow fallback = null;
            for (int index = 0; index < windows.Length; index++)
            {
                EditorWindow candidate = windows[index];
                if (candidate == null ||
                    ReferenceEquals(candidate, s_SceneView) ||
                    candidate is SceneView)
                {
                    continue;
                }

                if (candidate.GetType().Name == "InspectorWindow")
                {
                    inspector = candidate;
                    break;
                }

                if (fallback == null)
                {
                    fallback = candidate;
                }
            }

            EditorWindow decoy = inspector != null ? inspector : fallback;
            if (decoy == null)
            {
                diagnostic = "no-foreign-editor-window-available";
                return false;
            }

            decoy.Focus();
            diagnostic = $"focused-away-to={decoy.GetType().Name}";
            return ReferenceEquals(EditorWindow.focusedWindow, decoy);
        }

        private static bool TryFocusTarget(out string error)
        {
            Selection.activeGameObject = s_Target;
            if (!Omni.Logical.SceneViewViewportController.FocusSelection(s_SceneView) ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    s_SceneView, out s_StartEye))
            {
                error =
                    $"Could not frame the U-08 target for {s_Scenario.Id}; " +
                    $"setup={s_SetupTrace}; current={DescribeSceneViewState()}.";
                return false;
            }

            AppendSetupTrace("focused");
            Selection.activeGameObject = null;
            Begin(Phase.SettleBeforeCapture, PreCaptureSettleUpdates);
            error = string.Empty;
            return true;
        }

        private static void PrepareStandardTargetEvidence(GameObject target)
        {
            Renderer renderer = target != null
                ? target.GetComponentInChildren<Renderer>(true)
                : null;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (renderer == null || shader == null)
            {
                throw new InvalidOperationException(
                    "S00 target renderer or URP Unlit shader is unavailable.");
            }

            Material[] original = renderer.sharedMaterials;
            if (original == null || original.Length == 0)
            {
                throw new InvalidOperationException("S00 target has no material slots.");
            }

            var evidence = new Material(shader)
            {
                name = "Omni U-08 Standard Target Evidence",
                hideFlags = HideFlags.HideAndDontSave,
            };
            Color colour = new(1.0f, 0.0f, 1.0f, 1.0f);
            if (evidence.HasProperty("_BaseColor"))
            {
                evidence.SetColor("_BaseColor", colour);
            }
            if (evidence.HasProperty("_Color"))
            {
                evidence.SetColor("_Color", colour);
            }

            var replacements = new Material[original.Length];
            for (int i = 0; i < replacements.Length; i++)
            {
                replacements[i] = evidence;
            }

            s_TargetEvidenceRenderer = renderer;
            s_RestoreTargetMaterials = original;
            s_TargetEvidenceMaterial = evidence;
            renderer.sharedMaterials = replacements;
            RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(renderer);
        }

        private static void RestoreStandardTargetEvidence()
        {
            Renderer restoredRenderer = s_TargetEvidenceRenderer;
            if (s_TargetEvidenceRenderer != null && s_RestoreTargetMaterials != null)
            {
                s_TargetEvidenceRenderer.sharedMaterials = s_RestoreTargetMaterials;
            }
            if (s_TargetEvidenceMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(s_TargetEvidenceMaterial);
            }

            if (restoredRenderer != null)
            {
                // Material参照の変更はHierarchy通知を発生させないため、明示通知しないと
                // Orthographic/2Dで除外された対象が次のPerspective条件でもキャッシュから
                // 消えたままになります。復元を同じcold-path再収集契約へ接続します。
                RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(restoredRenderer);
            }

            s_TargetEvidenceRenderer = null;
            s_RestoreTargetMaterials = null;
            s_TargetEvidenceMaterial = null;
        }

        private static void RequestRightDrag()
        {
            Camera camera = s_SceneView.camera;
            var start = new Vector2(
                camera.pixelWidth * 0.68f,
                camera.pixelHeight * 0.72f);
            var end = start + s_Scenario.RequestedDrag;
            string startDiagnostic = "not-checked";
            string endDiagnostic = "not-checked";
            if (!OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    s_SceneView, start, out startDiagnostic) ||
                !OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    s_SceneView, end, out endDiagnostic))
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} RMB path is not on the Scene canvas: " +
                    $"start={startDiagnostic}, end={endDiagnostic}.");
                return;
            }

            s_Phase = Phase.WaitExternalInput;
            Action<bool, string> completion = (succeeded, evidence) =>
            {
                if (!s_Running)
                {
                    return;
                }
                s_ExternalInputSucceeded = succeeded;
                s_ExternalInputEvidence = evidence;
                if (!succeeded)
                {
                    Finish(
                        false,
                        $"External {s_SceneName}/{s_Scenario.Id} RMB drag failed: " +
                        evidence);
                    return;
                }
                // Unity標準clutchのMouseUp直後は、Omniのpost-Unity適用と論理Viewportの
                // 再構築が同じEditor更新境界を通過します。その過渡Eyeを安定値として
                // 保存せず、先に収束窓を通してから記録します。
                Begin(Phase.SettleAfterInput, PostGestureStabilityUpdates);
            };

            bool focusSceneViewBeforeSending = !s_Scenario.RequiresForeignFocusBeforeDrag;
            if (s_Scenario.PreDragVirtualKey != 0)
            {
                OmniExternalInputBridge.RequestRightDragAfterKeyPress(
                    s_SceneView,
                    start,
                    end,
                    s_Scenario.PreDragVirtualKey,
                    completion,
                    focusSceneViewBeforeSending);
                return;
            }

            OmniExternalInputBridge.RequestRightDrag(
                s_SceneView,
                start,
                end,
                completion,
                focusSceneViewBeforeSending);
        }

        private static void RecordPostInputState()
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    s_SceneView, out s_PostInputEye) ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView, out s_PostInputSnapshot))
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} could not read the settled " +
                    "post-input logical eye and pivot.");
                return;
            }

            s_PostInputRotation = s_SceneView.rotation;
            s_HasPostInputState = true;
            Begin(Phase.ConfirmAfterInput, PostGestureConfirmationUpdates);
        }

        private static void Verify()
        {
            if (s_Scenario.UsesNativePan)
            {
                VerifyNativePan();
                return;
            }

            VerifySpaceLook();
        }

        private static void VerifySpaceLook()
        {
            bool orthographic = s_Scenario.CameraMode == RmbCameraMode.Orthographic;
            Quaternion actual = s_SceneView.rotation;
            bool hasDriverDiagnostics = OmniSpaceLookDriver.TryGetLastDiagnostics(
                s_SceneView,
                out OmniSpaceLookDriver.SpaceLookDiagnostics driver);
            Quaternion gestureStart = hasDriverDiagnostics
                ? driver.StartRotation
                : s_StartRotation;
            float configuredStartError =
                Quaternion.Angle(s_Scenario.StartRotation, s_StartRotation);
            float driverStartError = Quaternion.Angle(s_StartRotation, gestureStart);
            float rotationDegrees = Quaternion.Angle(gestureStart, actual);
            Quaternion expected = Quaternion.identity;
            bool expectedResolved = hasDriverDiagnostics &&
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    gestureStart,
                    driver.CumulativeDelta,
                    driver.RotationBasis,
                    false,
                    false,
                    out expected);
            Vector3 startUp = gestureStart * Vector3.up;
            Vector3 startRight = gestureStart * Vector3.right;
            Vector3 actualForward = actual * Vector3.forward;
            float horizontalLook = Vector3.Dot(actualForward, startRight);
            float verticalLook = Vector3.Dot(actualForward, startUp);
            float upDrift = Vector3.Angle(actual * Vector3.up, startUp);
            float rightDrift = Vector3.Angle(actual * Vector3.right, startRight);
            float expectedError = expectedResolved
                ? Quaternion.Angle(actual, expected)
                : float.PositiveInfinity;
            float postApplyDrift =
                hasDriverDiagnostics && driver.HasLastAppliedRotation
                    ? Quaternion.Angle(actual, driver.LastAppliedRotation)
                    : float.PositiveInfinity;
            bool eyeAvailable = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out Omni.Logical.Position3 actualEye);
            bool snapshotAvailable =
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView, out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot actualSnapshot);
            Omni.Logical.Position3 expectedEye = hasDriverDiagnostics
                ? driver.StartEye
                : s_StartEye;
            bool requiresEyeTranslation = orthographic ||
                s_Scenario.PreDragVirtualKey != 0;
            bool eyeTransitionValid = eyeAvailable &&
                (requiresEyeTranslation
                    ? !actualEye.Equals(expectedEye)
                    : actualEye.Equals(expectedEye));
            bool rotationOriginMatchesEye = eyeAvailable &&
                hasDriverDiagnostics &&
                (s_Scenario.PreDragVirtualKey == 0 ||
                 actualEye.Equals(driver.RotationOriginEye));
            float recordedRotationDrift = s_HasPostInputState
                ? Quaternion.Angle(actual, s_PostInputRotation)
                : float.PositiveInfinity;
            bool recordedEyeStable = eyeAvailable &&
                s_HasPostInputState &&
                actualEye.Equals(s_PostInputEye);
            bool recordedPivotStable = snapshotAvailable &&
                s_HasPostInputState &&
                actualSnapshot.FocusPivot.Equals(
                    s_PostInputSnapshot.FocusPivot);
            bool orbitPivotStable = !orthographic ||
                (snapshotAvailable &&
                 actualSnapshot.FocusPivot.Equals(
                     s_StartSnapshot.FocusPivot));
            Vector2 gpuShift = s_AfterTargetCentre - s_BeforeTargetCentre;
            string driverDeltaDiagnostic = "driver-diagnostics-unavailable";
            bool driverDeltaValid = hasDriverDiagnostics &&
                TryValidateDriverDelta(
                    driver.CumulativeDelta,
                    s_Scenario.RequestedDrag,
                    out driverDeltaDiagnostic);
            string axisDiagnostic;
            bool axisMotionValid =
                driver.RotationBasis == OmniLookRotationBasis.World
                    ? TryValidateWorldBasisAxisMotion(
                        expectedResolved,
                        driver.RotationBasis == s_Scenario.RotationBasis,
                        driver.StartRotation,
                        actual,
                        s_Scenario.RequestedDrag,
                        out axisDiagnostic)
                    : TryValidateAxisMotion(
                        s_Scenario.RequestedDrag,
                        horizontalLook,
                        verticalLook,
                        upDrift,
                        rightDrift,
                        out axisDiagnostic);
            string gpuDiagnostic;
            bool gpuShiftValid;
            if (orthographic)
            {
                gpuShiftValid = TryValidateOrthographicGpuPresentation(
                    gpuShift,
                    s_BeforeTargetPixels,
                    s_AfterTargetPixels,
                    s_BeforePath,
                    s_AfterPath,
                    out gpuDiagnostic);
            }
            else
            {
                gpuShiftValid = driver.RotationBasis == OmniLookRotationBasis.World
                    ? TryValidateWorldBasisGpuPresentation(
                        gpuShift,
                        s_BeforeTargetPixels,
                        s_AfterTargetPixels,
                        driver.StartRotation,
                        s_Scenario.RequestedDrag,
                        out gpuDiagnostic)
                    : TryValidateGpuShift(
                        gpuShift,
                        s_Scenario.RequestedDrag,
                        out gpuDiagnostic);
            }
            bool modeMaintained = s_SceneView.orthographic == orthographic &&
                !s_SceneView.in2DMode &&
                !s_SceneView.isRotationLocked;

            if (!s_ExternalInputSucceeded ||
                GUIUtility.hotControl != 0 ||
                !eyeAvailable ||
                !snapshotAvailable ||
                !eyeTransitionValid ||
                !rotationOriginMatchesEye ||
                !hasDriverDiagnostics ||
                !driver.Completed ||
                driver.RotationBasis != s_Scenario.RotationBasis ||
                driver.AppliedDragEventCount <= 0 ||
                !driverDeltaValid ||
                rotationDegrees < MinimumRotationDegrees ||
                configuredStartError > MaximumRotationErrorDegrees ||
                driverStartError > MaximumRotationErrorDegrees ||
                !expectedResolved ||
                expectedError > MaximumRotationErrorDegrees ||
                postApplyDrift > MaximumRotationErrorDegrees ||
                recordedRotationDrift > MaximumRotationErrorDegrees ||
                !recordedEyeStable ||
                !recordedPivotStable ||
                !orbitPivotStable ||
                !modeMaintained ||
                !axisMotionValid ||
                !gpuShiftValid)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 disagreement: " +
                    $"rotation={rotationDegrees:G6}deg, " +
                    $"configuredStartError={configuredStartError:G6}deg, " +
                    $"driverStartError={driverStartError:G6}deg, " +
                    $"expectedError={expectedError:G6}deg, " +
                    $"postApplyDrift={postApplyDrift:G6}deg, " +
                    $"recordedDrift={recordedRotationDrift:G6}deg, driver=" +
                    $"{hasDriverDiagnostics}/{driver.Completed}/" +
                    $"{driver.AppliedDragEventCount}/{driver.CumulativeDelta}/" +
                    $"{driver.RotationBasis}/{driver.Diagnostic}, driverDelta={driverDeltaDiagnostic}, " +
                    $"horizontal={horizontalLook:G6}, vertical={verticalLook:G6}, " +
                    $"upDrift={upDrift:G6}, rightDrift={rightDrift:G6}, " +
                    $"axis={axisDiagnostic}, " +
                    $"eye={eyeAvailable}:settled={s_StartEye}, post={s_PostInputEye}, " +
                    $"gesture={expectedEye}->{actualEye}, " +
                    $"eyeTransition={eyeTransitionValid}, " +
                    $"rotationOrigin={driver.RotationOriginEye}/" +
                    $"{rotationOriginMatchesEye}, postStable=" +
                    $"{recordedEyeStable}/{recordedPivotStable}, " +
                    $"orbitPivotStable={orbitPivotStable}, mode={modeMaintained}, " +
                    $"gpu={s_BeforeTargetCentre}->{s_AfterTargetCentre} shift={gpuShift} " +
                    $"({gpuDiagnostic}), " +
                    $"pixels={s_BeforeTargetPixels}/{s_AfterTargetPixels}, " +
                    $"hotControl={GUIUtility.hotControl}, external={s_ExternalInputEvidence}, " +
                    $"flight={OmniFreeFlightDriver.GetInputDiagnosticForTesting()}, " +
                    $"beginSource={driver.BeginSource}, " +
                    $"beginFocusedWindow={driver.BeginFocusedWindowName}, " +
                    $"beginMouseOverIsSceneView={driver.BeginMouseOverIsSceneView}, " +
                    $"beginViewTool={driver.BeginViewTool}, " +
                    $"captures={s_BeforePath}|{s_AfterPath}");
                return;
            }

            Finish(
                true,
                $"{s_SceneName}/{s_Scenario.Id} U-08 RMB GPU verification: PASS, " +
                $"rotation={rotationDegrees:G6}deg, " +
                $"configuredStartError={configuredStartError:G6}deg, " +
                $"driverStartError={driverStartError:G6}deg, " +
                $"expectedError={expectedError:G6}deg, " +
                $"postApplyDrift={postApplyDrift:G6}deg, driver=" +
                $"{driver.AppliedDragEventCount}/{driver.CumulativeDelta}/{driver.RotationBasis}, " +
                $"logicalEye={s_StartEye}->{actualEye}, " +
                $"rotationOrigin={driver.RotationOriginEye}, gpuShift={gpuShift}, " +
                $"stableRepaints={PostGestureStabilityUpdates + PostGestureConfirmationUpdates}, " +
                $"pixels={s_BeforeTargetPixels}/{s_AfterTargetPixels}, " +
                $"beginSource={driver.BeginSource}, " +
                $"beginFocusedWindow={driver.BeginFocusedWindowName}, " +
                $"beginMouseOverIsSceneView={driver.BeginMouseOverIsSceneView}, " +
                $"beginViewTool={driver.BeginViewTool}, " +
                $"external={s_ExternalInputEvidence}, captures={s_BeforePath}|{s_AfterPath}");
        }

        private static void VerifyNativePan()
        {
            Quaternion actualRotation = s_SceneView.rotation;
            bool hasDriverDiagnostics = OmniSpaceLookDriver.TryGetLastDiagnostics(
                s_SceneView,
                out OmniSpaceLookDriver.SpaceLookDiagnostics driver);
            bool eyeAvailable = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out Omni.Logical.Position3 actualEye);
            bool snapshotAvailable =
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView, out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot actualSnapshot);
            float rotationChange = Quaternion.Angle(s_StartRotation, actualRotation);
            float recordedRotationDrift = s_HasPostInputState
                ? Quaternion.Angle(s_PostInputRotation, actualRotation)
                : float.PositiveInfinity;
            bool eyeChanged = eyeAvailable && !actualEye.Equals(s_StartEye);
            bool pivotChanged = snapshotAvailable &&
                !actualSnapshot.FocusPivot.Equals(s_StartSnapshot.FocusPivot);
            bool recordedEyeStable = eyeAvailable &&
                s_HasPostInputState &&
                actualEye.Equals(s_PostInputEye);
            bool recordedPivotStable = snapshotAvailable &&
                s_HasPostInputState &&
                actualSnapshot.FocusPivot.Equals(
                    s_PostInputSnapshot.FocusPivot);
            Vector2 gpuShift = s_AfterTargetCentre - s_BeforeTargetCentre;
            bool gpuShiftValid = TryValidateNativePanGpuShift(
                gpuShift,
                s_Scenario.RequestedDrag,
                out string gpuDiagnostic);
            bool modeMaintained = s_Scenario.CameraMode == RmbCameraMode.TwoD
                ? s_SceneView.in2DMode && s_SceneView.orthographic
                : s_SceneView.isRotationLocked;

            if (!s_ExternalInputSucceeded ||
                GUIUtility.hotControl != 0 ||
                hasDriverDiagnostics ||
                !eyeAvailable ||
                !snapshotAvailable ||
                rotationChange > MaximumRotationErrorDegrees ||
                recordedRotationDrift > MaximumRotationErrorDegrees ||
                !eyeChanged ||
                !pivotChanged ||
                !recordedEyeStable ||
                !recordedPivotStable ||
                !gpuShiftValid ||
                !modeMaintained)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 native-pan disagreement: " +
                    $"rotationChange={rotationChange:G6}deg, " +
                    $"recordedDrift={recordedRotationDrift:G6}deg, " +
                    $"driver={hasDriverDiagnostics}/{driver.Completed}/" +
                    $"{driver.AppliedDragEventCount}/{driver.Diagnostic}, " +
                    $"eye={eyeAvailable}:{s_StartEye}->{s_PostInputEye}->{actualEye}, " +
                    $"eyeChanged={eyeChanged}, pivotChanged={pivotChanged}, " +
                    $"postStable={recordedEyeStable}/{recordedPivotStable}, " +
                    $"mode={modeMaintained}, gpu={s_BeforeTargetCentre}->" +
                    $"{s_AfterTargetCentre} shift={gpuShift} ({gpuDiagnostic}), " +
                    $"pixels={s_BeforeTargetPixels}/{s_AfterTargetPixels}, " +
                    $"hotControl={GUIUtility.hotControl}, external={s_ExternalInputEvidence}, " +
                    $"captures={s_BeforePath}|{s_AfterPath}");
                return;
            }

            Finish(
                true,
                $"{s_SceneName}/{s_Scenario.Id} U-08 native-pan GPU verification: PASS, " +
                $"rotationChange={rotationChange:G6}deg, " +
                $"recordedDrift={recordedRotationDrift:G6}deg, " +
                $"logicalEye={s_StartEye}->{actualEye}, gpuShift={gpuShift}, " +
                $"stableRepaints={PostGestureStabilityUpdates + PostGestureConfirmationUpdates}, " +
                $"pixels={s_BeforeTargetPixels}/{s_AfterTargetPixels}, " +
                $"external={s_ExternalInputEvidence}, captures={s_BeforePath}|{s_AfterPath}");
        }

        private static bool TryValidateDriverDelta(
            Vector2 actual,
            Vector2 requested,
            out string diagnostic)
        {
            const float inactiveAxisTolerance = 1.0f;
            const float minimumActiveDelta = 2.0f;
            const float minimumDirectionDot = 0.94f;
            bool requestX = Mathf.Abs(requested.x) > Mathf.Epsilon;
            bool requestY = Mathf.Abs(requested.y) > Mathf.Epsilon;
            bool xValid = requestX
                ? Mathf.Abs(actual.x) >= minimumActiveDelta && actual.x * requested.x > 0.0f
                : Mathf.Abs(actual.x) <= inactiveAxisTolerance;
            bool yValid = requestY
                ? Mathf.Abs(actual.y) >= minimumActiveDelta && actual.y * requested.y > 0.0f
                : Mathf.Abs(actual.y) <= inactiveAxisTolerance;
            float directionDot = actual.sqrMagnitude > Mathf.Epsilon &&
                requested.sqrMagnitude > Mathf.Epsilon
                    ? Vector2.Dot(actual.normalized, requested.normalized)
                    : -1.0f;
            bool directionValid = directionDot >= minimumDirectionDot;
            diagnostic =
                $"requested={requested}, actual={actual}, directionDot={directionDot:G6}";
            return xValid && yValid && directionValid;
        }

        private static bool TryValidateAxisMotion(
            Vector2 requested,
            float horizontalLook,
            float verticalLook,
            float upDrift,
            float rightDrift,
            out string diagnostic)
        {
            bool horizontalOnly =
                Mathf.Abs(requested.x) > Mathf.Epsilon &&
                Mathf.Abs(requested.y) <= Mathf.Epsilon;
            bool verticalOnly =
                Mathf.Abs(requested.y) > Mathf.Epsilon &&
                Mathf.Abs(requested.x) <= Mathf.Epsilon;
            bool valid = true;
            if (horizontalOnly)
            {
                valid = horizontalLook * Mathf.Sign(requested.x) > 0.0f &&
                    Mathf.Abs(verticalLook) <= 0.03f &&
                    upDrift <= MaximumAxisDriftDegrees;
            }
            else if (verticalOnly)
            {
                valid = -verticalLook * Mathf.Sign(requested.y) > 0.0f &&
                    Mathf.Abs(horizontalLook) <= 0.03f &&
                    rightDrift <= MaximumAxisDriftDegrees;
            }

            diagnostic =
                $"horizontalOnly={horizontalOnly}, verticalOnly={verticalOnly}, valid={valid}";
            return valid;
        }

        private static bool TryValidateWorldBasisAxisMotion(
            bool expectedResolved,
            bool basisMatches,
            Quaternion startRotation,
            Quaternion actualRotation,
            Vector2 requested,
            out string diagnostic)
        {
            Vector3 startForward = startRotation * Vector3.forward;
            Vector3 startRight = startRotation * Vector3.right;
            Vector3 startUp = startRotation * Vector3.up;
            Vector3 actualForward = actualRotation * Vector3.forward;
            Vector3 actualUp = actualRotation * Vector3.up;
            float poleAlignment = Mathf.Abs(Vector3.Dot(startForward.normalized, Vector3.up));
            bool horizontalOnly = Mathf.Abs(requested.x) > Mathf.Epsilon &&
                Mathf.Abs(requested.y) <= Mathf.Epsilon;
            bool poleHorizontal = horizontalOnly && poleAlignment >= 0.999f;
            float forwardMotion = Vector3.Angle(startForward, actualForward);
            float yawDirection = Vector3.Dot(actualForward, startRight) * Mathf.Sign(requested.x);
            float rollDrift = Vector3.Angle(startUp, actualUp);
            bool poleYawValid = !poleHorizontal ||
                (forwardMotion >= MinimumRotationDegrees &&
                 yawDirection > 0.0f &&
                 rollDrift <= MaximumAxisDriftDegrees);
            diagnostic =
                $"worldBasisExpectedResolved={expectedResolved}, basisMatches={basisMatches}, " +
                $"poleHorizontal={poleHorizontal}, forwardMotion={forwardMotion:G6}, " +
                $"yawDirection={yawDirection:G6}, rollDrift={rollDrift:G6}, " +
                $"poleYawValid={poleYawValid}";
            return expectedResolved && basisMatches && poleYawValid;
        }

        private static bool TryValidateGpuShift(
            Vector2 shift,
            Vector2 requested,
            out string diagnostic)
        {
            bool requestX = Mathf.Abs(requested.x) > Mathf.Epsilon;
            bool requestY = Mathf.Abs(requested.y) > Mathf.Epsilon;
            float horizontalEvidence = requestX
                ? -Mathf.Sign(requested.x) * shift.x
                : 0.0f;
            float verticalEvidence = requestY
                ? Mathf.Sign(requested.y) * shift.y
                : 0.0f;
            bool horizontalValid = requestX
                ? horizontalEvidence >= MinimumGpuShiftPixels
                : Mathf.Abs(shift.x) <= Mathf.Max(8.0f, Mathf.Abs(shift.y) * 0.20f);
            bool verticalValid = requestY
                ? verticalEvidence >= MinimumGpuShiftPixels
                : Mathf.Abs(shift.y) <= Mathf.Max(8.0f, Mathf.Abs(shift.x) * 0.20f);
            diagnostic =
                $"horizontalEvidence={horizontalEvidence:G6}, " +
                $"verticalEvidence={verticalEvidence:G6}, " +
                $"horizontalValid={horizontalValid}, verticalValid={verticalValid}";
            return horizontalValid && verticalValid;
        }

        private static bool TryValidateWorldBasisGpuPresentation(
            Vector2 shift,
            int beforeTargetPixels,
            int afterTargetPixels,
            Quaternion startRotation,
            Vector2 requested,
            out string diagnostic)
        {
            bool targetVisible =
                beforeTargetPixels >= MinimumTargetPixels &&
                afterTargetPixels >= MinimumTargetPixels;
            Vector3 startForward = startRotation * Vector3.forward;
            bool poleHorizontal =
                Mathf.Abs(requested.x) > Mathf.Epsilon &&
                Mathf.Abs(requested.y) <= Mathf.Epsilon &&
                Mathf.Abs(Vector3.Dot(startForward.normalized, Vector3.up)) >= 0.999f;
            if (poleHorizontal)
            {
                bool directionValid = TryValidateGpuShift(
                    shift, requested, out string directionDiagnostic);
                diagnostic =
                    $"worldPoleHorizontal=true, targetVisible={targetVisible}, " +
                    directionDiagnostic;
                return targetVisible && directionValid;
            }

            bool presentationChanged = shift.magnitude >= MinimumGpuShiftPixels;
            diagnostic =
                $"worldBasisShift={shift.magnitude:G6}px, targetVisible={targetVisible}, " +
                $"presentationChanged={presentationChanged}";
            return targetVisible && presentationChanged;
        }

        private static bool TryValidateNativePanGpuShift(
            Vector2 shift,
            Vector2 requested,
            out string diagnostic)
        {
            bool requestX = Mathf.Abs(requested.x) > Mathf.Epsilon;
            bool requestY = Mathf.Abs(requested.y) > Mathf.Epsilon;
            float horizontalEvidence = requestX
                ? Mathf.Sign(requested.x) * shift.x
                : 0.0f;
            float verticalEvidence = requestY
                ? -Mathf.Sign(requested.y) * shift.y
                : 0.0f;
            bool horizontalValid = requestX
                ? horizontalEvidence >= MinimumGpuShiftPixels
                : Mathf.Abs(shift.x) <= Mathf.Max(8.0f, Mathf.Abs(shift.y) * 0.20f);
            bool verticalValid = requestY
                ? verticalEvidence >= MinimumGpuShiftPixels
                : Mathf.Abs(shift.y) <= Mathf.Max(8.0f, Mathf.Abs(shift.x) * 0.20f);
            diagnostic =
                $"panHorizontalEvidence={horizontalEvidence:G6}, " +
                $"panVerticalEvidence={verticalEvidence:G6}, " +
                $"horizontalValid={horizontalValid}, verticalValid={verticalValid}";
            return horizontalValid && verticalValid;
        }

        private static bool TryValidateOrthographicGpuPresentation(
            Vector2 centreShift,
            int beforeTargetPixels,
            int afterTargetPixels,
            string beforePath,
            string afterPath,
            out string diagnostic)
        {
            const float maximumCentreShiftPixels = 6.0f;
            const float minimumTargetAreaRatio = 0.80f;
            const int minimumChangedPixels = 1000;
            int largerArea = Mathf.Max(beforeTargetPixels, afterTargetPixels);
            int smallerArea = Mathf.Min(beforeTargetPixels, afterTargetPixels);
            float areaRatio = largerArea > 0 ? smallerArea / (float)largerArea : 0.0f;
            bool imageMeasured = TryMeasureImageDifference(
                beforePath,
                afterPath,
                out int changedPixels,
                out string imageDiagnostic);
            bool centreStable = centreShift.magnitude <= maximumCentreShiftPixels;
            bool areaStable = areaRatio >= minimumTargetAreaRatio;
            bool imageChanged = imageMeasured && changedPixels >= minimumChangedPixels;
            diagnostic =
                $"centreStable={centreStable}/{centreShift.magnitude:G6}px, " +
                $"areaStable={areaStable}/{areaRatio:G6}, " +
                $"imageChanged={imageChanged}/{changedPixels}; {imageDiagnostic}";
            return centreStable && areaStable && imageChanged;
        }

        private static bool TryMeasureImageDifference(
            string beforePath,
            string afterPath,
            out int changedPixels,
            out string diagnostic)
        {
            changedPixels = 0;
            diagnostic = "image-difference-unavailable";
            if (!File.Exists(beforePath) || !File.Exists(afterPath))
            {
                return false;
            }

            var before = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var after = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!before.LoadImage(File.ReadAllBytes(beforePath), false) ||
                    !after.LoadImage(File.ReadAllBytes(afterPath), false) ||
                    before.width != after.width ||
                    before.height != after.height)
                {
                    diagnostic =
                        $"decode-or-size-mismatch={before.width}x{before.height}/" +
                        $"{after.width}x{after.height}";
                    return false;
                }

                Color32[] beforePixels = before.GetPixels32();
                Color32[] afterPixels = after.GetPixels32();
                for (int index = 0; index < beforePixels.Length; index++)
                {
                    Color32 left = beforePixels[index];
                    Color32 right = afterPixels[index];
                    int maximumChannelDelta = Mathf.Max(
                        Mathf.Abs(left.r - right.r),
                        Mathf.Max(
                            Mathf.Abs(left.g - right.g),
                            Mathf.Abs(left.b - right.b)));
                    if (maximumChannelDelta >= 8)
                    {
                        changedPixels++;
                    }
                }

                diagnostic =
                    $"changedPixels={changedPixels}/{beforePixels.Length}, " +
                    $"image={before.width}x{before.height}";
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(before);
                UnityEngine.Object.DestroyImmediate(after);
            }
        }

        private static bool TryResolveScenario(
            string scenarioId,
            out SpaceLookScenario scenario)
        {
            scenario = default;
            string normalized = string.IsNullOrWhiteSpace(scenarioId)
                ? DefaultScenarioId
                : scenarioId.Trim().ToLowerInvariant();
            const string refocusSuffix = "-refocus";
            bool requiresForeignFocusBeforeDrag =
                normalized.EndsWith(refocusSuffix, StringComparison.Ordinal);
            string parseTarget = requiresForeignFocusBeforeDrag
                ? normalized.Substring(0, normalized.Length - refocusSuffix.Length)
                : normalized;
            string[] parts = parseTarget.Split('-');

            RmbCameraMode cameraMode;
            OmniLookRotationBasis rotationBasis = OmniLookRotationBasis.View;
            string postureId;
            string directionId;
            int preDragVirtualKey = 0;
            if (parts.Length == 3 &&
                string.Equals(parts[2], "world", StringComparison.Ordinal))
            {
                cameraMode = RmbCameraMode.Perspective;
                rotationBasis = OmniLookRotationBasis.World;
                postureId = parts[0];
                directionId = parts[1];
            }
            else if (parts.Length == 3 &&
                string.Equals(parts[2], "w", StringComparison.Ordinal))
            {
                cameraMode = RmbCameraMode.Perspective;
                postureId = parts[0];
                directionId = parts[1];
                preDragVirtualKey = ForwardVirtualKey;
            }
            else if (parts.Length == 3 &&
                string.Equals(parts[0], "orthographic", StringComparison.Ordinal) &&
                string.Equals(parts[1], "roll", StringComparison.Ordinal))
            {
                cameraMode = RmbCameraMode.Orthographic;
                postureId = parts[1];
                directionId = parts[2];
            }
            else if (parts.Length == 2 &&
                (string.Equals(parts[0], "2d", StringComparison.Ordinal) ||
                 string.Equals(parts[0], "locked", StringComparison.Ordinal)))
            {
                cameraMode = string.Equals(parts[0], "2d", StringComparison.Ordinal)
                    ? RmbCameraMode.TwoD
                    : RmbCameraMode.RotationLocked;
                postureId = "upright";
                directionId = parts[1];
            }
            else if (parts.Length == 2)
            {
                cameraMode = RmbCameraMode.Perspective;
                postureId = parts[0];
                directionId = parts[1];
            }
            else
            {
                return false;
            }

            if (!TryResolveStartRotation(postureId, out Quaternion startRotation) ||
                !TryResolveRequestedDrag(
                    directionId,
                    cameraMode,
                    out Vector2 requestedDrag))
            {
                return false;
            }

            scenario = new SpaceLookScenario(
                normalized,
                startRotation,
                requestedDrag,
                cameraMode,
                rotationBasis,
                preDragVirtualKey,
                requiresForeignFocusBeforeDrag);
            return true;
        }

        /// <summary>
        /// CameraCombinationVerificationの大量TMPとは独立した、最初の有効CubeをGPU証拠対象にします。
        /// 検証開始時だけ走査し、製品の毎フレーム描画経路には入りません。
        /// </summary>
        private static GameObject ResolveCameraCombinationTarget(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                for (int index = 0; index < renderers.Length; index++)
                {
                    MeshRenderer renderer = renderers[index];
                    if (renderer != null &&
                        renderer.gameObject.activeInHierarchy &&
                        string.Equals(renderer.gameObject.name, "Cube", StringComparison.Ordinal) &&
                        OmniApproachDriver.TryResolveApproachFocus(
                            renderer.gameObject,
                            out Omni.Logical.Position3 _,
                            out Omni.Logical.Scalar _))
                    {
                        return renderer.gameObject;
                    }
                }
            }

            return null;
        }

        private static bool TryResolveStartRotation(
            string postureId,
            out Quaternion startRotation)
        {
            switch (postureId)
            {
                case "upright":
                    startRotation = Quaternion.identity;
                    return true;
                case "top":
                    startRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                    return true;
                case "bottom":
                    startRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                    return true;
                case "roll":
                    startRotation = Quaternion.AngleAxis(90.0f, Vector3.forward);
                    return true;
                default:
                    startRotation = Quaternion.identity;
                    return false;
            }
        }

        private static bool TryResolveRequestedDrag(
            string directionId,
            RmbCameraMode cameraMode,
            out Vector2 requestedDrag)
        {
            // SendInputのrelative mouse moveは、UnityのMouseJumping/FPS clutch中に通常の
            // 画面座標移動より約2倍のEvent.deltaとして届きます。120pxでは縦シナリオの
            // 対象が画面外へ出て軸検証前に失敗するため、実操作として十分な5度以上を保ちつつ
            // 透視投影では対象画素を残す小振幅へ固定します。正投影は対象を中心に保ったまま
            // 回転するため、GPU画像差を十分に観測できる大振幅を使います。製品感度は変更しません。
            bool orthographic = cameraMode == RmbCameraMode.Orthographic;
            switch (directionId)
            {
                case "horizontal":
                    requestedDrag = orthographic
                        ? new Vector2(120.0f, 0.0f)
                        : new Vector2(40.0f, 0.0f);
                    return true;
                case "vertical":
                    requestedDrag = orthographic
                        ? new Vector2(0.0f, 120.0f)
                        : new Vector2(0.0f, 40.0f);
                    return true;
                case "diagonal":
                    requestedDrag = orthographic
                        ? new Vector2(90.0f, 70.0f)
                        : new Vector2(30.0f, 24.0f);
                    return true;
                default:
                    requestedDrag = Vector2.zero;
                    return false;
            }
        }

        private static bool TryMeasureTarget(
            string path,
            out Vector2 centre,
            out int pixelCount,
            out string diagnostic)
        {
            TargetMaskProjection targetMaskProjection =
                ResolveTargetMaskProjectionForTesting(
                s_RadialFixture,
                s_SceneView?.camera != null && s_SceneView.camera.orthographic);

            centre = Vector2.zero;
            pixelCount = 0;
            diagnostic = "radial-target-mask-unavailable";
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(s_SceneView.camera);
            var hits = new List<GameObject>();
            var fullViewport = new Rect(
                0.0f,
                0.0f,
                s_SceneView.camera.pixelWidth,
                s_SceneView.camera.pixelHeight);
            OmniSelfCenteredRadialGpuPicker.PickResult pick =
                targetMaskProjection == TargetMaskProjection.Radial
                    ? OmniSelfCenteredRadialGpuPicker.TryPickRectDetailed(
                        s_SceneView, in context, fullViewport, hits)
                    : OmniSelfCenteredRadialGpuPicker.TryPickUnityRectDetailed(
                        s_SceneView, fullViewport, hits);
            byte[] mask = null;
            int width = 0;
            int height = 0;
            if (pick.Status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !OmniSelfCenteredRadialGpuPicker.TryCopyLastTargetMask(
                    s_Target, out mask, out width, out height) ||
                mask == null ||
                mask.Length != width * height ||
                !File.Exists(path))
            {
                diagnostic =
                    $"projection={targetMaskProjection}, " +
                    $"status={pick.Status}/{pick.FailureStage}, " +
                    $"candidates={pick.CandidateCount}, draws={pick.DrawCount}, " +
                    $"decoded={pick.DecodedId}, hits={hits.Count}, " +
                    $"mask={width}x{height}, target={s_Target?.name}";
                return false;
            }

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!image.LoadImage(File.ReadAllBytes(path), false) ||
                    image.width != width ||
                    image.height != height)
                {
                    diagnostic =
                        $"capture/mask mismatch: image={image.width}x{image.height}, " +
                        $"mask={width}x{height}";
                    return false;
                }

                bool visible = GalaxyWheelGpu.HasMaskedTargetPixelEvidenceForTests(
                    image.GetPixels32(),
                    mask,
                    width,
                    height,
                    out double coverage,
                    out float targetP90,
                    out int targetPixels,
                    out int outsidePixels);
                long sumX = 0;
                long sumY = 0;
                int count = 0;
                for (int index = 0; index < mask.Length; index++)
                {
                    if (mask[index] == 0)
                    {
                        continue;
                    }
                    sumX += index % width;
                    sumY += index / width;
                    count++;
                }

                if (!visible || count < MinimumTargetPixels)
                {
                    diagnostic =
                        $"visible={visible}, maskPixels={count}, targetPixels={targetPixels}, " +
                        $"outsidePixels={outsidePixels}, coverage={coverage:R}, " +
                        $"targetP90={targetP90:G6}";
                    return false;
                }

                centre = new Vector2(sumX / (float)count, sumY / (float)count);
                pixelCount = count;
                diagnostic =
                    $"maskPixels={count}, centre={centre}, coverage={coverage:R}, " +
                    $"targetP90={targetP90:G6}";
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static bool TryMeasureLargestTargetComponent(
            string path,
            out Vector2 centre,
            out int pixelCount,
            out string diagnostic)
        {
            centre = Vector2.zero;
            pixelCount = 0;
            diagnostic = "capture-unread";
            if (!File.Exists(path))
            {
                return false;
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(path), false))
                {
                    diagnostic = "png-decode-failed";
                    return false;
                }

                Color32[] pixels = texture.GetPixels32();
                int width = texture.width;
                int height = texture.height;
                var visited = new bool[pixels.Length];
                var queue = new int[pixels.Length];
                long bestX = 0;
                long bestY = 0;
                int bestCount = 0;
                for (int index = 0; index < pixels.Length; index++)
                {
                    if (visited[index] || !IsTargetPixel(pixels[index]))
                    {
                        continue;
                    }

                    int head = 0;
                    int tail = 0;
                    int count = 0;
                    long sumX = 0;
                    long sumY = 0;
                    visited[index] = true;
                    queue[tail++] = index;
                    while (head < tail)
                    {
                        int current = queue[head++];
                        int x = current % width;
                        int y = current / width;
                        count++;
                        sumX += x;
                        sumY += y;
                        Enqueue(x - 1, y, width, height, pixels, visited, queue, ref tail);
                        Enqueue(x + 1, y, width, height, pixels, visited, queue, ref tail);
                        Enqueue(x, y - 1, width, height, pixels, visited, queue, ref tail);
                        Enqueue(x, y + 1, width, height, pixels, visited, queue, ref tail);
                    }

                    if (count > bestCount)
                    {
                        bestCount = count;
                        bestX = sumX;
                        bestY = sumY;
                    }
                }

                if (bestCount < MinimumTargetPixels)
                {
                    diagnostic =
                        $"largest-magenta-component={bestCount}, image={width}x{height}";
                    return false;
                }

                centre = new Vector2(
                    bestX / (float)bestCount,
                    bestY / (float)bestCount);
                pixelCount = bestCount;
                diagnostic =
                    $"largest-magenta-component={bestCount}, centre={centre}, image={width}x{height}";
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void Enqueue(
            int x,
            int y,
            int width,
            int height,
            Color32[] pixels,
            bool[] visited,
            int[] queue,
            ref int tail)
        {
            if (x < 0 || x >= width || y < 0 || y >= height)
            {
                return;
            }
            int index = y * width + x;
            if (visited[index] || !IsTargetPixel(pixels[index]))
            {
                return;
            }
            visited[index] = true;
            queue[tail++] = index;
        }

        private static bool IsTargetPixel(Color32 pixel) =>
            pixel.r >= 70 && pixel.b >= 60 && pixel.g <= 40;

        private static void Begin(Phase phase, int updates)
        {
            s_Phase = phase;
            s_RemainingUpdates = updates;
            s_SceneView?.Repaint();
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            Action<bool, string> completion = s_Completion;
            s_Completion = null;
            OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting = false;
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            OmniExternalInputBridge.CancelWithoutCallback();
            OmniSceneViewCapture.CancelWithoutCallback();
            try
            {
                if (s_ViewState != null)
                {
                    s_ViewState.ComparisonMode = s_RestoreComparisonMode;
                    s_ViewState.WarpCameraOverride = s_RestoreWarpCameraOverride;
                    s_ViewState.SceneViewMode = s_RestoreSceneViewMode;
                    s_ViewState.StandardDisplayMode = s_RestoreStandardDisplayMode;
                    s_ViewState.RadialDisplayMode = s_RestoreRadialDisplayMode;
                    s_ViewState.ConnectionWireEnabled = s_RestoreConnectionWireEnabled;
                }
                RadialBatchRendererRegistry.Mode = s_RestoreBackendMode;
                OmniEditorSettings settings = OmniEditorSettings.instance;
                settings.LookRotationBasis = s_RestoreLookRotationBasis;
                settings.LookInvertHorizontal = s_RestoreInvertHorizontal;
                settings.LookInvertVertical = s_RestoreInvertVertical;
                RestoreStandardTargetEvidence();
                if (s_SceneView != null)
                {
                    s_SceneView.in2DMode = s_RestoreIn2DMode;
                    s_SceneView.isRotationLocked = s_RestoreRotationLocked;
                    s_SceneView.orthographic = s_RestoreOrthographic;
                    s_SceneView.size = s_RestoreSize;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                        s_SceneView, s_RestoreNavigatorVisible);
                    if (s_HasRestoreEye)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView, s_RestoreEye, s_RestoreRotation);
                    }
                    else
                    {
                        s_SceneView.rotation = s_RestoreRotation;
                    }
                    Omni.Logical.SceneViewViewportController.ResetFocusFrameCycleForTesting(
                        s_SceneView);
                    s_SceneView.Repaint();
                }
                Selection.activeGameObject = s_RestoreSelection;
                if (s_HasRestoreCursor)
                {
                    SetCursorPos(s_RestoreCursor.X, s_RestoreCursor.Y);
                }
            }
            catch (Exception restoreException)
            {
                succeeded = false;
                message += " Restore failed: " + restoreException;
            }
            finally
            {
                RestoreStandardTargetEvidence();
                s_SceneView = null;
                s_ViewState = null;
                s_Target = null;
                s_SceneName = null;
                s_Scenario = default;
                s_HasPostInputState = false;
                s_RadialFixture = false;
                s_Phase = Phase.None;
                completion?.Invoke(succeeded, message);
            }
        }

        private static void AbortForReload() =>
            Finish(
                false,
                $"{s_SceneName}/{s_Scenario.Id} U-08 verification aborted by assembly reload.");

        private static void AbortForQuit() =>
            Finish(
                false,
                $"{s_SceneName}/{s_Scenario.Id} U-08 verification aborted because Unity is quitting.");
    }
}
#endif
