using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// ホイール単独での、選択対象（またはpivot）への接近・後退を扱います。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>フォーカスはUnityの<see cref="Selection"/>をそのまま使います。</b>画面中央Rayのような
    /// 独自の判定は持ちません（首を振るたびに基準が変わる旧仕様の不満点そのものだったため）。
    /// 選択を変えるまで基準は絶対に変わりません。
    /// </para>
    /// <para>
    /// <b>寄る基準は表面です。</b>中心距離ではなく「中心距離−半径」を縮めるため、
    /// 対象を貫通しません。1ノッチで縮む割合は固定（<see cref="OmniEditorSettings.ApproachStepRatio"/>）
    /// なので、開始距離に関わらず同じノッチ数で同じ割合だけ寄れます。
    /// </para>
    /// <para>
    /// <b>オービット中心を対象へ再センタリングします。</b>
    /// <see cref="SceneViewLogicalViewportController.TryRecenterLogicalPivot"/>が
    /// <c>state.LogicalPivot</c>を対象へ直接書き換え、現在の回転は変えません。Unityのカメラモデル
    /// (<c>eye = pivot - rotation*forward*cameraDistance</c>)により、これだけでカメラは
    /// 「現在向いている方角から見て対象を中心に据えた位置」へ自動的に収まります
    /// （Fキー・Frame Selectedのホイールによる連続版）。
    /// </para>
    /// <para>
    /// <b>無選択時はpivotを動かさず距離だけ変えます。</b>再センタリングする対象が無いため、
    /// 現在の<c>sceneView.cameraDistance</c>をそのまま基準距離として使います。
    /// </para>
    /// </remarks>
    internal static class OmniApproachDriver
    {
        /// <summary>
        /// このScene Viewのホイール接近・後退を1回ぶん処理します。
        /// </summary>
        /// <remarks>
        /// 平行投影（<see cref="OrthoSceneViewDriver"/>が既にホイールで奥行き移動を担当）と、
        /// 飛行中（<see cref="OmniFreeFlightDriver"/>がホイールで速度段を担当）は対象外です。
        /// </remarks>
        internal static void HandleSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || sceneView.camera == null ||
                sceneView.camera.orthographic || viewState == null)
            {
                return;
            }

            if (SceneViewLogicalViewportController.IsNativeFlying(sceneView))
            {
                return;
            }

            Event current = Event.current;
            if (current == null || current.type != EventType.ScrollWheel)
            {
                return;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            int steps = OmniNavigationMath.ResolveScrollSteps(
                viewState.ApproachScrollAccumulator - current.delta.y,
                settings.NavigationScrollStepThreshold, settings.NavigationScrollStepMaxPerEvent,
                out double remaining);
            viewState.ApproachScrollAccumulator = remaining;

            current.Use();

            if (steps == 0)
            {
                return;
            }

            ApplyApproachStep(sceneView, steps);
        }

        private static void ApplyApproachStep(SceneView sceneView, int steps)
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            bool hasFocus = TryResolveApproachFocus(
                Selection.activeGameObject, out LogicalPosition3 focus, out double radius);

            double currentDistance;
            if (hasFocus)
            {
                if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out LogicalPosition3 eye) ||
                    !LogicalPosition3.TryDifference(focus, eye, out LogicalVector3 toFocus))
                {
                    return;
                }

                currentDistance = Magnitude(toFocus) - radius;
            }
            else
            {
                currentDistance = sceneView.cameraDistance;
                radius = 0.0;
            }

            if (!OmniNavigationMath.TryResolveApproachDistance(
                    currentDistance, steps, settings.ApproachStepRatio,
                    settings.ApproachMinimumSurfaceDistance, out double newSurfaceDistance))
            {
                return;
            }

            double oldCameraDistance = sceneView.cameraDistance;
            float oldSize = sceneView.size;
            if (!double.IsFinite(oldCameraDistance) || !(oldCameraDistance > 0.0) ||
                !float.IsFinite(oldSize) || !(oldSize > 0f))
            {
                return;
            }

            double newTotalDistance = newSurfaceDistance + radius;
            double scale = newTotalDistance / oldCameraDistance;
            if (!double.IsFinite(scale) || scale <= 0.0)
            {
                return;
            }

            var newSize = (float)(oldSize * scale);
            if (!float.IsFinite(newSize) || newSize <= 0f)
            {
                return;
            }

            if (hasFocus)
            {
                SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    sceneView, focus, newSize);
            }
            else
            {
                sceneView.size = newSize;
            }
        }

        /// <summary>
        /// 選択対象から、接近の基準となる論理位置と半径を解決します。
        /// </summary>
        /// <remarks>
        /// <see cref="LogicalTransform"/>を持つ対象は<c>TryGetWorldLogicalExact</c>の合成
        /// スケールをそのまま半径（÷2）として使います（<see cref="SceneViewLogicalViewportController"/>の
        /// <c>FocusSelection</c>が<c>diameter</c>として使っているのと同じ規約）。持たない対象は
        /// <see cref="Renderer"/>のローカルBoundsを<see cref="LogicalRenderPose.Basis"/>で
        /// ワールド換算した対角長を半径の近似として使います（Rayを使わない、旧仕様最大の
        /// 複雑さを避けるための簡略化）。
        /// </remarks>
        internal static bool TryResolveApproachFocus(
            GameObject selected, out LogicalPosition3 focus, out double radius)
        {
            focus = LogicalPosition3.Zero;
            radius = 0.0;
            if (selected == null)
            {
                return false;
            }

            if (selected.TryGetComponent(out LogicalTransform logicalTransform) &&
                logicalTransform.TryGetWorldLogicalExact(
                    out LogicalPosition3 logicalPosition, out LogicalQuaternion _,
                    out LogicalScalar scale))
            {
                double candidateRadius = System.Math.Abs(scale.ToDouble()) * 0.5;
                if (!double.IsFinite(candidateRadius))
                {
                    return false;
                }

                focus = logicalPosition;
                radius = candidateRadius;
                return true;
            }

            if (selected.TryGetComponent(out Renderer renderer) &&
                LogicalRenderPose.TryResolve(renderer.transform, out LogicalRenderPose pose) &&
                pose.TryGetLogicalPosition(out LogicalPosition3 renderPosition) &&
                LogicalRenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds localBounds))
            {
                var localExtents = new double3(
                    localBounds.extents.x, localBounds.extents.y, localBounds.extents.z);
                double3 worldExtent = math.mul(pose.Basis, localExtents);
                double candidateRadius = math.length(worldExtent);
                if (!double.IsFinite(candidateRadius))
                {
                    return false;
                }

                focus = renderPosition;
                radius = candidateRadius;
                return true;
            }

            return false;
        }

        /// <summary>診断ログ等では使わない、この駆動専用の単純な大きさ計算です。</summary>
        private static double Magnitude(in LogicalVector3 vector)
        {
            double x = vector.X.ToDouble();
            double y = vector.Y.ToDouble();
            double z = vector.Z.ToDouble();
            return System.Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
