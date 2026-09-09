using Omni.Core;
using Omni.Editor.Diagnostics;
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
    /// <see cref="Omni.Logical.SceneViewViewportController.TryRecenterPivot"/>が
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

            if (Omni.Logical.SceneViewViewportController.IsNativeFlying(sceneView))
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
                Selection.activeGameObject, out Omni.Logical.Position3 focus, out Omni.Logical.Scalar radius);

            Omni.Logical.Scalar currentDistance;
            Omni.Logical.Vector3 focusToEye = Omni.Logical.Vector3.Zero;
            bool hasFocusToEye = false;
            if (hasFocus)
            {
                if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out Omni.Logical.Position3 eye) ||
                    !Omni.Logical.Position3.TryDifference(focus, eye, out Omni.Logical.Vector3 toFocus) ||
                    !Omni.Logical.Vector3.TryLength(toFocus, out Omni.Logical.Scalar centreDistance) ||
                    !Omni.Logical.Scalar.TrySubtract(centreDistance, radius, out currentDistance))
                {
                    return;
                }

                hasFocusToEye = centreDistance > Omni.Logical.Scalar.Zero &&
                    Omni.Logical.Vector3.TryNegate(toFocus, out Omni.Logical.Vector3 towardEye) &&
                    Omni.Logical.Vector3.TryNormalize(towardEye, out focusToEye);
            }
            else
            {
                if (!Omni.Logical.Scalar.TryFromFloat(
                        sceneView.cameraDistance, out currentDistance))
                {
                    return;
                }

                radius = Omni.Logical.Scalar.Zero;
            }

            // Inspectorの距離値はLogical正本から直接受け取り、以降もLogical演算に留めます。
            Omni.Logical.Scalar minimum = ResolveMinimumSurfaceDistance(radius, currentDistance);
            if (!(minimum > Omni.Logical.Scalar.Zero) ||
                !OmniNavigationMath.TryResolveApproachDistance(
                    currentDistance, steps, settings.ApproachStepRatio,
                    minimum, out Omni.Logical.Scalar newSurfaceDistance) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    sceneView.cameraDistance, out Omni.Logical.Scalar oldCameraDistance))
            {
                return;
            }

            float oldSize = sceneView.size;
            if (!(oldCameraDistance > Omni.Logical.Scalar.Zero) ||
                !float.IsFinite(oldSize) || !(oldSize > 0f) ||
                !Omni.Logical.Scalar.TryAdd(
                    newSurfaceDistance, radius, out Omni.Logical.Scalar newTotalDistance) ||
                !Omni.Logical.Scalar.TrySubtract(
                    newSurfaceDistance, currentDistance, out Omni.Logical.Scalar stepDelta) ||
                !TryAbsolute(stepDelta, out Omni.Logical.Scalar stepMagnitude))
            {
                return;
            }

            float safeCeilingFloat =
                Omni.Logical.SceneViewViewportController.ResolveCameraDistanceSafeCeiling(sceneView);
            if (!Omni.Logical.Scalar.TryFromFloat(
                    safeCeilingFloat, out Omni.Logical.Scalar safeCeiling))
            {
                return;
            }

            Omni.Logical.Scalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            Omni.Logical.Scalar ceiling = safeCeiling < precisionCeiling
                ? safeCeiling
                : precisionCeiling;
            if (!OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out Omni.Logical.Scalar cappedTotalDistance,
                    out Omni.Logical.Scalar pivotExcess) ||
                !Omni.Logical.Scalar.TryDivide(
                    cappedTotalDistance, oldCameraDistance, out Omni.Logical.Scalar logicalScale) ||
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
                Omni.Logical.Position3 recenterPivot = focus;
                if (pivotExcess > Omni.Logical.Scalar.Zero)
                {
                    if (!TryResolveViewBackward(
                            sceneView, hasFocusToEye, focusToEye,
                            out Omni.Logical.Vector3 focusViewBackward) ||
                        !TryOffsetPosition(
                            focus, focusViewBackward, pivotExcess, out recenterPivot))
                    {
                        return;
                    }
                }

                if (Omni.Logical.SceneViewViewportController.TryRecenterPivot(
                        sceneView, recenterPivot, newSize))
                {
                    OmniInvariantMonitor.NotifyApproachFrameApplied(
                        sceneView, "legacy wheel");
                }
                return;
            }

            sceneView.size = newSize;
            if (pivotExcess > Omni.Logical.Scalar.Zero &&
                TryResolveViewBackward(
                    sceneView, false, Omni.Logical.Vector3.Zero,
                    out Omni.Logical.Vector3 cameraViewBackward) &&
                Omni.Logical.Vector3.TryScale(
                    cameraViewBackward, pivotExcess, out Omni.Logical.Vector3 logicalDelta))
            {
                Omni.Logical.SceneViewViewportController.TryTranslateCamera(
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
        /// 保持できます。呼び出し側は得られた目の位置を<see cref="Omni.Logical.SceneViewViewportController.TryMoveCamera"/>
        /// で一括コミットします。
        /// </remarks>
        internal static bool TryResolveAnchoredApproachEye(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Vector3 fallbackFocusToEye,
            double steps,
            out Omni.Logical.Position3 desiredEye)
        {
            desiredEye = startEye;
            if (!Omni.Logical.Position3.TryDifference(
                    startEye, anchor.Position, out Omni.Logical.Vector3 focusToEye) ||
                !Omni.Logical.Vector3.TryLength(focusToEye, out Omni.Logical.Scalar centreDistance))
            {
                return false;
            }

            Omni.Logical.Vector3 direction;
            if (centreDistance > Omni.Logical.Scalar.Zero)
            {
                if (!Omni.Logical.Vector3.TryNormalize(focusToEye, out direction))
                {
                    return false;
                }
            }
            else if (!Omni.Logical.Vector3.TryNormalize(fallbackFocusToEye, out direction))
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TrySubtract(
                    centreDistance, anchor.Radius, out Omni.Logical.Scalar surfaceDistance) ||
                !OmniNavigationMath.TryResolveApproachDistance(
                    surfaceDistance,
                    steps,
                    OmniEditorSettings.instance.ApproachStepRatio,
                    ResolveMinimumSurfaceDistance(anchor.Radius, surfaceDistance),
                    out Omni.Logical.Scalar newSurfaceDistance) ||
                !Omni.Logical.Scalar.TryAdd(
                    newSurfaceDistance, anchor.Radius, out Omni.Logical.Scalar newCentreDistance) ||
                !(newCentreDistance > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Vector3.TryScale(
                    direction, newCentreDistance, out Omni.Logical.Vector3 newFocusToEye))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(
                anchor.Position, newFocusToEye, out desiredEye);
        }


        /// <summary>
        /// 対象の半径に応じた接近限界を求め、絶対距離設定による極小域での後退を防ぎます。
        /// </summary>
        internal static Omni.Logical.Scalar ResolveMinimumSurfaceDistance(Omni.Logical.Scalar radius, Omni.Logical.Scalar surfaceDistance)
        {
            Omni.Logical.Scalar configured = OmniEditorSettings.instance.ApproachMinimumSurfaceDistance;
            Omni.Logical.Scalar scale = radius;
            if (!(scale > Omni.Logical.Scalar.Zero) && !TryAbsolute(surfaceDistance, out scale)) return configured;
            // 設定値は上限として使い、極小対象では半径の1%まで下げます。
            // 絶対1µmを強制すると、nm対象への接近が逆向きのジャンプになります。
            if (!Omni.Logical.Scalar.TryFromFloat(0.01f, out var fraction) ||
                !Omni.Logical.Scalar.TryMultiply(scale, fraction, out var relative)) return configured;
            Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.One, -Omni.Logical.Precision.FractionalBits, out var quantum);
            if (relative < quantum) relative = quantum;
            return relative < configured ? relative : configured;
        }

        /// <summary>方向と大きさから論理オフセットを作り、指定した論理位置へ加算します。</summary>
        private static bool TryOffsetPosition(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Vector3 direction,
            in Omni.Logical.Scalar magnitude,
            out Omni.Logical.Position3 result)
        {
            result = Omni.Logical.Position3.Zero;
            return Omni.Logical.Vector3.TryScale(
                    direction, magnitude, out Omni.Logical.Vector3 offset) &&
                Omni.Logical.Position3.TryAdd(position, offset, out result);
        }

        /// <summary>
        /// Unity回転からの方向だけをfloat境界で取得し、Logical単位ベクトルへ変換します。
        /// </summary>
        private static bool TryResolveViewBackward(
            SceneView sceneView,
            bool hasFocusToEye,
            in Omni.Logical.Vector3 focusToEye,
            out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;
            if (hasFocusToEye)
            {
                result = focusToEye;
                return true;
            }

            return TrySnapAndNormalize(sceneView.rotation * Vector3.back, out result);
        }

        /// <summary>
        /// 軸に沿っているはずの回転でも、Quaternionの内部表現は1e-7～1e-8オーダーの
        /// 残差を持つことがあります。丸めずに使うとフォールバック方向が別軸へわずかに
        /// ずれ、その後の移動量全体へ乗算されてしまいます（実機で確認済みの不具合）。
        /// </summary>
        private static bool TrySnapAndNormalize(Vector3 value, out Omni.Logical.Vector3 result)
        {
            const float snapEpsilon = 1e-6f;
            result = Omni.Logical.Vector3.Zero;
            float x = Mathf.Abs(value.x) < snapEpsilon ? 0f : value.x;
            float y = Mathf.Abs(value.y) < snapEpsilon ? 0f : value.y;
            float z = Mathf.Abs(value.z) < snapEpsilon ? 0f : value.z;
            return Omni.Logical.Vector3.TryFromFloat3(
                    new float3(x, y, z),
                    out Omni.Logical.Vector3 logicalBackward) &&
                Omni.Logical.Vector3.TryNormalize(logicalBackward, out result);
        }

        /// <summary>単体テスト専用に、軸残差の丸めと正規化だけを公開します。</summary>
        internal static bool TrySnapAndNormalizeForTesting(Vector3 value, out Omni.Logical.Vector3 result)
        {
            return TrySnapAndNormalize(value, out result);
        }

        /// <summary>
        /// 選択対象から、接近の基準となる論理位置と論理半径を解決します。
        /// </summary>
        internal static bool TryResolveApproachFocus(
            GameObject selected,
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar radius)
        {
            focus = Omni.Logical.Position3.Zero;
            radius = Omni.Logical.Scalar.Zero;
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
            if (selected.TryGetComponent(out Omni.Logical.Transform logicalTransform) &&
                logicalTransform.TryGetWorld(
                    out Omni.Logical.Position3 logicalPosition, out Omni.Logical.Quaternion _,
                    out Omni.Logical.Scalar scale) &&
                TryAbsolute(scale, out Omni.Logical.Scalar absoluteScale) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    absoluteScale, -1, out Omni.Logical.Scalar logicalRadius))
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
            out Omni.Logical.Position3 focus,
            out Omni.Logical.Scalar radius)
        {
            focus = Omni.Logical.Position3.Zero;
            radius = Omni.Logical.Scalar.Zero;
            bool hasCorner = false;
            Omni.Logical.Scalar minX = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar minY = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar minZ = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar maxX = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar maxY = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar maxZ = Omni.Logical.Scalar.Zero;
            if (renderers == null)
            {
                return false;
            }

            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            {
                Renderer renderer = renderers[rendererIndex];
                if (renderer == null ||
                    !Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds localBounds) ||
                    !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose) ||
                    !pose.TryGetPosition(out Omni.Logical.Position3 position))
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
                    if (!Omni.Logical.Vector3.TryFromFloat3(
                            new float3(localCorner.x, localCorner.y, localCorner.z),
                            out Omni.Logical.Vector3 logicalCorner) ||
                        !Omni.Logical.Matrix3x3.TryMultiplyVector(
                            pose.Basis, logicalCorner, out Omni.Logical.Vector3 worldOffset) ||
                        !Omni.Logical.Position3.TryAdd(position, worldOffset, out Omni.Logical.Position3 worldCorner))
                    {
                        return false;
                    }

                    Omni.Logical.Vector3 value = worldCorner.Value;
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
                !Omni.Logical.Scalar.TryAdd(minX, maxX, out Omni.Logical.Scalar sumX) ||
                !Omni.Logical.Scalar.TryAdd(minY, maxY, out Omni.Logical.Scalar sumY) ||
                !Omni.Logical.Scalar.TryAdd(minZ, maxZ, out Omni.Logical.Scalar sumZ) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(sumX, -1, out Omni.Logical.Scalar centerX) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(sumY, -1, out Omni.Logical.Scalar centerY) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(sumZ, -1, out Omni.Logical.Scalar centerZ) ||
                !Omni.Logical.Scalar.TrySubtract(maxX, minX, out Omni.Logical.Scalar width) ||
                !Omni.Logical.Scalar.TrySubtract(maxY, minY, out Omni.Logical.Scalar height) ||
                !Omni.Logical.Scalar.TrySubtract(maxZ, minZ, out Omni.Logical.Scalar depth) ||
                !Omni.Logical.Vector3.TryLength(
                    new Omni.Logical.Vector3(width, height, depth), out Omni.Logical.Scalar diagonal) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(diagonal, -1, out radius))
            {
                return false;
            }

            focus = new Omni.Logical.Position3(new Omni.Logical.Vector3(centerX, centerY, centerZ));
            return true;
        }

        private static bool TryAbsolute(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Math.TryAbs(value, out result);
        }
    }
}
