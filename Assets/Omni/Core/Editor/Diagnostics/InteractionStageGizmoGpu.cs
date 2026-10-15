using Omni.Editor.Viewport;
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 段階Sceneと最終受入Galaxyで、見えているRadialギズモへ実Windows LMBドラッグを送り、
    /// Move／Rotate／Scaleの論理姿勢とGPU表示が往復することを検証します。
    /// </summary>
    /// <remarks>
    /// このクラスはEditorの明示的な受入コマンドからだけ実行されます。製品APIで対象姿勢を
    /// 変更して合格させず、操作自体は<see cref="OmniExternalInputBridge.RequestLeftDrag"/>だけを
    /// 使用します。直接代入は開始状態の準備と、合否確定後のfinally相当の復元に限定します。
    /// </remarks>
    internal static class InteractionStageGizmoGpu
    {
        private const int SettleUpdates = 6;
        private const int HoverSettleUpdates = 3;
        private const int PostGestureStabilityUpdates = 10;
        private const int MaximumLayoutAttempts = 16;
        private const float ForcedCameraDistanceCeiling = 25.0f;
        private const float MinimumMovePixels = 4.0f;
        private const float MaximumRestoreCentreErrorPixels = 4.0f;
        private const float MinimumRotationDegrees = 3.0f;
        private const float MinimumScaleAreaChangeRatio = 0.10f;
        private const float MaximumRestoreAreaErrorRatio = 0.08f;
        private const float MaximumUnchangedPoseAngleDegrees = 0.05f;
        private const float DragPixels = 32.0f;
        private const float RotationDragPixels = 96.0f;
        private const int MaximumMoveReverseCorrections = 2;
        private const int MaximumScaleReverseCorrections = 2;
        private const double OverallTimeoutSeconds = 240.0;

        private enum Phase
        {
            None,
            FocusWindow,
            PrepareTool,
            WaitForLayout,
            CheckCandidate,
            MoveForward,
            MoveReverse,
            RotateForward,
            RotateReverse,
            ScaleForward,
            ScaleReverse,
            VerifyForward,
            VerifyReverse,
        }

        private readonly struct PoseSnapshot
        {
            internal PoseSnapshot(Omni.Logical.Transform logical)
            {
                Position = logical.LocalPosition;
                Rotation = logical.LocalRotation;
                Scale = logical.LocalScale;
            }

            internal Omni.Logical.Vector3 Position { get; }
            internal Omni.Logical.Quaternion Rotation { get; }
            internal Omni.Logical.Vector3 Scale { get; }
        }

        private readonly struct DragCandidate
        {
            internal DragCandidate(
                string label,
                Vector2 start,
                Vector2 forwardEnd,
                Vector2 reverseEnd)
            {
                Label = label;
                Start = start;
                ForwardEnd = forwardEnd;
                ReverseEnd = reverseEnd;
            }

            internal string Label { get; }
            internal Vector2 Start { get; }
            internal Vector2 ForwardEnd { get; }
            internal Vector2 ReverseEnd { get; }
        }

        private sealed class TargetEvidence
        {
            internal string Label;
            internal PoseSnapshot Pose;
            internal string ColorPath;
            internal string MaskPath;
            internal int Width;
            internal int Height;
            internal int TargetPixels;
            internal RectInt Bounds;
            internal Vector2 Centroid;
            internal double Coverage;
            internal float TargetP90;
            internal ulong MaskedColorHash;
            internal int BrgPoseResolutionCount;
            internal int BrgPoseNotificationCount;
            internal int BrgUnmatchedPoseNotificationCount;
            internal ulong BrgLastPoseNotificationEntityId;
            internal int BrgTargetResidentIndex;
            internal int BrgTargetDependencyResidentCount;
            internal bool BrgTargetDependencyContainsResident;
            internal bool BrgChangeEventsSubscribed;
            internal int BrgBackendGeneration;
            internal Quaternion NativeLocalRotation;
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

        private static readonly List<DragCandidate> Candidates = new(18);
        private static readonly StringBuilder Report = new(4096);

        private static Action<bool, string> s_Completion;
        private static Scene s_Scene;
        private static SceneView s_SceneView;
        private static GameObject s_Target;
        private static Omni.Logical.Transform s_PoseTarget;
        private static OmniViewState s_ViewState;
        private static bool s_Running;
        private static Phase s_Phase;
        private static int s_RemainingUpdates;
        private static double s_Deadline;
        private static int s_LayoutAttempts;
        private static int s_CandidateIndex;
        private static bool s_ForwardGesture;
        private static char s_ForwardCandidateAxis;
        private static float s_LastMoveSignedDragPixels;
        private static float s_PendingMoveSignedDragPixels;
        private static int s_MoveReverseCorrectionCount;
        private static TargetEvidence s_MoveEvidenceBeforeLastDrag;
        private static char s_AppliedScaleAxis;
        private static float s_LastReverseScaleDragPixels;
        private static float s_LastScaleSignedDragPixels;
        private static float s_PendingScaleSignedDragPixels;
        private static int s_ScaleReverseCorrectionCount;
        private static PoseSnapshot? s_ScalePoseBeforeLastDrag;
        private static Tool s_CurrentTool;
        private static DragCandidate s_ActiveCandidate;
        private static string s_LastInputEvidence;
        private static int s_RawMouseDownCount;
        private static int s_RawMouseDragCount;
        private static int s_RawMouseUpCount;
        private static string s_RunDirectory;
        private static TargetEvidence s_Baseline;
        private static TargetEvidence s_Forward;
        private static TargetEvidence s_Restored;

        private static GameObject s_RestoreSelection;
        private static Tool s_RestoreTool;
        private static PivotMode s_RestorePivotMode;
        private static PivotRotation s_RestorePivotRotation;
        private static bool s_RestoreComparisonMode;
        private static Camera s_RestoreWarpCameraOverride;
        private static SceneViewWarpMode s_RestoreSceneViewMode;
        private static OmniMeshDisplayMode s_RestoreStandardDisplayMode;
        private static OmniMeshDisplayMode s_RestoreRadialDisplayMode;
        private static bool s_RestoreConnectionWireEnabled;
        private static bool s_RestoreGridShowPlaneXZ;
        private static bool s_RestoreGridShowPlaneXY;
        private static bool s_RestoreGridShowPlaneYZ;
        private static bool s_RestoreNavigatorOverlayVisible;
        private static Omni.Logical.Position3 s_RestoreCameraPosition;
        private static bool s_HasRestoreCameraPosition;
        private static Quaternion s_RestoreSceneViewRotation;
        private static float s_RestoreSceneViewSize;
        private static bool s_RestoreOrthographic;
        private static bool s_RestoreIn2DMode;
        private static bool s_RestoreRotationLocked;
        private static float s_RestoreCameraDistanceSafeCeilingOverride;
        private static PoseSnapshot s_RestoreTargetPose;
        private static bool s_RestoreSceneWasDirty;
        private static NativePoint s_RestoreCursorPosition;
        private static bool s_HasRestoreCursorPosition;

        /// <summary>
        /// 現在開いているInteraction StageまたはGalaxyでG-05の実入力検証を開始します。
        /// </summary>
        /// <param name="completion">全証拠の保存後に一度だけ呼ぶ完了通知です。nullは不可です。</param>
        internal static void Run(Action<bool, string> completion)
        {
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }
            if (s_Running)
            {
                throw new InvalidOperationException("Interaction Stage gizmo verification is already running.");
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded ||
                !InteractionStageFocusGpu.IsSupportedScene(scene))
            {
                throw new InvalidOperationException(
                    "Open an Interaction Stage, generated Galaxy bisection Scene, or Galaxy before gizmo verification.");
            }

            RadialSceneBatchBackendMode expectedMode =
                InteractionStageFocusGpu.ResolveExpectedBackendForTesting(scene);
            if (RadialBatchRendererRegistry.Mode != expectedMode)
            {
                throw new InvalidOperationException(
                    $"{scene.name} requires backend={expectedMode}, actual={RadialBatchRendererRegistry.Mode}.");
            }

            SceneView sceneView = SceneView.lastActiveSceneView;
            GameObject target = ResolveGizmoVerificationTarget(scene);
            Omni.Logical.Transform logical = target != null
                ? target.GetComponent<Omni.Logical.Transform>()
                : null;
            OmniViewState state = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            if (sceneView == null || sceneView.camera == null || target == null ||
                logical == null || state == null ||
                !OmniApproachDriver.TryResolveApproachFocus(
                    target, out Omni.Logical.Position3 _, out Omni.Logical.Scalar _))
            {
                throw new InvalidOperationException(
                    "The active Scene View or direct Omni.Logical.Transform target is unavailable.");
            }

            if (expectedMode == RadialSceneBatchBackendMode.BatchRendererGroup)
            {
                RadialSceneBatchRendererService.EnsureInitialized();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                MeshRenderer targetRenderer =
                    target.GetComponentInChildren<MeshRenderer>(true);
                bool registered =
                    RadialSceneBatchRendererService.TryGetResidentDiagnostics(
                        targetRenderer,
                        logical,
                        out int residentIndex,
                        out int dependencyResidentCount,
                        out bool dependencyContainsResident);
                if (!RadialSceneBatchRendererService.IsActive ||
                    targetRenderer == null || !registered || !dependencyContainsResident)
                {
                    throw new InvalidOperationException(
                        "The physical BRG gizmo target is not backed by the active logical resident map: " +
                        $"active={RadialSceneBatchRendererService.IsActive}, " +
                        $"state={RadialSceneBatchRendererService.BackendState}, " +
                        $"targetRenderer={targetRenderer?.name ?? "<null>"}, " +
                        $"resident={residentIndex}, dependencyResidents={dependencyResidentCount}, " +
                        $"containsResident={dependencyContainsResident}, " +
                        $"logicalResidents={RadialSceneBatchRendererService.ResidentCountForDiagnostics}, " +
                        $"dependencyKeys={RadialSceneBatchRendererService.DependencyKeyCountForDiagnostics}, " +
                        $"subscribed={RadialSceneBatchRendererService.ChangeEventsSubscribedForDiagnostics}.");
                }
            }

            s_Running = true;
            s_Completion = completion;
            s_Scene = scene;
            s_SceneView = sceneView;
            s_Target = target;
            s_PoseTarget = logical;
            s_ViewState = state;
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
            s_RunDirectory = Path.GetFullPath(Path.Combine(
                "TestResults",
                "GalaxyFull",
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-G05-" + scene.name));
            Directory.CreateDirectory(s_RunDirectory);
            Report.Clear();
            Report.AppendLine("Interaction Stage physical gizmo GPU verification");
            Report.AppendLine("scene=" + scene.path);
            Report.AppendLine("target=" + HierarchyPath(target.transform));
            Report.AppendLine("backend=" + RadialBatchRendererRegistry.Mode);

            SaveRestoreState();
            EditorApplication.update -= Watchdog;
            EditorApplication.update += Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForAssemblyReload;
            EditorApplication.quitting -= AbortForEditorQuit;
            EditorApplication.quitting += AbortForEditorQuit;
            SceneView.beforeSceneGui -= CaptureRawSceneGuiInput;
            SceneView.beforeSceneGui += CaptureRawSceneGuiInput;

            state.ComparisonMode = false;
            state.WarpCameraOverride = InteractionStageCameraSource.ResolveOrAttach();
            if (state.WarpCameraOverride == null)
            {
                Finish(false,
                    "The fixture has no scene RadialCamera to supply Scene View settings.");
                return;
            }
            state.SceneViewMode = SceneViewWarpMode.Radial;
            state.StandardDisplayMode = OmniMeshDisplayMode.None;
            state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
            state.ConnectionWireEnabled = false;
            state.GridShowPlaneXZ = false;
            state.GridShowPlaneXY = false;
            state.GridShowPlaneYZ = false;
            // Overlay非表示は製品仕様上Unity標準描画へ戻る。診断中は表示したまま
            // 操作ゲートだけを閉じ、Radial描画とOS入力の所有権を両立する。
            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(sceneView, true);
            OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(sceneView);
            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                ForcedCameraDistanceCeiling;
            sceneView.in2DMode = false;
            sceneView.isRotationLocked = false;
            sceneView.orthographic = false;
            sceneView.rotation = OmniSceneViewVerification.DeterministicTargetFocusRotation;
            Tools.pivotMode = PivotMode.Pivot;
            Tools.pivotRotation = PivotRotation.Global;
            Tools.current = Tool.Move;
            Selection.activeGameObject = target;

            if (!Omni.Logical.SceneViewViewportController.ResetFocusFrameCycleForTesting(sceneView) ||
                !Omni.Logical.SceneViewViewportController.FocusSelection(sceneView))
            {
                Finish(false, "Could not establish the deterministic logical focus used by gizmo verification.");
                return;
            }

            Begin(Phase.FocusWindow, SettleUpdates);
        }

        private static void SaveRestoreState()
        {
            s_RestoreSelection = Selection.activeGameObject;
            s_RestoreTool = Tools.current;
            s_RestorePivotMode = Tools.pivotMode;
            s_RestorePivotRotation = Tools.pivotRotation;
            s_RestoreComparisonMode = s_ViewState.ComparisonMode;
            s_RestoreWarpCameraOverride = s_ViewState.WarpCameraOverride;
            s_RestoreSceneViewMode = s_ViewState.SceneViewMode;
            s_RestoreStandardDisplayMode = s_ViewState.StandardDisplayMode;
            s_RestoreRadialDisplayMode = s_ViewState.RadialDisplayMode;
            s_RestoreConnectionWireEnabled = s_ViewState.ConnectionWireEnabled;
            s_RestoreGridShowPlaneXZ = s_ViewState.GridShowPlaneXZ;
            s_RestoreGridShowPlaneXY = s_ViewState.GridShowPlaneXY;
            s_RestoreGridShowPlaneYZ = s_ViewState.GridShowPlaneYZ;
            s_RestoreNavigatorOverlayVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView);
            s_RestoreSceneViewRotation = s_SceneView.rotation;
            s_RestoreSceneViewSize = s_SceneView.size;
            s_RestoreOrthographic = s_SceneView.orthographic;
            s_RestoreIn2DMode = s_SceneView.in2DMode;
            s_RestoreRotationLocked = s_SceneView.isRotationLocked;
            s_RestoreCameraDistanceSafeCeilingOverride =
                Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting;
            s_HasRestoreCameraPosition =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    s_SceneView, out s_RestoreCameraPosition);
            s_RestoreTargetPose = new PoseSnapshot(s_PoseTarget);
            s_RestoreSceneWasDirty = s_Scene.isDirty;
            s_HasRestoreCursorPosition = GetCursorPos(out s_RestoreCursorPosition);
        }

        private static void Tick()
        {
            try
            {
                TickCore();
            }
            catch (Exception exception)
            {
                Finish(false, $"Gizmo phase {s_Phase} threw an exception: {exception}");
            }
        }

        private static void TickCore()
        {
            if (!s_Running || s_SceneView == null || s_SceneView.camera == null ||
                s_Target == null || s_PoseTarget == null)
            {
                Finish(false, "Scene View or gizmo target closed during verification.");
                return;
            }

            s_SceneView.Repaint();
            if (s_RemainingUpdates-- > 0)
            {
                return;
            }

            EditorApplication.update -= Tick;
            switch (s_Phase)
            {
                case Phase.FocusWindow:
                    s_SceneView.Focus();
                    GUIUtility.keyboardControl = 0;
                    if (GUIUtility.hotControl != 0)
                    {
                        Finish(
                            false,
                            "A pre-existing GUI hotControl prevented deterministic gizmo input: " +
                            GUIUtility.hotControl + ".");
                        return;
                    }
                    s_CurrentTool = Tool.Move;
                    Begin(Phase.PrepareTool, SettleUpdates);
                    break;

                case Phase.PrepareTool:
                    PrepareCurrentTool();
                    break;

                case Phase.WaitForLayout:
                    WaitForProductLayout();
                    break;

                case Phase.CheckCandidate:
                    CheckCandidateHover();
                    break;

                case Phase.MoveForward:
                case Phase.MoveReverse:
                case Phase.RotateForward:
                case Phase.RotateReverse:
                case Phase.ScaleForward:
                case Phase.ScaleReverse:
                    StartPhysicalDrag();
                    break;

                case Phase.VerifyForward:
                    StartGpuEvidence(
                        ToolLabel(s_CurrentTool) + "-forward",
                        evidence =>
                        {
                            s_Forward = evidence;
                            if (!ValidateForwardGesture(out string failure))
                            {
                                Finish(false, failure);
                                return;
                            }
                            s_ForwardCandidateAxis = ResolveCandidateAxis(
                                s_ActiveCandidate.Label);
                            StartCandidateProbe(false);
                        });
                    break;

                case Phase.VerifyReverse:
                    int reverseCorrectionCount = s_CurrentTool switch
                    {
                        Tool.Move => s_MoveReverseCorrectionCount,
                        Tool.Scale => s_ScaleReverseCorrectionCount,
                        _ => 0,
                    };
                    string restoredLabel = reverseCorrectionCount > 0
                        ? $"{ToolLabel(s_CurrentTool)}-restored-correction-{reverseCorrectionCount}"
                        : ToolLabel(s_CurrentTool) + "-restored";
                    StartGpuEvidence(
                        restoredLabel,
                        evidence =>
                        {
                            s_Restored = evidence;
                            if (!ValidateReverseGesture(out string failure))
                            {
                                if (s_CurrentTool == Tool.Move)
                                {
                                    if (TryScheduleMoveReverseCorrection(
                                            failure, out string moveCorrectionFailure))
                                    {
                                        return;
                                    }
                                    Finish(false, moveCorrectionFailure);
                                    return;
                                }
                                if (s_CurrentTool == Tool.Scale)
                                {
                                    if (TryScheduleScaleReverseCorrection(
                                            failure, out string scaleCorrectionFailure))
                                    {
                                        return;
                                    }
                                    Finish(false, scaleCorrectionFailure);
                                    return;
                                }
                                Finish(false, failure);
                                return;
                            }
                            AppendToolEvidence();
                            RestoreTargetPose(s_Baseline.Pose);
                            AdvanceToolOrFinish();
                        });
                    break;

                default:
                    Finish(false, "Unexpected gizmo verification phase: " + s_Phase + ".");
                    break;
            }
        }

        private static void PrepareCurrentTool()
        {
            Tools.current = s_CurrentTool;
            Tools.pivotMode = PivotMode.Pivot;
            Tools.pivotRotation = PivotRotation.Global;
            Selection.activeGameObject = s_Target;
            s_Baseline = null;
            s_Forward = null;
            s_Restored = null;
            s_LayoutAttempts = 0;
            s_ForwardCandidateAxis = '\0';
            s_LastMoveSignedDragPixels = 0.0f;
            s_PendingMoveSignedDragPixels = float.NaN;
            s_MoveReverseCorrectionCount = 0;
            s_MoveEvidenceBeforeLastDrag = null;
            s_AppliedScaleAxis = '\0';
            s_LastReverseScaleDragPixels = 0.0f;
            s_LastScaleSignedDragPixels = 0.0f;
            s_PendingScaleSignedDragPixels = float.NaN;
            s_ScaleReverseCorrectionCount = 0;
            s_ScalePoseBeforeLastDrag = null;
            Candidates.Clear();
            Begin(Phase.WaitForLayout, SettleUpdates);
        }

        private static void WaitForProductLayout()
        {
            if (!TryGetValidLayout(out Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot))
            {
                s_LayoutAttempts++;
                if (s_LayoutAttempts >= MaximumLayoutAttempts)
                {
                    string layoutDiagnostic = DescribeLastLayout();
                    Finish(
                        false,
                        $"No valid {s_CurrentTool} product gizmo Layout was published after " +
                        $"{s_LayoutAttempts} attempts. {layoutDiagnostic}");
                    return;
                }
                Begin(Phase.WaitForLayout, 1);
                return;
            }

            StartGpuEvidence(
                ToolLabel(s_CurrentTool) + "-baseline",
                evidence =>
                {
                    s_Baseline = evidence;
                    RequestGizmoPresentationCapture(snapshot);
                });
        }

        private static bool TryGetValidLayout(
            out Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot)
        {
            return Omni.Logical.LinearReferenceMeshRenderer.TryGetLastRadialGizmoLayoutSnapshot(
                       s_SceneView, out snapshot) &&
                   snapshot.GeometryValid &&
                   snapshot.Tool == s_CurrentTool &&
                   snapshot.TargetEntityId == s_Target.GetEntityId() &&
                   IsFinite(snapshot.Pivot);
        }

        private static string DescribeLastLayout()
        {
            if (!Omni.Logical.LinearReferenceMeshRenderer.TryGetLastRadialGizmoLayoutSnapshot(
                    s_SceneView,
                    out Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot))
            {
                return "lastLayout=unavailable";
            }

            EntityId expectedTarget = s_Target != null
                ? s_Target.GetEntityId()
                : EntityId.None;
            return
                $"lastLayout(revision={snapshot.Revision}, tool={snapshot.Tool}, " +
                $"expectedTool={s_CurrentTool}, target={snapshot.TargetEntityId}, " +
                $"expectedTarget={expectedTarget}, geometry={snapshot.GeometryValid}, " +
                $"handleSize={snapshot.HandleSize:G9}, pivot={snapshot.Pivot}, " +
                $"mouse={snapshot.MousePosition}, nearest={snapshot.NearestBefore}/" +
                $"{snapshot.NearestAfter}, self={snapshot.SelfControl}, " +
                $"hot={snapshot.HotControl})";
        }

        private static void RequestGizmoPresentationCapture(
            Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot)
        {
            string path = Path.Combine(
                s_RunDirectory,
                ToolLabel(s_CurrentTool) + "-handles-external.png");
            OmniExternalInputBridge.RequestSceneViewCapture(
                s_SceneView,
                path,
                GuardExternalCallback(
                    "Scene View gizmo capture",
                    (succeeded, evidence) =>
                    {
                        if (!succeeded || !File.Exists(path))
                        {
                            Finish(
                                false,
                                $"External {s_CurrentTool} gizmo capture failed: {evidence}");
                            return;
                        }

                        if (s_CurrentTool == Tool.Move &&
                            !ValidateMoveAxisPresentation(path, snapshot, out string failure))
                        {
                            Finish(false, failure);
                            return;
                        }

                        Report.AppendLine(
                            $"{ToolLabel(s_CurrentTool)} handles={path}; external={evidence}");
                        StartCandidateProbe(true);
                    }));
        }

        private static void StartCandidateProbe(bool forward)
        {
            if (!TryGetValidLayout(out Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot))
            {
                s_LayoutAttempts = 0;
                s_ForwardGesture = forward;
                Begin(Phase.WaitForLayout, 2);
                return;
            }

            s_ForwardGesture = forward;
            Candidates.Clear();
            BuildCandidates(in snapshot, Candidates);
            s_CandidateIndex = 0;
            if (Candidates.Count == 0)
            {
                Finish(false, $"No on-canvas {s_CurrentTool} drag candidates were generated.");
                return;
            }
            RequestNextCandidateMove();
        }

        private static void RequestNextCandidateMove()
        {
            if (s_CandidateIndex >= Candidates.Count)
            {
                Finish(
                    false,
                    $"None of {Candidates.Count} projected {s_CurrentTool} candidates became " +
                    "the product gizmo nearest control.");
                return;
            }

            s_ActiveCandidate = Candidates[s_CandidateIndex++];
            OmniExternalInputBridge.Request(
                s_SceneView,
                s_ActiveCandidate.Start,
                OmniExternalInputKind.MouseMove,
                virtualKey: 0,
                wheelDelta: 0,
                GuardExternalCallback(
                    "gizmo hover " + s_ActiveCandidate.Label,
                    (succeeded, evidence) =>
                    {
                        if (!succeeded)
                        {
                            Finish(false, "External gizmo hover failed: " + evidence);
                            return;
                        }
                        s_LastInputEvidence = evidence;
                        Begin(Phase.CheckCandidate, HoverSettleUpdates);
                    }));
        }

        private static void CheckCandidateHover()
        {
            if (!TryGetValidLayout(out Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot) ||
                Vector2.Distance(snapshot.MousePosition, s_ActiveCandidate.Start) > 5.0f ||
                !snapshot.GizmoBecameNearest)
            {
                RequestNextCandidateMove();
                return;
            }

            Phase gesturePhase = ResolveGesturePhase(s_CurrentTool, s_ForwardGesture);
            Begin(gesturePhase, 1);
        }

        private static Phase ResolveGesturePhase(Tool tool, bool forward)
        {
            return tool switch
            {
                Tool.Move => forward ? Phase.MoveForward : Phase.MoveReverse,
                Tool.Rotate => forward ? Phase.RotateForward : Phase.RotateReverse,
                Tool.Scale => forward ? Phase.ScaleForward : Phase.ScaleReverse,
                _ => throw new InvalidOperationException("Unsupported gizmo tool: " + tool),
            };
        }

        private static void StartPhysicalDrag()
        {
            s_RawMouseDownCount = 0;
            s_RawMouseDragCount = 0;
            s_RawMouseUpCount = 0;
            Vector2 end = s_ForwardGesture
                ? s_ActiveCandidate.ForwardEnd
                : s_ActiveCandidate.ReverseEnd;
            if (!s_ForwardGesture && s_CurrentTool == Tool.Move)
            {
                float signedPixels = float.IsFinite(s_PendingMoveSignedDragPixels)
                    ? s_PendingMoveSignedDragPixels
                    : -DragPixels;
                Vector2 dragDirection = signedPixels >= 0.0f
                    ? (s_ActiveCandidate.ForwardEnd - s_ActiveCandidate.Start).normalized
                    : (s_ActiveCandidate.ReverseEnd - s_ActiveCandidate.Start).normalized;
                end = s_ActiveCandidate.Start + dragDirection * Mathf.Abs(signedPixels);
                if (!IsSafeCanvasPoint(end))
                {
                    Finish(
                        false,
                        $"Move reverse correction left the Scene canvas: " +
                        $"candidate={s_ActiveCandidate.Label}, signedPixels={signedPixels:G9}, " +
                        $"start={s_ActiveCandidate.Start}, end={end}.");
                    return;
                }

                s_MoveEvidenceBeforeLastDrag = s_MoveReverseCorrectionCount == 0
                    ? s_Forward
                    : s_Restored;
                s_LastMoveSignedDragPixels = signedPixels;
                s_PendingMoveSignedDragPixels = float.NaN;
            }
            else if (!s_ForwardGesture && s_CurrentTool == Tool.Scale)
            {
                float signedPixels = s_PendingScaleSignedDragPixels;
                if (!float.IsFinite(signedPixels))
                {
                    if (!TryResolveAppliedScaleRatio(
                            s_Baseline?.Pose,
                            s_Forward?.Pose,
                            out float appliedScaleRatio,
                            out s_AppliedScaleAxis) ||
                        !TryResolveInverseScaleDragPixelsForTesting(
                            DragPixels,
                            appliedScaleRatio,
                            out float reversePixels))
                    {
                        Finish(
                            false,
                            $"Cannot resolve the multiplicative inverse Scale drag: " +
                            $"candidateAxis={s_ForwardCandidateAxis}, " +
                            $"appliedAxis={s_AppliedScaleAxis}, ratio={appliedScaleRatio:G9}.");
                        return;
                    }

                    signedPixels = -reversePixels;
                }

                Vector2 dragDirection = signedPixels >= 0.0f
                    ? (s_ActiveCandidate.ForwardEnd - s_ActiveCandidate.Start).normalized
                    : (s_ActiveCandidate.ReverseEnd - s_ActiveCandidate.Start).normalized;
                end = s_ActiveCandidate.Start + dragDirection * Mathf.Abs(signedPixels);
                if (!IsSafeCanvasPoint(end))
                {
                    Finish(
                        false,
                        $"Scale reverse correction left the Scene canvas: " +
                        $"candidate={s_ActiveCandidate.Label}, signedPixels={signedPixels:G9}, " +
                        $"start={s_ActiveCandidate.Start}, end={end}.");
                    return;
                }

                s_ScalePoseBeforeLastDrag = new PoseSnapshot(s_PoseTarget);
                s_LastScaleSignedDragPixels = signedPixels;
                s_LastReverseScaleDragPixels = Mathf.Abs(signedPixels);
                s_PendingScaleSignedDragPixels = float.NaN;
            }
            OmniExternalInputBridge.RequestLeftDrag(
                s_SceneView,
                s_ActiveCandidate.Start,
                end,
                GuardExternalCallback(
                    s_Phase.ToString(),
                    (succeeded, evidence) =>
                    {
                        if (!succeeded)
                        {
                            Finish(false, $"External {s_Phase} failed: {evidence}");
                            return;
                        }
                        s_LastInputEvidence = evidence;
                        Begin(
                            s_ForwardGesture ? Phase.VerifyForward : Phase.VerifyReverse,
                            PostGestureStabilityUpdates);
                    }));
        }

        private static void BuildCandidates(
            in Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot,
            List<DragCandidate> output)
        {
            if (s_CurrentTool == Tool.Move || s_CurrentTool == Tool.Scale)
            {
                float[] factors = s_CurrentTool == Tool.Move
                    ? new[] { 0.48f, 0.65f, 0.82f }
                    : new[] { 0.78f, 0.90f, 1.0f };
                if (ShouldIncludeCandidateAxis('X'))
                    AddAxisCandidates("X", snapshot.Pivot, snapshot.XTip, factors, output);
                if (ShouldIncludeCandidateAxis('Y'))
                    AddAxisCandidates("Y", snapshot.Pivot, snapshot.YTip, factors, output);
                if (ShouldIncludeCandidateAxis('Z'))
                    AddAxisCandidates("Z", snapshot.Pivot, snapshot.ZTip, factors, output);
                return;
            }

            if (s_CurrentTool == Tool.Rotate)
            {
                if (ShouldIncludeCandidateAxis('X'))
                    AddRotationCandidates(
                        "X", snapshot.RotateXStart, snapshot.RotateXEnd, output);
                if (ShouldIncludeCandidateAxis('Y'))
                    AddRotationCandidates(
                        "Y", snapshot.RotateYStart, snapshot.RotateYEnd, output);
                if (ShouldIncludeCandidateAxis('Z'))
                    AddRotationCandidates(
                        "Z", snapshot.RotateZStart, snapshot.RotateZEnd, output);
            }
        }

        private static bool ShouldIncludeCandidateAxis(char axis) =>
            s_ForwardGesture || s_ForwardCandidateAxis == '\0' ||
            s_ForwardCandidateAxis == axis;

        private static char ResolveCandidateAxis(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return '\0';
            }

            char axis = label[0];
            return axis == 'X' || axis == 'Y' || axis == 'Z' ? axis : '\0';
        }

        private static bool TryResolveAppliedScaleRatio(
            PoseSnapshot? baseline,
            PoseSnapshot? forward,
            out float ratio,
            out char appliedAxis)
        {
            ratio = float.NaN;
            appliedAxis = '\0';
            if (!baseline.HasValue || !forward.HasValue ||
                !baseline.Value.Scale.TryToFloat3(out float3 baselineScale) ||
                !forward.Value.Scale.TryToFloat3(out float3 forwardScale))
            {
                return false;
            }

            return TryResolveDominantScaleRatioForTesting(
                new Vector3(baselineScale.x, baselineScale.y, baselineScale.z),
                new Vector3(forwardScale.x, forwardScale.y, forwardScale.z),
                out appliedAxis,
                out ratio);
        }

        internal static bool TryResolveDominantScaleRatioForTesting(
            Vector3 baselineScale,
            Vector3 forwardScale,
            out char appliedAxis,
            out float ratio)
        {
            appliedAxis = '\0';
            ratio = float.NaN;
            float largestRelativeChange = 0.0f;
            for (int index = 0; index < 3; index++)
            {
                float before = baselineScale[index];
                float after = forwardScale[index];
                if (!float.IsFinite(before) || !float.IsFinite(after) ||
                    Mathf.Abs(before) <= 1e-20f)
                {
                    continue;
                }

                float candidateRatio = after / before;
                if (!float.IsFinite(candidateRatio) || candidateRatio <= 0.0f)
                {
                    continue;
                }

                float relativeChange = Mathf.Abs(candidateRatio - 1.0f);
                if (relativeChange <= largestRelativeChange)
                {
                    continue;
                }

                largestRelativeChange = relativeChange;
                ratio = candidateRatio;
                appliedAxis = index == 0 ? 'X' : index == 1 ? 'Y' : 'Z';
            }

            return appliedAxis != '\0' && largestRelativeChange > 1.0e-6f;
        }

        internal static bool TryResolveInverseScaleDragPixelsForTesting(
            float forwardPixels,
            float appliedScaleRatio,
            out float reversePixels)
        {
            reversePixels = 0.0f;
            if (!float.IsFinite(forwardPixels) || forwardPixels <= 0.0f ||
                !float.IsFinite(appliedScaleRatio) || appliedScaleRatio <= 0.0f)
            {
                return false;
            }

            reversePixels = forwardPixels / appliedScaleRatio;
            return float.IsFinite(reversePixels) && reversePixels > 0.0f;
        }

        internal static bool TryResolveScaleCorrectionDragPixelsForTesting(
            float baselineScale,
            float beforeScale,
            float afterScale,
            float signedAppliedPixels,
            out float correctionSignedPixels)
        {
            correctionSignedPixels = float.NaN;
            if (!float.IsFinite(baselineScale) || !float.IsFinite(beforeScale) ||
                !float.IsFinite(afterScale) || !float.IsFinite(signedAppliedPixels) ||
                Mathf.Abs(signedAppliedPixels) < 1.0e-4f)
            {
                return false;
            }

            float scalePerPixel = (afterScale - beforeScale) / signedAppliedPixels;
            if (!float.IsFinite(scalePerPixel) || Mathf.Abs(scalePerPixel) < 1.0e-8f)
            {
                return false;
            }

            correctionSignedPixels = (baselineScale - afterScale) / scalePerPixel;
            return float.IsFinite(correctionSignedPixels) &&
                   Mathf.Abs(correctionSignedPixels) >= 0.5f;
        }

        internal static bool TryResolveScreenCorrectionDragPixelsForTesting(
            Vector2 targetPoint,
            Vector2 beforePoint,
            Vector2 afterPoint,
            float signedAppliedPixels,
            out float correctionSignedPixels)
        {
            correctionSignedPixels = float.NaN;
            if (!IsFinite(targetPoint) || !IsFinite(beforePoint) || !IsFinite(afterPoint) ||
                !float.IsFinite(signedAppliedPixels) || Mathf.Abs(signedAppliedPixels) < 1.0e-4f)
            {
                return false;
            }

            Vector2 responsePerPixel = (afterPoint - beforePoint) / signedAppliedPixels;
            float responseSquared = responsePerPixel.sqrMagnitude;
            if (!float.IsFinite(responseSquared) || responseSquared < 1.0e-8f)
            {
                return false;
            }

            correctionSignedPixels =
                Vector2.Dot(targetPoint - afterPoint, responsePerPixel) / responseSquared;
            return float.IsFinite(correctionSignedPixels) &&
                   Mathf.Abs(correctionSignedPixels) >= 0.5f;
        }

        private static void AddAxisCandidates(
            string axis,
            Vector2 pivot,
            Vector2 tip,
            IReadOnlyList<float> factors,
            List<DragCandidate> output)
        {
            Vector2 projected = tip - pivot;
            if (!IsFinite(projected) || projected.sqrMagnitude < 16.0f)
            {
                return;
            }

            Vector2 direction = projected.normalized;
            for (int index = 0; index < factors.Count; index++)
            {
                float factor = factors[index];
                Vector2 start = Vector2.LerpUnclamped(pivot, tip, factor);
                TryAddCandidate(
                    new DragCandidate(
                        axis + "@" + factor.ToString("0.00"),
                        start,
                        start + direction * DragPixels,
                        start - direction * DragPixels),
                    output);
            }
        }

        private static void AddRotationCandidates(
            string axis,
            Vector2 start,
            Vector2 end,
            List<DragCandidate> output)
        {
            Vector2 tangent = end - start;
            if (!IsFinite(tangent) || tangent.sqrMagnitude < 9.0f)
            {
                return;
            }

            // Unity Discは円弧上の角度差を直接使わず、MouseDragの画面移動を接線方向へ
            // CalcLineTranslationして回転量へ変換します。18度分の投影点差は、斜めから見た
            // 円では数pxまで潰れて実回転が不変条件未満になるため、方向だけを円弧から取り、
            // 実入力距離は固定96pxにします。製品の回転値を直接書く代替ではありません。
            Vector2 drag = tangent.normalized * RotationDragPixels;

            TryAddCandidate(
                new DragCandidate(axis + "@ring-start", start, start + drag, start - drag),
                output);
            Vector2 midpoint = Vector2.Lerp(start, end, 0.45f);
            TryAddCandidate(
                new DragCandidate(
                    axis + "@ring-mid",
                    midpoint,
                    midpoint + drag,
                    midpoint - drag),
                output);
        }

        private static void TryAddCandidate(DragCandidate candidate, List<DragCandidate> output)
        {
            if (IsSafeCanvasPoint(candidate.Start) &&
                IsSafeCanvasPoint(candidate.ForwardEnd) &&
                IsSafeCanvasPoint(candidate.ReverseEnd))
            {
                output.Add(candidate);
            }
        }

        private static bool IsSafeCanvasPoint(Vector2 point)
        {
            if (!IsFinite(point) || s_SceneView?.camera == null)
            {
                return false;
            }

            const float margin = 8.0f;
            if (point.x < margin || point.y < margin ||
                point.x >= s_SceneView.camera.pixelWidth - margin ||
                point.y >= s_SceneView.camera.pixelHeight - margin)
            {
                return false;
            }

            return OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                s_SceneView, point, out string _);
        }

        private static void StartGpuEvidence(
            string label,
            Action<TargetEvidence> completion)
        {
            string path = Path.Combine(s_RunDirectory, label + ".png");
            OmniSceneViewCapture.Begin(
                path,
                (succeeded, message) =>
                {
                    try
                    {
                        if (!s_Running)
                        {
                            return;
                        }
                        if (!succeeded || !File.Exists(path))
                        {
                            Finish(
                                false,
                                $"GPU capture '{label}' failed: {message}; " +
                                OmniSceneViewCapture.DescribeStateForTesting());
                            return;
                        }
                        if (!TryCreateEvidence(label, path, out TargetEvidence evidence, out string failure))
                        {
                            Finish(false, $"GPU evidence '{label}' failed: {failure}");
                            return;
                        }
                        completion(evidence);
                    }
                    catch (Exception exception)
                    {
                        Finish(false, $"GPU evidence callback '{label}' failed: {exception}");
                    }
                });
            s_SceneView.Repaint();
        }

        private static bool TryCreateEvidence(
            string label,
            string colorPath,
            out TargetEvidence evidence,
            out string failure)
        {
            evidence = null;
            failure = null;
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(s_SceneView.camera);
            var hits = new List<GameObject>();
            byte[] mask = null;
            int maskWidth = 0;
            int maskHeight = 0;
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
            if (status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !OmniSelfCenteredRadialGpuPicker.TryCopyLastTargetMask(
                    s_Target,
                    out mask,
                    out maskWidth,
                    out maskHeight))
            {
                string hitPaths = string.Join(",", hits.ConvertAll(
                    candidate => HierarchyPath(candidate?.transform)));
                failure =
                    $"target ID mask unavailable: status={status}, hits=[{hitPaths}], " +
                    $"target={HierarchyPath(s_Target?.transform)}, mask={maskWidth}x{maskHeight}";
                return false;
            }

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                if (!ImageConversion.LoadImage(image, File.ReadAllBytes(colorPath), false) ||
                    image.width != maskWidth || image.height != maskHeight ||
                    mask.Length != image.width * image.height)
                {
                    failure =
                        $"color/mask size mismatch: image={image.width}x{image.height}, " +
                        $"mask={maskWidth}x{maskHeight}/{mask.Length}";
                    return false;
                }

                Color32[] pixels = image.GetPixels32();
                if (!GalaxyWheelGpu.HasMaskedTargetPixelEvidenceForTests(
                        pixels,
                        mask,
                        image.width,
                        image.height,
                        out double coverage,
                        out float targetP90,
                        out int targetPixelCount,
                        out int outsidePixelCount))
                {
                    failure =
                        $"target color is not distinguishable: targetPixels={targetPixelCount}, " +
                        $"outsidePixels={outsidePixelCount}, coverage={coverage:R}, " +
                        $"targetP90={targetP90:R}";
                    return false;
                }

                if (!TryMeasureMask(
                        mask,
                        image.width,
                        image.height,
                        out RectInt bounds,
                        out Vector2 centroid,
                        out int measuredPixels))
                {
                    failure = "target mask contains no measurable pixels";
                    return false;
                }

                string maskPath = Path.Combine(
                    s_RunDirectory,
                    label + "-target-id-mask.png");
                if (!TrySaveMask(maskPath, mask, image.width, image.height, out failure))
                {
                    return false;
                }

                MeshRenderer targetRenderer =
                    s_Target.GetComponentInChildren<MeshRenderer>(true);
                RadialSceneBatchRendererService.TryGetResidentDiagnostics(
                    targetRenderer,
                    s_PoseTarget,
                    out int residentIndex,
                    out int dependencyResidentCount,
                    out bool dependencyContainsResident);
                evidence = new TargetEvidence
                {
                    Label = label,
                    Pose = new PoseSnapshot(s_PoseTarget),
                    ColorPath = colorPath,
                    MaskPath = maskPath,
                    Width = image.width,
                    Height = image.height,
                    TargetPixels = measuredPixels,
                    Bounds = bounds,
                    Centroid = centroid,
                    Coverage = coverage,
                    TargetP90 = targetP90,
                    MaskedColorHash = ComputeMaskedColorHash(pixels, mask),
                    BrgPoseResolutionCount =
                        RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                    BrgPoseNotificationCount =
                        RadialSceneBatchRendererService.PoseNotificationCountForDiagnostics,
                    BrgUnmatchedPoseNotificationCount =
                        RadialSceneBatchRendererService.UnmatchedPoseNotificationCountForDiagnostics,
                    BrgLastPoseNotificationEntityId =
                        RadialSceneBatchRendererService.LastPoseNotificationEntityIdForDiagnostics,
                    BrgTargetResidentIndex = residentIndex,
                    BrgTargetDependencyResidentCount = dependencyResidentCount,
                    BrgTargetDependencyContainsResident = dependencyContainsResident,
                    BrgChangeEventsSubscribed =
                        RadialSceneBatchRendererService.ChangeEventsSubscribedForDiagnostics,
                    BrgBackendGeneration =
                        RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                    NativeLocalRotation = s_Target.transform.localRotation,
                };
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static bool TryMeasureMask(
            byte[] mask,
            int width,
            int height,
            out RectInt bounds,
            out Vector2 centroid,
            out int targetPixels)
        {
            int minX = width;
            int minY = height;
            int maxX = -1;
            int maxY = -1;
            long sumX = 0;
            long sumY = 0;
            targetPixels = 0;
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (mask[row + x] == 0)
                    {
                        continue;
                    }
                    targetPixels++;
                    sumX += x;
                    sumY += y;
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            if (targetPixels <= 0)
            {
                bounds = default;
                centroid = default;
                return false;
            }

            bounds = new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
            centroid = new Vector2(
                (float)(sumX / (double)targetPixels),
                (float)(sumY / (double)targetPixels));
            return true;
        }

        private static bool TrySaveMask(
            string path,
            byte[] mask,
            int width,
            int height,
            out string failure)
        {
            failure = null;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                var pixels = new Color32[mask.Length];
                for (int index = 0; index < mask.Length; index++)
                {
                    pixels[index] = mask[index] == 0
                        ? new Color32(0, 0, 0, 255)
                        : new Color32(255, 255, 255, 255);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                if (!File.Exists(path))
                {
                    failure = "target mask PNG was not created: " + path;
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                failure = exception.ToString();
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static ulong ComputeMaskedColorHash(Color32[] pixels, byte[] mask)
        {
            const ulong offset = 1469598103934665603UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offset;
            for (int index = 0; index < pixels.Length; index++)
            {
                if (mask[index] == 0)
                {
                    continue;
                }
                Color32 pixel = pixels[index];
                hash = (hash ^ pixel.r) * prime;
                hash = (hash ^ pixel.g) * prime;
                hash = (hash ^ pixel.b) * prime;
                hash = (hash ^ pixel.a) * prime;
            }
            return hash;
        }

        private static bool ValidateForwardGesture(out string failure)
        {
            failure = null;
            if (!HasPhysicalGestureEvidence(out failure))
            {
                return false;
            }
            if (s_Baseline == null || s_Forward == null)
            {
                failure = "forward evidence was not captured";
                return false;
            }

            if (s_Forward.BrgBackendGeneration != s_Baseline.BrgBackendGeneration)
            {
                failure =
                    $"{s_CurrentTool} drag rebuilt the complete BRG backend: " +
                    $"generation={s_Baseline.BrgBackendGeneration}->" +
                    $"{s_Forward.BrgBackendGeneration}. Pose-only input must update the " +
                    "existing resident without a Scene rescan.";
                return false;
            }

            float centreShift = Vector2.Distance(
                s_Baseline.Centroid, s_Forward.Centroid);
            float rotationChange = RotationAngle(
                s_Baseline.Pose.Rotation, s_Forward.Pose.Rotation);
            float scaleChange = ScaleRelativeDifference(
                s_Baseline.Pose.Scale, s_Forward.Pose.Scale);
            bool positionChanged =
                !s_Baseline.Pose.Position.Equals(s_Forward.Pose.Position);
            bool rotationUnchanged =
                rotationChange <= MaximumUnchangedPoseAngleDegrees;
            bool scaleUnchanged = scaleChange <= 0.001f;
            switch (s_CurrentTool)
            {
                case Tool.Move:
                    if (!positionChanged || !rotationUnchanged || !scaleUnchanged ||
                        centreShift < MinimumMovePixels)
                    {
                        failure =
                            $"MoveForward did not change only logical position and GPU placement: " +
                            $"positionChanged={positionChanged}, rotation={rotationChange:G6}deg, " +
                            $"scaleDelta={scaleChange:G6}, centreShift={centreShift:G6}px, " +
                            $"candidate={s_ActiveCandidate.Label}, input=[{s_LastInputEvidence}].";
                        return false;
                    }
                    break;

                case Tool.Rotate:
                    if (rotationChange < MinimumRotationDegrees ||
                        !s_Baseline.Pose.Position.Equals(s_Forward.Pose.Position) ||
                        !scaleUnchanged ||
                        s_Baseline.MaskedColorHash == s_Forward.MaskedColorHash)
                    {
                        failure =
                            $"RotateForward did not rotate only logical orientation and target GPU pixels: " +
                            $"rotation={rotationChange:G6}deg, " +
                            $"positionUnchanged={s_Baseline.Pose.Position.Equals(s_Forward.Pose.Position)}, " +
                            $"scaleDelta={scaleChange:G6}, colourHash=" +
                            $"{s_Baseline.MaskedColorHash:X16}->{s_Forward.MaskedColorHash:X16}, " +
                            $"brgPoseResolutions=" +
                            $"{s_Baseline.BrgPoseResolutionCount}->" +
                            $"{s_Forward.BrgPoseResolutionCount}, " +
                            $"brgNotifications={s_Baseline.BrgPoseNotificationCount}->" +
                            $"{s_Forward.BrgPoseNotificationCount}, " +
                            $"unmatched={s_Baseline.BrgUnmatchedPoseNotificationCount}->" +
                            $"{s_Forward.BrgUnmatchedPoseNotificationCount}, " +
                            $"lastNotification={s_Forward.BrgLastPoseNotificationEntityId}/" +
                            $"target={EntityId.ToULong(s_PoseTarget.GetEntityId())}, resident=" +
                            $"{s_Forward.BrgTargetResidentIndex}, dependencies=" +
                            $"{s_Forward.BrgTargetDependencyResidentCount}, contains=" +
                            $"{s_Forward.BrgTargetDependencyContainsResident}, subscribed=" +
                            $"{s_Forward.BrgChangeEventsSubscribed}, " +
                            $"nativeRotation=" +
                            $"{Quaternion.Angle(s_Baseline.NativeLocalRotation, s_Forward.NativeLocalRotation):G6}deg, " +
                            $"candidate={s_ActiveCandidate.Label}, input=[{s_LastInputEvidence}].";
                        return false;
                    }
                    break;

                case Tool.Scale:
                    double areaRatio = s_Forward.TargetPixels /
                        (double)Math.Max(1, s_Baseline.TargetPixels);
                    if (scaleChange < 0.03f ||
                        !s_Baseline.Pose.Position.Equals(s_Forward.Pose.Position) ||
                        !rotationUnchanged ||
                        Math.Abs(areaRatio - 1.0) < MinimumScaleAreaChangeRatio)
                    {
                        failure =
                            $"ScaleForward did not change logical scale and GPU apparent area: " +
                            $"scaleDelta={scaleChange:G6}, areaRatio={areaRatio:R}, " +
                            $"positionUnchanged={s_Baseline.Pose.Position.Equals(s_Forward.Pose.Position)}, " +
                            $"rotation={rotationChange:G6}deg, candidate={s_ActiveCandidate.Label}, " +
                            $"input=[{s_LastInputEvidence}].";
                        return false;
                    }
                    break;

                default:
                    failure = "unsupported tool during forward validation: " + s_CurrentTool;
                    return false;
            }

            return true;
        }

        private static bool ValidateReverseGesture(out string failure)
        {
            failure = null;
            if (!HasPhysicalGestureEvidence(out failure))
            {
                return false;
            }
            if (s_Baseline == null || s_Forward == null || s_Restored == null)
            {
                failure = "reverse evidence was not captured";
                return false;
            }

            if (s_Restored.BrgBackendGeneration != s_Baseline.BrgBackendGeneration)
            {
                failure =
                    $"{s_CurrentTool} reverse drag rebuilt the complete BRG backend: " +
                    $"generation={s_Baseline.BrgBackendGeneration}/" +
                    $"{s_Forward.BrgBackendGeneration}/" +
                    $"{s_Restored.BrgBackendGeneration}.";
                return false;
            }

            if (!TryPositionRestorationRatio(
                    s_Baseline.Pose,
                    s_Forward.Pose,
                    s_Restored.Pose,
                    out float positionRatio))
            {
                failure = "logical position restoration ratio could not be calculated";
                return false;
            }

            float rotationError = RotationAngle(
                s_Baseline.Pose.Rotation, s_Restored.Pose.Rotation);
            float scaleError = ScaleRelativeDifference(
                s_Baseline.Pose.Scale, s_Restored.Pose.Scale);
            float centreError = Vector2.Distance(
                s_Baseline.Centroid, s_Restored.Centroid);
            double areaError = Math.Abs(
                s_Restored.TargetPixels /
                (double)Math.Max(1, s_Baseline.TargetPixels) - 1.0);
            bool positionRestored = s_CurrentTool == Tool.Move
                ? positionRatio <= 0.08f
                : s_Baseline.Pose.Position.Equals(s_Restored.Pose.Position);
            if (!positionRestored || rotationError > 1.0f || scaleError > 0.05f ||
                centreError > MaximumRestoreCentreErrorPixels ||
                areaError > MaximumRestoreAreaErrorRatio)
            {
                failure =
                    $"{s_CurrentTool} reverse drag did not restore logical pose and GPU target: " +
                    $"positionRatio={positionRatio:G6}, rotationError={rotationError:G6}deg, " +
                    $"scaleError={scaleError:G6}, centreError={centreError:G6}px, " +
                    $"areaError={areaError:R}, candidate={s_ActiveCandidate.Label}, " +
                    $"scale={DescribeVector(s_Baseline.Pose.Scale)}->" +
                    $"{DescribeVector(s_Forward.Pose.Scale)}->" +
                    $"{DescribeVector(s_Restored.Pose.Scale)}, " +
                    $"appliedScaleAxis={s_AppliedScaleAxis}, " +
                    $"reverseScalePixels={s_LastReverseScaleDragPixels:G6}, " +
                    $"moveCorrections={s_MoveReverseCorrectionCount}, " +
                    $"scaleCorrections={s_ScaleReverseCorrectionCount}, " +
                    $"input=[{s_LastInputEvidence}].";
                return false;
            }

            return true;
        }

        private static bool TryScheduleMoveReverseCorrection(
            string validationFailure,
            out string failure)
        {
            failure = validationFailure;
            if (s_CurrentTool != Tool.Move ||
                s_MoveReverseCorrectionCount >= MaximumMoveReverseCorrections ||
                s_Baseline == null || s_Forward == null || s_Restored == null ||
                s_MoveEvidenceBeforeLastDrag == null)
            {
                if (s_CurrentTool == Tool.Move &&
                    s_MoveReverseCorrectionCount >= MaximumMoveReverseCorrections)
                {
                    failure += $" Move reverse correction exhausted " +
                               $"{MaximumMoveReverseCorrections} measured attempts.";
                }
                return false;
            }

            if (s_Restored.BrgBackendGeneration != s_Baseline.BrgBackendGeneration ||
                RotationAngle(s_Baseline.Pose.Rotation, s_Restored.Pose.Rotation) > 1.0f ||
                ScaleRelativeDifference(s_Baseline.Pose.Scale, s_Restored.Pose.Scale) > 0.001f)
            {
                return false;
            }

            float correctionSignedPixels = float.NaN;
            if (!TryResolveScreenCorrectionDragPixelsForTesting(
                    s_Baseline.Centroid,
                    s_MoveEvidenceBeforeLastDrag.Centroid,
                    s_Restored.Centroid,
                    s_LastMoveSignedDragPixels,
                    out correctionSignedPixels) ||
                Mathf.Abs(correctionSignedPixels) > DragPixels)
            {
                failure +=
                    $" Move reverse residual could not be converted into a safe physical correction: " +
                    $"target={s_Baseline.Centroid}, before={s_MoveEvidenceBeforeLastDrag.Centroid}, " +
                    $"after={s_Restored.Centroid}, lastSignedPixels={s_LastMoveSignedDragPixels:G9}, " +
                    $"correctionSignedPixels={correctionSignedPixels:G9}.";
                return false;
            }

            s_MoveReverseCorrectionCount++;
            s_PendingMoveSignedDragPixels = correctionSignedPixels;
            Report.AppendLine(
                $"move reverse correction {s_MoveReverseCorrectionCount}: " +
                $"target={s_Baseline.Centroid}, before={s_MoveEvidenceBeforeLastDrag.Centroid}, " +
                $"after={s_Restored.Centroid}, lastSignedPixels={s_LastMoveSignedDragPixels:G9}, " +
                $"nextSignedPixels={correctionSignedPixels:G9}");
            failure = null;
            StartCandidateProbe(false);
            return true;
        }

        private static bool TryScheduleScaleReverseCorrection(
            string validationFailure,
            out string failure)
        {
            failure = validationFailure;
            if (s_CurrentTool != Tool.Scale || s_ScaleReverseCorrectionCount >= MaximumScaleReverseCorrections ||
                s_Baseline == null || s_Forward == null || s_Restored == null ||
                !s_ScalePoseBeforeLastDrag.HasValue)
            {
                if (s_CurrentTool == Tool.Scale &&
                    s_ScaleReverseCorrectionCount >= MaximumScaleReverseCorrections)
                {
                    failure += $" Scale reverse correction exhausted " +
                               $"{MaximumScaleReverseCorrections} measured attempts.";
                }
                return false;
            }

            if (s_Restored.BrgBackendGeneration != s_Baseline.BrgBackendGeneration ||
                !s_Baseline.Pose.Position.Equals(s_Restored.Pose.Position) ||
                RotationAngle(s_Baseline.Pose.Rotation, s_Restored.Pose.Rotation) > 1.0f ||
                ScaleRelativeDifference(s_Baseline.Pose.Scale, s_Restored.Pose.Scale) <= 0.05f)
            {
                return false;
            }

            float baselineScale = float.NaN;
            float beforeScale = float.NaN;
            float afterScale = float.NaN;
            float correctionSignedPixels = float.NaN;
            if (!TryGetScaleComponent(s_Baseline.Pose, s_AppliedScaleAxis, out baselineScale) ||
                !TryGetScaleComponent(
                    s_ScalePoseBeforeLastDrag.Value, s_AppliedScaleAxis, out beforeScale) ||
                !TryGetScaleComponent(s_Restored.Pose, s_AppliedScaleAxis, out afterScale) ||
                !TryResolveScaleCorrectionDragPixelsForTesting(
                    baselineScale,
                    beforeScale,
                    afterScale,
                    s_LastScaleSignedDragPixels,
                    out correctionSignedPixels) ||
                Mathf.Abs(correctionSignedPixels) > DragPixels)
            {
                failure +=
                    $" Scale reverse residual could not be converted into a safe physical correction: " +
                    $"axis={s_AppliedScaleAxis}, baseline={baselineScale:G9}, " +
                    $"before={beforeScale:G9}, after={afterScale:G9}, " +
                    $"lastSignedPixels={s_LastScaleSignedDragPixels:G9}, " +
                    $"correctionSignedPixels={correctionSignedPixels:G9}.";
                return false;
            }

            s_ScaleReverseCorrectionCount++;
            s_PendingScaleSignedDragPixels = correctionSignedPixels;
            Report.AppendLine(
                $"scale reverse correction {s_ScaleReverseCorrectionCount}: " +
                $"axis={s_AppliedScaleAxis}, baseline={baselineScale:G9}, " +
                $"before={beforeScale:G9}, after={afterScale:G9}, " +
                $"lastSignedPixels={s_LastScaleSignedDragPixels:G9}, " +
                $"nextSignedPixels={correctionSignedPixels:G9}");
            failure = null;
            StartCandidateProbe(false);
            return true;
        }

        private static bool TryGetScaleComponent(
            PoseSnapshot pose,
            char axis,
            out float value)
        {
            value = float.NaN;
            if (!pose.Scale.TryToFloat3(out float3 scale))
            {
                return false;
            }

            value = axis switch
            {
                'X' => scale.x,
                'Y' => scale.y,
                'Z' => scale.z,
                _ => float.NaN,
            };
            return float.IsFinite(value);
        }

        private static bool HasPhysicalGestureEvidence(out string failure)
        {
            failure = null;
            if (GUIUtility.hotControl != 0 ||
                s_RawMouseDownCount < 1 ||
                s_RawMouseDragCount < 1 ||
                s_RawMouseUpCount < 1 ||
                string.IsNullOrWhiteSpace(s_LastInputEvidence))
            {
                failure =
                    $"Physical {s_Phase} input did not complete through Scene GUI: " +
                    $"down/drag/up={s_RawMouseDownCount}/{s_RawMouseDragCount}/" +
                    $"{s_RawMouseUpCount}, hotControl={GUIUtility.hotControl}, " +
                    $"external=[{s_LastInputEvidence ?? "<none>"}].";
                return false;
            }
            return true;
        }

        private static bool TryPositionRestorationRatio(
            PoseSnapshot baseline,
            PoseSnapshot forward,
            PoseSnapshot restored,
            out float ratio)
        {
            ratio = float.PositiveInfinity;
            if (!Omni.Logical.Vector3.TrySubtract(
                    forward.Position, baseline.Position, out Omni.Logical.Vector3 forwardDelta) ||
                !Omni.Logical.Vector3.TrySubtract(
                    restored.Position, baseline.Position, out Omni.Logical.Vector3 restoredDelta) ||
                !Omni.Logical.Vector3.TryLength(
                    forwardDelta, out Omni.Logical.Scalar forwardLength) ||
                !Omni.Logical.Vector3.TryLength(
                    restoredDelta, out Omni.Logical.Scalar restoredLength))
            {
                return false;
            }

            if (forwardLength.IsZero)
            {
                ratio = restoredLength.IsZero ? 0.0f : float.PositiveInfinity;
                return true;
            }
            return Omni.Logical.Scalar.TryDivide(
                       restoredLength, forwardLength, out Omni.Logical.Scalar logicalRatio) &&
                   logicalRatio.TryToFloat(out ratio) &&
                   float.IsFinite(ratio);
        }

        private static float RotationAngle(
            in Omni.Logical.Quaternion first,
            in Omni.Logical.Quaternion second)
        {
            if (!first.TryToFloat4(out float ax, out float ay, out float az, out float aw) ||
                !second.TryToFloat4(out float bx, out float by, out float bz, out float bw))
            {
                return float.PositiveInfinity;
            }

            Quaternion a = new Quaternion(ax, ay, az, aw).normalized;
            Quaternion b = new Quaternion(bx, by, bz, bw).normalized;
            return Quaternion.Angle(a, b);
        }

        private static float ScaleRelativeDifference(
            in Omni.Logical.Vector3 first,
            in Omni.Logical.Vector3 second)
        {
            if (!first.TryToFloat3(out float3 a) || !second.TryToFloat3(out float3 b))
            {
                return float.PositiveInfinity;
            }

            float3 denominator = math.max(math.abs(a), new float3(1.0e-6f));
            return math.cmax(math.abs(b - a) / denominator);
        }

        private static string DescribeVector(in Omni.Logical.Vector3 value)
        {
            return value.TryToFloat3(out float3 converted)
                ? $"({converted.x:G9},{converted.y:G9},{converted.z:G9})"
                : "<non-float>";
        }

        private static void AppendToolEvidence()
        {
            float rotationChange = RotationAngle(
                s_Baseline.Pose.Rotation, s_Forward.Pose.Rotation);
            float scaleChange = ScaleRelativeDifference(
                s_Baseline.Pose.Scale, s_Forward.Pose.Scale);
            float centreShift = Vector2.Distance(
                s_Baseline.Centroid, s_Forward.Centroid);
            float restoreCentreError = Vector2.Distance(
                s_Baseline.Centroid, s_Restored.Centroid);
            Report.AppendLine(
                $"{ToolLabel(s_CurrentTool)} PASS: candidate={s_ActiveCandidate.Label}, " +
                $"centreShift={centreShift:G6}px, restoreCentre={restoreCentreError:G6}px, " +
                $"rotation={rotationChange:G6}deg, scaleDelta={scaleChange:G6}, " +
                $"pixels={s_Baseline.TargetPixels}/{s_Forward.TargetPixels}/" +
                $"{s_Restored.TargetPixels}, stableRepaints={PostGestureStabilityUpdates}, " +
                $"brgPoseResolutions={s_Baseline.BrgPoseResolutionCount}/" +
                $"{s_Forward.BrgPoseResolutionCount}/" +
                $"{s_Restored.BrgPoseResolutionCount}, " +
                $"brgNotifications={s_Baseline.BrgPoseNotificationCount}/" +
                $"{s_Forward.BrgPoseNotificationCount}/" +
                $"{s_Restored.BrgPoseNotificationCount}, unmatched=" +
                $"{s_Baseline.BrgUnmatchedPoseNotificationCount}/" +
                $"{s_Forward.BrgUnmatchedPoseNotificationCount}/" +
                $"{s_Restored.BrgUnmatchedPoseNotificationCount}, resident=" +
                $"{s_Restored.BrgTargetResidentIndex}, dependencies=" +
                $"{s_Restored.BrgTargetDependencyResidentCount}, contains=" +
                $"{s_Restored.BrgTargetDependencyContainsResident}, subscribed=" +
                $"{s_Restored.BrgChangeEventsSubscribed}, " +
                $"brgGeneration={s_Baseline.BrgBackendGeneration}/" +
                $"{s_Forward.BrgBackendGeneration}/" +
                $"{s_Restored.BrgBackendGeneration}, " +
                $"appliedScaleAxis={s_AppliedScaleAxis}, " +
                $"reverseScalePixels={s_LastReverseScaleDragPixels:G6}, " +
                $"moveCorrections={s_MoveReverseCorrectionCount}, " +
                $"scaleCorrections={s_ScaleReverseCorrectionCount}, " +
                $"down/drag/up={s_RawMouseDownCount}/{s_RawMouseDragCount}/" +
                $"{s_RawMouseUpCount}, input=[{s_LastInputEvidence}]");
            Report.AppendLine(
                $"  colour={s_Baseline.ColorPath}|{s_Forward.ColorPath}|{s_Restored.ColorPath}");
            Report.AppendLine(
                $"  masks={s_Baseline.MaskPath}|{s_Forward.MaskPath}|{s_Restored.MaskPath}");
        }

        private static void AdvanceToolOrFinish()
        {
            if (s_CurrentTool == Tool.Move)
            {
                s_CurrentTool = Tool.Rotate;
                Begin(Phase.PrepareTool, SettleUpdates);
                return;
            }
            if (s_CurrentTool == Tool.Rotate)
            {
                s_CurrentTool = Tool.Scale;
                Begin(Phase.PrepareTool, SettleUpdates);
                return;
            }

            string reportPath = Path.Combine(s_RunDirectory, "gizmo-gpu-report.txt");
            Report.AppendLine("result=PASS");
            File.WriteAllText(reportPath, Report.ToString());
            Finish(
                true,
                $"Physical gizmo GPU verification: PASS, scene={s_Scene.name}, " +
                $"target={HierarchyPath(s_Target.transform)}, report={reportPath}, " +
                $"MoveForward/MoveReverse/RotateForward/RotateReverse/" +
                $"ScaleForward/ScaleReverse=True.");
        }

        private enum AxisColour
        {
            Red,
            Green,
            Blue,
        }

        private static bool ValidateMoveAxisPresentation(
            string path,
            Omni.Logical.LinearReferenceMeshRenderer.RadialGizmoLayoutSnapshot snapshot,
            out string failure)
        {
            failure = null;
            if (!OmniExternalInputBridge.TryGetLastPublishedCapturePixel(
                    out Vector2Int captureCentre))
            {
                failure =
                    "Move gizmo external capture did not publish its camera-centre pixel mapping.";
                return false;
            }

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                if (!ImageConversion.LoadImage(image, File.ReadAllBytes(path), false))
                {
                    failure = "Move gizmo external PNG could not be decoded: " + path;
                    return false;
                }

                Vector2 cameraCentre = new(
                    s_SceneView.camera.pixelWidth * 0.5f,
                    s_SceneView.camera.pixelHeight * 0.5f);
                Vector2 offset = (Vector2)captureCentre - cameraCentre;
                Vector2 pivot = snapshot.Pivot + offset;
                var diagnostics = new List<string>(3);
                int eligible = 0;
                int passed = 0;
                ValidateAxis(
                    "X", AxisColour.Red, pivot, snapshot.XTip + offset,
                    image, diagnostics, ref eligible, ref passed);
                ValidateAxis(
                    "Y", AxisColour.Green, pivot, snapshot.YTip + offset,
                    image, diagnostics, ref eligible, ref passed);
                ValidateAxis(
                    "Z", AxisColour.Blue, pivot, snapshot.ZTip + offset,
                    image, diagnostics, ref eligible, ref passed);
                string diagnostic = string.Join("; ", diagnostics);
                if (eligible < 2 || passed != eligible)
                {
                    failure =
                        $"G-05 move gizmo projection/presentation mismatch: eligible={eligible}, " +
                        $"passed={passed}, required=all eligible axes, capture={image.width}x{image.height}, " +
                        $"cameraCentre={cameraCentre}, captureCentre={captureCentre}, " +
                        $"offset={offset}; {diagnostic}";
                    return false;
                }

                Report.AppendLine(
                    $"G-05 axis presentation PASS: eligible={eligible}, passed={passed}; " +
                    diagnostic);
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static void ValidateAxis(
            string label,
            AxisColour colour,
            Vector2 pivot,
            Vector2 expectedTip,
            Texture2D image,
            List<string> diagnostics,
            ref int eligible,
            ref int passed)
        {
            float expectedLength = Vector2.Distance(pivot, expectedTip);
            if (!float.IsFinite(expectedLength) || expectedLength < 25.0f)
            {
                diagnostics.Add(
                    $"{label}=foreshortened(expected={expectedLength:G6}px)");
                return;
            }

            Color32[] pixels = image.GetPixels32();
            if (HasAxisColourBeyondExpectedTip(
                    pixels,
                    image.width,
                    image.height,
                    pivot,
                    expectedTip,
                    colour))
            {
                diagnostics.Add(
                    $"{label}=unmeasurable(reference colour continues beyond expected tip)");
                return;
            }

            eligible++;
            bool found = TryMeasureAxisColourExtent(
                pixels,
                image.width,
                image.height,
                pivot,
                expectedTip,
                colour,
                out float measuredLength,
                out int colouredSamples);
            float ratio = found ? measuredLength / expectedLength : 0.0f;
            bool axisPassed = found && ratio >= 0.90f && ratio <= 1.10f;
            if (axisPassed)
            {
                passed++;
            }
            diagnostics.Add(
                $"{label}=expected:{expectedLength:G6}px/measured:{measuredLength:G6}px/" +
                $"ratio:{ratio:G6}/samples:{colouredSamples}/pass:{axisPassed}");
        }

        private static bool TryMeasureAxisColourExtent(
            Color32[] pixels,
            int width,
            int height,
            Vector2 pivot,
            Vector2 expectedTip,
            AxisColour colour,
            out float measuredLength,
            out int colouredSamples)
        {
            measuredLength = 0.0f;
            colouredSamples = 0;
            Vector2 axis = expectedTip - pivot;
            float expectedLength = axis.magnitude;
            if (expectedLength <= 0.0f)
            {
                return false;
            }

            float maximumT = 0.0f;
            const int radialSearch = 4;
            for (int step = 5; step <= 115; step++)
            {
                float t = step / 100.0f;
                Vector2 point = pivot + axis * t;
                bool colourFound = false;
                int centreX = Mathf.RoundToInt(point.x);
                int centreTopY = Mathf.RoundToInt(point.y);
                for (int dy = -radialSearch; dy <= radialSearch && !colourFound; dy++)
                {
                    int topY = centreTopY + dy;
                    int y = height - 1 - topY;
                    if (y < 0 || y >= height)
                    {
                        continue;
                    }
                    int row = y * width;
                    for (int dx = -radialSearch; dx <= radialSearch; dx++)
                    {
                        int x = centreX + dx;
                        if (x < 0 || x >= width)
                        {
                            continue;
                        }
                        if (IsAxisColour(pixels[row + x], colour))
                        {
                            colourFound = true;
                            break;
                        }
                    }
                }

                if (colourFound)
                {
                    colouredSamples++;
                    maximumT = t;
                }
            }

            measuredLength = maximumT * expectedLength;
            return colouredSamples >= 5 && maximumT > 0.0f;
        }

        private static bool IsAxisColour(Color32 pixel, AxisColour colour)
        {
            return colour switch
            {
                AxisColour.Red =>
                    pixel.r >= 90 && pixel.r >= pixel.g * 1.50f &&
                    pixel.r >= pixel.b * 1.50f,
                AxisColour.Green =>
                    pixel.g >= 90 && pixel.g >= pixel.r * 1.12f &&
                    pixel.g >= pixel.b * 1.08f,
                AxisColour.Blue =>
                    pixel.b >= 100 && pixel.b >= pixel.r * 1.12f &&
                    pixel.b >= pixel.g * 1.05f,
                _ => false,
            };
        }

        internal static bool IsAxisColourForTesting(Color32 pixel, int axis)
        {
            return axis >= 0 && axis <= 2 &&
                   IsAxisColour(pixel, (AxisColour)axis);
        }

        internal static bool HasAxisColourBeyondExpectedTipForTesting(
            Color32[] pixels,
            int width,
            int height,
            Vector2 pivot,
            Vector2 expectedTip,
            int axis)
        {
            return axis >= 0 && axis <= 2 &&
                   HasAxisColourBeyondExpectedTip(
                       pixels,
                       width,
                       height,
                       pivot,
                       expectedTip,
                       (AxisColour)axis);
        }

        private static bool HasAxisColourBeyondExpectedTip(
            Color32[] pixels,
            int width,
            int height,
            Vector2 pivot,
            Vector2 expectedTip,
            AxisColour colour)
        {
            if (pixels == null || pixels.Length != width * height ||
                width <= 0 || height <= 0)
            {
                return false;
            }

            Vector2 axis = expectedTip - pivot;
            if (axis.sqrMagnitude <= 0.0f)
            {
                return false;
            }

            const int radialSearch = 2;
            int matchingSamples = 0;
            for (int step = 113; step <= 130; step++)
            {
                Vector2 point = pivot + axis * (step / 100.0f);
                int centreX = Mathf.RoundToInt(point.x);
                int centreTopY = Mathf.RoundToInt(point.y);
                bool found = false;
                for (int dy = -radialSearch; dy <= radialSearch && !found; dy++)
                {
                    int y = height - 1 - (centreTopY + dy);
                    if (y < 0 || y >= height)
                    {
                        continue;
                    }

                    int row = y * width;
                    for (int dx = -radialSearch; dx <= radialSearch; dx++)
                    {
                        int x = centreX + dx;
                        if (x >= 0 && x < width && IsAxisColour(pixels[row + x], colour))
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (found)
                {
                    matchingSamples++;
                }
            }

            return matchingSamples >= 5;
        }

        private static void CaptureRawSceneGuiInput(SceneView sceneView)
        {
            if (!ReferenceEquals(sceneView, s_SceneView) || Event.current == null ||
                Event.current.button != 0)
            {
                return;
            }

            switch (Event.current.rawType)
            {
                case EventType.MouseDown:
                    s_RawMouseDownCount++;
                    break;
                case EventType.MouseDrag:
                    s_RawMouseDragCount++;
                    break;
                case EventType.MouseUp:
                    s_RawMouseUpCount++;
                    break;
            }
        }

        private static void RestoreTargetPose(PoseSnapshot pose)
        {
            if (s_PoseTarget == null)
            {
                return;
            }

            s_PoseTarget.LocalPosition = pose.Position;
            s_PoseTarget.LocalRotation = pose.Rotation;
            s_PoseTarget.LocalScale = pose.Scale;
            s_PoseTarget.SyncUnityTransform();
            RadialGlobalRenderSystem.MarkDirty();
            OmniSceneRendererRegistry.MarkDirty();
            s_SceneView?.Repaint();
        }

        private static void Begin(Phase phase, int updates)
        {
            if (!s_Running)
            {
                return;
            }

            s_Phase = phase;
            s_RemainingUpdates = Math.Max(0, updates);
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            s_SceneView?.Repaint();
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
                        $"External callback '{operation}' failed in phase {s_Phase}: {exception}");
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
                $"Physical gizmo verification timed out in phase {s_Phase}; " +
                $"externalPending={OmniExternalInputBridge.IsPending}, " +
                $"capture={OmniSceneViewCapture.DescribeStateForTesting()}.");
        }

        private static void AbortForAssemblyReload()
        {
            Finish(
                false,
                $"Physical gizmo verification was interrupted by assembly reload in phase {s_Phase}.");
        }

        private static void AbortForEditorQuit()
        {
            Finish(
                false,
                $"Physical gizmo verification was interrupted by Editor quit in phase {s_Phase}.");
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            Action<bool, string> completion = s_Completion;
            string runDirectory = s_RunDirectory;
            EditorApplication.update -= Tick;
            EditorApplication.update -= Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForAssemblyReload;
            EditorApplication.quitting -= AbortForEditorQuit;
            SceneView.beforeSceneGui -= CaptureRawSceneGuiInput;
            OmniExternalInputBridge.CancelWithoutCallback();
            OmniSceneViewCapture.CancelWithoutCallback();

            try
            {
                if (GUIUtility.hotControl != 0)
                {
                    GUIUtility.hotControl = 0;
                }
                RestoreTargetPose(s_RestoreTargetPose);
                if (s_ViewState != null)
                {
                    s_ViewState.ComparisonMode = s_RestoreComparisonMode;
                    s_ViewState.WarpCameraOverride = s_RestoreWarpCameraOverride;
                    s_ViewState.SceneViewMode = s_RestoreSceneViewMode;
                    s_ViewState.StandardDisplayMode = s_RestoreStandardDisplayMode;
                    s_ViewState.RadialDisplayMode = s_RestoreRadialDisplayMode;
                    s_ViewState.ConnectionWireEnabled = s_RestoreConnectionWireEnabled;
                    s_ViewState.GridShowPlaneXZ = s_RestoreGridShowPlaneXZ;
                    s_ViewState.GridShowPlaneXY = s_RestoreGridShowPlaneXY;
                    s_ViewState.GridShowPlaneYZ = s_RestoreGridShowPlaneYZ;
                }
                if (s_SceneView != null)
                {
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                        s_SceneView, s_RestoreNavigatorOverlayVisible);
                    s_SceneView.in2DMode = s_RestoreIn2DMode;
                    s_SceneView.isRotationLocked = s_RestoreRotationLocked;
                    s_SceneView.orthographic = s_RestoreOrthographic;
                    if (float.IsFinite(s_RestoreSceneViewSize) &&
                        s_RestoreSceneViewSize > 0.0f)
                    {
                        s_SceneView.size = s_RestoreSceneViewSize;
                    }
                    if (s_HasRestoreCameraPosition)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            s_SceneView,
                            s_RestoreCameraPosition,
                            s_RestoreSceneViewRotation);
                    }
                    else
                    {
                        s_SceneView.rotation = s_RestoreSceneViewRotation;
                    }
                    s_SceneView.Repaint();
                }

                Tools.current = s_RestoreTool;
                Tools.pivotMode = s_RestorePivotMode;
                Tools.pivotRotation = s_RestorePivotRotation;
                Selection.activeGameObject = s_RestoreSelection;
                if (s_HasRestoreCursorPosition)
                {
                    SetCursorPos(s_RestoreCursorPosition.X, s_RestoreCursorPosition.Y);
                }
                Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                    s_RestoreCameraDistanceSafeCeilingOverride;
                if (!s_RestoreSceneWasDirty && s_Scene.IsValid() && s_Scene.isLoaded)
                {
                    ClearSceneDirtinessForVerification(s_Scene);
                }
            }
            catch (Exception restoreException)
            {
                succeeded = false;
                message += "\nState restore failed: " + restoreException;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(runDirectory))
                {
                    Directory.CreateDirectory(runDirectory);
                    Report.AppendLine("result=" + (succeeded ? "PASS" : "FAIL"));
                    Report.AppendLine("message=" + message);
                    File.WriteAllText(
                        Path.Combine(runDirectory, "gizmo-gpu-final.txt"),
                        Report.ToString());
                }
            }
            catch (Exception reportException)
            {
                succeeded = false;
                message += "\nFinal report write failed: " + reportException;
            }

            ClearState();
            completion?.Invoke(succeeded, message);
        }

        private static void ClearState()
        {
            s_Completion = null;
            s_Scene = default;
            s_SceneView = null;
            s_Target = null;
            s_PoseTarget = null;
            s_ViewState = null;
            s_Phase = Phase.None;
            s_RemainingUpdates = 0;
            s_Deadline = 0.0;
            s_LayoutAttempts = 0;
            s_CandidateIndex = 0;
            s_ForwardGesture = false;
            s_ForwardCandidateAxis = '\0';
            s_LastMoveSignedDragPixels = 0.0f;
            s_PendingMoveSignedDragPixels = float.NaN;
            s_MoveReverseCorrectionCount = 0;
            s_MoveEvidenceBeforeLastDrag = null;
            s_AppliedScaleAxis = '\0';
            s_LastReverseScaleDragPixels = 0.0f;
            s_LastScaleSignedDragPixels = 0.0f;
            s_PendingScaleSignedDragPixels = float.NaN;
            s_ScaleReverseCorrectionCount = 0;
            s_ScalePoseBeforeLastDrag = null;
            s_CurrentTool = Tool.None;
            s_LastInputEvidence = null;
            s_RawMouseDownCount = 0;
            s_RawMouseDragCount = 0;
            s_RawMouseUpCount = 0;
            s_RunDirectory = null;
            s_Baseline = null;
            s_Forward = null;
            s_Restored = null;
            s_RestoreSelection = null;
            s_ViewState = null;
            s_HasRestoreCameraPosition = false;
            s_HasRestoreCursorPosition = false;
            Candidates.Clear();
            Report.Clear();
        }

        private static void ClearSceneDirtinessForVerification(Scene scene)
        {
            System.Reflection.MethodInfo method = typeof(EditorSceneManager).GetMethod(
                "ClearSceneDirtiness",
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);
            if (method == null)
            {
                throw new MissingMethodException(
                    typeof(EditorSceneManager).FullName,
                    "ClearSceneDirtiness");
            }
            method.Invoke(null, new object[] { scene });
        }

        private static bool IsFinite(Vector2 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y);
        }

        private static string ToolLabel(Tool tool)
        {
            return tool.ToString().ToLowerInvariant();
        }

        private static GameObject ResolveGizmoVerificationTarget(Scene scene)
        {
            // GalaxyのMoonは、共通F検証角では別IslandのEarthに完全遮蔽される場合があります。
            // ID passは対象単独maskを返せるため、遮蔽物の色をMoonの色と誤認しないよう、
            // G-05だけは同じAuthoring Lineup上で実際に前面表示されるEarthを操作します。
            // Moonの選択・F・Wheel契約は各専用acceptanceが引き続き実Moonで検証します。
            if (string.Equals(scene.name, "Galaxy", StringComparison.Ordinal))
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
                    for (int index = 0; index < descendants.Length; index++)
                    {
                        Transform universe = descendants[index];
                        if (!universe.gameObject.activeInHierarchy ||
                            !string.Equals(universe.name, "Universe", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        Transform lineup = universe.Find("Lineup");
                        Transform earth = lineup == null ? null : lineup.Find("Earth");
                        if (earth != null && earth.gameObject.activeInHierarchy)
                        {
                            return earth.gameObject;
                        }
                    }
                }
            }

            return InteractionStageFocusGpu.ResolveVerificationTarget(scene);
        }

        private static string HierarchyPath(Transform value)
        {
            if (value == null)
            {
                return "<none>";
            }
            string path = value.name;
            while (value.parent != null)
            {
                value = value.parent;
                path = value.name + "/" + path;
            }
            return path;
        }
    }
}
#endif
