using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準RMBクラッチを維持したまま、姿勢計算だけをカメラlocal軸基準へ置き換えます。
    /// </summary>
    /// <remarks>
    /// MouseDown／MouseUp／MouseDragを消費せず、beforeSceneGuiでは記録だけを行うため、
    /// Unity標準のhotControl、MouseJumping、RMB+WASD、drag/click識別はそのまま機能します。
    /// duringSceneGuiで入力所有を確定し、標準処理が完全に戻ったone-shot delayCallで
    /// ドラッグ開始Quaternionと累積deltaから姿勢を再構成して上書きするため、Unity
    /// world-up回転、イベント分割、Repaint回数によるドリフトを残しません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSpaceLookDriver
    {
        private static readonly Dictionary<SceneView, DragState> States = new();
        private static readonly List<SceneView> PendingPostUnityApplications = new();
        private static bool s_PostUnityApplyScheduled;

        static OmniSpaceLookDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearAll;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.quitting -= ClearAll;
            EditorApplication.quitting += ClearAll;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
        }

        /// <summary>Unity標準処理より前にRMB gestureとdeltaだけを記録します。</summary>
        /// <remarks>
        /// ここでEventを消費するとUnityはMouseDragを観測できず、MouseUpを右クリックとして
        /// native popupを開くため、姿勢の適用だけをduringSceneGuiへ分離します。
        /// </remarks>
        internal static void ObserveBeforeSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            Event current = Event.current;
            if (sceneView?.camera == null || viewState == null || current == null)
            {
                return;
            }

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                Cancel(sceneView, "cancelled:overlay-hidden");
                return;
            }

            if (current.type == EventType.MouseDown &&
                IsPointerEventOwnedBySceneViewForTesting(
                    current.type,
                    current.button,
                    current.alt,
                    current.mousePosition,
                    sceneView.camera.pixelWidth,
                    sceneView.camera.pixelHeight) &&
                IsRotationEligible(sceneView))
            {
                _ = TryBegin(sceneView);
                return;
            }

            bool hasLatchedGesture =
                States.TryGetValue(sceneView, out DragState state) && state.Active;
            if (!ShouldRoutePointerEventForTesting(
                    hasLatchedGesture,
                    current.type,
                    current.button,
                    current.alt,
                    current.mousePosition,
                    sceneView.camera.pixelWidth,
                    sceneView.camera.pixelHeight))
            {
                return;
            }

            if (!IsRotationEligible(sceneView))
            {
                Cancel(sceneView, "cancelled:ineligible");
                return;
            }

            if (!ShouldHandleDragForTesting(hasLatchedGesture, Tools.viewTool))
            {
                return;
            }

            if (!hasLatchedGesture)
            {
                if (!TryBegin(sceneView))
                {
                    return;
                }

                state = States[sceneView];
            }

            Vector2 baseDelta = state.HasPendingRotation
                ? state.PendingCumulativeDelta
                : state.CumulativeDelta;
            Vector2 nextCumulativeDelta = baseDelta + current.delta;
            if (!IsFinite(nextCumulativeDelta) ||
                !OmniNavigationMath.TryResolveSpaceLookRotation(
                    state.StartRotation,
                    nextCumulativeDelta,
                    state.InvertHorizontal,
                    state.InvertVertical,
                    out Quaternion rotation))
            {
                Cancel(sceneView, "cancelled:invalid-delta");
                return;
            }

            state.PendingCumulativeDelta = nextCumulativeDelta;
            state.PendingRotation = rotation;
            state.HasPendingRotation = true;
            state.LastDiagnostic = "pending:before-scene-gui";
        }

        /// <summary>
        /// 現在のScene GUIイベントがOmni宇宙空間RMB Lookなら、標準処理後の適用を予約します。
        /// </summary>
        /// <returns>MouseDragを所有し、one-shot適用を予約した場合だけtrueです。</returns>
        internal static bool TryHandleSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            Event current = Event.current;
            if (sceneView?.camera == null || viewState == null || current == null)
            {
                return false;
            }

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                Cancel(sceneView, "cancelled:overlay-hidden");
                return false;
            }

            bool rightMouseUp =
                (current.type == EventType.MouseUp || current.rawType == EventType.MouseUp) &&
                current.button == 1;
            if (SchedulePendingRotationAfterUnity(sceneView))
            {
                if (rightMouseUp)
                {
                    Complete(sceneView);
                }
                return true;
            }

            if (rightMouseUp)
            {
                Complete(sceneView);
                return false;
            }

            if (current.type == EventType.Ignore)
            {
                if (States.TryGetValue(sceneView, out DragState ignoredState) &&
                    ShouldCompleteOnIgnoreForTesting(
                        ignoredState.Active,
                        ignoredState.AppliedDragEventCount,
                        GUIUtility.hotControl))
                {
                    Complete(sceneView, "completed:event-ignore-after-drag");
                }
                else
                {
                    Cancel(sceneView, "cancelled:event-ignore");
                }
                return false;
            }

            if (current.type == EventType.MouseDown &&
                IsPointerEventOwnedBySceneViewForTesting(
                    current.type,
                    current.button,
                    current.alt,
                    current.mousePosition,
                    sceneView.camera.pixelWidth,
                    sceneView.camera.pixelHeight) &&
                IsRotationEligible(sceneView) &&
                TryBegin(sceneView))
            {
                return false;
            }

            bool hasLatchedGesture =
                States.TryGetValue(sceneView, out DragState state) && state.Active;
            if (!ShouldRoutePointerEventForTesting(
                    hasLatchedGesture,
                    current.type,
                    current.button,
                    current.alt,
                    current.mousePosition,
                    sceneView.camera.pixelWidth,
                    sceneView.camera.pixelHeight))
            {
                return false;
            }

            if (!IsRotationEligible(sceneView))
            {
                Cancel(sceneView, "cancelled:ineligible");
                return false;
            }

            if (!ShouldHandleDragForTesting(hasLatchedGesture, Tools.viewTool))
            {
                return false;
            }

            if (!hasLatchedGesture)
            {
                if (!TryBegin(sceneView))
                {
                    return false;
                }

                state = States[sceneView];
            }

            Vector2 nextCumulativeDelta = state.CumulativeDelta + current.delta;
            if (!IsFinite(nextCumulativeDelta) ||
                !OmniNavigationMath.TryResolveSpaceLookRotation(
                    state.StartRotation,
                    nextCumulativeDelta,
                    state.InvertHorizontal,
                    state.InvertVertical,
                    out Quaternion rotation))
            {
                Cancel(sceneView, "cancelled:invalid-delta");
                return false;
            }

            state.PendingCumulativeDelta = nextCumulativeDelta;
            state.PendingRotation = rotation;
            state.HasPendingRotation = true;
            state.LastDiagnostic = "pending:during-scene-gui-fallback";
            _ = SchedulePendingRotationAfterUnity(sceneView);
            return true;
        }

        private static bool SchedulePendingRotationAfterUnity(SceneView sceneView)
        {
            if (!States.TryGetValue(sceneView, out DragState state) ||
                !state.HasPendingRotation)
            {
                return false;
            }

            if (!state.PostUnityApplyScheduled)
            {
                state.PostUnityApplyScheduled = true;
                PendingPostUnityApplications.Add(sceneView);
            }

            if (!s_PostUnityApplyScheduled)
            {
                s_PostUnityApplyScheduled = true;
                EditorApplication.delayCall -= ApplyPendingRotationsAfterUnity;
                EditorApplication.delayCall += ApplyPendingRotationsAfterUnity;
            }
            return true;
        }

        /// <summary>Scene View標準処理が完全に戻ったone-shot境界でOmni姿勢を確定します。</summary>
        private static void ApplyPendingRotationsAfterUnity()
        {
            EditorApplication.delayCall -= ApplyPendingRotationsAfterUnity;
            s_PostUnityApplyScheduled = false;
            int count = PendingPostUnityApplications.Count;
            for (int index = 0; index < count; index++)
            {
                SceneView sceneView = PendingPostUnityApplications[index];
                if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
                {
                    state.PostUnityApplyScheduled = false;
                    _ = TryApplyPendingRotation(sceneView);
                }
            }
            if (count > 0)
            {
                PendingPostUnityApplications.RemoveRange(0, count);
            }
        }

        /// <summary>beforeSceneGuiで凍結した姿勢をUnity標準処理後に一度だけ適用します。</summary>
        private static bool TryApplyPendingRotation(SceneView sceneView)
        {
            if (!States.TryGetValue(sceneView, out DragState state) ||
                !state.HasPendingRotation)
            {
                return false;
            }

            Quaternion rotation = state.PendingRotation;
            bool applied = state.Orthographic
                ? SceneViewLogicalViewportController.TryApplyTrackballOrbitAroundTarget(
                    sceneView,
                    TrackballOrbitTargetMode.LogicalPivotFallback,
                    state.RotationOriginFocusPivot,
                    state.RotationOriginEye,
                    state.StartRotation,
                    state.StartPivotDistance,
                    rotation)
                : SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    sceneView, state.RotationOriginEye, rotation);
            if (!applied)
            {
                Cancel(sceneView, "cancelled:apply-failed");
                return false;
            }

            state.CumulativeDelta = state.PendingCumulativeDelta;
            state.AppliedDragEventCount++;
            state.LastAppliedRotation = rotation;
            state.HasLastAppliedRotation = true;
            state.HasPendingRotation = false;
            state.LastDiagnostic = "applied:post-unity-delay-call";
            sceneView.Repaint();
            return true;
        }

        /// <summary>指定Scene Viewの未完了RMB Lookを破棄します。</summary>
        internal static void Cancel(SceneView sceneView)
        {
            Cancel(sceneView, "cancelled:external");
        }

        /// <summary>
        /// 同じRMB gesture中に自由飛行が確定したとき、遅延回転の位置基準へその並進を合成します。
        /// </summary>
        internal static void NotifyLogicalTranslation(
            SceneView sceneView, in LogicalVector3 logicalDelta)
        {
            if (sceneView == null ||
                logicalDelta == LogicalVector3.Zero ||
                !States.TryGetValue(sceneView, out DragState state) ||
                !state.Active)
            {
                return;
            }

            if (!TryRebaseForLogicalTranslation(
                    state.RotationOriginEye,
                    state.RotationOriginFocusPivot,
                    logicalDelta,
                    out LogicalPosition3 rebasedEye,
                    out LogicalPosition3 rebasedFocusPivot))
            {
                Cancel(sceneView, "cancelled:translation-rebase-failed");
                return;
            }

            // StartEyeはMouseDown時の診断証拠として不変に保ち、適用基準だけを移動します。
            state.RotationOriginEye = rebasedEye;
            state.RotationOriginFocusPivot = rebasedFocusPivot;
        }

        /// <summary>自由飛行差分をRMB回転のEye／Focus基準へ同じ量だけ加算します。</summary>
        internal static bool TryRebaseForLogicalTranslation(
            in LogicalPosition3 originEye,
            in LogicalPosition3 originFocusPivot,
            in LogicalVector3 logicalDelta,
            out LogicalPosition3 rebasedEye,
            out LogicalPosition3 rebasedFocusPivot)
        {
            rebasedEye = LogicalPosition3.Zero;
            rebasedFocusPivot = LogicalPosition3.Zero;
            return LogicalPosition3.TryAdd(originEye, logicalDelta, out rebasedEye) &&
                LogicalPosition3.TryAdd(
                    originFocusPivot, logicalDelta, out rebasedFocusPivot);
        }

        private static void Cancel(SceneView sceneView, string diagnostic)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                state.Active = false;
                state.HasPendingRotation = false;
                state.LastDiagnostic = diagnostic;
            }
        }

        /// <summary>直近の実RMB gestureで製品経路が受け取った入力と適用結果です。</summary>
        internal readonly struct SpaceLookDiagnostics
        {
            internal readonly bool Completed;
            internal readonly Quaternion StartRotation;
            internal readonly LogicalPosition3 StartEye;
            internal readonly LogicalPosition3 RotationOriginEye;
            internal readonly Vector2 CumulativeDelta;
            internal readonly int AppliedDragEventCount;
            internal readonly Quaternion LastAppliedRotation;
            internal readonly bool HasLastAppliedRotation;
            internal readonly string Diagnostic;

            internal SpaceLookDiagnostics(
                bool completed,
                Quaternion startRotation,
                LogicalPosition3 startEye,
                LogicalPosition3 rotationOriginEye,
                Vector2 cumulativeDelta,
                int appliedDragEventCount,
                Quaternion lastAppliedRotation,
                bool hasLastAppliedRotation,
                string diagnostic)
            {
                Completed = completed;
                StartRotation = startRotation;
                StartEye = startEye;
                RotationOriginEye = rotationOriginEye;
                CumulativeDelta = cumulativeDelta;
                AppliedDragEventCount = appliedDragEventCount;
                LastAppliedRotation = lastAppliedRotation;
                HasLastAppliedRotation = hasLastAppliedRotation;
                Diagnostic = diagnostic;
            }
        }

        internal static bool TryGetLastDiagnostics(
            SceneView sceneView,
            out SpaceLookDiagnostics diagnostics)
        {
            diagnostics = default;
            if (sceneView == null || !States.TryGetValue(sceneView, out DragState state))
            {
                return false;
            }

            diagnostics = new SpaceLookDiagnostics(
                state.Completed,
                state.StartRotation,
                state.StartEye,
                state.RotationOriginEye,
                state.CumulativeDelta,
                state.AppliedDragEventCount,
                state.LastAppliedRotation,
                state.HasLastAppliedRotation,
                state.LastDiagnostic);
            return true;
        }

        internal static bool IsRotationEligibleForTesting(
            bool in2DMode,
            bool rotationLocked) =>
            !in2DMode && !rotationLocked;

        /// <summary>
        /// 現在のOnSceneGUIへ配送されたRMBイベントが、このScene Viewのカメラ領域内かを判定します。
        /// SceneView.mouseOverWindowはScene切替直後に旧Viewを指すため、入力所有権には使いません。
        /// </summary>
        internal static bool IsPointerEventOwnedBySceneViewForTesting(
            EventType eventType,
            int button,
            bool alt,
            Vector2 mousePosition,
            int pixelWidth,
            int pixelHeight)
        {
            bool rightPointerEvent =
                eventType == EventType.MouseDown || eventType == EventType.MouseDrag;
            return rightPointerEvent && button == 1 && !alt &&
                pixelWidth > 0 && pixelHeight > 0 &&
                float.IsFinite(mousePosition.x) && float.IsFinite(mousePosition.y) &&
                mousePosition.x >= 0.0f && mousePosition.x < pixelWidth &&
                mousePosition.y >= 0.0f && mousePosition.y < pixelHeight;
        }

        internal static bool ShouldRoutePointerEventForTesting(
            bool hasLatchedGesture,
            EventType eventType,
            int button,
            bool alt,
            Vector2 mousePosition,
            int pixelWidth,
            int pixelHeight)
        {
            // MouseDown時点でScene Viewが所有したRMB clutchは、Unity標準と同じく
            // MouseUpまでcaptureを維持します。MouseJumpingや大きな物理マウス移動で
            // cursor座標が一時的にviewport外へ出ても、同じMouseDragを捨てません。
            if (hasLatchedGesture)
            {
                return eventType == EventType.MouseDrag && button == 1 && !alt;
            }

            return IsPointerEventOwnedBySceneViewForTesting(
                eventType,
                button,
                alt,
                mousePosition,
                pixelWidth,
                pixelHeight);
        }

        /// <summary>
        /// MouseDownで所有済みのgestureは、Unity標準clutchがTools.viewToolをFPSへ
        /// 反映するより先に最初のMouseDragが届いても継続します。MouseDownを取り逃した
        /// 復旧経路だけは、UnityがFPS操作だと確定した場合に限定します。
        /// </summary>
        internal static bool ShouldHandleDragForTesting(
            bool hasLatchedGesture,
            ViewTool viewTool) =>
            hasLatchedGesture || viewTool == ViewTool.FPS;

        /// <summary>
        /// Unity標準RMB clutchがMouseUpを消費し、解放後のIgnoreだけを公開する場合の
        /// 終了判定です。実際に姿勢を適用済みで、他GUI controlも所有していないgestureだけを
        /// 正常完了とし、未開始や競合中のIgnoreはCancelのままにします。
        /// </summary>
        internal static bool ShouldCompleteOnIgnoreForTesting(
            bool active,
            int appliedDragEventCount,
            int hotControl) =>
            active && appliedDragEventCount > 0 && hotControl == 0;

        internal static void ResetDiagnosticsForTesting(SceneView sceneView)
        {
            if (sceneView != null)
            {
                for (int index = PendingPostUnityApplications.Count - 1; index >= 0; index--)
                {
                    if (ReferenceEquals(PendingPostUnityApplications[index], sceneView))
                    {
                        PendingPostUnityApplications.RemoveAt(index);
                    }
                }
                States.Remove(sceneView);
            }
        }

        private static bool TryBegin(SceneView sceneView)
        {
            if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 logicalEye) ||
                !SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot))
            {
                return false;
            }

            if (!States.TryGetValue(sceneView, out DragState state))
            {
                state = new DragState();
                States.Add(sceneView, state);
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            state.Active = true;
            state.Completed = false;
            state.StartRotation = sceneView.rotation;
            state.StartEye = logicalEye;
            state.StartFocusPivot = snapshot.LogicalFocusPivot;
            state.RotationOriginEye = logicalEye;
            state.RotationOriginFocusPivot = snapshot.LogicalFocusPivot;
            state.StartPivotDistance = sceneView.cameraDistance;
            state.Orthographic = sceneView.camera.orthographic;
            state.InvertHorizontal = settings.LookInvertHorizontal;
            state.InvertVertical = settings.LookInvertVertical;
            state.CumulativeDelta = Vector2.zero;
            state.PendingCumulativeDelta = Vector2.zero;
            state.PendingRotation = Quaternion.identity;
            state.HasPendingRotation = false;
            state.AppliedDragEventCount = 0;
            state.LastAppliedRotation = Quaternion.identity;
            state.HasLastAppliedRotation = false;
            state.LastDiagnostic = "active";
            return true;
        }

        private static void Complete(SceneView sceneView)
        {
            Complete(sceneView, "completed:mouse-up");
        }

        private static void Complete(SceneView sceneView, string diagnostic)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                state.Active = false;
                state.Completed = true;
                state.LastDiagnostic = diagnostic;
            }
        }

        private static bool IsRotationEligible(SceneView sceneView) =>
            sceneView != null &&
            IsRotationEligibleForTesting(
                sceneView.in2DMode,
                sceneView.isRotationLocked);

        private static void OnEditorFocusChanged(bool focused)
        {
            if (!focused)
            {
                ClearAll();
            }
        }

        private static void ClearAll()
        {
            EditorApplication.delayCall -= ApplyPendingRotationsAfterUnity;
            s_PostUnityApplyScheduled = false;
            PendingPostUnityApplications.Clear();
            States.Clear();
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private sealed class DragState
        {
            internal bool Active;
            internal bool Completed;
            internal Quaternion StartRotation;
            internal LogicalPosition3 StartEye;
            internal LogicalPosition3 StartFocusPivot;
            internal LogicalPosition3 RotationOriginEye;
            internal LogicalPosition3 RotationOriginFocusPivot;
            internal float StartPivotDistance;
            internal bool Orthographic;
            internal bool InvertHorizontal;
            internal bool InvertVertical;
            internal Vector2 CumulativeDelta;
            internal Vector2 PendingCumulativeDelta;
            internal Quaternion PendingRotation;
            internal bool HasPendingRotation;
            internal bool PostUnityApplyScheduled;
            internal int AppliedDragEventCount;
            internal Quaternion LastAppliedRotation;
            internal bool HasLastAppliedRotation;
            internal string LastDiagnostic;
        }
    }
}
