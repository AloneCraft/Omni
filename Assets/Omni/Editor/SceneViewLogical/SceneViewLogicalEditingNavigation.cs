using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>極小編集の操作を既存の論理視点へコミットします。位置の正本を複製しません。</summary>
    internal static partial class SceneViewLogicalViewportController
    {
        private sealed partial class ViewportState
        {
            internal LogicalScalar EditingSize = LogicalScalar.One;
            internal double LastNearUpdate;
            internal bool EditingProjectionTracked, EditingOrthographic;
            internal float EditingProjectionSize;
            internal Quaternion EditingRotation;
            internal readonly List<EditingViewBookmark> EditingHistory = new();
        }

        private readonly struct EditingViewBookmark
        {
            internal readonly LogicalPosition3 Eye, Focus;
            internal readonly LogicalScalar Size, Near;
            internal readonly Quaternion Rotation;
            internal readonly float ViewSize;
            internal readonly float OrthoDepthOffset;
            internal readonly bool Orthographic, AutomaticNear, EditingPreview;
            internal EditingViewBookmark(SceneView view, ViewportState viewport, LogicalPosition3 eye)
            {
                Eye = eye; Focus = viewport.LogicalFocusPivot; Size = viewport.EditingSize;
                Rotation = view.rotation; ViewSize = view.size; Orthographic = view.orthographic;
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                Near = state.LogicalNearClip; AutomaticNear = state.AutomaticLogicalNear;
                EditingPreview = state.EditingOrthographicPreview;
                OrthoDepthOffset = state.OrthoWarpDepthOffset;
            }
        }

        /// <summary>編集尺度だけを公開します。選択変更では更新しません。</summary>
        internal static LogicalScalar GetEditingSize(SceneView view) =>
            view != null && TryGetState(view, out var state) ? state.EditingSize : LogicalScalar.One;

        internal static bool CanRestoreEditingView(SceneView view) =>
            view != null && TryGetState(view, out var state) && state.EditingHistory.Count > 0;

        private static void CaptureEditingProjectionBasis(SceneView view, ViewportState state)
        {
            if (!state.EditingProjectionTracked) return;
            state.EditingOrthographic = view.orthographic;
            state.EditingProjectionSize = view.size;
            state.EditingRotation = view.rotation;
        }

        /// <summary>Unity標準の投影／軸切替でも、表示用proxyの距離差を論理移動へ混入させません。</summary>
        internal static bool SynchronizeNativeEditingProjection(SceneView view)
        {
            if (view?.camera == null || !TryGetState(view, out var state) ||
                !state.EditingProjectionTracked ||
                view.in2DMode || !OmniViewStateRegistry.GetOrCreate(view).IsSelfCenteredRadialSceneViewActive)
                return false;
            bool projectionChanged = state.EditingOrthographic != view.orthographic;
            if (IsNativeFlying(view)) state.EditingRotation = view.rotation;
            bool rotationChanged = !state.EditingRotation.Equals(view.rotation);
            if (!projectionChanged && !rotationChanged) return false;
            // 現在のcameraDistanceは既に新しい投影の値です。最後にコミットした基準からEyeを復元します。
            if (!TryAddUnityDelta(state.LogicalPivot, state.LastPhysicalCameraOffset, out var eye)) return false;
            if (rotationChanged)
            {
                if (!LogicalPosition3.TryDifference(eye, state.LogicalFocusPivot, out var offset) ||
                    !LogicalVector3.TryLength(offset, out var distance) ||
                    !LogicalVector3.TryFromFloat3((float3)(view.rotation * Vector3.back), out var backward) ||
                    !LogicalVector3.TryScale(backward, distance, out var nextOffset) ||
                    !LogicalPosition3.TryAdd(state.LogicalFocusPivot, nextOffset, out eye)) return false;
                state.EditingRotation = view.rotation;
            }
            float priorSize = state.EditingProjectionSize;
            bool orthographic = view.orthographic;
            state.EditingOrthographic = orthographic; // 再入する視点照会から同じ切替を処理させません。
            if (projectionChanged) return SetEditingProjection(view, eye, orthographic, priorSize);
            if (!TryAddUnityDelta(eye, -GetPhysicalCameraOffset(view), out var pivot)) return false;
            state.LogicalPivot = pivot;
            // rotationのsetterやLookAtを呼ばず、Unity標準の軸切替アニメーションを継続させます。
            CommitCameraState(view, state, GetPhysicalCameraOffset(view));
            return true;
        }

        private static bool FocusLogicalEditingSelection(SceneView view)
        {
            if (Selection.gameObjects.Length == 0 || !TryGetState(view, out var state) ||
                !TryResolveEditingEnvelope(Selection.gameObjects, out var focus, out var radius)) return false;
            if (!(radius > LogicalScalar.Zero))
                LogicalScalar.TryScaleByPowerOfTwo(state.EditingSize, -1, out radius);
            float halfFov = EditingHalfFov(view);
            float aspect = view.camera.aspect;
            if (!float.IsFinite(aspect) || aspect <= 0 || !(halfFov > 0)) return false;
            // SceneViewの保存画角は縦横の狭い側の画角です（縦長Viewでも同じ余白）。
            float limitingAngle = halfFov;
            if (!ScaleEditing(radius, 1.2f / Mathf.Sin(limitingAngle), out var distance) ||
                !ScaleEditing(radius, 2f, out var diameter) ||
                !TryGetLogicalCameraPosition(view, out var oldEye)) return false;
            var bookmark = new EditingViewBookmark(view, state, oldEye);
            if (!TryPlaceEditingView(view, focus, distance, view.rotation)) return false;
            // 履歴は小さく制限し、Scene Viewを閉じると既存stateと共に解放します。
            if (!TryGetLogicalCameraPosition(view, out var newEye) || oldEye != newEye ||
                bookmark.Focus != focus || bookmark.Size != diameter)
            {
                if (state.EditingHistory.Count >= 16) state.EditingHistory.RemoveAt(0);
                state.EditingHistory.Add(bookmark);
            }
            state.EditingSize = diameter;
            state.LastFramedTarget = ResolveFocusIdentity(Selection.activeGameObject);
            state.NearFrameApplied = false;
            UpdateAutomaticLogicalNear(view);
            if (view.orthographic) OmniViewStateRegistry.GetOrCreate(view).EditingOrthographicPreview = true;
            return true;
        }

        /// <summary>全選択の子Rendererを論理Boundsで囲みます。重複Rendererは除外します。</summary>
        internal static bool TryResolveEditingEnvelope(GameObject[] selection,
            out LogicalPosition3 center, out LogicalScalar radius)
        {
            center = LogicalPosition3.Zero; radius = LogicalScalar.Zero;
            if (selection == null) return false;
            var renderers = new HashSet<Renderer>();
            var points = new List<LogicalPosition3>();
            foreach (var selected in selection)
            {
                if (selected != null)
                {
                    bool hasRenderer = false;
                    foreach (var renderer in selected.GetComponentsInChildren<Renderer>(false))
                    {
                        renderers.Add(renderer);
                        hasRenderer |= LogicalRenderProxyRegistry.TryGetLocalBounds(renderer, out _);
                    }
                    if (!hasRenderer && LogicalRenderPose.TryResolve(selected.transform, out var pose) &&
                        pose.TryGetLogicalPosition(out var position)) points.Add(position);
                }
            }
            // Rendererの論理8頂点と、Rendererを持たない選択点を同じAABBへ加えます。
            bool found = false;
            LogicalVector3 min = default, max = default;
            foreach (var renderer in renderers)
            {
                if (!LogicalRenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds bounds) ||
                    !LogicalRenderPose.TryResolve(renderer.transform, out var pose) ||
                    !pose.TryGetLogicalPosition(out var position)) continue;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 local = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                        (corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                    if (!LogicalVector3.TryFromFloat3((float3)local, out var logical) ||
                        !LogicalMatrix3x3.TryMultiplyVector(pose.Basis, logical, out var offset) ||
                        !LogicalPosition3.TryAdd(position, offset, out var world)) return false;
                    Include(world.Value);
                }
            }
            foreach (var point in points) Include(point.Value);
            void Include(LogicalVector3 p)
            {
                if (!found) { min = max = p; found = true; }
                else
                {
                    min = new LogicalVector3(p.X < min.X ? p.X : min.X, p.Y < min.Y ? p.Y : min.Y, p.Z < min.Z ? p.Z : min.Z);
                    max = new LogicalVector3(p.X > max.X ? p.X : max.X, p.Y > max.Y ? p.Y : max.Y, p.Z > max.Z ? p.Z : max.Z);
                }
            }
            if (!found || !LogicalVector3.TrySubtract(max, min, out var span) ||
                !ScaleEditingVector(span, 0.5f, out var half) ||
                !LogicalVector3.TryAdd(min, half, out var middle) ||
                !LogicalVector3.TryLength(half, out radius)) return false;
            center = new LogicalPosition3(middle); return true;
        }

        /// <summary>論理注視点と距離から視点を作り、有限なUnity proxyへ分離します。</summary>
        internal static bool TryPlaceEditingView(SceneView view, in LogicalPosition3 focus,
            in LogicalScalar distance, Quaternion rotation)
        {
            if (view?.camera == null || !(distance > LogicalScalar.Zero) || !IsFinite(rotation) ||
                rotation.Equals(default(Quaternion)) || !TryGetState(view, out var state)) return false;
            if (!LogicalVector3.TryFromFloat3((float3)(rotation * Vector3.back), out var backward) ||
                !LogicalVector3.TryScale(backward, distance, out var offset) ||
                !LogicalPosition3.TryAdd(focus, offset, out var eye)) return false;
            float sine = Mathf.Sin(EditingHalfFov(view));
            float proxy = distance.TryToFloat(out float finiteDistance) && float.IsFinite(finiteDistance)
                ? Mathf.Clamp(finiteDistance, MinimumCameraDistanceProxy, ResolveCameraDistanceSafeCeiling(view))
                : ResolveCameraDistanceSafeCeiling(view);
            float size = proxy * sine;
            if (view.orthographic && (!ScaleEditing(distance, sine, out var halfHeight) ||
                !halfHeight.TryToFloat(out size) || !float.IsFinite(size) || size <= 0)) return false;
            state.EditingProjectionTracked = true;
            CaptureEditingProjectionBasis(view, state);
            view.LookAt(Vector3.zero, rotation, size, view.orthographic, true);
            view.camera.orthographic = view.orthographic;
            if (!TryMoveLogicalCamera(view, eye, rotation, OmniViewStateRegistry.GetOrCreate(view).ComparisonMode)) return false;
            OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
            state.LogicalFocusPivot = focus;
            UpdateAutomaticLogicalNear(view);
            return true;
        }

        /// <summary>一定倍率で接近します。透視では論理Eye、平行では表示範囲を更新します。</summary>
        internal static bool StepEditingDistance(SceneView view, bool closer)
        {
            if (!TryGetState(view, out var state)) return false;
            float factor = closer ? 1f / 1.2f : 1.2f;
            if (view.orthographic)
            {
                if (!TryGetLogicalCameraPosition(view, out var eye)) return false;
                float size = view.size * factor;
                if (!float.IsFinite(size) || size <= 0) return false;
                view.size = size;
                bool moved = TryMoveLogicalCamera(view, eye, view.rotation);
                OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
                return moved;
            }
            if (!TryGetLogicalCameraPosition(view, out var start) ||
                !LogicalPosition3.TryDifference(start, state.LogicalFocusPivot, out var delta) ||
                !LogicalVector3.TryLength(delta, out var distance) ||
                !ScaleEditing(distance, factor, out var next)) return false;
            return TryPlaceEditingView(view, state.LogicalFocusPivot, next, view.rotation);
        }

        /// <summary>軸方向／15度回転。距離を維持して論理回転中心の周囲を移動します。</summary>
        internal static bool RotateEditingView(SceneView view, Quaternion rotation)
        {
            if (!IsFinite(rotation) || rotation.Equals(default(Quaternion))) return false;
            // 連続回転の長さのずれを補正します。Fは保存済みの姿勢をそのまま使います。
            rotation = rotation.normalized;
            if (!TryGetState(view, out var state) || !TryGetLogicalCameraPosition(view, out var eye) ||
                !LogicalPosition3.TryDifference(eye, state.LogicalFocusPivot, out var offset) ||
                !LogicalVector3.TryLength(offset, out var distance)) return false;
            float size = view.size;
            bool result = TryPlaceEditingView(view, state.LogicalFocusPivot, distance, rotation);
            if (result && view.orthographic && TryGetLogicalCameraPosition(view, out var rotatedEye))
            {
                view.size = size;
                result = TryMoveLogicalCamera(view, rotatedEye, rotation);
                OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
            }
            return result;
        }

        /// <summary>回転中心の画面尺度を維持して透視／平行投影を切り替えます。</summary>
        internal static bool ToggleEditingProjection(SceneView view)
        {
            if (!TryGetLogicalCameraPosition(view, out var eye)) return false;
            return SetEditingProjection(view, eye, !view.orthographic, view.size);
        }

        private static bool SetEditingProjection(SceneView view, LogicalPosition3 eye, bool orthographic, float priorSize)
        {
            if (!TryGetState(view, out var state) ||
                !LogicalPosition3.TryDifference(eye, state.LogicalFocusPivot, out var delta) ||
                !LogicalVector3.TryLength(delta, out var distance)) return false;
            float halfFov = EditingHalfFov(view);
            state.EditingProjectionTracked = true;
            state.EditingOrthographic = orthographic;
            if (orthographic)
            {
                if (!ScaleEditing(distance, Mathf.Tan(halfFov), out var height) ||
                    !height.TryToFloat(out float size) || size <= 0 || !float.IsFinite(size)) return false;
                view.LookAt(Vector3.zero, view.rotation, size, true, true);
                // LookAtはSceneViewの状態だけを更新します。実Cameraは次Repaintまで旧投影で、
                // cameraDistanceがFOV=0の透視式へ入り最大値になるため、同時に同期します。
                view.camera.orthographic = true;
                OmniViewStateRegistry.GetOrCreate(view).EditingOrthographicPreview = true;
                bool moved = TryMoveLogicalCamera(view, eye, view.rotation);
                OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
                return moved;
            }
            if (!LogicalScalar.TryFromFloat(priorSize / Mathf.Tan(halfFov), out distance)) return false;
            view.orthographic = false;
            view.camera.orthographic = false;
            return TryPlaceEditingView(view, state.LogicalFocusPivot, distance, view.rotation);
        }

        /// <summary>Overlayから、直前のフォーカス前の視点へ戻します。</summary>
        internal static bool RestoreEditingView(SceneView view)
        {
            if (!TryGetState(view, out var state) || state.EditingHistory.Count == 0) return false;
            var prior = state.EditingHistory[state.EditingHistory.Count - 1];
            state.EditingOrthographic = prior.Orthographic;
            view.LookAt(Vector3.zero, prior.Rotation, prior.ViewSize, prior.Orthographic, true);
            view.camera.orthographic = prior.Orthographic;
            if (!TryMoveLogicalCamera(view, prior.Eye, prior.Rotation)) return false;
            state.EditingHistory.RemoveAt(state.EditingHistory.Count - 1);
            state.LogicalFocusPivot = prior.Focus; state.EditingSize = prior.Size;
            var settings = OmniViewStateRegistry.GetOrCreate(view);
            settings.AutomaticLogicalNear = prior.AutomaticNear; settings.LogicalNearClip = prior.Near;
            settings.EditingOrthographicPreview = prior.EditingPreview;
            settings.OrthoWarpDepthOffset = prior.OrthoDepthOffset;
            OrthoSceneViewDriver.NotifyNavigationZoom(view, settings);
            return true;
        }

        /// <summary>描画直前にも呼び、接近時のNear低下を同一フレームへ反映します。</summary>
        internal static void UpdateAutomaticLogicalNear(SceneView view)
        {
            if (view == null || !TryGetState(view, out var state)) return;
            var settings = OmniViewStateRegistry.GetOrCreate(view);
            double now = EditorApplication.timeSinceStartup;
            double elapsed = Math.Max(0, Math.Min(0.1, now - state.LastNearUpdate));
            state.LastNearUpdate = now;
            if (!settings.AutomaticLogicalNear || !settings.IsSelfCenteredRadialSceneViewActive ||
                !TryGetLogicalCameraPosition(view, out var eye) ||
                !LogicalPosition3.TryDifference(eye, state.LogicalFocusPivot, out var offset) ||
                !LogicalVector3.TryLength(offset, out var distance)) return;
            settings.LogicalNearClip = ResolveEditingNear(settings.LogicalNearClip, distance, state.EditingSize, elapsed);
        }

        internal static LogicalScalar ResolveEditingNear(LogicalScalar current, LogicalScalar distance,
            LogicalScalar size, double elapsed)
        {
            if (!ScaleEditing(distance < size ? distance : size, 0.01f, out var target)) return current;
            LogicalScalar.TryScaleByPowerOfTwo(LogicalScalar.One, -LogicalPrecision.FractionalBits, out var quantum);
            if (target < quantum) target = quantum;
            if (target <= current) return target;
            if (LogicalScalar.TryFromDouble(1 - Math.Exp(-Math.Max(0, elapsed) / 0.2), out var t) &&
                LogicalScalar.TryLerpLog2(current, target, t, out var smooth)) return smooth;
            return current;
        }

        private static bool ScaleEditing(LogicalScalar value, float factor, out LogicalScalar result)
        {
            result = default;
            return LogicalScalar.TryFromFloat(factor, out var scale) && LogicalScalar.TryMultiply(value, scale, out result);
        }
        // camera.fieldOfViewは平行投影で0になり得るため、保存された透視画角を使います。
        private static float EditingHalfFov(SceneView view) => view.cameraSettings.fieldOfView * Mathf.Deg2Rad * 0.5f;
        private static bool ScaleEditingVector(LogicalVector3 value, float factor, out LogicalVector3 result)
        {
            result = default;
            return LogicalScalar.TryFromFloat(factor, out var scale) && LogicalVector3.TryScale(value, scale, out result);
        }
    }
}
