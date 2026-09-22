using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEngine;
using UnityVector3 = UnityEngine.Vector3;
using UnityQuaternion = UnityEngine.Quaternion;

namespace Omni.Logical
{
    internal static partial class SceneViewViewportController
    {
        private sealed class NativeFlightFrame
        {
            internal Camera Camera;
            internal Position3 LogicalPivot;
            internal UnityVector3 PhysicalPivot;
            internal UnityQuaternion Rotation;
            internal OmniNativeFlightStepBridge.Sample Sample;
        }

        private sealed partial class ViewportState
        {
            internal Camera NativeFlightOwnerCamera;
            internal NativeFlightFrame PendingNativeFlightStep;
            internal int NativeFlightIntegratedSteps;
            internal string NativeFlightStepDiagnostic = "NotObserved";
        }

        private static bool s_NativeFlightEndSubscribed;

        private static bool OwnsNativeFlightTranslation(SceneView view, ViewportState state)
        {
            return s_NativeFlightEndSubscribed && OmniNativeFlightStepBridge.Available &&
                view != null && view.camera != null && state.NativeFlightOwnerCamera == view.camera &&
                state.PivotWritePath == PivotWritePath.Native && !UsesVirtualViewport(view) &&
                !OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view);
        }

        private static void PrepareNativeFlightStep(SceneView view, ViewportState state)
        {
            state.PendingNativeFlightStep = null;
            state.NativeFlightOwnerCamera = null;
            if (!s_NativeFlightEndSubscribed || view == null || view.camera == null ||
                SceneView.lastActiveSceneView != view || state.PivotWritePath != PivotWritePath.Native ||
                UsesVirtualViewport(view) || OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view) ||
                !OmniNativeFlightStepBridge.TryRead(view, out var sample)) return;
            state.NativeFlightOwnerCamera = view.camera;
            state.PendingNativeFlightStep = new NativeFlightFrame
            {
                Camera = view.camera, LogicalPivot = state.Pivot, PhysicalPivot = view.pivot,
                Rotation = view.rotation, Sample = sample,
            };
        }

        private static void CompleteNativeFlightStep(SceneView view)
        {
            if (view == null || !TryGetState(view, out var state)) return;
            NativeFlightFrame frame = state.PendingNativeFlightStep;
            state.PendingNativeFlightStep = null;
            if (frame == null || !OwnsNativeFlightTranslation(view, state) ||
                frame.Camera == null || frame.Camera != view.camera || SceneView.lastActiveSceneView != view ||
                !OmniNativeFlightStepBridge.TryRead(view, out var sample)) return;
            if (sample.TimerStamp == frame.Sample.TimerStamp ||
                !ReferenceEquals(sample.Motion, frame.Sample.Motion)) return;

            // Unity 自身がこの Layout で計算した速度・時間だけを使う。入力、加速、
            // イージング、解放後の減速を再実装せず、float 絶対座標への加算だけを置換する。
            UnityVector3 step = frame.Rotation * (sample.LocalVelocity * sample.DeltaTime);
            if (sample.DeltaTime < 0f || !IsFinite(step))
            {
                state.NativeFlightStepDiagnostic = "Unavailable: non-finite native step";
                state.NativeFlightOwnerCamera = null;
                return;
            }
            if (step.Equals(UnityVector3.zero)) return;
            bool integrated = TryIntegrateNativeFlightStep(view, frame.Camera, frame.LogicalPivot,
                frame.PhysicalPivot, frame.Rotation, step);
            if (!integrated)
                state.NativeFlightStepDiagnostic = "Unavailable: native motion boundary changed";
        }

        /// <summary>
        /// Unity の丸め済み絶対 pivot 差分ではなく、計算済み並進を Logical へ一度だけ積みます。
        /// Camera 置換・別所有者による書換え・不正値は採用しません。
        /// </summary>
        internal static bool TryIntegrateNativeFlightStep(SceneView view, Camera expectedCamera,
            Position3 expectedLogicalPivot, UnityVector3 beforePhysicalPivot,
            UnityQuaternion expectedRotation, UnityVector3 worldStep)
        {
            if (view == null || expectedCamera == null || view.camera != expectedCamera ||
                !TryGetState(view, out var state) || state.PivotWritePath != PivotWritePath.Native ||
                UsesVirtualViewport(view) || !state.Pivot.Equals(expectedLogicalPivot) ||
                !view.rotation.Equals(expectedRotation) || !IsFinite(beforePhysicalPivot) ||
                !IsFinite(worldStep) || worldStep.Equals(UnityVector3.zero) ||
                !view.pivot.Equals(beforePhysicalPivot + worldStep) ||
                !TryAddUnityDelta(expectedLogicalPivot, worldStep, out var nextPivot) ||
                !TryResolveUnityPivotFrom(nextPivot, out _)) return false;

            state.Pivot = nextPivot;
            TryTranslateFocus(state, worldStep);
            CommitCameraState(view, state, GetPhysicalCameraOffset(view));
            state.NativeFlightIntegratedSteps++;
            state.NativeFlightStepDiagnostic = "Applied";
            return true;
        }
    }
}
