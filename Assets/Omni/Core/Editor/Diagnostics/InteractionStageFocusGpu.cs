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
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 単純化したInteraction Stage上で、実KeyDown(F)からGPU上の対象Instanceまでを検証します。
    /// Galaxy固有の背景・重複名・Show切替を持ち込まず、最初に壊れる層を確定するためのゲートです。
    /// </summary>
    internal static class InteractionStageFocusGpu
    {
        private const int SettleUpdates = 6;
        private const int PostFocusStabilityUpdates = 10;
        private const float MaximumCentreErrorPixels = 4.0f;
        private const float MinimumNearApparentSizeRatio = 1.05f;
        private const float ForcedCameraDistanceCeiling = 25.0f;
        private const double OverallTimeoutSeconds = 120.0;
        private static readonly Omni.Logical.Scalar MaximumFarReturnDriftMetres =
            Omni.Logical.ScalarField.FromString("0.000000001");

        private enum Phase
        {
            None,
            FocusWindow,
            SendFirstFocus,
            VerifyFirstFocus,
            WaitForScreenPoint,
            SendClickMouseDown,
            SendClickMouseUp,
            VerifyClick,
            SendRepeatedFocus,
            VerifyRepeatedFocus,
            SendThirdFocus,
            VerifyThirdFocus,
            ResolveConfirmedMiss,
            SendMissMouseDown,
            SendMissMouseUp,
            VerifyMiss,
            SendReselect,
            VerifyReselect,
            ResolveHierarchyRow,
            SendHierarchyDoubleClick,
            VerifyHierarchyDoubleClick,
        }

        private static Action<bool, string> s_Completion;
        private static SceneView s_SceneView;
        private static GameObject s_Moon;
        private static GameObject s_RestoreSelection;
        private static OmniViewState s_ViewState;
        private static bool s_RestoreComparisonMode;
        private static Camera s_RestoreWarpCameraOverride;
        private static SceneViewWarpMode s_RestoreSceneViewMode;
        private static OmniMeshDisplayMode s_RestoreStandardDisplayMode;
        private static OmniMeshDisplayMode s_RestoreRadialDisplayMode;
        private static bool s_RestoreConnectionWireEnabled;
        private static bool s_RestoreNavigatorOverlayVisible;
        private static bool s_RestoreExploreFromSceneView;
        private static Omni.Logical.Position3 s_RestoreCameraPosition;
        private static bool s_HasRestoreCameraPosition;
        private static Quaternion s_RestoreSceneViewRotation;
        private static float s_RestoreSceneViewSize;
        private static float s_RestoreCameraDistanceSafeCeilingOverride;
        private static int s_FocusRevisionBefore;
        private static bool s_FirstOsInputResult;
        private static bool s_RepeatedOsInputResult;
        private static bool s_ThirdOsInputResult;
        private static bool s_ClickMouseDownResult;
        private static bool s_ClickMouseUpResult;
        private static bool s_MissMouseDownResult;
        private static bool s_MissMouseUpResult;
        private static bool s_ReselectOsInputResult;
        private static string s_ClickMouseDownEvidence;
        private static string s_ClickMouseUpEvidence;
        private static string s_MissMouseDownEvidence;
        private static string s_MissMouseUpEvidence;
        private static string s_ReselectEvidence;
        private static string s_FirstFocusEvidence;
        private static string s_RepeatedFocusEvidence;
        private static string s_ThirdFocusEvidence;
        private static string s_HierarchyDoubleClickEvidence;
        private static int s_ClickRevisionBefore;
        private static int s_MissRevisionBefore;
        private static int s_ReselectRevisionBefore;
        private static Vector2 s_MissPosition;
        private static bool s_MissProbeCompleted;
        private static string s_MissProbeDiagnostic;
        private static string s_ColorDiagnostic;
        private static string s_CapturePath;
        private static string s_NearCapturePath;
        private static string s_ThirdCapturePath;
        private static string s_TargetMaskPath;
        private static byte[] s_TargetMask;
        private static int s_TargetMaskWidth;
        private static int s_TargetMaskHeight;
        private static int s_RemainingUpdates;
        private static float s_FirstSize;
        private static float s_RepeatedSize;
        private static float s_ThirdSize;
        private static Omni.Logical.Scalar s_FirstSurfaceDistance;
        private static Omni.Logical.Scalar s_RepeatedSurfaceDistance;
        private static Omni.Logical.Scalar s_ThirdSurfaceDistance;
        private static Omni.Logical.Position3 s_FirstCameraPosition;
        private static Omni.Logical.Position3 s_ThirdCameraPosition;
        private static int s_FirstApparentDiameter;
        private static int s_RepeatedApparentDiameter;
        private static int s_ThirdApparentDiameter;
        private static Vector2 s_FirstProjectedCentre;
        private static Vector2 s_ThirdProjectedCentre;
        private static Vector2 s_TargetClickPosition;
        private static Vector2 s_HierarchyRowScreenPosition;
        private static Rect s_HierarchyRowInputRect;
        private static bool s_HierarchyRowReady;
        private static int s_HierarchyRowsObserved;
        private static string s_LastHierarchyRowObserved;
        private static int s_HierarchyFocusRevisionBefore;
        private static int s_HierarchyCallbackRevisionBefore;
        private static Vector2 s_PendingGuiPosition;
        private static Vector2 s_PhysicalScreenPosition;
        private static Phase s_PhaseAfterScreenPoint;
        private static bool s_ScreenPointReady;
        private static bool s_LastForegroundResult;
        private static uint s_LastSendInputCount;
        private static EditorApplication.CallbackFunction s_PointerPrimeUpdate;
        private static NativePoint s_RestoreCursorPosition;
        private static bool s_HasRestoreCursorPosition;
        private static bool s_BeforeMouseDownSeen;
        private static bool s_BeforeMouseUpSeen;
        private static Vector2 s_BeforeMouseDownPosition;
        private static Vector2 s_BeforeMouseUpPosition;
        private static Phase s_Phase;
        private static bool s_Running;
        private static double s_Deadline;
        // 外部入力で Unity を前面にした最初の成功から Finish までの、前面に関する観測窓です。
        private static OmniExternalInputObservationWindow s_ObservationWindow;
        // 観測の途中で assembly の再読み込みが始まり、打ち切った場合に true です。
        private static bool s_InterruptedByAssemblyReload;
        // Run が復元する値を保存した後だけ true です。保存前の Finish は Scene View・選択・設定を戻しません。
        private static bool s_HasRestoreState;
        // 観測の途中で崩れた前提の記録です（外部 F の後に描画や BRG が進まないまま検証した場合）。Finish の前提に入ります。
        private static readonly List<OmniObservationReport> s_RecordedPreconditions = new();
        // 観測の前提に使う Editor の環境と観測窓の端点を読む口です。テストだけが偽の値を返す口を渡します。
        private static OmniObservationSampler s_Sampler = OmniObservationSampler.Live;
        // 観測の間の Scene View Camera の描画の開始の回数です。
        private static OmniObservationRenderCounter s_RenderCounter;
        // 外部 F が完了した時点の描画回数と BRG の culling の値です。検証の前に描画が進んだことの前提に使います。
        private static OmniObservationWindowSample s_RenderWindowBegin;
        // この Scene の期待 backend が BRG で、外部 F の後に BRG の culling が進んだことも前提にする場合は true です。
        private static bool s_RequireBrgAdvance;
        // 現在の描画窓で BRG の前進を問う場合は true です（窓の開始の時点で決めます）。
        private static bool s_RenderWindowRequiresBrg;
        // 落ち着きの更新を終えても描画が始まっていない検証で、描画を待つ期限です（Editor の時刻、0 は未設定）。
        private static double s_RenderWaitDeadline;
        private const string ObserverName = nameof(InteractionStageFocusGpu);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            internal int X;
            internal int Y;
        }

        private const uint InputMouse = 0;
        private const uint MouseEventLeftDown = 0x0002;
        private const uint MouseEventLeftUp = 0x0004;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMouseInput
        {
            internal int Dx;
            internal int Dy;
            internal uint MouseData;
            internal uint Flags;
            internal uint Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct NativeInputUnion
        {
            [FieldOffset(0)] internal NativeMouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeInput
        {
            internal uint Type;
            internal NativeInputUnion Union;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr windowHandle);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(
            uint inputCount,
            [In] NativeInput[] inputs,
            int inputSize);

        internal static void Run(
            Action<bool, string> completion,
            bool allowLegacyForBrgStage = false)
        {
            // 観測の前提が崩れている場合は、例外（Failed と区別できない）ではなく Unavailable の完了を返します。
            if (s_Running)
            {
                CompleteUnavailable(
                    completion,
                    "Interaction Stage focus verification is already running.",
                    OmniObservationReason.ObservationAlreadyRunning);
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded ||
                !IsSupportedScene(scene))
            {
                CompleteUnavailable(
                    completion,
                    "Open S00, S01, S02, S04, S05, a generated Galaxy bisection Scene, " +
                    "or Galaxy before verification.",
                    OmniObservationReason.UnsupportedScene);
                return;
            }

            // Scene の集合と Play・コンパイルは、backend より先に確かめます（他の Scene が読み込まれた Editor の
            // backend の値は、段の観測の前提として意味を持たないためです）。
            SceneView sceneView = SceneView.lastActiveSceneView;
            OmniObservationReport editorPreconditions = OmniObservationPreconditions.Evaluate(
                ObserverName,
                OmniObservationEnvironmentReader.Capture(sceneView, includeOcclusion: false),
                new OmniObservationRequirements
                {
                    // 段階 Scene は単独で開いて観測します。他の Scene の物体が撮影に写らないことの前提です。
                    expectedScenePaths = IsStageSceneForObservation(scene)
                        ? new[] { DescribeObservedScenePath(scene) }
                        : null,
                    allowPlayMode = false,
                });
            if (!editorPreconditions.IsPassed)
            {
                completion?.Invoke(
                    false,
                    editorPreconditions.PrependMarker(
                        "Interaction Stage focus preconditions were not met: " +
                        editorPreconditions.detail));
                return;
            }

            RadialSceneBatchBackendMode expectedMode =
                ResolveExpectedBackendForTesting(scene, allowLegacyForBrgStage);
            if (RadialBatchRendererRegistry.Mode != expectedMode)
            {
                CompleteUnavailable(
                    completion,
                    $"{scene.name} requires backend={expectedMode}, actual=" +
                    $"{RadialBatchRendererRegistry.Mode}.",
                    OmniObservationReason.BackendMismatch);
                return;
            }

            if (sceneView == null || sceneView.camera == null)
            {
                CompleteUnavailable(
                    completion,
                    "The active Scene View is unavailable.",
                    OmniObservationReason.SceneViewUnavailable);
                return;
            }

            // ここから先は前提ではなく、段の fixture と製品の F フォーカスの経路の失敗です（Moon が段の Scene に無い、
            // Moon の論理 bounds を F の対象として解決できない、Scene View の状態を作れない）。
            GameObject moon = ResolveVerificationTarget(scene);
            if (moon == null ||
                !OmniApproachDriver.TryResolveApproachFocus(
                    moon, out Omni.Logical.Position3 _, out Omni.Logical.Scalar _))
            {
                CompleteFailed(
                    completion,
                    moon == null
                        ? $"{scene.name} has no active staged Moon."
                        : "The staged Moon logical bounds could not be resolved as the F focus target.");
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null)
            {
                CompleteFailed(completion, "Could not create staged Scene View state.");
                return;
            }
            if (!Omni.Logical.SceneViewViewportController.ResetFocusFrameCycleForTesting(sceneView))
            {
                CompleteFailed(completion, "Could not reset the independent F focus verification cycle.");
                return;
            }

            BeginObservation(completion, null, null);
            s_SceneView = sceneView;
            s_Moon = moon;
            s_RequireBrgAdvance = expectedMode == RadialSceneBatchBackendMode.BatchRendererGroup;
            // BeginObservation の後の例外は、必ず Finish で観測を閉じます（実行中の印と購読を残さないため）。観測を
            // 閉じた後の例外（完了の呼び出しの例外など）は、握りつぶさずに呼び出し元へ伝えます。
            try
            {
                StartVerification(sceneView, moon, state);
            }
            catch (Exception exception) when (s_Running)
            {
                Finish(false, "Interaction Stage focus setup failed: " + exception);
            }
        }

        private static void StartVerification(SceneView sceneView, GameObject moon, OmniViewState state)
        {
            s_RenderCounter = OmniObservationRenderCounter.Begin(sceneView.camera);
            s_RestoreSelection = Selection.activeGameObject;
            s_RestoreComparisonMode = state.ComparisonMode;
            s_RestoreWarpCameraOverride = state.WarpCameraOverride;
            s_RestoreSceneViewMode = state.SceneViewMode;
            s_RestoreStandardDisplayMode = state.StandardDisplayMode;
            s_RestoreRadialDisplayMode = state.RadialDisplayMode;
            s_RestoreConnectionWireEnabled = state.ConnectionWireEnabled;
            s_RestoreExploreFromSceneView = state.ExploreFromSceneView;
            s_RestoreNavigatorOverlayVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            s_RestoreSceneViewRotation = sceneView.rotation;
            s_RestoreSceneViewSize = sceneView.size;
            s_RestoreCameraDistanceSafeCeilingOverride =
                Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting;
            s_ViewState = state;
            s_HasRestoreState = true;
            Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                ForcedCameraDistanceCeiling;
            s_HasRestoreCameraPosition =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out s_RestoreCameraPosition);
            s_HasRestoreCursorPosition = GetCursorPos(out s_RestoreCursorPosition);
            s_BeforeMouseDownSeen = false;
            s_BeforeMouseUpSeen = false;
            s_ThirdOsInputResult = false;
            s_ThirdFocusEvidence = null;
            s_HierarchyDoubleClickEvidence = null;
            s_NearCapturePath = null;
            s_ThirdCapturePath = null;
            s_BeforeMouseDownPosition = default;
            s_BeforeMouseUpPosition = default;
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
            // 対象クリックと今回の回帰対象である自己中心Fを、直前Scene Viewの保存状態に
            // 依存させず同じ実入力経路で検証します。終了時には元のView固有状態へ戻します。
            state.ExploreFromSceneView = true;
            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(sceneView, true);
            // Fは回転維持が製品契約なので、検証開始角が直前Sceneの操作履歴に依存すると、
            // Galaxyの別Show用オブジェクトが偶然Moonを遮蔽して結果が非決定になります。
            // 全Stage共通の固定視線をセットアップし、その回転を実KeyDown(F)が維持することを
            // VerifyCentredMoonで確認します。製品操作の合格証拠は引き続き外部SendInputです。
            sceneView.rotation =
                OmniSceneViewVerification.DeterministicTargetFocusRotation;
            Selection.activeGameObject = moon;
            Begin(Phase.FocusWindow, 2);
        }

        private static void Tick()
        {
            try
            {
                TickCore();
            }
            // 観測を閉じた後の例外（完了の呼び出しの例外など）は、握りつぶさずに Editor の更新へ伝えます。
            catch (Exception exception) when (s_Running)
            {
                Finish(
                    false,
                    $"Interaction Stage phase {s_Phase} threw an exception: {exception}");
            }
        }

        private static void TickCore()
        {
            if (!s_Running || s_SceneView == null || s_SceneView.camera == null)
            {
                Finish(false, "Scene View closed during Interaction Stage verification.");
                return;
            }

            s_SceneView.Repaint();
            if (s_Phase == Phase.ResolveHierarchyRow)
            {
                // HierarchyはScene Viewとは別のGUIViewです。Editor更新だけでは行GUIが
                // 再評価されない場合があるため、画面座標を得るまでは明示的に再描画します。
                TryCaptureNewHierarchyRowScreenPoint();
                EditorApplication.RepaintHierarchyWindow();
            }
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
                    Begin(Phase.SendFirstFocus, 2);
                    break;
                case Phase.SendFirstFocus:
                    s_FocusRevisionBefore = OmniInvariantMonitor.FocusFrameAppliedRevision;
                    RequestExternalFocus(
                        (succeeded, evidence) =>
                        {
                            s_FirstOsInputResult = succeeded;
                            s_FirstFocusEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(false, "External KeyDown/KeyUp(F) failed: " + evidence);
                                return;
                            }
                            BeginRenderWindow();
                            Begin(Phase.VerifyFirstFocus, PostFocusStabilityUpdates);
                        });
                    break;
                case Phase.VerifyFirstFocus:
                    if (!EnsureRenderedSinceFocus("first F"))
                    {
                        return;
                    }
                    if (!VerifyCentredMoon(out s_FirstProjectedCentre, out string firstFailure))
                    {
                        Finish(false, firstFailure);
                        return;
                    }
                    s_FirstSize = s_SceneView.size;
                    string firstDistanceFailure = null;
                    if (!CaptureTargetMask(out string firstMaskFailure) ||
                        !TryMeasureTargetMask(
                            out s_FirstApparentDiameter, out int _, out int _) ||
                        !TryMeasureSurfaceDistance(
                            out s_FirstSurfaceDistance, out firstDistanceFailure) ||
                        !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out s_FirstCameraPosition))
                    {
                        Finish(
                            false,
                            firstMaskFailure ?? firstDistanceFailure ??
                            "The first F target mask or logical camera was unavailable.");
                        return;
                    }
                    // このStageのMoonは1e12m級です。ここでOverlayを隠してUnity標準表示へ
                    // 戻すと、論理位置が物理Scene View pivotへ露出してUnity内部のfar-plane
                    // 投影警告を検証自身が作ります。Overlay表示/非表示の組合せは安全域内の
                    // FocusCycle_MatrixPreservesFarNearFarAcrossOverlayCameraAndInputで検証し、
                    // 巨大座標の実OS入力/GPU受入はRadial表示のままfar→near→farを確認します。
                    Begin(Phase.SendRepeatedFocus, 2);
                    break;
                case Phase.WaitForScreenPoint:
                    if (!s_ScreenPointReady)
                    {
                        Finish(
                            false,
                            $"Could not resolve Scene View GUI position " +
                            $"{s_PendingGuiPosition} to a physical screen point.");
                        return;
                    }
                    Begin(s_PhaseAfterScreenPoint, 1);
                    break;
                case Phase.SendClickMouseDown:
                    RequestExternalMouse(
                        OmniExternalInputKind.MouseClick,
                        (succeeded, evidence) =>
                        {
                            s_ClickMouseDownResult = succeeded;
                            s_ClickMouseUpResult = succeeded;
                            s_ClickMouseDownEvidence = evidence;
                            s_ClickMouseUpEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(
                                    false,
                                    "External Moon click failed: " + evidence +
                                    $", rawDown={s_BeforeMouseDownSeen}/" +
                                    $"{s_BeforeMouseDownPosition}, hotControl=" +
                                    $"{GUIUtility.hotControl}, control=" +
                                    $"{(Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic)}");
                                return;
                            }
                            Begin(Phase.VerifyClick, SettleUpdates);
                        });
                    break;
                case Phase.SendClickMouseUp:
                    RequestExternalMouse(
                        OmniExternalInputKind.MouseUp,
                        (succeeded, evidence) =>
                        {
                            s_ClickMouseUpResult = succeeded;
                            s_ClickMouseUpEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(false, "External Moon MouseUp failed: " + evidence);
                                return;
                            }
                            Begin(Phase.VerifyClick, SettleUpdates);
                        });
                    break;
                case Phase.VerifyClick:
                    if (OmniInvariantMonitor.SelectionClickAppliedRevision <=
                            s_ClickRevisionBefore ||
                        !ReferenceEquals(
                            FindNamedAncestor(Selection.activeGameObject, "Moon"),
                            s_Moon) ||
                        GUIUtility.hotControl != 0)
                    {
                        Finish(
                            false,
                            $"Actual staged click did not select Moon: " +
                            $"position={s_TargetClickPosition}, screen={s_PhysicalScreenPosition}, " +
                            $"foreground={s_LastForegroundResult}, sendInput={s_LastSendInputCount}, osInput=" +
                            $"{s_ClickMouseDownResult}/{s_ClickMouseUpResult}, " +
                            $"externalDown={s_ClickMouseDownEvidence}, " +
                            $"externalUp={s_ClickMouseUpEvidence}, " +
                            $"revision={s_ClickRevisionBefore}->" +
                            $"{OmniInvariantMonitor.SelectionClickAppliedRevision}, " +
                            $"selection={HierarchyPath(Selection.activeTransform)}, " +
                            $"before=down({s_BeforeMouseDownSeen}," +
                            $"{s_BeforeMouseDownPosition})/up({s_BeforeMouseUpSeen}," +
                            $"{s_BeforeMouseUpPosition}), " +
                            $"hotControl={GUIUtility.hotControl}, control=" +
                            $"{(Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic)}.");
                        return;
                    }
                    if (!OmniInvariantMonitor.TryGetLastResult(
                            OmniInvariantId.SelectionOutlinePresented,
                            out OmniInvariantResult outline) ||
                        !outline.Ok || outline.Skipped)
                    {
                        Finish(false, "Staged Moon selection outline was not presented after click.");
                        return;
                    }
                    Begin(Phase.SendRepeatedFocus, 2);
                    break;
                case Phase.SendRepeatedFocus:
                    s_FocusRevisionBefore = OmniInvariantMonitor.FocusFrameAppliedRevision;
                    RequestExternalFocus(
                        (succeeded, evidence) =>
                        {
                            s_RepeatedOsInputResult = succeeded;
                            s_RepeatedFocusEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(false, "Repeated external F failed: " + evidence);
                                return;
                            }
                            BeginRenderWindow();
                            Begin(Phase.VerifyRepeatedFocus, PostFocusStabilityUpdates);
                        });
                    break;
                case Phase.VerifyRepeatedFocus:
                    if (!EnsureRenderedSinceFocus("repeated F"))
                    {
                        return;
                    }
                    if (!VerifyCentredMoon(out Vector2 repeatedCentre, out string repeatedFailure))
                    {
                        Finish(false, repeatedFailure);
                        return;
                    }
                    s_RepeatedSize = s_SceneView.size;
                    string repeatedDistanceFailure = null;
                    if (!CaptureTargetMask(out string maskFailure) ||
                        !TryMeasureTargetMask(
                            out s_RepeatedApparentDiameter, out int _, out int _) ||
                        !TryMeasureSurfaceDistance(
                            out s_RepeatedSurfaceDistance, out repeatedDistanceFailure))
                    {
                        Finish(false, maskFailure ?? repeatedDistanceFailure ??
                            "The repeated F target mask was empty.");
                        return;
                    }
                    bool hasFocusState =
                        Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                            s_SceneView, out GameObject framedTarget, out bool nearFrameApplied);
                    if (!float.IsFinite(s_RepeatedSize) || s_RepeatedSize <= 0.0f ||
                        !hasFocusState || !nearFrameApplied ||
                        !ReferenceEquals(framedTarget, s_Moon) ||
                        s_RepeatedSurfaceDistance.IsNegative ||
                        s_RepeatedSurfaceDistance >= s_FirstSurfaceDistance ||
                        s_RepeatedApparentDiameter <
                            s_FirstApparentDiameter * MinimumNearApparentSizeRatio ||
                        Vector2.Distance(repeatedCentre, s_FirstProjectedCentre) > 0.5f)
                    {
                        Finish(
                            false,
                            $"Repeated F did not apply a visible, outside-surface near frame: " +
                            $"state={hasFocusState}/{nearFrameApplied}/" +
                            $"{HierarchyPath(framedTarget?.transform)}, " +
                            $"size={s_FirstSize:G9}->{s_RepeatedSize:G9}, " +
                            $"surface={s_FirstSurfaceDistance}->{s_RepeatedSurfaceDistance}, " +
                            $"diameter={s_FirstApparentDiameter}->{s_RepeatedApparentDiameter}px, " +
                            $"centre={s_FirstProjectedCentre}->{repeatedCentre}, " +
                            $"event={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}.");
                        return;
                    }

                    string path = Path.GetFullPath(Path.Combine(
                        Application.dataPath,
                        "..",
                        "Temp",
                        "InteractionStages",
                        SceneManager.GetActiveScene().name + "_focus_near.png"));
                    OmniSceneViewCapture.Begin(
                        path,
                        (ok, message) =>
                        {
                            string colorDiagnostic = "capture-failed";
                            bool colorVisible = ok &&
                                ValidateTargetColor(path, out colorDiagnostic);
                            if (!colorVisible)
                            {
                                Finish(
                                    false,
                                    ok
                                        ? $"GPU ID hit Moon but real color target pixels were absent: " +
                                          $"{colorDiagnostic}, forward={DescribeForwardState()}, " +
                                          $"capture={path}"
                                        : message);
                                return;
                            }

                            s_ColorDiagnostic = colorDiagnostic;
                            s_NearCapturePath = path;
                            Begin(Phase.SendThirdFocus, 2);
                        });
                    break;
                case Phase.SendThirdFocus:
                    s_FocusRevisionBefore = OmniInvariantMonitor.FocusFrameAppliedRevision;
                    RequestExternalFocus(
                        (succeeded, evidence) =>
                        {
                            s_ThirdOsInputResult = succeeded;
                            s_ThirdFocusEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(false, "Third external F failed: " + evidence);
                                return;
                            }
                            BeginRenderWindow();
                            Begin(Phase.VerifyThirdFocus, PostFocusStabilityUpdates);
                        });
                    break;
                case Phase.VerifyThirdFocus:
                    if (!EnsureRenderedSinceFocus("third F"))
                    {
                        return;
                    }
                    if (!VerifyCentredMoon(
                            out s_ThirdProjectedCentre, out string thirdFailure))
                    {
                        Finish(false, thirdFailure);
                        return;
                    }
                    s_ThirdSize = s_SceneView.size;
                    string thirdDistanceFailure = null;
                    if (!CaptureTargetMask(out string thirdMaskFailure) ||
                        !TryMeasureTargetMask(
                            out s_ThirdApparentDiameter, out int _, out int _) ||
                        !TryMeasureSurfaceDistance(
                            out s_ThirdSurfaceDistance, out thirdDistanceFailure) ||
                        !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            s_SceneView, out s_ThirdCameraPosition))
                    {
                        Finish(
                            false,
                            thirdMaskFailure ?? thirdDistanceFailure ??
                            "The third F target mask or logical camera was unavailable.");
                        return;
                    }
                    bool hasThirdFocusState =
                        Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                            s_SceneView,
                            out GameObject thirdFramedTarget,
                            out bool thirdNearFrameApplied);
                    float sizeTolerance = Mathf.Max(
                        1.0e-5f,
                        Mathf.Abs(s_FirstSize) * 1.0e-5f);
                    bool logicalFarReturn =
                        IsFarReturnWithinToleranceForTesting(
                            s_FirstCameraPosition,
                            s_ThirdCameraPosition,
                            s_FirstSurfaceDistance,
                            s_ThirdSurfaceDistance,
                            out Omni.Logical.Scalar cameraDrift,
                            out Omni.Logical.Scalar surfaceDrift);
                    bool thirdFarReturn =
                        float.IsFinite(s_ThirdSize) && s_ThirdSize > 0.0f &&
                        hasThirdFocusState && !thirdNearFrameApplied &&
                        ReferenceEquals(thirdFramedTarget, s_Moon) &&
                        logicalFarReturn &&
                        Mathf.Abs(s_ThirdSize - s_FirstSize) <= sizeTolerance &&
                        Math.Abs(s_ThirdApparentDiameter - s_FirstApparentDiameter) <= 1 &&
                        Vector2.Distance(
                            s_ThirdProjectedCentre, s_FirstProjectedCentre) <= 0.5f;
                    if (!thirdFarReturn)
                    {
                        Finish(
                            false,
                            $"Third F did not return to the first stable far frame: " +
                            $"state={hasThirdFocusState}/{thirdNearFrameApplied}/" +
                            $"{HierarchyPath(thirdFramedTarget?.transform)}, " +
                            $"camera={s_FirstCameraPosition}->{s_ThirdCameraPosition}, " +
                            $"cameraDrift={cameraDrift}, surfaceDrift={surfaceDrift}, " +
                            $"logicalTolerance={MaximumFarReturnDriftMetres}, " +
                            $"size={s_FirstSize:G9}->{s_ThirdSize:G9} " +
                            $"(tolerance={sizeTolerance:G9}), " +
                            $"surface={s_FirstSurfaceDistance}->{s_ThirdSurfaceDistance}, " +
                            $"diameter={s_FirstApparentDiameter}->{s_ThirdApparentDiameter}px, " +
                            $"centre={s_FirstProjectedCentre}->{s_ThirdProjectedCentre}, " +
                            $"event={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}.");
                        return;
                    }

                    string thirdPath = Path.GetFullPath(Path.Combine(
                        Application.dataPath,
                        "..",
                        "Temp",
                        "InteractionStages",
                        SceneManager.GetActiveScene().name + "_focus_far_return.png"));
                    OmniSceneViewCapture.Begin(
                        thirdPath,
                        (ok, message) =>
                        {
                            string colorDiagnostic = "capture-failed";
                            bool colorVisible = ok &&
                                ValidateTargetColor(thirdPath, out colorDiagnostic);
                            if (!colorVisible)
                            {
                                Finish(
                                    false,
                                    ok
                                        ? $"Third far-return GPU image lost target pixels: " +
                                          $"{colorDiagnostic}, capture={thirdPath}"
                                        : message);
                                return;
                            }

                            s_ColorDiagnostic = colorDiagnostic;
                            s_CapturePath = thirdPath;
                            s_ThirdCapturePath = thirdPath;
                            BeginHierarchyDoubleClickVerification();
                        });
                    break;
                case Phase.ResolveConfirmedMiss:
                    if (!s_MissProbeCompleted || !float.IsFinite(s_MissPosition.x) ||
                        !float.IsFinite(s_MissPosition.y))
                    {
                        Finish(
                            false,
                            "No point jointly empty in GPU and Unity Picking exists in the staged " +
                            $"Scene View: {s_MissProbeDiagnostic}");
                        return;
                    }
                    s_MissRevisionBefore =
                        OmniInvariantMonitor.SelectionClickAppliedRevision;
                    s_PendingGuiPosition = s_MissPosition;
                    Begin(Phase.SendMissMouseDown, 1);
                    break;
                case Phase.SendMissMouseDown:
                    RequestExternalMouse(
                        OmniExternalInputKind.MouseClick,
                        (succeeded, evidence) =>
                        {
                            s_MissMouseDownResult = succeeded;
                            s_MissMouseUpResult = succeeded;
                            s_MissMouseDownEvidence = evidence;
                            s_MissMouseUpEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(false, "External Miss click failed: " + evidence);
                                return;
                            }
                            Begin(Phase.VerifyMiss, SettleUpdates);
                        });
                    break;
                case Phase.SendMissMouseUp:
                    RequestExternalMouse(
                        OmniExternalInputKind.MouseUp,
                        (succeeded, evidence) =>
                        {
                            s_MissMouseUpResult = succeeded;
                            s_MissMouseUpEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(false, "External Miss MouseUp failed: " + evidence);
                                return;
                            }
                            Begin(Phase.VerifyMiss, SettleUpdates);
                        });
                    break;
                case Phase.VerifyMiss:
                    if (OmniInvariantMonitor.SelectionClickAppliedRevision <=
                            s_MissRevisionBefore ||
                        Selection.activeGameObject != null ||
                        GUIUtility.hotControl != 0)
                    {
                        Finish(
                            false,
                            $"Actual staged Miss did not clear selection: " +
                            $"position={s_MissPosition}, screen={s_PhysicalScreenPosition}, " +
                            $"foreground={s_LastForegroundResult}, sendInput={s_LastSendInputCount}, osInput=" +
                            $"{s_MissMouseDownResult}/{s_MissMouseUpResult}, " +
                            $"externalDown={s_MissMouseDownEvidence}, " +
                            $"externalUp={s_MissMouseUpEvidence}, " +
                            $"revision={s_MissRevisionBefore}->" +
                            $"{OmniInvariantMonitor.SelectionClickAppliedRevision}, " +
                            $"selection={HierarchyPath(Selection.activeTransform)}, " +
                            $"missProbe={s_MissProbeDiagnostic}, " +
                            $"hotControl={GUIUtility.hotControl}, control=" +
                            $"{(Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic)}.");
                        return;
                    }
                    s_ReselectRevisionBefore =
                        OmniInvariantMonitor.SelectionClickAppliedRevision;
                    if (!TryFindUnobstructedTargetPoint(out s_TargetClickPosition))
                    {
                        Finish(
                            false,
                            "The near-frame Moon had no GPU-confirmed point for actual " +
                            "reselection after the Miss contract was verified.");
                        return;
                    }
                    s_PendingGuiPosition = s_TargetClickPosition;
                    Begin(Phase.SendReselect, 1);
                    break;
                case Phase.SendReselect:
                    RequestExternalMouse(
                        OmniExternalInputKind.MouseClick,
                        (succeeded, evidence) =>
                        {
                            s_ReselectOsInputResult = succeeded;
                            s_ReselectEvidence = evidence;
                            if (!succeeded)
                            {
                                Finish(
                                    false,
                                    "External Moon reselection failed after Miss: " + evidence);
                                return;
                            }
                            Begin(Phase.VerifyReselect, SettleUpdates);
                        });
                    break;
                case Phase.VerifyReselect:
                    if (OmniInvariantMonitor.SelectionClickAppliedRevision <=
                            s_ReselectRevisionBefore ||
                        !ReferenceEquals(
                            FindNamedAncestor(Selection.activeGameObject, "Moon"),
                            s_Moon) ||
                        GUIUtility.hotControl != 0 ||
                        !OmniInvariantMonitor.TryGetLastResult(
                            OmniInvariantId.SelectionOutlinePresented,
                            out OmniInvariantResult reselectOutline) ||
                        !reselectOutline.Ok || reselectOutline.Skipped)
                    {
                        Finish(
                            false,
                            $"Actual Moon reselection after Miss did not restore selection " +
                            $"and outline: position={s_TargetClickPosition}, " +
                            $"osInput={s_ReselectOsInputResult}, " +
                            $"evidence={s_ReselectEvidence}, revision=" +
                            $"{s_ReselectRevisionBefore}->" +
                            $"{OmniInvariantMonitor.SelectionClickAppliedRevision}, " +
                            $"selection={HierarchyPath(Selection.activeTransform)}, " +
                            $"hotControl={GUIUtility.hotControl}.");
                        return;
                    }
                    Begin(Phase.SendThirdFocus, 2);
                    break;
                case Phase.ResolveHierarchyRow:
                    EditorApplication.hierarchyWindowItemByEntityIdOnGUI -=
                        CaptureHierarchyRowScreenPoint;
                    if (!s_HierarchyRowReady)
                    {
                        Finish(
                            false,
                            "The selected Moon hierarchy row did not expose a physical screen " +
                            $"point: rowsObserved={s_HierarchyRowsObserved}, " +
                            $"lastRow={s_LastHierarchyRowObserved ?? "<none>"}, " +
                            $"targetEntity={EntityId.ToULong(s_Moon.GetEntityId())}.");
                        return;
                    }
                    Begin(Phase.SendHierarchyDoubleClick, 1);
                    break;
                case Phase.SendHierarchyDoubleClick:
                    OmniExternalInputBridge.RequestEditorWindowDoubleClick(
                        s_SceneView,
                        s_HierarchyRowInputRect,
                        s_HierarchyRowScreenPosition,
                        GuardExternalCallback(
                            "hierarchy double click",
                            (succeeded, evidence) =>
                            {
                                s_HierarchyDoubleClickEvidence = evidence;
                                if (!succeeded)
                                {
                                    Finish(
                                        false,
                                        "External Hierarchy double click failed: " + evidence);
                                    return;
                                }
                                Begin(
                                    Phase.VerifyHierarchyDoubleClick,
                                    PostFocusStabilityUpdates);
                            }));
                    break;
                case Phase.VerifyHierarchyDoubleClick:
                    bool hasHierarchyFocusState =
                        Omni.Logical.SceneViewViewportController.TryGetFocusFrameStateForTesting(
                            s_SceneView,
                            out GameObject hierarchyFramedTarget,
                            out bool hierarchyNearFrameApplied);
                    int hierarchyFocusRevision =
                        OmniInvariantMonitor.FocusFrameAppliedRevision;
                    int hierarchyCallbackRevision =
                        Omni.Logical.SceneViewViewportController
                            .HierarchyDoubleClickObservedRevision;
                    if (hierarchyFocusRevision != s_HierarchyFocusRevisionBefore + 1 ||
                        hierarchyCallbackRevision != s_HierarchyCallbackRevisionBefore + 1 ||
                        !hasHierarchyFocusState || !hierarchyNearFrameApplied ||
                        !ReferenceEquals(hierarchyFramedTarget, s_Moon) ||
                        !ReferenceEquals(
                            FindNamedAncestor(Selection.activeGameObject, "Moon"),
                            s_Moon))
                    {
                        Finish(
                            false,
                            "Physical Hierarchy double click did not apply exactly one near " +
                            $"focus: focusRevision={s_HierarchyFocusRevisionBefore}->" +
                            $"{hierarchyFocusRevision}, callbackRevision=" +
                            $"{s_HierarchyCallbackRevisionBefore}->{hierarchyCallbackRevision}, " +
                            $"state={hasHierarchyFocusState}/{hierarchyNearFrameApplied}/" +
                            $"{HierarchyPath(hierarchyFramedTarget?.transform)}, selection=" +
                            $"{HierarchyPath(Selection.activeTransform)}, evidence=" +
                            $"{s_HierarchyDoubleClickEvidence}.");
                        return;
                    }
                    FinishSuccessfulVerification();
                    break;
            }
        }

        private static void BeginHierarchyDoubleClickVerification()
        {
            s_HierarchyRowReady = false;
            s_HierarchyRowScreenPosition = default;
            s_HierarchyRowInputRect = default;
            s_HierarchyRowsObserved = 0;
            s_LastHierarchyRowObserved = null;
            s_HierarchyFocusRevisionBefore =
                OmniInvariantMonitor.FocusFrameAppliedRevision;
            s_HierarchyCallbackRevisionBefore =
                Omni.Logical.SceneViewViewportController
                    .HierarchyDoubleClickObservedRevision;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI -=
                CaptureHierarchyRowScreenPoint;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI +=
                CaptureHierarchyRowScreenPoint;
            Selection.activeGameObject = s_Moon;
            EditorGUIUtility.PingObject(s_Moon);
            EditorApplication.RepaintHierarchyWindow();
            Begin(Phase.ResolveHierarchyRow, SettleUpdates);
        }

        private static void TryCaptureNewHierarchyRowScreenPoint()
        {
            if (!s_Running || s_HierarchyRowReady || s_Moon == null)
            {
                return;
            }

            foreach (HierarchyWindow window in Resources.FindObjectsOfTypeAll<HierarchyWindow>())
            {
                if (window == null)
                {
                    continue;
                }

                List<HierarchyViewItem> items =
                    window.rootVisualElement.Query<HierarchyViewItem>().ToList();
                foreach (HierarchyViewItem item in items)
                {
                    HierarchyView view = item?.View;
                    Hierarchy hierarchy = view?.Source;
                    if (item == null || hierarchy == null)
                    {
                        continue;
                    }

                    HierarchyNode node = item.Node;
                    EntityId entityId = hierarchy.GetEntityIdFromNode(node);
                    UnityEngine.Object rowObject = EditorUtility.EntityIdToObject(entityId);
                    s_HierarchyRowsObserved++;
                    s_LastHierarchyRowObserved = rowObject == null
                        ? $"<null>/{EntityId.ToULong(entityId)}"
                        : $"{rowObject.name}/{rowObject.GetType().Name}/" +
                          $"{EntityId.ToULong(entityId)}";
                    if (!ReferenceEquals(rowObject, s_Moon))
                    {
                        continue;
                    }

                    Vector2 screenPoint = window.position.position + item.worldBound.center;
                    if (!float.IsFinite(screenPoint.x) || !float.IsFinite(screenPoint.y))
                    {
                        continue;
                    }

                    s_HierarchyRowScreenPosition = screenPoint;
                    s_HierarchyRowInputRect = new Rect(
                        screenPoint.x - 4.0f,
                        screenPoint.y - 4.0f,
                        8.0f,
                        8.0f);
                    s_HierarchyRowReady = true;
                    return;
                }
            }
        }

        private static void CaptureHierarchyRowScreenPoint(EntityId entityId, Rect rowRect)
        {
            if (!s_Running || s_HierarchyRowReady)
            {
                return;
            }

            UnityEngine.Object rowObject = EditorUtility.EntityIdToObject(entityId);
            s_HierarchyRowsObserved++;
            s_LastHierarchyRowObserved = rowObject == null
                ? $"<null>/{EntityId.ToULong(entityId)}"
                : $"{rowObject.name}/{rowObject.GetType().Name}/" +
                  $"{EntityId.ToULong(entityId)}";
            if (!ReferenceEquals(rowObject, s_Moon))
            {
                return;
            }

            Vector2 screenPoint = GUIUtility.GUIToScreenPoint(rowRect.center);
            if (!float.IsFinite(screenPoint.x) || !float.IsFinite(screenPoint.y))
            {
                return;
            }

            s_HierarchyRowScreenPosition = screenPoint;
            s_HierarchyRowInputRect = new Rect(
                screenPoint.x - 4.0f,
                screenPoint.y - 4.0f,
                8.0f,
                8.0f);
            s_HierarchyRowReady = true;
        }

        private static void FinishSuccessfulVerification()
        {
            if (!TrySaveTargetMask(
                    out string maskPath,
                    out string savedMaskFailure))
            {
                Finish(
                    false,
                    "Actual input passed, but its GPU target ID mask could not be " +
                    "preserved as same-run evidence: " + savedMaskFailure);
                return;
            }

            s_TargetMaskPath = maskPath;
            Finish(
                true,
                $"Interaction Stage focus GPU verification: PASS, " +
                $"scene={SceneManager.GetActiveScene().name}, " +
                $"target={HierarchyPath(s_Moon.transform)}, " +
                $"centre={s_FirstProjectedCentre}, " +
                $"far/near/farSize={s_FirstSize:G9}/{s_RepeatedSize:G9}/" +
                $"{s_ThirdSize:G9}, " +
                $"far/near/farSurface={s_FirstSurfaceDistance}/" +
                $"{s_RepeatedSurfaceDistance}/{s_ThirdSurfaceDistance}, " +
                $"far/near/farDiameter=" +
                $"{s_FirstApparentDiameter}/{s_RepeatedApparentDiameter}/" +
                $"{s_ThirdApparentDiameter}px, " +
                $"focusOsInput={s_FirstOsInputResult}/" +
                $"{s_RepeatedOsInputResult}/{s_ThirdOsInputResult}, " +
                $"thirdFocusOsInput={s_ThirdOsInputResult}, thirdFarReturn=True, " +
                $"farReturnLogicalTolerance={MaximumFarReturnDriftMetres}, " +
                $"stabilityRepaints={PostFocusStabilityUpdates}, " +
                $"focusEvidence=[{s_FirstFocusEvidence}] / " +
                $"[{s_RepeatedFocusEvidence}] / [{s_ThirdFocusEvidence}], " +
                $"nearCapture={s_NearCapturePath}, " +
                $"farReturnCapture={s_ThirdCapturePath}, clickOsInput=" +
                $"{s_ClickMouseDownResult}/{s_ClickMouseUpResult}, " +
                $"miss={s_MissPosition}/" +
                $"{s_MissMouseDownResult}/{s_MissMouseUpResult}, " +
                $"reselect={s_ReselectOsInputResult}/[{s_ReselectEvidence}], " +
                $"hierarchyDoubleClick=[{s_HierarchyDoubleClickEvidence}], " +
                $"color={s_ColorDiagnostic}, capture={s_CapturePath}, " +
                $"targetMask={s_TargetMaskPath}");
        }

        private static bool VerifyCentredMoon(out Vector2 projectedCentre, out string failure)
        {
            projectedCentre = Vector2.zero;
            failure = null;
            if (OmniInvariantMonitor.FocusFrameAppliedRevision <= s_FocusRevisionBefore)
            {
                bool vetoed = RadialGlobalRenderSystem.TryGetViewportVeto(
                    out string vetoReason);
                failure =
                    $"Actual KeyDown(F) did not produce FocusFrameApplied: " +
                    $"osInput={s_FirstOsInputResult}/{s_RepeatedOsInputResult}/" +
                    $"{s_ThirdOsInputResult}, " +
                    $"mode={s_ViewState?.SceneViewMode}, " +
                    $"virtual={(Omni.Logical.SceneViewViewportController.UsesVirtualViewport(s_SceneView))}, " +
                    $"veto={vetoed}:{vetoReason ?? "<none>"}, " +
                    $"event={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}.";
                return false;
            }

            if (OmniInvariantMonitor.FocusFrameAppliedRevision != s_FocusRevisionBefore + 1)
            {
                failure =
                    $"One physical F produced multiple focus transitions: " +
                    $"revision={s_FocusRevisionBefore}->" +
                    $"{OmniInvariantMonitor.FocusFrameAppliedRevision}, " +
                    $"event={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}.";
                return false;
            }

            GameObject selectedMoon =
                FindNamedAncestor(Selection.activeGameObject, "Moon");
            float rotationErrorDegrees = Quaternion.Angle(
                s_SceneView.rotation,
                OmniSceneViewVerification.DeterministicTargetFocusRotation);
            if (!ReferenceEquals(selectedMoon, s_Moon) ||
                rotationErrorDegrees > 1.0e-3f ||
                GUIUtility.hotControl != 0)
            {
                failure =
                    $"F did not preserve selection, rotation, or input ownership: " +
                    $"selection={HierarchyPath(Selection.activeTransform)}, " +
                    $"expected={HierarchyPath(s_Moon.transform)}, " +
                    $"rotationError={rotationErrorDegrees:G9}deg, " +
                    $"hotControl={GUIUtility.hotControl}, " +
                    $"event={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}.";
                return false;
            }

            if (!OmniApproachDriver.TryResolveApproachFocus(
                    s_Moon, out Omni.Logical.Position3 target, out Omni.Logical.Scalar radius) ||
                !OmniNavigationProjection.TryProject(
                    s_SceneView, s_ViewState, target,
                    out Vector3 _, out projectedCentre, out float depth) || depth <= 0.0f)
            {
                failure = "Staged Moon could not be projected after F.";
                return false;
            }

            Vector2 viewportCentre = new(
                s_SceneView.camera.pixelWidth * 0.5f,
                s_SceneView.camera.pixelHeight * 0.5f);
            float centreError = Vector2.Distance(projectedCentre, viewportCentre);
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(s_SceneView.camera);
            OmniSelfCenteredRadialGpuPicker.PickResult pick =
                OmniSelfCenteredRadialGpuPicker.TryPickDetailed(
                    s_SceneView, in context, viewportCentre);
            if (centreError > MaximumCentreErrorPixels ||
                pick.Status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !ReferenceEquals(FindNamedAncestor(pick.Hit, "Moon"), s_Moon))
            {
                var fullHits = new List<GameObject>();
                var authoringCandidates = new List<Renderer>();
                OmniSelfCenteredRadialGpuPicker
                    .CollectAuthoringPickCandidatesForTesting(authoringCandidates);
                bool hasSnapshot = RadialViewRegistry.TryGetLatest(
                    s_SceneView.camera.GetEntityId(),
                    out Omni.Rendering.Radial.ViewSnapshot pickerSnapshot);
                string authoringNames = string.Join(",", authoringCandidates.ConvertAll(
                    candidate => DescribeAuthoringCandidate(
                        candidate, in context, hasSnapshot, in pickerSnapshot)));
                OmniSelfCenteredRadialGpuPicker.PickStatus fullStatus =
                    OmniSelfCenteredRadialGpuPicker.TryPickRect(
                        s_SceneView,
                        in context,
                        new Rect(
                            0.0f,
                            0.0f,
                            s_SceneView.camera.pixelWidth,
                            s_SceneView.camera.pixelHeight),
                        fullHits);
                string fullNames = string.Join(",", fullHits.ConvertAll(
                    candidate => HierarchyPath(candidate != null ? candidate.transform : null)));
                string visualization = Path.GetFullPath(Path.Combine(
                    "Temp",
                    "InteractionStages",
                    SceneManager.GetActiveScene().name + "_picker_ids.png"));
                bool visualizationSaved =
                    OmniSelfCenteredRadialGpuPicker.SaveLastReadbackVisualization(visualization);
                string distanceDiagnostic = "unavailable";
                if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        s_SceneView, out Omni.Logical.Position3 cameraPosition) &&
                    Omni.Logical.Position3.TryDifference(
                        target, cameraPosition, out Omni.Logical.Vector3 targetFromCamera) &&
                    Omni.Logical.Vector3.TryLength(
                        targetFromCamera, out Omni.Logical.Scalar targetDistance))
                {
                    distanceDiagnostic =
                        $"eye={cameraPosition}, distance={targetDistance}, radius={radius}";
                }
                failure =
                    $"F state and GPU display disagree: projected={projectedCentre}, " +
                    $"viewportCentre={viewportCentre}, error={centreError:G6}px, " +
                    $"picker={pick.Status}, stage={pick.FailureStage}, " +
                    $"candidates={pick.CandidateCount}, draws={pick.DrawCount}, " +
                    $"hit={HierarchyPath(pick.Hit?.transform)}, " +
                    $"expected={HierarchyPath(s_Moon.transform)}, full={fullStatus}, " +
                    $"fullHits=[{fullNames}], authoring=[{authoringNames}], " +
                    $"size={s_SceneView.size:G9}, " +
                    $"cameraDistance={s_SceneView.cameraDistance:G9}, {distanceDiagnostic}, " +
                    $"pickerImage={visualizationSaved}:{visualization}.";
                return false;
            }

            return true;
        }

        private static string DescribeAuthoringCandidate(
            Renderer candidate,
            in Omni.Logical.SceneViewRenderContext context,
            bool hasSnapshot,
            in Omni.Rendering.Radial.ViewSnapshot snapshot)
        {
            if (candidate == null)
            {
                return "<null>";
            }

            bool hasPose = RadialGlobalRenderSystem.TryResolveRenderPose(
                candidate, s_SceneView.camera, in context, out Omni.Logical.RenderPose pose);
            Omni.Rendering.Radial.DrawTransform radialTransform = default;
            bool hasTransform = hasPose && hasSnapshot &&
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    snapshot.WarpCenter, in pose, out radialTransform);
            bool layerVisible =
                (s_SceneView.camera.cullingMask & (1 << candidate.gameObject.layer)) != 0;
            MeshFilter filter = candidate.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            Material[] materials = candidate.sharedMaterials;
            Material source = materials != null && materials.Length > 0 ? materials[0] : null;
            bool hasPass = OmniSelfCenteredRadialGpuPicker.TryResolvePickingPassForTesting(
                candidate, source, out Material picker, out int pickerPass);
            return
                $"{HierarchyPath(candidate.transform)}" +
                $"(enabled={candidate.enabled},active={candidate.gameObject.activeInHierarchy}," +
                $"layer={layerVisible},excluded={RadialGlobalRenderSystem.IsWarpExcluded(candidate)}," +
                $"suppressed={RadialRendererSuppressionRegistry.IsPersistentlySuppressed(candidate)}," +
                $"snapshot={hasSnapshot},pose={hasPose},transform={hasTransform}," +
                $"warpCenter={(hasSnapshot ? snapshot.WarpCenter.ToString() : "<none>")}," +
                $"eye={(hasSnapshot ? snapshot.GpuFrame.EyeRelative.ToString() : "<none>")}/" +
                $"{(hasSnapshot ? snapshot.GpuFrame.EyeRelativeExponent : 0.0f):G9}," +
                $"relative={(hasTransform ? radialTransform.RelativePositionMantissa.ToString() : "<none>")}/" +
                $"{(hasTransform ? radialTransform.RelativePositionExponent : 0.0f):G9}," +
                $"basisExp={(hasTransform ? radialTransform.BasisExponent : 0.0f):G9}," +
                $"mesh={mesh?.name ?? "<none>"}/{mesh?.subMeshCount ?? 0}," +
                $"material={source?.name ?? "<none>"}/{source?.shader?.name ?? "<none>"}," +
                $"sourcePass={source?.FindPass("ScenePickingPass") ?? -1}," +
                $"picker={picker?.shader?.name ?? "<none>"}/{pickerPass}/{hasPass})";
        }

        internal static bool IsSupportedScene(Scene scene)
        {
            string name = scene.name;
            return string.Equals(name, "S00_StandardPrimitive", StringComparison.Ordinal) ||
                   string.Equals(name, "S01_LogicalNear", StringComparison.Ordinal) ||
                   string.Equals(name, "S02_LogicalFarRadial", StringComparison.Ordinal) ||
                   string.Equals(name, "S04_CachedPopulation", StringComparison.Ordinal) ||
                   string.Equals(name, "S05_GalaxyRepresentativeBrg", StringComparison.Ordinal) ||
                   IsGeneratedGalaxyBisectionScene(scene) ||
                   string.Equals(name, "Galaxy", StringComparison.Ordinal);
        }

        /// <summary>
        /// 段階受入が単独で開いて観測する S00～S05 の Scene です（Galaxy と bisection の生成 Scene は含みません）。
        /// </summary>
        private static bool IsStageSceneForObservation(Scene scene)
        {
            string name = scene.name;
            return string.Equals(name, "S00_StandardPrimitive", StringComparison.Ordinal) ||
                   string.Equals(name, "S01_LogicalNear", StringComparison.Ordinal) ||
                   string.Equals(name, "S02_LogicalFarRadial", StringComparison.Ordinal) ||
                   string.Equals(name, "S04_CachedPopulation", StringComparison.Ordinal) ||
                   string.Equals(name, "S05_GalaxyRepresentativeBrg", StringComparison.Ordinal);
        }

        private static string DescribeObservedScenePath(Scene scene)
        {
            return string.IsNullOrEmpty(scene.path)
                ? OmniObservationEnvironmentReader.UntitledScenePath
                : scene.path;
        }

        private static void CompleteUnavailable(
            Action<bool, string> completion,
            string message,
            OmniObservationReason reason)
        {
            OmniObservationReport report = OmniObservationReport.Create(
                ObserverName,
                OmniObservationOutcome.Unavailable,
                new[] { reason },
                message);
            completion?.Invoke(false, report.PrependMarker(message));
        }

        // 観測を始める前に見つかった製品・fixture の失敗を、Failed のマーカー付きで返します。
        private static void CompleteFailed(Action<bool, string> completion, string message)
        {
            OmniObservationReport report = OmniObservationReport.Create(
                ObserverName,
                OmniObservationOutcome.Failed,
                null,
                message);
            completion?.Invoke(false, report.PrependMarker(message));
        }

        /// <summary>
        /// 観測の状態を始めます。<see cref="Run"/> と、観測の開始と終了だけを確かめるテストの入口が共有します。
        /// assembly の再読み込みと Editor の終了は、ここから <see cref="Finish"/> までの間に起きれば観測を打ち切ります。
        /// </summary>
        private static void BeginObservation(
            Action<bool, string> completion,
            OmniExternalInputObservationWindow windowOverride,
            OmniObservationSampler samplerOverride)
        {
            s_Running = true;
            s_ObservationWindow?.Close();
            s_RenderCounter?.Close();
            s_RenderCounter = null;
            s_RequireBrgAdvance = false;
            s_Sampler = samplerOverride ?? OmniObservationSampler.Live;
            // 実行ではブリッジの完了を購読する窓を作ります。テストだけが記録済みの窓を渡せます。
            s_ObservationWindow = windowOverride ?? OmniExternalInputObservationWindow.Begin(s_Sampler);
            s_InterruptedByAssemblyReload = false;
            s_RecordedPreconditions.Clear();
            s_Deadline = EditorApplication.timeSinceStartup + OverallTimeoutSeconds;
            EditorApplication.update -= Watchdog;
            EditorApplication.update += Watchdog;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += AbortForAssemblyReload;
            EditorApplication.quitting -= AbortForEditorQuit;
            EditorApplication.quitting += AbortForEditorQuit;
            s_Completion = completion;
        }

        /// <summary>
        /// Scene View・入力・撮影・Scene の変更なしに、実行と同じ <see cref="BeginObservation"/> で観測の状態だけを
        /// 始めます。<paramref name="window"/> が null なら実行と同じくブリッジを購読する窓を使います。
        /// <paramref name="sampler"/> を渡すと、終了の前提の判定は実 Editor ではなくその値を読みます。終わりは
        /// <see cref="FinishForTesting"/> などの、実行と同じ終了の経路で迎えます。
        /// </summary>
        internal static void BeginObservationOnlyForTesting(
            Action<bool, string> completion,
            OmniExternalInputObservationWindow window = null,
            OmniObservationSampler sampler = null)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "Interaction Stage focus verification is running; the observation-only test cannot start.");
            }

            BeginObservation(completion, window, sampler);
        }

        internal static void FinishForTesting(bool succeeded, string message) =>
            Finish(succeeded, message);

        internal static void AbortForAssemblyReloadForTesting() => AbortForAssemblyReload();

        internal static bool IsRunningForTesting => s_Running;

        /// <summary>前面の観測窓が、Unity を前面にして成功した外部要求の完了を受け取って始まっていれば true です。</summary>
        internal static bool IsObservationWindowStartedForTesting =>
            s_ObservationWindow != null && s_ObservationWindow.Started;

        /// <summary>
        /// Finish の時点の Editor の状態（Play・コンパイル・更新）、前面の観測窓、assembly の再読み込みをまとめた
        /// 前提の報告です。実行の途中で他の主体が Play やコンパイルを始めた観測は、計測の合否によらず Unavailable です。
        /// </summary>
        private static OmniObservationReport EvaluateObservationPreconditions()
        {
            OmniObservationReport environment = OmniObservationPreconditions.Evaluate(
                ObserverName,
                s_Sampler.CaptureEnvironment(s_SceneView, includeOcclusion: false),
                new OmniObservationRequirements { allowPlayMode = false });
            OmniObservationReport window = s_ObservationWindow?.Evaluate(ObserverName);
            OmniObservationReport reload = s_InterruptedByAssemblyReload
                ? OmniObservationReport.Create(
                    ObserverName,
                    OmniObservationOutcome.Unavailable,
                    new[] { OmniObservationReason.AssemblyReloadInterrupted },
                    $"assembly reload started in phase {s_Phase}")
                : null;
            var reports = new List<OmniObservationReport> { environment, window, reload };
            reports.AddRange(s_RecordedPreconditions);
            return OmniObservationPreconditions.Merge(ObserverName, reports.ToArray());
        }

        /// <summary>
        /// 外部 F の完了から検証までに、Scene View の描画が進んだか（期待 backend が BRG で BRG が有効なら、BRG の
        /// culling も進んだか）を判定します。描画が進まないまま読んだ表示の状態は、F を反映した描画の証拠にならないため、
        /// 前提の崩れとして記録し Unavailable を返します。描画が進んだのに BRG の culling が進まなかった場合は製品の
        /// 失敗の証拠なので、記録せず Failed を返します（呼び出し側が計測の不合格として観測を終えます）。
        /// </summary>
        /// <param name="label">記録の補足の頭に付ける名前です。</param>
        /// <param name="begin">窓の開始の値です。</param>
        /// <param name="end">窓の終了の値です。</param>
        /// <param name="requireBrgAdvance">BRG の culling の前進を問うなら true です。</param>
        /// <param name="detail">Passed 以外のときの補足です。</param>
        internal static OmniObservationOutcome RecordRenderWindow(
            string label,
            in OmniObservationWindowSample begin,
            in OmniObservationWindowSample end,
            bool requireBrgAdvance,
            out string detail)
        {
            OmniObservationReport report = OmniObservationPreconditions.EvaluateWindow(
                ObserverName,
                begin,
                end,
                new OmniObservationWindowRequirements
                {
                    minimumObservedFrames = 1,
                    requireBrgAdvance = requireBrgAdvance,
                });
            detail = report.IsPassed ? string.Empty : label + ": " + report.detail;
            if (report.Outcome == OmniObservationOutcome.Unavailable)
            {
                s_RecordedPreconditions.Add(OmniObservationReport.Create(
                    ObserverName,
                    OmniObservationOutcome.Unavailable,
                    report.GetReasons(),
                    detail));
            }

            return report.Outcome;
        }

        // 外部 F の完了の時点を描画窓の開始にします。BRG の前進は、期待 backend が BRG で、窓の開始の時点で BRG が
        // 有効な場合だけ問います（BRG の無効は製品の失敗で、前提の崩れではないためです）。
        private static void BeginRenderWindow()
        {
            s_RenderWindowRequiresBrg = s_RequireBrgAdvance && RadialSceneBatchRendererService.IsActive;
            s_RenderWindowBegin = SampleRenderWindow();
            s_RenderWaitDeadline = 0.0;
        }

        private static OmniObservationWindowSample SampleRenderWindow()
        {
            return s_Sampler.SampleWindow(
                s_RenderWindowRequiresBrg ? s_SceneView?.camera : null,
                s_RenderCounter?.Count ?? 0);
        }

        /// <summary>外部 F の後の描画窓を検証の直前に閉じた結果です。</summary>
        internal enum RenderWindowState
        {
            /// <summary>描画がまだ始まっておらず、期限まで待ちます。観測は続きます。</summary>
            Waiting,

            /// <summary>描画が進み、検証に進めます。</summary>
            Rendered,

            /// <summary>前提の崩れか製品の失敗で、観測を終えました。</summary>
            Finished,
        }

        // 検証の直前に描画窓を閉じます。描画がまだ始まっていなければ、同じ phase を次の更新でやり直して描画の開始を
        // 待ち、false を返します。前提が崩れているか、描画が進んだのに BRG が cull しなかった場合は、観測を終えて false
        // を返します。
        private static bool EnsureRenderedSinceFocus(string label)
        {
            switch (CloseRenderWindow(label, EditorApplication.timeSinceStartup))
            {
                case RenderWindowState.Rendered:
                    return true;
                case RenderWindowState.Waiting:
                    Begin(s_Phase, 0);
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 外部 F の完了から開いた描画窓を閉じます。落ち着きの更新（<see cref="PostFocusStabilityUpdates"/>）を終えても
        /// 描画が始まっていなければ、更新の回数ではなく描画の開始を期限（<see cref="OmniObservationPreconditions.RenderStartWaitSeconds"/>）
        /// まで待ちます（Editor の更新と Scene View の描画は同じ頻度とは限らないためです）。期限を過ぎても描画が無ければ
        /// 前提の崩れとして、描画が進んだのに BRG が cull しなければ製品の失敗として、観測を終えます。
        /// </summary>
        /// <param name="label">記録の補足の頭に付ける名前です。</param>
        /// <param name="now">現在の Editor の時刻です。</param>
        private static RenderWindowState CloseRenderWindow(string label, double now)
        {
            OmniObservationWindowSample end = SampleRenderWindow();
            if (OmniObservationPreconditions.ShouldWaitForRender(
                    s_RenderWindowBegin, end, now, ref s_RenderWaitDeadline))
            {
                return RenderWindowState.Waiting;
            }

            OmniObservationOutcome renderWindow = RecordRenderWindow(
                label,
                s_RenderWindowBegin,
                end,
                s_RenderWindowRequiresBrg,
                out string detail);
            if (renderWindow == OmniObservationOutcome.Passed)
            {
                return RenderWindowState.Rendered;
            }

            Finish(
                false,
                renderWindow == OmniObservationOutcome.Failed
                    ? $"The Scene View rendered after {label} but BRG did not cull it: {detail}"
                    : $"The Scene View did not render after {label} within " +
                      OmniObservationPreconditions.RenderStartWaitSeconds.ToString(
                          System.Globalization.CultureInfo.InvariantCulture) +
                      "s after settling, before verification.");
            return RenderWindowState.Finished;
        }

        /// <summary>
        /// 実行の外部 F の完了と同じ <see cref="BeginRenderWindow"/> で描画窓を開きます。観測は
        /// <see cref="BeginObservationOnlyForTesting"/> で始めておきます。
        /// </summary>
        internal static void BeginRenderWindowForTesting() => BeginRenderWindow();

        /// <summary>検証の直前と同じ <see cref="CloseRenderWindow"/> で、指定した時刻に描画窓を閉じます。</summary>
        internal static RenderWindowState CloseRenderWindowForTesting(string label, double now) =>
            CloseRenderWindow(label, now);

        /// <summary>
        /// 基礎段階で一条件ずつ増やすBackend契約です。S00～S04はLegacyのまま
        /// Transform、Logical、遠距離、キャッシュを分離し、S05で初めてBRGを追加します。
        /// 後段の結果で前段を代替しないよう、実行入口もこの判定だけを使用します。
        /// </summary>
        internal static RadialSceneBatchBackendMode ResolveExpectedBackendForTesting(
            Scene scene,
            bool allowLegacyForBrgStage = false)
        {
            if (!IsSupportedScene(scene))
            {
                throw new ArgumentException(
                    $"Scene '{scene.name}' is not an Interaction Stage focus target.",
                    nameof(scene));
            }

            string name = scene.name;
            bool legacyStage =
                string.Equals(name, "S00_StandardPrimitive", StringComparison.Ordinal) ||
                string.Equals(name, "S01_LogicalNear", StringComparison.Ordinal) ||
                string.Equals(name, "S02_LogicalFarRadial", StringComparison.Ordinal) ||
                string.Equals(name, "S04_CachedPopulation", StringComparison.Ordinal);
            return legacyStage || allowLegacyForBrgStage
                ? RadialSceneBatchBackendMode.Legacy
                : RadialSceneBatchBackendMode.BatchRendererGroup;
        }

        private static bool IsGeneratedGalaxyBisectionScene(Scene scene)
        {
            const string directory =
                "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/GalaxyIntermediate/";
            return !string.IsNullOrEmpty(scene.path) &&
                   scene.path.StartsWith(directory, StringComparison.Ordinal) &&
                   scene.path.EndsWith(".unity", StringComparison.Ordinal);
        }

        private static void RequestExternalFocus(Action<bool, string> completion)
        {
            Vector2 centre = new(
                s_SceneView.camera.pixelWidth * 0.5f,
                s_SceneView.camera.pixelHeight * 0.5f);
            OmniExternalInputBridge.Request(
                s_SceneView,
                centre,
                OmniExternalInputKind.KeyDown,
                virtualKey: 0x46,
                wheelDelta: 0,
                GuardExternalCallback("focus KeyDown", (downSucceeded, downEvidence) =>
                {
                    if (!downSucceeded)
                    {
                        completion(false, "down={" + downEvidence + "}");
                        return;
                    }

                    // 外部processの応答はSendInputがOS queueへKeyDownを積んだ直後に返ります。
                    // 同じEditor updateでKeyUpを要求するとUnityが両方を処理する前にreleaseされ、
                    // 高負荷SceneではKeyUpしかScene GUIへ届かないことがあります。実ユーザーの
                    // key press同様、KeyDownが製品入口へ到達するか数update待ってから解放します。
                    int remainingUpdates = 8;
                    void ReleaseAfterKeyDownWasObserved()
                    {
                        if (OmniInvariantMonitor.FocusFrameAppliedRevision <=
                                s_FocusRevisionBefore &&
                            remainingUpdates-- > 0)
                        {
                            return;
                        }

                        EditorApplication.update -= ReleaseAfterKeyDownWasObserved;
                        OmniExternalInputBridge.Request(
                            s_SceneView,
                            centre,
                            OmniExternalInputKind.KeyUp,
                            virtualKey: 0x46,
                            wheelDelta: 0,
                            GuardExternalCallback("focus KeyUp", (upSucceeded, upEvidence) =>
                                completion(
                                    upSucceeded,
                                    "down={" + downEvidence + "}, up={" + upEvidence + "}")));
                    }

                    EditorApplication.update += ReleaseAfterKeyDownWasObserved;
                }));
        }

        private static void RequestExternalMouse(
            OmniExternalInputKind kind,
            Action<bool, string> completion)
        {
            if (kind == OmniExternalInputKind.MouseDown ||
                kind == OmniExternalInputKind.MouseClick)
            {
                OmniExternalInputBridge.Request(
                    s_SceneView,
                    s_PendingGuiPosition,
                    OmniExternalInputKind.MouseMove,
                    virtualKey: 0,
                    wheelDelta: 0,
                    GuardExternalCallback("pointer prime move", (moveSucceeded, moveEvidence) =>
                    {
                        if (!moveSucceeded)
                        {
                            completion(false, "move={" + moveEvidence + "}");
                            return;
                        }

                        int remainingUpdates = 2;
                        void SendDownAfterHoverWasObserved()
                        {
                            if (remainingUpdates-- > 0)
                            {
                                return;
                            }

                            EditorApplication.update -= s_PointerPrimeUpdate;
                            s_PointerPrimeUpdate = null;
                            OmniExternalInputBridge.Request(
                                s_SceneView,
                                s_PendingGuiPosition,
                                kind,
                                virtualKey: 0,
                                wheelDelta: 0,
                                GuardExternalCallback("pointer gesture", (downSucceeded, downEvidence) =>
                                    completion(
                                        downSucceeded,
                                        "move={" + moveEvidence + "}, gesture={" +
                                        downEvidence + "}")));
                        }

                        s_PointerPrimeUpdate = SendDownAfterHoverWasObserved;
                        EditorApplication.update += s_PointerPrimeUpdate;
                        s_SceneView.Repaint();
                    }));
                return;
            }

            OmniExternalInputBridge.Request(
                s_SceneView,
                s_PendingGuiPosition,
                kind,
                virtualKey: 0,
                wheelDelta: 0,
                GuardExternalCallback("pointer input", completion));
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
                // 観測を閉じた後の例外（完了の呼び出しの例外など）は、握りつぶさずに呼び出し元へ伝えます。
                catch (Exception exception) when (s_Running)
                {
                    Finish(
                        false,
                        $"External input callback '{operation}' failed in phase " +
                        $"{s_Phase}: {exception}");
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
                $"Interaction Stage verification timed out in phase {s_Phase}; " +
                $"externalPending={OmniExternalInputBridge.IsPending}.");
        }

        private static void AbortForAssemblyReload()
        {
            // 打ち切りは製品の不合格の証拠ではないので、Finish の前提で Unavailable にします。
            if (s_Running)
            {
                s_InterruptedByAssemblyReload = true;
            }
            Finish(false, $"Interaction Stage verification was interrupted by assembly reload in phase {s_Phase}.");
        }

        private static void AbortForEditorQuit()
        {
            Finish(false, $"Interaction Stage verification was interrupted by Editor quit in phase {s_Phase}.");
        }

        private static void CaptureRawSceneGuiInput(SceneView sceneView)
        {
            if (!ReferenceEquals(sceneView, s_SceneView) || Event.current == null)
            {
                return;
            }

            EventType type = Event.current.rawType;
            if (type == EventType.MouseDown)
            {
                s_BeforeMouseDownSeen = true;
                s_BeforeMouseDownPosition = Event.current.mousePosition;
            }
            else if (type == EventType.MouseUp)
            {
                s_BeforeMouseUpSeen = true;
                s_BeforeMouseUpPosition = Event.current.mousePosition;
            }
        }

        private static void RequestPhysicalScreenPoint(
            Vector2 guiPosition, Phase nextPhase)
        {
            s_PendingGuiPosition = guiPosition;
            s_PhaseAfterScreenPoint = nextPhase;
            s_ScreenPointReady = false;
            SceneView.duringSceneGui -= CapturePhysicalScreenPoint;
            SceneView.duringSceneGui += CapturePhysicalScreenPoint;
            s_SceneView.Repaint();
            Begin(Phase.WaitForScreenPoint, SettleUpdates);
        }

        private static void CapturePhysicalScreenPoint(SceneView sceneView)
        {
            if (!ReferenceEquals(sceneView, s_SceneView) ||
                Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            s_PhysicalScreenPosition = GUIUtility.GUIToScreenPoint(s_PendingGuiPosition);
            s_ScreenPointReady = float.IsFinite(s_PhysicalScreenPosition.x) &&
                float.IsFinite(s_PhysicalScreenPosition.y);
            SceneView.duringSceneGui -= CapturePhysicalScreenPoint;
        }

        private static bool SendPhysicalMouse(EventType type)
        {
            if (!s_ScreenPointReady || s_SceneView == null)
            {
                return false;
            }

            s_SceneView.Focus();
            IntPtr mainWindow =
                System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            s_LastForegroundResult = mainWindow != IntPtr.Zero &&
                SetForegroundWindow(mainWindow);
            bool positioned = SetCursorPos(
                Mathf.RoundToInt(s_PhysicalScreenPosition.x),
                Mathf.RoundToInt(s_PhysicalScreenPosition.y));
            if (!positioned)
            {
                return false;
            }

            uint flags = type == EventType.MouseDown
                ? MouseEventLeftDown
                : type == EventType.MouseUp
                    ? MouseEventLeftUp
                    : 0u;
            if (flags == 0u)
            {
                return false;
            }

            var inputs = new[]
            {
                new NativeInput
                {
                    Type = InputMouse,
                    Union = new NativeInputUnion
                    {
                        Mouse = new NativeMouseInput
                        {
                            Flags = flags,
                        },
                    },
                },
            };
            s_LastSendInputCount = SendInput(
                1u, inputs, Marshal.SizeOf<NativeInput>());
            return s_LastSendInputCount == 1u;
        }

        private static bool TryFindUnobstructedTargetPoint(out Vector2 position)
        {
            position = Vector2.zero;
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(
                    s_SceneView.camera);
            float width = s_SceneView.camera.pixelWidth;
            float height = s_SceneView.camera.pixelHeight;
            Vector2[] candidates =
            {
                new(width * 0.72f, height * 0.50f),
                new(width * 0.68f, height * 0.40f),
                new(width * 0.68f, height * 0.60f),
                new(width * 0.62f, height * 0.50f),
                new(width * 0.50f, height * 0.35f),
                new(width * 0.50f, height * 0.65f),
                new(width * 0.50f, height * 0.50f),
            };
            for (int index = 0; index < candidates.Length; index++)
            {
                if (!OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                        s_SceneView, candidates[index], out string _))
                {
                    continue;
                }

                OmniSelfCenteredRadialGpuPicker.PickResult pick =
                    OmniSelfCenteredRadialGpuPicker.TryPickDetailed(
                        s_SceneView, in context, candidates[index]);
                if (pick.Status == OmniSelfCenteredRadialGpuPicker.PickStatus.Hit &&
                    ReferenceEquals(FindNamedAncestor(pick.Hit, "Moon"), s_Moon))
                {
                    position = candidates[index];
                    return true;
                }
            }
            return false;
        }

        private static void RequestConfirmedMissProbe()
        {
            s_MissPosition = new Vector2(float.NaN, float.NaN);
            s_MissProbeCompleted = false;
            s_MissProbeDiagnostic = "waiting-for-scene-gui";
            SceneView.duringSceneGui -= ResolveConfirmedMissInSceneGui;
            SceneView.duringSceneGui += ResolveConfirmedMissInSceneGui;
            s_SceneView.Repaint();
        }

        private static void ResolveConfirmedMissInSceneGui(SceneView sceneView)
        {
            if (!ReferenceEquals(sceneView, s_SceneView) || Event.current == null ||
                Event.current.type != EventType.Repaint)
            {
                return;
            }

            SceneView.duringSceneGui -= ResolveConfirmedMissInSceneGui;
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(
                    s_SceneView.camera);
            Vector2[] viewportCandidates =
            {
                new(0.90f, 0.50f), new(0.85f, 0.28f), new(0.85f, 0.72f),
                new(0.15f, 0.28f), new(0.15f, 0.72f), new(0.05f, 0.08f),
                new(0.95f, 0.08f), new(0.05f, 0.92f), new(0.95f, 0.92f),
                new(0.50f, 0.08f), new(0.50f, 0.92f), new(0.08f, 0.50f),
            };
            string diagnostic = string.Empty;
            for (int index = 0; index < viewportCandidates.Length; index++)
            {
                Vector2 viewport = viewportCandidates[index];
                Vector2 candidate = new(
                    s_SceneView.camera.pixelWidth * viewport.x,
                    s_SceneView.camera.pixelHeight * viewport.y);
                bool isSceneCanvas =
                    OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                        s_SceneView, candidate, out string uiDiagnostic);
                GameObject unityHit =
                    Omni.Logical.LinearReferenceMeshRenderer.PickNonRadialGameObject(
                        s_SceneView, candidate);
                OmniSelfCenteredRadialGpuPicker.PickResult pick =
                    OmniSelfCenteredRadialGpuPicker.TryPickDetailed(
                        s_SceneView, in context, candidate);
                diagnostic +=
                    $"[{candidate}:ui={uiDiagnostic},gpu={pick.Status}/" +
                    $"{HierarchyPath(pick.Hit?.transform)}," +
                    $"unity={HierarchyPath(unityHit?.transform)}]";
                if (isSceneCanvas &&
                    Omni.Logical.LinearReferenceMeshRenderer.IsJointPickingEmptyForTesting(
                        pick.Status, unityHit))
                {
                    s_MissPosition = candidate;
                    s_MissProbeDiagnostic = diagnostic;
                    s_MissProbeCompleted = true;
                    return;
                }
            }

            s_MissProbeDiagnostic = diagnostic;
            s_MissProbeCompleted = true;
        }

        /// <summary>
        /// 中央対象帯と同じ高さの左右背景を比較し、実カラー描画が存在することを確認します。
        /// Skyboxの縦グラデーションは左右比較では差にならないため、空画像を成功扱いしません。
        /// </summary>
        private static bool ValidateTargetColor(string path, out string diagnostic)
        {
            diagnostic = "unavailable";
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return false;
            }

            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!ImageConversion.LoadImage(image, File.ReadAllBytes(path), false) ||
                    image.width < 64 || image.height < 64)
                {
                    return false;
                }

                Color32[] pixels = image.GetPixels32();
                int centreX = image.width / 2;
                int centreY = image.height / 2;
                int halfBand = Mathf.Max(2, image.height / 100);
                int leftX = Mathf.Max(4, image.width / 12);
                int rightX = Mathf.Min(image.width - 5, image.width - image.width / 12);
                Color centre = AveragePatch(pixels, image.width, image.height, centreX, centreY, halfBand);
                Color left = AveragePatch(pixels, image.width, image.height, leftX, centreY, halfBand);
                Color right = AveragePatch(pixels, image.width, image.height, rightX, centreY, halfBand);
                Color background = (left + right) * 0.5f;
                float delta = Mathf.Max(
                    Mathf.Abs(centre.r - background.r),
                    Mathf.Abs(centre.g - background.g),
                    Mathf.Abs(centre.b - background.b));
                if (s_TargetMask == null ||
                    s_TargetMaskWidth != image.width ||
                    s_TargetMaskHeight != image.height ||
                    s_TargetMask.Length != pixels.Length)
                {
                    diagnostic =
                        $"target-mask-size-mismatch: mask={s_TargetMaskWidth}x{s_TargetMaskHeight}, " +
                        $"image={image.width}x{image.height}";
                    return false;
                }

                Vector4 outsideSum = Vector4.zero;
                int outsideCount = 0;
                for (int index = 0; index < pixels.Length; index++)
                {
                    if (s_TargetMask[index] != 0) continue;
                    Color32 value = pixels[index];
                    outsideSum += new Vector4(value.r, value.g, value.b, value.a) / 255.0f;
                    outsideCount++;
                }
                Color maskBackground = outsideCount > 0
                    ? (Color)(outsideSum / outsideCount)
                    : background;
                var targetDeltas = new List<float>();
                for (int index = 0; index < pixels.Length; index++)
                {
                    if (s_TargetMask[index] == 0) continue;
                    Color32 value = pixels[index];
                    float r = value.r / 255.0f;
                    float g = value.g / 255.0f;
                    float b = value.b / 255.0f;
                    targetDeltas.Add(Mathf.Max(
                        Mathf.Abs(r - maskBackground.r),
                        Mathf.Abs(g - maskBackground.g),
                        Mathf.Abs(b - maskBackground.b)));
                }
                targetDeltas.Sort();
                int percentileIndex = targetDeltas.Count == 0
                    ? 0
                    : Mathf.Clamp(
                        Mathf.CeilToInt(targetDeltas.Count * 0.90f) - 1,
                        0,
                        targetDeltas.Count - 1);
                float targetP90 = targetDeltas.Count > 0
                    ? targetDeltas[percentileIndex]
                    : 0.0f;
                bool requiresStageColorContinuity = string.Equals(
                    SceneManager.GetActiveScene().name,
                    "S02_LogicalFarRadial",
                    StringComparison.Ordinal);
                bool hasStageColorContinuity =
                    HasS02StageColorCoverageForTesting(
                        pixels,
                        s_TargetMask,
                        out int stageColorPixels,
                        out int stageTargetPixels);
                diagnostic =
                    $"centre={centre}, background={background}, maxChannelDelta={delta:G6}, " +
                    $"maskBackground={maskBackground}, targetPixels={targetDeltas.Count}, " +
                    $"targetP90Delta={targetP90:G6}, stageColor=" +
                    $"{stageColorPixels}/{stageTargetPixels}";
                return targetDeltas.Count >= 64 &&
                       targetP90 >= 12.0f / 255.0f &&
                       (!requiresStageColorContinuity || hasStageColorContinuity);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// S02のStageColorはemission付きマゼンタであり、IDマスク内の95%以上がこの色相を
        /// 保つ必要があります。背景との差の上位値だけでは、Depth Priming Equalで多数の
        /// fragmentが脱落した粒状画像も合格するため、対象全体の連続性を別に検査します。
        /// </summary>
        internal static bool HasS02StageColorCoverageForTesting(
            Color32[] pixels,
            byte[] targetMask,
            out int stageColorPixels,
            out int targetPixels)
        {
            stageColorPixels = 0;
            targetPixels = 0;
            if (pixels == null || targetMask == null || pixels.Length != targetMask.Length)
            {
                return false;
            }

            for (int index = 0; index < pixels.Length; index++)
            {
                if (targetMask[index] == 0)
                {
                    continue;
                }

                targetPixels++;
                Color32 value = pixels[index];
                if (value.r > value.g + 20 && value.b > value.g + 10)
                {
                    stageColorPixels++;
                }
            }

            return targetPixels >= 64 &&
                   stageColorPixels >= Mathf.CeilToInt(targetPixels * 0.95f);
        }

        private static bool CaptureTargetMask(out string failure)
        {
            failure = null;
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(s_SceneView.camera);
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
            if (status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit ||
                !OmniSelfCenteredRadialGpuPicker.TryCopyLastTargetMask(
                    s_Moon,
                    out s_TargetMask,
                    out s_TargetMaskWidth,
                    out s_TargetMaskHeight))
            {
                failure =
                    $"Moon GPU target mask was unavailable: status={status}, " +
                    $"hits={hits.Count}, size={s_TargetMaskWidth}x{s_TargetMaskHeight}.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 実GPU Pickingで判定に使用した対象IDだけを二値PNGとして保存します。
        /// 通常描画では呼ばず、明示的な受入検証の成功証拠だけを永続化します。
        /// </summary>
        private static bool TrySaveTargetMask(out string path, out string failure)
        {
            path = null;
            failure = null;
            if (s_TargetMask == null || s_TargetMaskWidth <= 0 ||
                s_TargetMaskHeight <= 0 ||
                s_TargetMask.Length != s_TargetMaskWidth * s_TargetMaskHeight)
            {
                failure =
                    $"invalid mask {s_TargetMaskWidth}x{s_TargetMaskHeight}/" +
                    $"{s_TargetMask?.Length ?? 0}";
                return false;
            }
            if (string.IsNullOrWhiteSpace(s_CapturePath))
            {
                failure = "the corresponding color capture path is empty";
                return false;
            }

            path = Path.Combine(
                Path.GetDirectoryName(s_CapturePath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(s_CapturePath) + "_target-id-mask.png");
            var texture = new Texture2D(
                s_TargetMaskWidth,
                s_TargetMaskHeight,
                TextureFormat.RGBA32,
                false,
                true)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                var pixels = new Color32[s_TargetMask.Length];
                for (int index = 0; index < s_TargetMask.Length; index++)
                {
                    pixels[index] = s_TargetMask[index] == 0
                        ? new Color32(0, 0, 0, 255)
                        : new Color32(255, 255, 255, 255);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllBytes(path, texture.EncodeToPNG());
                if (!File.Exists(path))
                {
                    failure = "PNG write completed without producing a file";
                    path = null;
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                failure = exception.ToString();
                path = null;
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static bool TryMeasureTargetMask(
            out int apparentDiameter, out int targetPixels, out int width)
        {
            apparentDiameter = 0;
            targetPixels = 0;
            width = 0;
            if (s_TargetMask == null || s_TargetMaskWidth <= 0 || s_TargetMaskHeight <= 0 ||
                s_TargetMask.Length != s_TargetMaskWidth * s_TargetMaskHeight)
            {
                return false;
            }

            int minX = s_TargetMaskWidth;
            int minY = s_TargetMaskHeight;
            int maxX = -1;
            int maxY = -1;
            for (int y = 0; y < s_TargetMaskHeight; y++)
            {
                int row = y * s_TargetMaskWidth;
                for (int x = 0; x < s_TargetMaskWidth; x++)
                {
                    if (s_TargetMask[row + x] == 0)
                    {
                        continue;
                    }

                    targetPixels++;
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            if (targetPixels == 0)
            {
                return false;
            }

            width = maxX - minX + 1;
            int height = maxY - minY + 1;
            apparentDiameter = Math.Max(width, height);
            return apparentDiameter > 0;
        }

        private static bool TryMeasureSurfaceDistance(
            out Omni.Logical.Scalar surfaceDistance, out string failure)
        {
            surfaceDistance = Omni.Logical.Scalar.Zero;
            failure = null;
            if (!OmniApproachDriver.TryResolveApproachFocus(
                    s_Moon, out Omni.Logical.Position3 focus, out Omni.Logical.Scalar radius) ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    s_SceneView, out Omni.Logical.Position3 cameraPosition) ||
                !Omni.Logical.Position3.TryDifference(
                    focus, cameraPosition, out Omni.Logical.Vector3 focusFromCamera) ||
                !Omni.Logical.Vector3.TryLength(
                    focusFromCamera, out Omni.Logical.Scalar centreDistance) ||
                !Omni.Logical.Scalar.TrySubtract(
                    centreDistance, radius, out surfaceDistance))
            {
                failure = "Could not measure the logical camera-to-Moon surface distance.";
                return false;
            }

            return true;
        }

        internal static bool IsFarReturnWithinToleranceForTesting(
            in Omni.Logical.Position3 firstCamera,
            in Omni.Logical.Position3 returnedCamera,
            in Omni.Logical.Scalar firstSurfaceDistance,
            in Omni.Logical.Scalar returnedSurfaceDistance,
            out Omni.Logical.Scalar cameraDrift,
            out Omni.Logical.Scalar surfaceDrift)
        {
            cameraDrift = Omni.Logical.Scalar.Zero;
            surfaceDrift = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.Position3.TryDifference(
                    returnedCamera, firstCamera, out Omni.Logical.Vector3 cameraDelta) ||
                !Omni.Logical.Vector3.TryLength(cameraDelta, out cameraDrift) ||
                !Omni.Logical.Scalar.TrySubtract(
                    returnedSurfaceDistance,
                    firstSurfaceDistance,
                    out surfaceDrift))
            {
                return false;
            }

            if (surfaceDrift.IsNegative &&
                !Omni.Logical.Scalar.TryNegate(surfaceDrift, out surfaceDrift))
            {
                return false;
            }

            return cameraDrift <= MaximumFarReturnDriftMetres &&
                surfaceDrift <= MaximumFarReturnDriftMetres;
        }

        private static Color AveragePatch(
            Color32[] pixels, int width, int height, int centreX, int centreY, int halfBand)
        {
            Vector4 sum = Vector4.zero;
            int count = 0;
            int minX = Mathf.Clamp(centreX - halfBand, 0, width - 1);
            int maxX = Mathf.Clamp(centreX + halfBand, 0, width - 1);
            int minY = Mathf.Clamp(centreY - halfBand, 0, height - 1);
            int maxY = Mathf.Clamp(centreY + halfBand, 0, height - 1);
            for (int y = minY; y <= maxY; y++)
            {
                int row = y * width;
                for (int x = minX; x <= maxX; x++)
                {
                    Color32 value = pixels[row + x];
                    sum += new Vector4(value.r, value.g, value.b, value.a) / 255.0f;
                    count++;
                }
            }

            return count > 0 ? (Color)(sum / count) : Color.clear;
        }

        private static string DescribeForwardState()
        {
            Renderer renderer = s_Moon != null ? s_Moon.GetComponentInChildren<Renderer>() : null;
            if (renderer == null)
            {
                return "renderer=<none>";
            }

            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            int useTransformId = Shader.PropertyToID("_RadialGlobal_UseRadialTransform");
            int relativeId = Shader.PropertyToID("_RadialGlobal_RadialTransformRelative");
            int exponentsId = Shader.PropertyToID("_RadialGlobal_RadialTransformExponents");
            (int pose, int mpb, int bounds, int precise) = RadialGlobalRenderSystem.LastCameraWork;
            bool hasSafety = Omni.Logical.RenderProxyRegistry.TryGetLastResult(
                renderer, out Omni.Logical.PhysicalSafetyResult safety);
            bool hasProxy = Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(
                renderer, out Omni.Logical.RenderProxyDiagnostics proxy);
            bool frustumVisible = s_SceneView != null &&
                GeometryUtility.TestPlanesAABB(
                    GeometryUtility.CalculateFrustumPlanes(s_SceneView.camera),
                    renderer.bounds);
            string localBounds = renderer is MeshRenderer meshRenderer
                ? meshRenderer.localBounds.ToString()
                : "<not-mesh>";
            string proxyText = hasProxy
                ? proxy.BoundsOverridden + "/" + proxy.CullingBoundsCenter + "/" +
                    proxy.LastSynchronizedFrame + "/" +
                    proxy.SourceForceRenderingOff + "/" + proxy.Unsupported
                : "<none>";
            bool target = false;
            var targets = RadialGlobalRenderSystem.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                if (ReferenceEquals(targets[i], renderer))
                {
                    target = true;
                    break;
                }
            }
            EntityId sceneViewId = s_SceneView?.camera != null
                ? s_SceneView.camera.GetEntityId()
                : EntityId.None;
            bool hasCurrentSnapshot = RadialViewRegistry.TryGetCurrent(
                sceneViewId, out Omni.Rendering.Radial.ViewSnapshot currentSnapshot);
            bool hasLatestSnapshot = RadialViewRegistry.TryGetLatest(
                sceneViewId, out Omni.Rendering.Radial.ViewSnapshot latestSnapshot);
            RadialBatchViewKey expectedView = s_SceneView?.camera != null
                ? RadialBatchViewKey.FromCamera(s_SceneView.camera)
                : default;
            RadialBatchViewKey actualView =
                RadialSceneBatchRendererService.LastCameraViewKeyForDiagnostics;

            return
                $"target={target},preciseTargets={RadialGlobalRenderSystem.PreciseTargetCount}," +
                $"cameraWork={pose}/{mpb}/{bounds}/{precise}," +
                $"enabled={renderer.enabled},forceOff={renderer.forceRenderingOff}," +
                $"persistent={RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer)}," +
                $"warpExcluded={RadialGlobalRenderSystem.IsWarpExcluded(renderer)}," +
                $"isVisible={renderer.isVisible},frustum={frustumVisible}," +
                $"cameraPos={s_SceneView?.camera?.transform.position.ToString() ?? "<none>"}," +
                $"worldBounds={renderer.bounds},localBounds={localBounds}," +
                $"boundsOverride={(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer))}," +
                $"proxy={proxyText}," +
                $"safety={(hasSafety ? safety.IsSafe.ToString() : "<none>")}," +
                $"brgCamera={expectedView.Value}/{actualView.Value}," +
                $"brgCulls={RadialSceneBatchRendererService.CameraCullingInvocationCountForDiagnostics}," +
                $"brgVisible={RadialSceneBatchRendererService.LastCameraVisibleCountForDiagnostics}," +
                $"brgCommands={RadialSceneBatchRendererService.LastCameraCommandCountForDiagnostics}," +
                $"snapshot={hasCurrentSnapshot}/{hasLatestSnapshot}/" +
                $"{(hasCurrentSnapshot ? currentSnapshot.IsRadialActive : false)}/" +
                $"{(hasLatestSnapshot ? latestSnapshot.IsRadialActive : false)}," +
                $"useTransform={block.GetFloat(useTransformId):G9}," +
                $"relative={block.GetVector(relativeId)},exponents={block.GetVector(exponentsId)}," +
                $"material={renderer.sharedMaterial?.name}/{renderer.sharedMaterial?.shader?.name}";
        }

        private static void Begin(Phase phase, int updates)
        {
            s_Phase = phase;
            s_RemainingUpdates = updates;
            EditorApplication.update -= Tick;
            if (s_PointerPrimeUpdate != null)
            {
                EditorApplication.update -= s_PointerPrimeUpdate;
                s_PointerPrimeUpdate = null;
            }
            EditorApplication.update += Tick;
            s_SceneView.Repaint();
        }

        private static GameObject Find(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < descendants.Length; i++)
                {
                    if (descendants[i].gameObject.activeInHierarchy &&
                        string.Equals(descendants[i].name, name, StringComparison.Ordinal))
                    {
                        return descendants[i].gameObject;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// 同名の比較Islandが存在しても、実操作対象は常に
        /// Universe/Lineup/MoonというAuthoring pathから決定します。
        /// 名前だけの先頭一致は分割Sceneの検証対象をすり替えるため使用しません。
        /// </summary>
        internal static GameObject ResolveVerificationTarget(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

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
                    Transform moon = lineup == null ? null : lineup.Find("Moon");
                    if (moon != null && moon.gameObject.activeInHierarchy)
                    {
                        return moon.gameObject;
                    }
                }
            }

            // S00～S04はGalaxy階層を持ち込まず、通常Transform、Omni.Logical.Transform、
            // 遠距離、キャッシュだけを一条件ずつ追加します。同名のPopulation要素や
            // 診断デコイを拾わず、fixture正本の直下Moonだけを対象にします。
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
                for (int index = 0; index < descendants.Length; index++)
                {
                    Transform rig = descendants[index];
                    if (!rig.gameObject.activeInHierarchy ||
                        !string.Equals(
                            rig.name, "OmniInteractionTestRig", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Transform moon = rig.Find("Moon");
                    if (moon != null && moon.gameObject.activeInHierarchy)
                    {
                        return moon.gameObject;
                    }
                }
            }

            return null;
        }

        private static GameObject FindNamedAncestor(GameObject value, string name)
        {
            Transform current = value != null ? value.transform : null;
            while (current != null)
            {
                if (string.Equals(current.name, name, StringComparison.Ordinal))
                {
                    return current.gameObject;
                }
                current = current.parent;
            }
            return null;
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

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            Action<bool, string> completion = s_Completion;
            // 復元の前に、Editor の状態と前面の観測窓を読みます。前提が崩れた実行は合否によらず Unavailable です。
            // 評価が例外になっても、購読の解除・復元・完了の呼び出しは必ず行います（評価できなかった観測は Failed です）。
            OmniObservationReport observationPreconditions = null;
            string preconditionFailure = null;
            try
            {
                observationPreconditions = EvaluateObservationPreconditions();
            }
            catch (Exception exception)
            {
                preconditionFailure = exception.ToString();
            }
            finally
            {
                s_ObservationWindow?.Close();
                s_ObservationWindow = null;
                s_RenderCounter?.Close();
                s_RenderCounter = null;
                s_Sampler = OmniObservationSampler.Live;
                s_RequireBrgAdvance = false;
                s_RenderWindowRequiresBrg = false;
                s_RenderWaitDeadline = 0.0;
                s_InterruptedByAssemblyReload = false;
                s_RecordedPreconditions.Clear();
            }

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
            SceneView.duringSceneGui -= CapturePhysicalScreenPoint;
            SceneView.duringSceneGui -= ResolveConfirmedMissInSceneGui;
            SceneView.beforeSceneGui -= CaptureRawSceneGuiInput;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI -=
                CaptureHierarchyRowScreenPoint;
            string restoreFailure = null;
            try
            {
                RestoreSavedState();
            }
            catch (Exception restoreException)
            {
                restoreFailure = restoreException.ToString();
                succeeded = false;
                message += " Restore failed: " + restoreException;
            }
            finally
            {
                s_HasRestoreState = false;
                s_HasRestoreCursorPosition = false;
                s_HasRestoreCameraPosition = false;
                s_Deadline = 0.0;
                s_Completion = null;
                s_SceneView = null;
                s_Moon = null;
                s_RestoreSelection = null;
                s_ViewState = null;
                s_NearCapturePath = null;
                s_ThirdCapturePath = null;
                s_HierarchyDoubleClickEvidence = null;
                s_HierarchyRowReady = false;
                s_TargetMaskPath = null;
                s_TargetMask = null;
                s_TargetMaskWidth = 0;
                s_TargetMaskHeight = 0;
                s_Phase = Phase.None;
            }

            // 復元の失敗と前提を評価できなかった終了は、前提が崩れていても Failed です。
            OmniObservationReport observation = OmniObservationPreconditions.Conclude(
                ObserverName, observationPreconditions, preconditionFailure, succeeded, restoreFailure);
            if (preconditionFailure != null)
            {
                message += " Observation preconditions could not be evaluated: " + preconditionFailure;
            }
            completion?.Invoke(observation.IsPassed, observation.PrependMarker(message));
        }

        // Run が保存した Scene View・選択・設定とカーソルを戻します。保存より前の終了では何も戻しません。
        private static void RestoreSavedState()
        {
            if (s_HasRestoreState)
            {
                if (s_ViewState != null)
                {
                    s_ViewState.ComparisonMode = s_RestoreComparisonMode;
                    s_ViewState.WarpCameraOverride = s_RestoreWarpCameraOverride;
                    s_ViewState.SceneViewMode = s_RestoreSceneViewMode;
                    s_ViewState.StandardDisplayMode = s_RestoreStandardDisplayMode;
                    s_ViewState.RadialDisplayMode = s_RestoreRadialDisplayMode;
                    s_ViewState.ConnectionWireEnabled = s_RestoreConnectionWireEnabled;
                    s_ViewState.ExploreFromSceneView = s_RestoreExploreFromSceneView;
                }
                if (s_SceneView != null)
                {
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                        s_SceneView, s_RestoreNavigatorOverlayVisible);
                    if (float.IsFinite(s_RestoreSceneViewSize) && s_RestoreSceneViewSize > 0f)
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
                }
                Selection.activeGameObject = s_RestoreSelection;
                Omni.Logical.SceneViewViewportController.CameraDistanceSafeCeilingOverrideForTesting =
                    s_RestoreCameraDistanceSafeCeilingOverride;
            }
            if (s_HasRestoreCursorPosition)
            {
                SetCursorPos(s_RestoreCursorPosition.X, s_RestoreCursorPosition.Y);
            }
        }
    }
}
#endif
