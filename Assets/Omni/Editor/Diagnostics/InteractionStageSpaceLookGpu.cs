#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewLogical;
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
        private const double OverallTimeoutSeconds = 120.0;
        private const float MinimumRotationDegrees = 5.0f;
        private const float MaximumRotationErrorDegrees = 1.0f;
        private const float MaximumAxisDriftDegrees = 1.0f;
        private const float MinimumGpuShiftPixels = 12.0f;
        private const int MinimumTargetPixels = 100;
        private const string DefaultScenarioId = "roll-horizontal";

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
        };

        private enum Phase
        {
            None,
            SettleBeforeCapture,
            WaitBeforeCapture,
            SendRightDrag,
            WaitExternalInput,
            SettleAfterInput,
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
                string id, Quaternion startRotation, Vector2 requestedDrag)
            {
                Id = id;
                StartRotation = startRotation;
                RequestedDrag = requestedDrag;
            }

            internal string Id { get; }

            internal Quaternion StartRotation { get; }

            internal Vector2 RequestedDrag { get; }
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
        private static LogicalPosition3 s_StartEye;
        private static string s_SceneName;
        private static SpaceLookScenario s_Scenario;

        private static GameObject s_RestoreSelection;
        private static LogicalPosition3 s_RestoreEye;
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
        private static bool s_RestoreInvertHorizontal;
        private static bool s_RestoreInvertVertical;
        private static NativePoint s_RestoreCursor;
        private static bool s_HasRestoreCursor;

        internal static void Run(Action<bool, string> completion) =>
            Run(DefaultScenarioId, completion);

        internal static string[] GetScenarioIdsForTesting() =>
            (string[])ScenarioIds.Clone();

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
            bool radialFixture =
                scene.IsValid() && scene.isLoaded &&
                InteractionStageFocusGpu.IsSupportedScene(scene);
            if (!standardFixture && !radialFixture)
            {
                throw new InvalidOperationException(
                    "Open S00, S02, S05, a Galaxy bisection Scene, or Galaxy before U-08 RMB verification.");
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
            s_RestoreSelection = Selection.activeGameObject;
            s_HasRestoreEye = SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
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
            s_RestoreInvertHorizontal = settings.LookInvertHorizontal;
            s_RestoreInvertVertical = settings.LookInvertVertical;
            s_HasRestoreCursor = GetCursorPos(out s_RestoreCursor);

            string runId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
            string outputDirectory = Path.GetFullPath(Path.Combine(
                "TestResults", "GalaxyFull",
                runId + "-U08-" + s_SceneName + "-" + s_Scenario.Id));
            Directory.CreateDirectory(outputDirectory);
            s_BeforePath = Path.Combine(outputDirectory, "before.png");
            s_AfterPath = Path.Combine(outputDirectory, "after.png");

            try
            {
                Selection.activeGameObject = null;
                settings.LookInvertHorizontal = false;
                settings.LookInvertVertical = false;
                RadialBatchRendererRegistry.Mode =
                    radialFixture &&
                    !string.Equals(
                        scene.name, "S02_LogicalFarRadial", StringComparison.Ordinal)
                        ? RadialSceneBatchBackendMode.BatchRendererGroup
                        : RadialSceneBatchBackendMode.Legacy;
                viewState.ComparisonMode = false;
                viewState.WarpCameraOverride = null;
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
                if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out LogicalPosition3 initialEye) ||
                    !SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        sceneView, initialEye, s_Scenario.StartRotation) ||
                    !SceneViewLogicalViewportController.ResetFocusFrameCycleForTesting(
                        sceneView))
                {
                    throw new InvalidOperationException(
                        $"Could not establish U-08 camera orientation {s_Scenario.Id}.");
                }

                Selection.activeGameObject = target;
                if (!SceneViewLogicalViewportController.FocusSelection(sceneView) ||
                    !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out s_StartEye))
                {
                    throw new InvalidOperationException(
                        $"Could not frame the U-08 target for {s_Scenario.Id}.");
                }
                Selection.activeGameObject = null;

                sceneView.Focus();
                sceneView.Repaint();
                Begin(Phase.SettleBeforeCapture, PreCaptureSettleUpdates);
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
            if (EditorApplication.timeSinceStartup >= s_Deadline)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 verification timed out in phase " +
                    s_Phase +
                    "; capture=" + OmniSceneViewCapture.DescribeStateForTesting() + ".");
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
                    case Phase.SettleBeforeCapture:
                        BeginCapture(before: true);
                        break;
                    case Phase.SendRightDrag:
                        RequestRightDrag();
                        break;
                    case Phase.SettleAfterInput:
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
                                $"{message}; {diagnostic}; path={path}");
                            return;
                        }

                        if (before)
                        {
                            if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                    s_SceneView, out s_StartEye))
                            {
                                Finish(
                                    false,
                                    $"{s_SceneName}/{s_Scenario.Id} could not read the " +
                                    "settled pre-input logical eye.");
                                return;
                            }
                            s_BeforeTargetCentre = centre;
                            s_BeforeTargetPixels = pixelCount;
                            Begin(Phase.SendRightDrag, 2);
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
            OmniExternalInputBridge.RequestRightDrag(
                s_SceneView,
                start,
                end,
                (succeeded, evidence) =>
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
                    Begin(Phase.SettleAfterInput, PostGestureStabilityUpdates);
                });
        }

        private static void Verify()
        {
            Quaternion actual = s_SceneView.rotation;
            bool hasDriverDiagnostics = OmniSpaceLookDriver.TryGetLastDiagnostics(
                s_SceneView,
                out OmniSpaceLookDriver.SpaceLookDiagnostics driver);
            Quaternion gestureStart = hasDriverDiagnostics
                ? driver.StartRotation
                : s_Scenario.StartRotation;
            float startRotationError =
                Quaternion.Angle(s_Scenario.StartRotation, gestureStart);
            float rotationDegrees = Quaternion.Angle(gestureStart, actual);
            Quaternion expected = Quaternion.identity;
            bool expectedResolved = hasDriverDiagnostics &&
                OmniNavigationMath.TryResolveSpaceLookRotation(
                gestureStart,
                driver.CumulativeDelta,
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
            bool eyeAvailable = SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                s_SceneView, out LogicalPosition3 actualEye);
            LogicalPosition3 expectedEye = hasDriverDiagnostics
                ? driver.StartEye
                : s_StartEye;
            Vector2 gpuShift = s_AfterTargetCentre - s_BeforeTargetCentre;
            string driverDeltaDiagnostic = "driver-diagnostics-unavailable";
            bool driverDeltaValid = hasDriverDiagnostics &&
                TryValidateDriverDelta(
                    driver.CumulativeDelta,
                    s_Scenario.RequestedDrag,
                    out driverDeltaDiagnostic);
            bool axisMotionValid =
                TryValidateAxisMotion(
                    s_Scenario.RequestedDrag,
                    horizontalLook,
                    verticalLook,
                    upDrift,
                    rightDrift,
                    out string axisDiagnostic);
            bool gpuShiftValid = TryValidateGpuShift(
                gpuShift,
                s_Scenario.RequestedDrag,
                out string gpuDiagnostic);

            if (!s_ExternalInputSucceeded ||
                GUIUtility.hotControl != 0 ||
                !eyeAvailable ||
                !actualEye.Equals(expectedEye) ||
                !hasDriverDiagnostics ||
                !driver.Completed ||
                driver.AppliedDragEventCount <= 0 ||
                !driverDeltaValid ||
                rotationDegrees < MinimumRotationDegrees ||
                startRotationError > MaximumRotationErrorDegrees ||
                !expectedResolved ||
                expectedError > MaximumRotationErrorDegrees ||
                postApplyDrift > MaximumRotationErrorDegrees ||
                !axisMotionValid ||
                !gpuShiftValid)
            {
                Finish(
                    false,
                    $"{s_SceneName}/{s_Scenario.Id} U-08 disagreement: " +
                    $"rotation={rotationDegrees:G6}deg, startError={startRotationError:G6}deg, " +
                    $"expectedError={expectedError:G6}deg, " +
                    $"postApplyDrift={postApplyDrift:G6}deg, driver=" +
                    $"{hasDriverDiagnostics}/{driver.Completed}/" +
                    $"{driver.AppliedDragEventCount}/{driver.CumulativeDelta}/" +
                    $"{driver.Diagnostic}, driverDelta={driverDeltaDiagnostic}, " +
                    $"horizontal={horizontalLook:G6}, vertical={verticalLook:G6}, " +
                    $"upDrift={upDrift:G6}, rightDrift={rightDrift:G6}, " +
                    $"axis={axisDiagnostic}, " +
                    $"eye={eyeAvailable}:settled={s_StartEye}, " +
                    $"gesture={expectedEye}->{actualEye}, " +
                    $"gpu={s_BeforeTargetCentre}->{s_AfterTargetCentre} shift={gpuShift} " +
                    $"({gpuDiagnostic}), " +
                    $"pixels={s_BeforeTargetPixels}/{s_AfterTargetPixels}, " +
                    $"hotControl={GUIUtility.hotControl}, external={s_ExternalInputEvidence}, " +
                    $"captures={s_BeforePath}|{s_AfterPath}");
                return;
            }

            Finish(
                true,
                $"{s_SceneName}/{s_Scenario.Id} U-08 RMB GPU verification: PASS, " +
                $"rotation={rotationDegrees:G6}deg, startError={startRotationError:G6}deg, " +
                $"expectedError={expectedError:G6}deg, " +
                $"postApplyDrift={postApplyDrift:G6}deg, driver=" +
                $"{driver.AppliedDragEventCount}/{driver.CumulativeDelta}, " +
                $"logicalEye={actualEye}, gpuShift={gpuShift}, " +
                $"stableRepaints={PostGestureStabilityUpdates}, " +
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

        private static bool TryResolveScenario(
            string scenarioId,
            out SpaceLookScenario scenario)
        {
            scenario = default;
            string normalized = string.IsNullOrWhiteSpace(scenarioId)
                ? DefaultScenarioId
                : scenarioId.Trim().ToLowerInvariant();
            string[] parts = normalized.Split('-');
            if (parts.Length != 2)
            {
                return false;
            }

            Quaternion startRotation;
            switch (parts[0])
            {
                case "upright":
                    startRotation = Quaternion.identity;
                    break;
                case "top":
                    startRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                    break;
                case "bottom":
                    startRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                    break;
                case "roll":
                    startRotation = Quaternion.AngleAxis(90.0f, Vector3.forward);
                    break;
                default:
                    return false;
            }

            Vector2 requestedDrag;
            switch (parts[1])
            {
                case "horizontal":
                    requestedDrag = new Vector2(120.0f, 0.0f);
                    break;
                case "vertical":
                    requestedDrag = new Vector2(0.0f, 120.0f);
                    break;
                case "diagonal":
                    requestedDrag = new Vector2(90.0f, 70.0f);
                    break;
                default:
                    return false;
            }

            scenario = new SpaceLookScenario(
                normalized,
                startRotation,
                requestedDrag);
            return true;
        }

        private static bool TryMeasureTarget(
            string path,
            out Vector2 centre,
            out int pixelCount,
            out string diagnostic)
        {
            if (!s_RadialFixture)
            {
                return TryMeasureLargestTargetComponent(
                    path, out centre, out pixelCount, out diagnostic);
            }

            centre = Vector2.zero;
            pixelCount = 0;
            diagnostic = "radial-target-mask-unavailable";
            SceneViewLogicalRenderContext context =
                SceneViewLogicalViewportController.GetLastRenderedContext(s_SceneView.camera);
            var hits = new List<GameObject>();
            OmniSelfCenteredRadialGpuPicker.PickStatus status =
                OmniSelfCenteredRadialGpuPicker.TryPickRect(
                    s_SceneView,
                    in context,
                    new Rect(
                        0.0f,
                        0.0f,
                        s_SceneView.camera.pixelWidth,
                        s_SceneView.camera.pixelHeight),
                    hits);
            byte[] mask = null;
            int width = 0;
            int height = 0;
            if (status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !OmniSelfCenteredRadialGpuPicker.TryCopyLastTargetMask(
                    s_Target, out mask, out width, out height) ||
                mask == null ||
                mask.Length != width * height ||
                !File.Exists(path))
            {
                diagnostic =
                    $"status={status}, hits={hits.Count}, mask={width}x{height}, " +
                    $"target={s_Target?.name}";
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
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            OmniExternalInputBridge.CancelWithoutCallback();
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
                settings.LookInvertHorizontal = s_RestoreInvertHorizontal;
                settings.LookInvertVertical = s_RestoreInvertVertical;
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
                        SceneViewLogicalViewportController.TryMoveLogicalCamera(
                            s_SceneView, s_RestoreEye, s_RestoreRotation);
                    }
                    else
                    {
                        s_SceneView.rotation = s_RestoreRotation;
                    }
                    SceneViewLogicalViewportController.ResetFocusFrameCycleForTesting(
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
                s_SceneView = null;
                s_ViewState = null;
                s_Target = null;
                s_SceneName = null;
                s_Scenario = default;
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
