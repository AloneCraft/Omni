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
    /// <b>無選択時は、cameraDistanceの安全上限に達するまではpivotを動かさず距離だけ変えます。</b>
    /// 再センタリングする対象が無いため、現在の<c>sceneView.cameraDistance</c>をそのまま
    /// 基準距離として使います。
    /// </para>
    /// <para>
    /// <b>対象の内側にいる場合の挙動（後退で抜け出す・近づく方向は無効）は、
    /// このクラスではなく<see cref="OmniNavigationMath.TryResolveApproachDistance"/>側の
    /// 対称モデルに委ねています。</b>ここでは<c>currentDistance</c>（中心距離−半径、
    /// 負なら内側）をそのまま渡すだけで、符号による分岐は一切持ちません。
    /// </para>
    /// <para>
    /// <b>後退でcameraDistanceの安全上限を超える場合、超過分をLogicalPivotへ逃がします。</b>
    /// <c>SceneViewLogicalViewportController.ClampCameraDistance</c>が毎フレーム
    /// <c>cameraDistance</c>を上限付近へ強制的に書き戻すため、超過分を<c>sceneView.size</c>へ
    /// そのまま反映すると次フレームで打ち消され、後退が見た目上まったく効かなくなります
    /// （実機で確認済みの不具合）。<see cref="OmniNavigationMath.TryResolveCappedApproachDistance"/>で
    /// 超過分を分離し、視線後方（<c>rotation*Vector3.back</c>）へその分だけ
    /// <c>LogicalPivot</c>を押し出すことで、<c>cameraDistance</c>自体は安全な範囲に
    /// 留めたまま実際の目の位置（論理距離）は上限なく後退できます。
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

        internal static void ApplyApproachStep(SceneView sceneView, int steps)
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            bool hasFocus = TryResolveApproachFocus(
                Selection.activeGameObject, out LogicalPosition3 focus, out LogicalScalar radius);

            LogicalScalar currentDistance;
            LogicalVector3 focusToEye = LogicalVector3.Zero;
            bool hasFocusToEye = false;
            if (hasFocus)
            {
                if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out LogicalPosition3 eye) ||
                    !LogicalPosition3.TryDifference(focus, eye, out LogicalVector3 toFocus) ||
                    !LogicalVector3.TryLength(toFocus, out LogicalScalar centreDistance) ||
                    !LogicalScalar.TrySubtract(centreDistance, radius, out currentDistance))
                {
                    return;
                }

                hasFocusToEye = centreDistance > LogicalScalar.Zero &&
                    LogicalVector3.TryNegate(toFocus, out LogicalVector3 towardEye) &&
                    LogicalVector3.TryNormalize(towardEye, out focusToEye);
            }
            else
            {
                if (!LogicalScalar.TryFromFloat(
                        sceneView.cameraDistance, out currentDistance))
                {
                    return;
                }

                radius = LogicalScalar.Zero;
            }

            // Inspectorの距離値はLogical正本から直接受け取り、以降もLogical演算に留めます。
            LogicalScalar minimum = settings.ApproachMinimumSurfaceDistance;
            if (!(minimum > LogicalScalar.Zero) ||
                !OmniNavigationMath.TryResolveApproachDistance(
                    currentDistance, steps, settings.ApproachStepRatio,
                    minimum, out LogicalScalar newSurfaceDistance) ||
                !LogicalScalar.TryFromFloat(
                    sceneView.cameraDistance, out LogicalScalar oldCameraDistance))
            {
                return;
            }

            float oldSize = sceneView.size;
            if (!(oldCameraDistance > LogicalScalar.Zero) ||
                !float.IsFinite(oldSize) || !(oldSize > 0f) ||
                !LogicalScalar.TryAdd(
                    newSurfaceDistance, radius, out LogicalScalar newTotalDistance) ||
                !LogicalScalar.TrySubtract(
                    newSurfaceDistance, currentDistance, out LogicalScalar stepDelta) ||
                !TryAbsolute(stepDelta, out LogicalScalar stepMagnitude))
            {
                return;
            }

            float safeCeilingFloat =
                SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(sceneView) *
                SceneViewLogicalViewportController.CameraDistanceLimitRatio;
            if (!LogicalScalar.TryFromFloat(
                    safeCeilingFloat, out LogicalScalar safeCeiling))
            {
                return;
            }

            LogicalScalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            LogicalScalar ceiling = safeCeiling < precisionCeiling
                ? safeCeiling
                : precisionCeiling;
            if (!OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out LogicalScalar cappedTotalDistance,
                    out LogicalScalar pivotExcess) ||
                !LogicalScalar.TryDivide(
                    cappedTotalDistance, oldCameraDistance, out LogicalScalar logicalScale) ||
                !logicalScale.TryToFloat(out float scale))
            {
                return;
            }

            float newSize = oldSize * scale;
            if (!float.IsFinite(newSize) || !(newSize > 0f))
            {
                return;
            }

            if (hasFocus)
            {
                LogicalPosition3 recenterPivot = focus;
                if (pivotExcess > LogicalScalar.Zero)
                {
                    if (!TryResolveViewBackward(
                            sceneView, hasFocusToEye, focusToEye,
                            out LogicalVector3 focusViewBackward) ||
                        !TryOffsetLogicalPosition(
                            focus, focusViewBackward, pivotExcess, out recenterPivot))
                    {
                        return;
                    }
                }

                SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    sceneView, recenterPivot, newSize);
                return;
            }

            sceneView.size = newSize;
            if (pivotExcess > LogicalScalar.Zero &&
                TryResolveViewBackward(
                    sceneView, false, LogicalVector3.Zero,
                    out LogicalVector3 cameraViewBackward) &&
                LogicalVector3.TryScale(
                    cameraViewBackward, pivotExcess, out LogicalVector3 logicalDelta))
            {
                SceneViewLogicalViewportController.TryTranslateLogicalCamera(
                    sceneView, logicalDelta);
            }
        }

        /// <summary>
        /// 方向と大きさから論理オフセットを作り、指定した論理位置へ加算します。
        /// </summary>
        private static bool TryOffsetLogicalPosition(
            in LogicalPosition3 position,
            in LogicalVector3 direction,
            in LogicalScalar magnitude,
            out LogicalPosition3 result)
        {
            result = LogicalPosition3.Zero;
            return LogicalVector3.TryScale(
                    direction, magnitude, out LogicalVector3 offset) &&
                LogicalPosition3.TryAdd(position, offset, out result);
        }

        /// <summary>
        /// Unity回転からの方向だけをfloat境界で取得し、Logical単位ベクトルへ変換します。
        /// </summary>
        private static bool TryResolveViewBackward(
            SceneView sceneView,
            bool hasFocusToEye,
            in LogicalVector3 focusToEye,
            out LogicalVector3 result)
        {
            result = LogicalVector3.Zero;
            if (hasFocusToEye)
            {
                result = focusToEye;
                return true;
            }

            Vector3 physicalBackward = sceneView.rotation * Vector3.back;
            return LogicalVector3.TryFromFloat3(
                    new float3(
                        physicalBackward.x,
                        physicalBackward.y,
                        physicalBackward.z),
                    out LogicalVector3 logicalBackward) &&
                LogicalVector3.TryNormalize(logicalBackward, out result);
        }

        /// <summary>
        /// 選択対象から、接近の基準となる論理位置と論理半径を解決します。
        /// </summary>
        internal static bool TryResolveApproachFocus(
            GameObject selected,
            out LogicalPosition3 focus,
            out LogicalScalar radius)
        {
            focus = LogicalPosition3.Zero;
            radius = LogicalScalar.Zero;
            if (selected == null)
            {
                return false;
            }

            if (selected.TryGetComponent(out LogicalTransform logicalTransform) &&
                logicalTransform.TryGetWorldLogical(
                    out LogicalPosition3 logicalPosition, out LogicalQuaternion _,
                    out LogicalScalar scale) &&
                TryAbsolute(scale, out LogicalScalar absoluteScale) &&
                LogicalScalar.TryScaleByPowerOfTwo(
                    absoluteScale, -1, out LogicalScalar logicalRadius))
            {
                focus = logicalPosition;
                radius = logicalRadius;
                return true;
            }

            if (selected.TryGetComponent(out Renderer renderer) &&
                LogicalRenderPose.TryResolve(renderer.transform, out LogicalRenderPose pose) &&
                pose.TryGetLogicalPosition(out LogicalPosition3 renderPosition) &&
                LogicalRenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds localBounds) &&
                LogicalVector3.TryFromFloat3(
                    new float3(
                        localBounds.extents.x,
                        localBounds.extents.y,
                        localBounds.extents.z),
                    out LogicalVector3 localExtents) &&
                LogicalMatrix3x3.TryMultiplyVector(
                    pose.Basis, localExtents, out LogicalVector3 worldExtent) &&
                LogicalVector3.TryLength(worldExtent, out LogicalScalar rendererRadius))
            {
                focus = renderPosition;
                radius = rendererRadius;
                return true;
            }

            return false;
        }

        private static bool TryAbsolute(
            in LogicalScalar value,
            out LogicalScalar result)
        {
            if (!value.IsNegative)
            {
                result = value;
                return true;
            }

            return LogicalScalar.TryNegate(value, out result);
        }
    }
}
