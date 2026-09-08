using Omni.Core;
using Omni.Editor.Diagnostics;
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
            LogicalScalar minimum = ResolveMinimumSurfaceDistance(radius, currentDistance);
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
                SceneViewLogicalViewportController.ResolveCameraDistanceSafeCeiling(sceneView);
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

                if (SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                        sceneView, recenterPivot, newSize))
                {
                    OmniInvariantMonitor.NotifyApproachFrameApplied(
                        sceneView, "legacy wheel");
                }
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

            OmniInvariantMonitor.NotifyApproachFrameApplied(
                sceneView, "legacy wheel");
        }


        /// <summary>
        /// 固定アンカーの画面位置を変えずに、表面距離だけを指数曲線で変更する新しい目の位置を解きます。
        /// </summary>
        /// <remarks>
        /// Pivotをアンカーへ再センタリングしないため、画面中央以外のアンカーもDolly中に同じGUI位置を
        /// 保持できます。呼び出し側は得られた目の位置を<see cref="SceneViewLogicalViewportController.TryMoveLogicalCamera"/>
        /// で一括コミットします。
        /// </remarks>
        internal static bool TryResolveAnchoredApproachEye(
            in OmniNavigationAnchor anchor,
            in LogicalPosition3 startEye,
            in LogicalVector3 fallbackFocusToEye,
            double steps,
            out LogicalPosition3 desiredEye)
        {
            desiredEye = startEye;
            if (!LogicalPosition3.TryDifference(
                    startEye, anchor.LogicalPosition, out LogicalVector3 focusToEye) ||
                !LogicalVector3.TryLength(focusToEye, out LogicalScalar centreDistance))
            {
                return false;
            }

            LogicalVector3 direction;
            if (centreDistance > LogicalScalar.Zero)
            {
                if (!LogicalVector3.TryNormalize(focusToEye, out direction))
                {
                    return false;
                }
            }
            else if (!LogicalVector3.TryNormalize(fallbackFocusToEye, out direction))
            {
                return false;
            }

            if (!LogicalScalar.TrySubtract(
                    centreDistance, anchor.LogicalRadius, out LogicalScalar surfaceDistance) ||
                !OmniNavigationMath.TryResolveApproachDistance(
                    surfaceDistance,
                    steps,
                    OmniEditorSettings.instance.ApproachStepRatio,
                    ResolveMinimumSurfaceDistance(anchor.LogicalRadius, surfaceDistance),
                    out LogicalScalar newSurfaceDistance) ||
                !LogicalScalar.TryAdd(
                    newSurfaceDistance, anchor.LogicalRadius, out LogicalScalar newCentreDistance) ||
                !(newCentreDistance > LogicalScalar.Zero) ||
                !LogicalVector3.TryScale(
                    direction, newCentreDistance, out LogicalVector3 newFocusToEye))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(
                anchor.LogicalPosition, newFocusToEye, out desiredEye);
        }


        /// <summary>
        /// 対象の半径に応じた接近限界を求め、絶対距離設定による極小域での後退を防ぎます。
        /// </summary>
        internal static LogicalScalar ResolveMinimumSurfaceDistance(LogicalScalar radius, LogicalScalar surfaceDistance)
        {
            LogicalScalar configured = OmniEditorSettings.instance.ApproachMinimumSurfaceDistance;
            LogicalScalar scale = radius;
            if (!(scale > LogicalScalar.Zero) && !TryAbsolute(surfaceDistance, out scale)) return configured;
            // 設定値は上限として使い、極小対象では半径の1%まで下げます。
            // 絶対1µmを強制すると、nm対象への接近が逆向きのジャンプになります。
            if (!LogicalScalar.TryFromFloat(0.01f, out var fraction) ||
                !LogicalScalar.TryMultiply(scale, fraction, out var relative)) return configured;
            LogicalScalar.TryScaleByPowerOfTwo(LogicalScalar.One, -LogicalPrecision.FractionalBits, out var quantum);
            if (relative < quantum) relative = quantum;
            return relative < configured ? relative : configured;
        }

        /// <summary>方向と大きさから論理オフセットを作り、指定した論理位置へ加算します。</summary>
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

            // 子を含む全Rendererの8頂点をLogical空間で包む。Transform自身のScaleだけを
            // 半径にすると、複数Rendererを持つPrefabでDolly基準が一部の見た目を貫通します。
            Renderer[] renderers = selected.GetComponentsInChildren<Renderer>(false);
            if (TryResolveRendererEnvelope(renderers, out focus, out radius))
            {
                return true;
            }

            // Rendererを持たないLogicalTransformは、従来どおり合成スケールの半分を
            // 半径にする。論理オブジェクトだけで構成された既存シーンのDolly基準を保つ。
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


            return false;
        }

        /// <summary>
        /// 各RendererのローカルBoundsの8頂点を世界Logical座標へ変換し、全体を囲む球を返します。
        /// </summary>
        private static bool TryResolveRendererEnvelope(
            Renderer[] renderers,
            out LogicalPosition3 focus,
            out LogicalScalar radius)
        {
            focus = LogicalPosition3.Zero;
            radius = LogicalScalar.Zero;
            bool hasCorner = false;
            LogicalScalar minX = LogicalScalar.Zero;
            LogicalScalar minY = LogicalScalar.Zero;
            LogicalScalar minZ = LogicalScalar.Zero;
            LogicalScalar maxX = LogicalScalar.Zero;
            LogicalScalar maxY = LogicalScalar.Zero;
            LogicalScalar maxZ = LogicalScalar.Zero;
            if (renderers == null)
            {
                return false;
            }

            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                Renderer renderer = renderers[rendererIndex];
                if (renderer == null ||
                    !LogicalRenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds localBounds) ||
                    !LogicalRenderPose.TryResolve(renderer.transform, out LogicalRenderPose pose) ||
                    !pose.TryGetLogicalPosition(out LogicalPosition3 position))
                {
                    continue;
                }

                Vector3 center = localBounds.center;
                Vector3 extents = localBounds.extents;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 localCorner = center + new Vector3(
                        (corner & 1) == 0 ? -extents.x : extents.x,
                        (corner & 2) == 0 ? -extents.y : extents.y,
                        (corner & 4) == 0 ? -extents.z : extents.z);
                    if (!LogicalVector3.TryFromFloat3(
                            new float3(localCorner.x, localCorner.y, localCorner.z),
                            out LogicalVector3 logicalCorner) ||
                        !LogicalMatrix3x3.TryMultiplyVector(
                            pose.Basis, logicalCorner, out LogicalVector3 worldOffset) ||
                        !LogicalPosition3.TryAdd(position, worldOffset, out LogicalPosition3 worldCorner))
                    {
                        return false;
                    }

                    LogicalVector3 value = worldCorner.Value;
                    if (!hasCorner)
                    {
                        minX = maxX = value.X;
                        minY = maxY = value.Y;
                        minZ = maxZ = value.Z;
                        hasCorner = true;
                        continue;
                    }

                    if (value.X < minX) minX = value.X;
                    if (value.Y < minY) minY = value.Y;
                    if (value.Z < minZ) minZ = value.Z;
                    if (value.X > maxX) maxX = value.X;
                    if (value.Y > maxY) maxY = value.Y;
                    if (value.Z > maxZ) maxZ = value.Z;
                }
            }

            if (!hasCorner ||
                !LogicalScalar.TryAdd(minX, maxX, out LogicalScalar sumX) ||
                !LogicalScalar.TryAdd(minY, maxY, out LogicalScalar sumY) ||
                !LogicalScalar.TryAdd(minZ, maxZ, out LogicalScalar sumZ) ||
                !LogicalScalar.TryScaleByPowerOfTwo(sumX, -1, out LogicalScalar centerX) ||
                !LogicalScalar.TryScaleByPowerOfTwo(sumY, -1, out LogicalScalar centerY) ||
                !LogicalScalar.TryScaleByPowerOfTwo(sumZ, -1, out LogicalScalar centerZ) ||
                !LogicalScalar.TrySubtract(maxX, minX, out LogicalScalar width) ||
                !LogicalScalar.TrySubtract(maxY, minY, out LogicalScalar height) ||
                !LogicalScalar.TrySubtract(maxZ, minZ, out LogicalScalar depth) ||
                !LogicalVector3.TryLength(
                    new LogicalVector3(width, height, depth), out LogicalScalar diagonal) ||
                !LogicalScalar.TryScaleByPowerOfTwo(diagonal, -1, out radius))
            {
                return false;
            }

            focus = new LogicalPosition3(new LogicalVector3(centerX, centerY, centerZ));
            return true;
        }

        private static bool TryAbsolute(in LogicalScalar value, out LogicalScalar result)
        {
            return Omni.Logic.Math.TryAbs(value, out result);
        }
    }
}
