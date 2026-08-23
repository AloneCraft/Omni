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
    /// （実機で確認済みの不具合）。<see cref="OmniNavigationMath.ResolveCappedApproachDistance"/>で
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
                Selection.activeGameObject, out LogicalPosition3 focus, out double radius);

            double currentDistance;
            // focusからeyeへ向かう単位ベクトル。pivotを視線後方へ押し出すときの向きに使う。
            // sceneView.rotation*Vector3.back はカメラが対象を正面に捉えているときしか
            // 正しくないため（対象を選び直した直後などは画面中心から外れている）、
            // 実際の論理位置から求める。正面に捉えているときは両者は一致する。
            Vector3 focusToEye = Vector3.zero;
            bool hasFocusToEye = false;
            if (hasFocus)
            {
                if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        sceneView, out LogicalPosition3 eye) ||
                    !LogicalPosition3.TryDifference(focus, eye, out LogicalVector3 toFocus))
                {
                    return;
                }

                double centreDistance = Magnitude(toFocus);
                currentDistance = centreDistance - radius;

                if (centreDistance > 0.0)
                {
                    focusToEye = new Vector3(
                        (float)(-toFocus.X.ToDouble() / centreDistance),
                        (float)(-toFocus.Y.ToDouble() / centreDistance),
                        (float)(-toFocus.Z.ToDouble() / centreDistance));
                    hasFocusToEye = IsFinite(focusToEye) && focusToEye != Vector3.zero;
                }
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

            // cameraDistanceの安全上限（SceneViewLogicalViewportController.ClampCameraDistanceが
            // 毎フレーム強制する上限と同じ式）を超える後退は、sceneView.sizeへそのまま反映しても
            // 次フレームに書き戻されて無効化される（実機で確認済みの不具合）。超過分は
            // LogicalPivotを視線後方へ押し出すことで表現する。
            double safeCeiling =
                SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(sceneView) *
                SceneViewLogicalViewportController.CameraDistanceLimitRatio;

            // 巨大な対象の表面すれすれでは、1ノッチの移動量がcameraDistance(float32)のulpを
            // 下回り、sceneView.sizeへ書いても丸めで完全に消える（実機で確認済みの不具合。
            // 半径131,072mの球の表面1.07mmで、移動量0.46mmに対しulpが15.6mm）。安全上限とは
            // 別に精度上限も掛け、小さい方を採用する。こちらも超過分はLogicalPivotへ逃がす。
            double stepMagnitude = System.Math.Abs(newSurfaceDistance - currentDistance);
            double precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            double ceiling = System.Math.Min(safeCeiling, precisionCeiling);

            OmniNavigationMath.ResolveCappedApproachDistance(
                newTotalDistance, ceiling, out double cappedTotalDistance, out double pivotExcess);

            double scale = cappedTotalDistance / oldCameraDistance;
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
                LogicalPosition3 recenterPivot = focus;
                if (pivotExcess > 0.0)
                {
                    Vector3 viewBackward = sceneView.rotation * Vector3.back;
                    if (hasFocusToEye)
                    {
                        viewBackward = focusToEye;
                    }

                    if (!TryOffsetLogicalPosition(
                            focus, viewBackward, pivotExcess, out recenterPivot))
                    {
                        return;
                    }
                }

                SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    sceneView, recenterPivot, newSize);
            }
            else
            {
                sceneView.size = newSize;
                if (pivotExcess > 0.0)
                {
                    Vector3 viewBackward = sceneView.rotation * Vector3.back;
                    var logicalDelta = new double3(
                        (double)viewBackward.x * pivotExcess,
                        (double)viewBackward.y * pivotExcess,
                        (double)viewBackward.z * pivotExcess);
                    SceneViewLogicalViewportController.TryTranslateLogicalCamera(
                        sceneView, logicalDelta);
                }
            }
        }

        /// <summary>
        /// <paramref name="direction"/>×<paramref name="magnitude"/>ぶんの論理オフセットを
        /// <paramref name="position"/>へ加算します。<paramref name="magnitude"/>はdoubleのまま
        /// 扱うため、<c>cameraDistance</c>の安全上限を大きく超える後退量でも精度を落としません。
        /// </summary>
        private static bool TryOffsetLogicalPosition(
            in LogicalPosition3 position, Vector3 direction, double magnitude,
            out LogicalPosition3 result)
        {
            result = LogicalPosition3.Zero;
            if (!LogicalScalar.TryFromDouble(direction.x * magnitude, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(direction.y * magnitude, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(direction.z * magnitude, out LogicalScalar z))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(position, new LogicalVector3(x, y, z), out result);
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

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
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
