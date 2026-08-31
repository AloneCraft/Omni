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
    /// MouseDown／MouseUpは消費しないため、Unity標準のhotControl、MouseJumping、
    /// RMB+WASDショートカットはそのまま機能します。MouseDragだけをUnity適用前に消費し、
    /// ドラッグ開始Quaternionと累積deltaから姿勢を毎回再構成するため、イベント分割や
    /// Repaint回数によるドリフトを発生させません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSpaceLookDriver
    {
        private static readonly Dictionary<SceneView, DragState> States = new();

        static OmniSpaceLookDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearAll;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.quitting -= ClearAll;
            EditorApplication.quitting += ClearAll;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
        }

        /// <summary>
        /// 現在のScene GUIイベントがOmni宇宙空間RMB Lookなら、論理正本へ姿勢を適用します。
        /// </summary>
        /// <returns>MouseDragを適用し、Unity標準回転を抑止した場合だけtrueです。</returns>
        internal static bool TryHandleSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            Event current = Event.current;
            if (sceneView?.camera == null || viewState == null || current == null)
            {
                return false;
            }

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                Cancel(sceneView);
                return false;
            }

            if ((current.type == EventType.MouseUp || current.rawType == EventType.MouseUp) &&
                current.button == 1)
            {
                Complete(sceneView);
                return false;
            }

            if (current.type == EventType.Ignore)
            {
                Cancel(sceneView);
                return false;
            }

            if (current.type == EventType.MouseDown &&
                current.button == 1 &&
                !current.alt &&
                IsRotationEligible(sceneView) &&
                SceneView.mouseOverWindow == sceneView)
            {
                TryBegin(sceneView);
                return false;
            }

            if (current.type != EventType.MouseDrag ||
                current.button != 1 ||
                current.alt)
            {
                return false;
            }

            if (!IsRotationEligible(sceneView) || Tools.viewTool != ViewTool.FPS)
            {
                Cancel(sceneView);
                return false;
            }

            if (!States.TryGetValue(sceneView, out DragState state) || !state.Active)
            {
                if (SceneView.mouseOverWindow != sceneView || !TryBegin(sceneView))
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
                Cancel(sceneView);
                return false;
            }

            bool applied = state.Orthographic
                ? SceneViewLogicalViewportController.TryApplyTrackballOrbitAroundTarget(
                    sceneView,
                    TrackballOrbitTargetMode.LogicalPivotFallback,
                    state.StartFocusPivot,
                    state.StartEye,
                    state.StartRotation,
                    state.StartPivotDistance,
                    rotation)
                : SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    sceneView, state.StartEye, rotation);
            if (!applied)
            {
                Cancel(sceneView);
                return false;
            }

            state.CumulativeDelta = nextCumulativeDelta;
            state.AppliedDragEventCount++;
            state.LastAppliedRotation = rotation;
            state.HasLastAppliedRotation = true;
            current.Use();
            sceneView.Repaint();
            return true;
        }

        /// <summary>指定Scene Viewの未完了RMB Lookを破棄します。</summary>
        internal static void Cancel(SceneView sceneView)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                state.Active = false;
                state.LastDiagnostic = "cancelled";
            }
        }

        /// <summary>直近の実RMB gestureで製品経路が受け取った入力と適用結果です。</summary>
        internal readonly struct SpaceLookDiagnostics
        {
            internal readonly bool Completed;
            internal readonly Quaternion StartRotation;
            internal readonly LogicalPosition3 StartEye;
            internal readonly Vector2 CumulativeDelta;
            internal readonly int AppliedDragEventCount;
            internal readonly Quaternion LastAppliedRotation;
            internal readonly bool HasLastAppliedRotation;
            internal readonly string Diagnostic;

            internal SpaceLookDiagnostics(
                bool completed,
                Quaternion startRotation,
                LogicalPosition3 startEye,
                Vector2 cumulativeDelta,
                int appliedDragEventCount,
                Quaternion lastAppliedRotation,
                bool hasLastAppliedRotation,
                string diagnostic)
            {
                Completed = completed;
                StartRotation = startRotation;
                StartEye = startEye;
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

        internal static void ResetDiagnosticsForTesting(SceneView sceneView)
        {
            if (sceneView != null)
            {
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
            state.StartPivotDistance = sceneView.cameraDistance;
            state.Orthographic = sceneView.camera.orthographic;
            state.InvertHorizontal = settings.LookInvertHorizontal;
            state.InvertVertical = settings.LookInvertVertical;
            state.CumulativeDelta = Vector2.zero;
            state.AppliedDragEventCount = 0;
            state.LastAppliedRotation = Quaternion.identity;
            state.HasLastAppliedRotation = false;
            state.LastDiagnostic = "active";
            return true;
        }

        private static void Complete(SceneView sceneView)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                state.Active = false;
                state.Completed = true;
                state.LastDiagnostic = "completed";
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
            internal float StartPivotDistance;
            internal bool Orthographic;
            internal bool InvertHorizontal;
            internal bool InvertVertical;
            internal Vector2 CumulativeDelta;
            internal int AppliedDragEventCount;
            internal Quaternion LastAppliedRotation;
            internal bool HasLastAppliedRotation;
            internal string LastDiagnostic;
        }
    }
}
