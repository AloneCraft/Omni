using Omni.Editor.Viewport;
using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Viewport", sourceAssembly: null, sourceClassName: "SceneViewLogicalViewportController")]
    /// <summary>極小編集の操作を既存の論理視点へコミットします。位置の正本を複製しません。</summary>
    internal static partial class SceneViewViewportController
    {
        private sealed partial class ViewportState
        {
            internal Omni.Logical.Scalar EditingSize = Omni.Logical.Scalar.One;
            internal double LastNearUpdate;
            internal bool EditingProjectionTracked, EditingOrthographic;
            internal float EditingProjectionSize;
            internal bool HasEditingPerspectiveDistance;
            internal Omni.Logical.Scalar EditingPerspectiveDistance;
            internal float EditingPerspectiveOrthoSize;
            internal global::UnityEngine.Quaternion EditingRotation;
            internal readonly List<EditingViewBookmark> EditingHistory = new();
        }

        private readonly struct EditingViewBookmark
        {
            internal readonly Omni.Logical.Position3 Eye, Focus;
            internal readonly Omni.Logical.Scalar Size, Near;
            internal readonly global::UnityEngine.Quaternion Rotation;
            internal readonly float ViewSize;
            internal readonly float OrthoDepthOffset;
            internal readonly bool Orthographic, AutomaticNear, EditingPreview;
            internal EditingViewBookmark(SceneView view, ViewportState viewport, Omni.Logical.Position3 eye)
            {
                Eye = eye; Focus = viewport.FocusPivot; Size = viewport.EditingSize;
                Rotation = view.rotation; ViewSize = view.size; Orthographic = view.orthographic;
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
                Near = state.NearClip; AutomaticNear = state.AutomaticNear;
                EditingPreview = state.EditingOrthographicPreview;
                OrthoDepthOffset = state.OrthoWarpDepthOffset;
            }
        }

        /// <summary>編集尺度だけを公開します。選択変更では更新しません。</summary>
        internal static Omni.Logical.Scalar GetEditingSize(SceneView view) =>
            view != null && TryGetState(view, out var state) ? state.EditingSize : Omni.Logical.Scalar.One;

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
            if (!TryAddUnityDelta(state.Pivot, state.LastPhysicalCameraOffset, out var eye)) return false;
            if (rotationChanged)
            {
                if (!Omni.Logical.Position3.TryDifference(eye, state.FocusPivot, out var offset) ||
                    !Omni.Logical.Vector3.TryLength(offset, out var distance) ||
                    !Omni.Logical.Vector3.TryFromFloat3((float3)(view.rotation * global::UnityEngine.Vector3.back), out var backward) ||
                    !Omni.Logical.Vector3.TryScale(backward, distance, out var nextOffset) ||
                    !Omni.Logical.Position3.TryAdd(state.FocusPivot, nextOffset, out eye)) return false;
                state.EditingRotation = view.rotation;
            }
            float priorSize = state.EditingProjectionSize;
            bool orthographic = view.orthographic;
            state.EditingOrthographic = orthographic; // 再入する視点照会から同じ切替を処理させません。
            if (projectionChanged) return SetEditingProjection(view, eye, orthographic, priorSize);
            if (!TryAddUnityDelta(eye, -GetPhysicalCameraOffset(view), out var pivot)) return false;
            state.Pivot = pivot;
            // rotationのsetterやLookAtを呼ばず、Unity標準の軸切替アニメーションを継続させます。
            CommitCameraState(view, state, GetPhysicalCameraOffset(view));
            return true;
        }

        /// <summary>遠いフレームで対象を収める倍率（直径に対する、画角の狭い側での余白込みの比）です。</summary>
        private const float FarFrameEditingScale = 0.6f;

        private static bool FocusEditingSelection(SceneView view)
        {
            if (Selection.gameObjects.Length == 0 || !TryGetState(view, out var state) ||
                !TryResolveEditingEnvelope(
                    Selection.gameObjects, out var focus, out var diameter)) return false;
            if (!(diameter > Omni.Logical.Scalar.Zero))
            {
                // Rendererを持たない点対象にも、操作履歴ではなくLogical表現の最小単位を与えます。
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    Omni.Logical.Scalar.One,
                    -Omni.Logical.Precision.FractionalBits,
                    out diameter);
            }
            float halfFov = EditingHalfFov(view);
            float aspect = view.camera.aspect;
            if (!float.IsFinite(aspect) || aspect <= 0 || !(halfFov > 0)) return false;
            UnityEngine.Object focusIdentity = ResolveFocusIdentity(Selection.activeGameObject);
            bool useNear = ResolveNextFocusFrame(state, focusIdentity);
            // SceneViewの保存画角は縦横の狭い側の画角です（縦長Viewでも同じ余白）。
            float limitingAngle = halfFov;
            float frameScale = useNear ? 0.15f : FarFrameEditingScale;
            if (!ScaleEditing(diameter, frameScale / Mathf.Sin(limitingAngle), out var distance) ||
                (useNear && !TryKeepNearFrameOutsideDiameter(diameter, distance, out distance)) ||
                (useNear && !TryCapNearFrameAtFarFrame(diameter, limitingAngle, ref distance)) ||
                !TryGetCameraPosition(view, out var oldEye)) return false;
            var bookmark = new EditingViewBookmark(view, state, oldEye);
            if (!TryPlaceEditingView(view, focus, distance, view.rotation)) return false;
            // 履歴は小さく制限し、Scene Viewを閉じると既存stateと共に解放します。
            if (!TryGetCameraPosition(view, out var newEye) || oldEye != newEye ||
                bookmark.Focus != focus || bookmark.Size != diameter)
            {
                if (state.EditingHistory.Count >= 16) state.EditingHistory.RemoveAt(0);
                state.EditingHistory.Add(bookmark);
            }
            state.EditingSize = diameter;
            CommitFocusFrame(state, focusIdentity, useNear);
            UpdateAutomaticNear(view);
            if (view.orthographic) OmniViewStateRegistry.GetOrCreate(view).EditingOrthographicPreview = true;
            // 自己中心Radialの論理Fも、通常のFと同じく意図した大移動として監視へ伝えます。
            // 通知が無いと遠方天体へのFが「Move within bound」「Stable without input」の破れとして警告されます。
            Omni.Editor.Diagnostics.OmniInvariantMonitor.NotifyFocusFrameApplied(
                view,
                Selection.activeGameObject,
                true,
                $"frame={(useNear ? "near" : "far")}, size={view.size:G9}, distance={distance}");
            return true;
        }

        /// <summary>
        /// 近いフレームの距離を、同じ対象の遠いフレームの距離以下に抑えます。近いフレームの最小距離
        /// （<see cref="TryKeepNearFrameOutsideDiameter"/>、固定Near Clipの余白）は対象の大きさに依らないため、
        /// 小さい対象（既定の画角60°では直径＝Boundsの対角線が約4.5cm未満。画角が狭いほど閾値は小さい）では
        /// 遠いフレームより遠くなり、2回目のFで離れて対象が点以下になりました。
        /// </summary>
        private static bool TryCapNearFrameAtFarFrame(
            in Omni.Logical.Scalar diameter, float limitingAngle, ref Omni.Logical.Scalar nearDistance)
        {
            if (!ScaleEditing(diameter, FarFrameEditingScale / Mathf.Sin(limitingAngle),
                    out Omni.Logical.Scalar farDistance)) return false;
            if (farDistance < nearDistance) nearDistance = farDistance;
            return true;
        }

        /// <summary>全選択の子Rendererを論理Boundsで囲みます。重複Rendererは除外します。</summary>
        internal static bool TryResolveEditingEnvelope(GameObject[] selection,
            out Omni.Logical.Position3 center, out Omni.Logical.Scalar diameter)
        {
            center = Omni.Logical.Position3.Zero; diameter = Omni.Logical.Scalar.Zero;
            if (selection == null) return false;
            var renderers = new HashSet<Renderer>();
            var points = new List<Omni.Logical.Position3>();
            // Rendererを持たない対象（頂点を実行時に生成するVGの惑星など）は、INavigationBoundsSourceで大きさを宣言する。
            // 宣言が無いと点（直径0）として扱われ、巨大な天体でもFで天体の中心へ入っていた。実行時は何も問い合わせない
            // （Fやダブルクリックのときだけ、Editorがこの宣言を読む）。
            var declared = new List<(UnityEngine.Transform Transform, Bounds Bounds)>();
            var declaredSources = new List<Omni.Logical.INavigationBoundsSource>();
            foreach (var selected in selection)
            {
                if (selected != null)
                {
                    bool hasRenderer = false;
                    foreach (var renderer in selected.GetComponentsInChildren<Renderer>(false))
                    {
                        renderers.Add(renderer);
                        hasRenderer |= Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out _);
                    }
                    declaredSources.Clear();
                    selected.GetComponentsInChildren(false, declaredSources);
                    bool hasDeclared = false;
                    foreach (var source in declaredSources)
                    {
                        if (source is Component component && component != null &&
                            source.TryGetNavigationLocalBounds(out Bounds declaredBounds) &&
                            IsFiniteEditingBounds(declaredBounds))
                        {
                            declared.Add((component.transform, declaredBounds));
                            hasDeclared = true;
                        }
                    }
                    if (!hasRenderer && !hasDeclared && Omni.Logical.RenderPose.TryResolve(selected.transform, out var pose) &&
                        pose.TryGetPosition(out var position)) points.Add(position);
                }
            }
            // Rendererの論理8頂点と、Rendererを持たない選択点を同じAABBへ加えます。
            bool found = false;
            Omni.Logical.Vector3 min = default, max = default;
            var items = new List<(UnityEngine.Transform Transform, Bounds Bounds)>();
            foreach (var renderer in renderers)
            {
                if (Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds rendererBounds))
                    items.Add((renderer.transform, rendererBounds));
            }
            items.AddRange(declared);
            foreach (var item in items)
            {
                Bounds bounds = item.Bounds;
                if (!Omni.Logical.RenderPose.TryResolve(item.Transform, out var pose) ||
                    !pose.TryGetPosition(out var position)) continue;
                for (int corner = 0; corner < 8; corner++)
                {
                    global::UnityEngine.Vector3 doubledLocal =
                        bounds.center * 2f +
                        global::UnityEngine.Vector3.Scale(
                            bounds.size,
                            new global::UnityEngine.Vector3(
                                (corner & 1) == 0 ? -1 : 1,
                                (corner & 2) == 0 ? -1 : 1,
                                (corner & 4) == 0 ? -1 : 1));
                    if (!Omni.Logical.Vector3.TryFromFloat3(
                            (float3)doubledLocal, out var logicalDoubled) ||
                        !Omni.Logical.Matrix3x3.TryMultiplyVector(
                            pose.Basis, logicalDoubled, out var doubledOffset) ||
                        !ScaleEditingVectorByPowerOfTwo(
                            position.Value, 1, out var doubledPosition) ||
                        !Omni.Logical.Vector3.TryAdd(
                            doubledPosition, doubledOffset, out var doubledWorld))
                    {
                        return false;
                    }
                    Include(doubledWorld);
                }
            }
            foreach (var point in points)
            {
                if (!ScaleEditingVectorByPowerOfTwo(
                        point.Value, 1, out var doubledPoint))
                {
                    return false;
                }
                Include(doubledPoint);
            }
            void Include(Omni.Logical.Vector3 p)
            {
                if (!found) { min = max = p; found = true; }
                else
                {
                    min = new Omni.Logical.Vector3(p.X < min.X ? p.X : min.X, p.Y < min.Y ? p.Y : min.Y, p.Z < min.Z ? p.Z : min.Z);
                    max = new Omni.Logical.Vector3(p.X > max.X ? p.X : max.X, p.Y > max.Y ? p.Y : max.Y, p.Z > max.Z ? p.Z : max.Z);
                }
            }
            if (!found || !Omni.Logical.Vector3.TrySubtract(max, min, out var span) ||
                !ScaleEditingVectorByPowerOfTwo(span, -1, out var worldSpan) ||
                !Omni.Logical.Vector3.TryAdd(min, worldSpan, out var doubledMiddle) ||
                !ScaleEditingVectorByPowerOfTwo(doubledMiddle, -1, out var middle) ||
                !Omni.Logical.Vector3.TryLength(worldSpan, out diameter)) return false;
            // min/maxは実座標を2倍した値です。(min+max)/4は中間和が表現範囲を
            // 越え得るため、min+(max-min)/2という[min,max]内の補間を先に作り、
            // 最後に2で割って同じ中心を得ます。
            center = new Omni.Logical.Position3(middle); return true;
        }

        private static bool IsFiniteEditingBounds(Bounds bounds)
        {
            global::UnityEngine.Vector3 c = bounds.center, e = bounds.extents;
            return float.IsFinite(c.x) && float.IsFinite(c.y) && float.IsFinite(c.z) &&
                float.IsFinite(e.x) && float.IsFinite(e.y) && float.IsFinite(e.z) &&
                e.x >= 0f && e.y >= 0f && e.z >= 0f;
        }

        /// <summary>論理注視点と距離から視点を作り、有限なUnity proxyへ分離します。</summary>
        internal static bool TryPlaceEditingView(SceneView view, in Omni.Logical.Position3 focus,
            in Omni.Logical.Scalar distance, global::UnityEngine.Quaternion rotation)
        {
            if (view?.camera == null || !(distance > Omni.Logical.Scalar.Zero) || !IsFinite(rotation) ||
                rotation.Equals(default(global::UnityEngine.Quaternion)) || !TryGetState(view, out var state)) return false;
            if (!Omni.Logical.Vector3.TryFromFloat3((float3)(rotation * global::UnityEngine.Vector3.back), out var backward) ||
                !Omni.Logical.Vector3.TryScale(backward, distance, out var offset) ||
                !Omni.Logical.Position3.TryAdd(focus, offset, out var eye)) return false;
            float sine = Mathf.Sin(EditingHalfFov(view));
            float proxy = distance.TryToFloat(out float finiteDistance) && float.IsFinite(finiteDistance)
                ? Mathf.Clamp(finiteDistance, MinimumCameraDistanceProxy, ResolveCameraDistanceSafeCeiling(view))
                : ResolveCameraDistanceSafeCeiling(view);
            float size = proxy * sine;
            if (view.orthographic && (!ScaleEditing(distance, sine, out var halfHeight) ||
                !halfHeight.TryToFloat(out size) || !float.IsFinite(size) || size <= 0)) return false;
            state.EditingProjectionTracked = true;
            CaptureEditingProjectionBasis(view, state);
            view.LookAt(global::UnityEngine.Vector3.zero, rotation, size, view.orthographic, true);
            view.camera.orthographic = view.orthographic;
            OmniViewState omniState = OmniViewStateRegistry.GetOrCreate(view);
            bool preferObserverWarped =
                omniState.IsRadialSceneViewActive && !omniState.ExploreFromSceneView;
            if (!TryMoveCamera(view, eye, rotation, preferObserverWarped)) return false;
            OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
            state.FocusPivot = focus;
            UpdateAutomaticNear(view);
            return true;
        }

        /// <summary>一定倍率で接近します。透視では論理Eye、平行では表示範囲を更新します。</summary>
        internal static bool StepEditingDistance(SceneView view, bool closer)
        {
            if (!TryGetState(view, out var state)) return false;
            float factor = closer ? 1f / 1.2f : 1.2f;
            if (view.orthographic)
            {
                if (!TryGetCameraPosition(view, out var eye)) return false;
                float size = view.size * factor;
                if (!float.IsFinite(size) || size <= 0) return false;
                view.size = size;
                bool moved = TryMoveCamera(view, eye, view.rotation);
                OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
                if (moved) NotifyEditingViewReplaced(view, closer ? "Closer" : "Further");
                return moved;
            }
            if (!TryGetCameraPosition(view, out var start) ||
                !Omni.Logical.Position3.TryDifference(start, state.FocusPivot, out var delta) ||
                !Omni.Logical.Vector3.TryLength(delta, out var distance) ||
                !ScaleEditingRatio(distance, closer ? 5 : 6, closer ? 6 : 5, out var next)) return false;
            bool placed = TryPlaceEditingView(view, state.FocusPivot, next, view.rotation);
            if (placed) NotifyEditingViewReplaced(view, closer ? "Closer" : "Further");
            return placed;
        }

        /// <summary>軸方向／15度回転。距離を維持して論理回転中心の周囲を移動します。</summary>
        internal static bool RotateEditingView(SceneView view, global::UnityEngine.Quaternion rotation)
        {
            if (!IsFinite(rotation) || rotation.Equals(default(global::UnityEngine.Quaternion))) return false;
            // 連続回転の長さのずれを補正します。Fは保存済みの姿勢をそのまま使います。
            rotation = rotation.normalized;
            if (!TryGetState(view, out var state) || !TryGetCameraPosition(view, out var eye)) return false;
            float size = view.size;
            bool result;
            if (!view.orthographic)
            {
                float pivotDistance = view.cameraDistance;
                if (!float.IsFinite(pivotDistance) || pivotDistance < 0) return false;
                OrbitPresentationState presentation = CaptureOrbitPresentation(
                    view, state.FocusPivot, eye);
                result = TryApplyTrackballOrbitAroundTarget(
                    view, TrackballOrbitTargetMode.PivotFallback,
                    state.FocusPivot, eye, view.rotation, pivotDistance,
                    rotation, presentation, out _);
            }
            else
            {
                if (!Omni.Logical.Position3.TryDifference(eye, state.FocusPivot, out var offset) ||
                    !Omni.Logical.Vector3.TryLength(offset, out var distance)) return false;
                result = TryPlaceEditingView(view, state.FocusPivot, distance, rotation);
            }
            if (result && view.orthographic && TryGetCameraPosition(view, out var rotatedEye))
            {
                view.size = size;
                result = TryMoveCamera(view, rotatedEye, rotation);
                OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
            }
            if (result) NotifyEditingViewReplaced(view, "Rotate");
            return result;
        }

        /// <summary>回転中心の画面尺度を維持して透視／平行投影を切り替えます。</summary>
        internal static bool ToggleEditingProjection(SceneView view)
        {
            if (!TryGetCameraPosition(view, out var eye)) return false;
            bool toggled = SetEditingProjection(view, eye, !view.orthographic, view.size);
            if (toggled) NotifyEditingViewReplaced(view, "Projection");
            return toggled;
        }

        private static bool SetEditingProjection(SceneView view, Omni.Logical.Position3 eye, bool orthographic, float priorSize)
        {
            if (!TryGetState(view, out var state) ||
                !Omni.Logical.Position3.TryDifference(eye, state.FocusPivot, out var delta) ||
                !Omni.Logical.Vector3.TryLength(delta, out var distance)) return false;
            float halfFov = EditingHalfFov(view);
            state.EditingProjectionTracked = true;
            state.EditingOrthographic = orthographic;
            if (orthographic)
            {
                if (!ScaleEditing(distance, Mathf.Tan(halfFov), out var height) ||
                    !height.TryToFloat(out float size) || size <= 0 || !float.IsFinite(size)) return false;
                view.LookAt(global::UnityEngine.Vector3.zero, view.rotation, size, true, true);
                // LookAtはSceneViewの状態だけを更新します。実Cameraは次Repaintまで旧投影で、
                // cameraDistanceがFOV=0の透視式へ入り最大値になるため、同時に同期します。
                view.camera.orthographic = true;
                OmniViewStateRegistry.GetOrCreate(view).EditingOrthographicPreview = true;
                bool moved = TryMoveCamera(view, eye, view.rotation);
                OrthoSceneViewDriver.NotifyNavigationZoom(view, OmniViewStateRegistry.GetOrCreate(view));
                if (moved)
                {
                    // 平行投影のsizeはUnity境界のfloatです。ズームしていない投影往復で
                    // そこからLogical距離を再構成すると最小尺度では1量子ずれるため、
                    // 対応する透視距離を正本のまま保持します。
                    state.HasEditingPerspectiveDistance = true;
                    state.EditingPerspectiveDistance = distance;
                    state.EditingPerspectiveOrthoSize = view.size;
                }
                return moved;
            }
            if (state.HasEditingPerspectiveDistance &&
                priorSize.Equals(state.EditingPerspectiveOrthoSize))
            {
                distance = state.EditingPerspectiveDistance;
            }
            else if (!Omni.Logical.Scalar.TryFromFloat(
                         priorSize / Mathf.Tan(halfFov), out distance))
            {
                return false;
            }
            view.orthographic = false;
            view.camera.orthographic = false;
            bool placed = TryPlaceEditingView(view, state.FocusPivot, distance, view.rotation);
            if (placed) state.HasEditingPerspectiveDistance = false;
            return placed;
        }

        /// <summary>Overlayから、直前のフォーカス前の視点へ戻します。</summary>
        internal static bool RestoreEditingView(SceneView view)
        {
            if (!TryGetState(view, out var state) || state.EditingHistory.Count == 0) return false;
            var prior = state.EditingHistory[state.EditingHistory.Count - 1];
            state.EditingOrthographic = prior.Orthographic;
            view.LookAt(global::UnityEngine.Vector3.zero, prior.Rotation, prior.ViewSize, prior.Orthographic, true);
            view.camera.orthographic = prior.Orthographic;
            if (!TryMoveCamera(view, prior.Eye, prior.Rotation)) return false;
            state.EditingHistory.RemoveAt(state.EditingHistory.Count - 1);
            state.FocusPivot = prior.Focus; state.EditingSize = prior.Size;
            var settings = OmniViewStateRegistry.GetOrCreate(view);
            settings.AutomaticNear = prior.AutomaticNear; settings.NearClip = prior.Near;
            settings.EditingOrthographicPreview = prior.EditingPreview;
            settings.OrthoWarpDepthOffset = prior.OrthoDepthOffset;
            OrthoSceneViewDriver.NotifyNavigationZoom(view, settings);
            NotifyEditingViewReplaced(view, "Restore");
            return true;
        }

        /// <summary>
        /// Overlay操作または設定元Cameraへの一回同期がScene View姿勢を即時に
        /// 置き換えたことを不変条件モニタへ伝えます。
        /// </summary>
        /// <remarks>
        /// Overlayのボタン操作と自動化からの設定元Camera同期はScene ViewのIMGUI入力として
        /// 届かないため、通知しないと利用者が指示した視点変更が「Stable without input」の
        /// 破れとして警告されます（UB-014）。
        /// 比較基準だけを破棄し、違反の記録は残します。収束追跡を伴うFの通知
        /// （NotifyFocusFrameApplied）と混ざらないよう、共通の配置処理（TryPlaceEditingView）の中ではなく、
        /// 各操作または一回同期の成功時に呼びます。
        /// </remarks>
        private static void NotifyEditingViewReplaced(SceneView view, string operation)
        {
            Omni.Editor.Diagnostics.OmniInvariantMonitor.NotifyCameraDiscontinuity(
                view, "editing navigation: " + operation);
        }

        /// <summary>描画直前にも呼び、接近時のNear低下を同一フレームへ反映します。</summary>
        internal static void UpdateAutomaticNear(SceneView view)
        {
            if (view == null || !TryGetState(view, out var state)) return;
            var settings = OmniViewStateRegistry.GetOrCreate(view);
            double now = EditorApplication.timeSinceStartup;
            double elapsed = global::System.Math.Max(0, global::System.Math.Min(0.1, now - state.LastNearUpdate));
            state.LastNearUpdate = now;
            if (!settings.AutomaticNear || !settings.IsSelfCenteredRadialSceneViewActive ||
                !TryGetCameraPosition(view, out var eye) ||
                !Omni.Logical.Position3.TryDifference(eye, state.FocusPivot, out var offset) ||
                !Omni.Logical.Vector3.TryLength(offset, out var distance)) return;
            settings.NearClip = ResolveEditingNear(settings.NearClip, distance, state.EditingSize, elapsed);
        }

        internal static Omni.Logical.Scalar ResolveEditingNear(Omni.Logical.Scalar current, Omni.Logical.Scalar distance,
            Omni.Logical.Scalar size, double elapsed)
        {
            if (!ScaleEditing(distance < size ? distance : size, 0.01f, out var target)) return current;
            Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.One, -Omni.Logical.Precision.FractionalBits, out var quantum);
            if (target < quantum) target = quantum;
            if (target <= current) return target;
            if (Omni.Logical.Scalar.TryFromDouble(1 - global::System.Math.Exp(-global::System.Math.Max(0, elapsed) / 0.2), out var t) &&
                Omni.Logical.Scalar.TryLerpLog2(current, target, t, out var smooth)) return smooth;
            return current;
        }

        private static bool ScaleEditing(Omni.Logical.Scalar value, float factor, out Omni.Logical.Scalar result)
        {
            result = default;
            return Omni.Logical.Scalar.TryFromFloat(factor, out var scale) && Omni.Logical.Scalar.TryMultiply(value, scale, out result);
        }

        /// <summary>整数比を係数へ先に丸めず、積と商の最後で一度だけLogical量子へ丸めます。</summary>
        private static bool ScaleEditingRatio(
            Omni.Logical.Scalar value, int numerator, int denominator,
            out Omni.Logical.Scalar result)
        {
            result = default;
            if (numerator <= 0 || denominator <= 0 ||
                !Omni.Logical.Scalar.TryFromDouble(numerator, out var logicalNumerator) ||
                !Omni.Logical.Scalar.TryFromDouble(denominator, out var logicalDenominator))
            {
                return false;
            }

            if (Omni.Logical.Scalar.TryMultiply(
                    value, logicalNumerator, out var scaled))
            {
                return Omni.Logical.Scalar.TryDivide(
                    scaled, logicalDenominator, out result);
            }

            // 最終値が縮小側で表現できる場合は、中間積だけのoverflowで操作を拒否しない。
            return Omni.Logical.Scalar.TryDivide(
                       value, logicalDenominator, out var divided) &&
                   Omni.Logical.Scalar.TryMultiply(
                       divided, logicalNumerator, out result);
        }
        // camera.fieldOfViewは平行投影で0になり得るため、保存された透視画角を使います。
        private static float EditingHalfFov(SceneView view) => view.cameraSettings.fieldOfView * Mathf.Deg2Rad * 0.5f;
        private static bool ScaleEditingVector(Omni.Logical.Vector3 value, float factor, out Omni.Logical.Vector3 result)
        {
            result = default;
            return Omni.Logical.Scalar.TryFromFloat(factor, out var scale) && Omni.Logical.Vector3.TryScale(value, scale, out result);
        }

        private static bool ScaleEditingVectorByPowerOfTwo(
            in Omni.Logical.Vector3 value,
            int exponent,
            out Omni.Logical.Vector3 result)
        {
            result = default;
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.X, exponent, out var x) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.Y, exponent, out var y) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.Z, exponent, out var z))
            {
                return false;
            }

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }
    }
}
