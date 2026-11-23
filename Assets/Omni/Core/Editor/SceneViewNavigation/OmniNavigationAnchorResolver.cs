using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>統一ナビゲーションが固定するアンカーの由来です。</summary>
    internal enum OmniNavigationAnchorSource
    {
        ActiveSelection,
        PointerHit,
        Pivot,
    }

    /// <summary>
    /// 1回のジェスチャー中に固定するLogicalアンカーです。
    /// </summary>
    /// <remarks>
    /// 選択・Hit Testを開始後に読み直さないため、ドラッグ途中でHierarchy選択やカーソル下の
    /// オブジェクトが変わっても、カメラの基準は飛びません。
    /// </remarks>
    internal readonly struct OmniNavigationAnchor
    {
        internal readonly OmniNavigationAnchorSource Source;
        internal readonly Omni.Logical.Position3 Position;
        internal readonly Omni.Logical.Scalar Diameter;
        internal readonly Vector3 DisplayPosition;
        internal readonly Vector2 GuiPosition;
        internal readonly float MappedDepth;
        internal readonly UnityEngine.Object Target;
        internal readonly bool TargetWasResolved;

        internal OmniNavigationAnchor(
            OmniNavigationAnchorSource source,
            in Omni.Logical.Position3 logicalPosition,
            in Omni.Logical.Scalar logicalDiameter,
            Vector3 displayPosition,
            Vector2 guiPosition,
            float mappedDepth,
            UnityEngine.Object target)
        {
            Source = source;
            Position = logicalPosition;
            Diameter = logicalDiameter;
            DisplayPosition = displayPosition;
            GuiPosition = guiPosition;
            MappedDepth = mappedDepth;
            Target = target;
            TargetWasResolved = target != null;
        }

        internal bool HasTarget => TargetWasResolved;
    }

    /// <summary>
    /// Pan / Orbit / Dolly / Wheelが共通で使うアンカーを優先順位どおりに解決します。
    /// </summary>
    internal static class OmniNavigationAnchorResolver
    {
        private static readonly Vector2[] PointerPickOffsets =
        {
            Vector2.zero,
            new Vector2(-OmniNavigationMath.PointerPickRadiusPixels, 0f),
            new Vector2(OmniNavigationMath.PointerPickRadiusPixels, 0f),
            new Vector2(0f, -OmniNavigationMath.PointerPickRadiusPixels),
            new Vector2(0f, OmniNavigationMath.PointerPickRadiusPixels),
            new Vector2(
                -OmniNavigationMath.PointerPickRadiusPixels,
                -OmniNavigationMath.PointerPickRadiusPixels),
            new Vector2(
                OmniNavigationMath.PointerPickRadiusPixels,
                -OmniNavigationMath.PointerPickRadiusPixels),
            new Vector2(
                -OmniNavigationMath.PointerPickRadiusPixels,
                OmniNavigationMath.PointerPickRadiusPixels),
            new Vector2(
                OmniNavigationMath.PointerPickRadiusPixels,
                OmniNavigationMath.PointerPickRadiusPixels),
        };

        internal static bool TryResolve(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor)
        {
            return TryResolve(
                sceneView, viewState, mousePosition, out anchor, out _);
        }

        /// <summary>
        /// RadialのEntity公転は、選択中のLogical中心を優先します。画面外へ出た
        /// Entityも有限のGUI中心を起点にでき、姿勢や表示proxyを書き換えません。
        /// </summary>
        internal static bool TryResolveOrbit(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor,
            out bool deferToUnity)
        {
            anchor = default;
            deferToUnity = false;
            UnityEngine.Object active = Selection.activeObject;
            if (sceneView?.camera != null && viewState != null &&
                active != null && active is not GameObject && active is not Component)
            {
                OmniNavigationSelectionTargetResolution resolution =
                    OmniApproachDriver.ResolveNavigationTarget(
                        sceneView, active, out OmniNavigationTarget target);
                if (resolution == OmniNavigationSelectionTargetResolution.DeferToUnity)
                {
                    deferToUnity = true;
                    return false;
                }

                if (resolution == OmniNavigationSelectionTargetResolution.Resolved)
                {
                    if (TryCreateObjectAnchor(
                            sceneView, viewState, active, in target,
                            OmniNavigationAnchorSource.ActiveSelection,
                            out anchor) &&
                        IsVisible(sceneView, anchor.GuiPosition, anchor.MappedDepth))
                    {
                        return true;
                    }

                    Camera camera = sceneView.camera;
                    float depth = Mathf.Max(0.01f, sceneView.cameraDistance);
                    Vector3 display = camera.transform.position +
                        camera.transform.forward * depth;
                    Vector2 gui = new Vector2(
                        camera.pixelWidth * 0.5f,
                        camera.pixelHeight * 0.5f);
                    if (IsFinite(display) && IsFinite(gui))
                    {
                        anchor = new OmniNavigationAnchor(
                            OmniNavigationAnchorSource.ActiveSelection,
                            target.Position,
                            target.Diameter,
                            display,
                            gui,
                            depth,
                            active);
                        return true;
                    }
                }
            }

            return TryResolve(
                sceneView, viewState, mousePosition, out anchor, out deferToUnity);
        }

        /// <summary>
        /// ホイールのアンカーを解決します。
        /// 選択があるときは、対象が画面外・背後にあっても選択対象のLogical中心をアンカーにします
        /// （向きは変えずに、目の位置だけが対象へ近づく・離れる）。
        /// 何も選択していない透視投影では、カーソル下の面（Rendererの表面、外部の面、物の中心の順）を基準にし、
        /// 何も無いときだけLogical Pivot（標準のsize）を基準にします。それ以外は<see cref="TryResolve"/>と同じです。
        /// </summary>
        internal static bool TryResolveWheel(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor,
            out bool deferToUnity)
        {
            UnityEngine.Object active = Selection.activeObject;
            if (active != null && sceneView?.camera != null && viewState != null &&
                !sceneView.camera.orthographic)
            {
                OmniNavigationSelectionTargetResolution resolution =
                    OmniApproachDriver.ResolveNavigationTarget(
                        sceneView, active, out OmniNavigationTarget target);
                if (resolution == OmniNavigationSelectionTargetResolution.DeferToUnity)
                {
                    anchor = default;
                    deferToUnity = true;
                    return false;
                }

                if (resolution == OmniNavigationSelectionTargetResolution.Resolved &&
                    TryCreateSelectionWheelAnchor(sceneView, viewState, active, in target, out anchor))
                {
                    deferToUnity = false;
                    return true;
                }
            }

            // 何も選択していない透視投影では、カーソルの下の物（普通の Renderer、次に外部の面）へ近づきます。
            // 1 段の移動量はその物までの距離に比例するので、遠くを向けば大きく、近くでは細かく動きます。
            // 以前は Unity 標準と同じく Pivot（前方 cameraDistance、多くは 1 m）を基準にしていたため、
            // 地球の規模の Scene で 1 段が 1.5 cm のまま変えられませんでした（2026-11-23 の利用者判断で変更）。
            // カーソルの下に何も無いときだけ Pivot へ戻します。
            if (active == null &&
                sceneView?.camera != null && !sceneView.camera.orthographic &&
                viewState != null &&
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                if (OmniPointerSurfaceResolver.TryResolveSurfaceAnchor(
                        sceneView, viewState, mousePosition, out anchor) == OmniPointerSurfaceStatus.Hit ||
                    TryResolveExternalSurfaceAnchor(sceneView, viewState, mousePosition, out anchor) ||
                    TryResolvePointerAnchor(sceneView, viewState, mousePosition, out anchor) ||
                    TryResolvePivot(sceneView, viewState, snapshot.Pivot, out anchor))
                {
                    deferToUnity = false;
                    return true;
                }
            }

            return TryResolve(sceneView, viewState, mousePosition, out anchor, out deferToUnity);
        }

        /// <summary>
        /// 選択対象のホイールアンカーを作ります。画面内ならそのまま、画面外・背後でもLogical中心で固定します。
        /// 画面外のアンカーは画面上の位置を持たない（GuiPositionを非有限にする）ので、
        /// ホイール直後のアンカー表示（輪）は描かれません。
        /// </summary>
        internal static bool TryCreateSelectionWheelAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            UnityEngine.Object active,
            in OmniNavigationTarget target,
            out OmniNavigationAnchor anchor)
        {
            if (TryCreateObjectAnchor(
                    sceneView, viewState, active, in target,
                    OmniNavigationAnchorSource.ActiveSelection, out anchor) &&
                IsVisible(sceneView, anchor.GuiPosition, anchor.MappedDepth))
            {
                return true;
            }

            Camera camera = sceneView.camera;
            float depth = Mathf.Max(0.01f, sceneView.cameraDistance);
            Vector3 display = camera.transform.position + camera.transform.forward * depth;
            if (!IsFinite(display))
            {
                anchor = default;
                return false;
            }

            UnityEngine.Object identity = active is Component component ? component.gameObject : active;
            anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.ActiveSelection,
                target.Position,
                target.Diameter,
                display,
                new Vector2(float.NaN, float.NaN),
                depth,
                identity);
            return true;
        }

        /// <summary>
        /// Logicalアンカーを解決し、選択対象の表示空間が非互換ならUnity標準操作への委譲を返します。
        /// </summary>
        internal static bool TryResolve(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor,
            out bool deferToUnity)
        {
            anchor = default;
            deferToUnity = false;
            if (sceneView?.camera == null || viewState == null ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return false;
            }

            UnityEngine.Object active = Selection.activeObject;
            if (active != null)
            {
                OmniNavigationSelectionTargetResolution selectionResolution =
                    OmniApproachDriver.ResolveNavigationTarget(
                        sceneView, active, out OmniNavigationTarget selectionTarget);
                if (selectionResolution ==
                    OmniNavigationSelectionTargetResolution.DeferToUnity)
                {
                    deferToUnity = true;
                    return false;
                }

                if (selectionResolution == OmniNavigationSelectionTargetResolution.Resolved &&
                    TryCreateObjectAnchor(
                        sceneView, viewState, active, in selectionTarget,
                        OmniNavigationAnchorSource.ActiveSelection,
                        out OmniNavigationAnchor selected) &&
                    IsVisible(sceneView, selected.GuiPosition, selected.MappedDepth))
                {
                    anchor = selected;
                    return true;
                }
            }

            if (TryResolvePointerAnchor(sceneView, viewState, mousePosition, out OmniNavigationAnchor hit))
            {
                anchor = hit;
                return true;
            }

            return TryResolvePivot(
                sceneView, viewState, snapshot.Pivot, out anchor);
        }

        /// <summary>
        /// 中ドラッグ開始位置の最前面表面を優先し、背景だけをLogical Pivotへ戻します。
        /// 選択中オブジェクトはPanの基準に使いません。
        /// </summary>
        internal static bool TryResolvePan(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor,
            out OmniPointerSurfaceStatus surfaceStatus)
        {
            anchor = default;
            surfaceStatus = OmniPointerSurfaceResolver.TryResolveSurfaceAnchor(
                sceneView, viewState, mousePosition, out OmniNavigationAnchor surfaceAnchor);
            if (surfaceStatus == OmniPointerSurfaceStatus.Hit)
            {
                anchor = surfaceAnchor;
                return true;
            }

            if (surfaceStatus == OmniPointerSurfaceStatus.Unavailable ||
                sceneView?.camera == null || viewState == null ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return false;
            }

            return TryResolvePivot(sceneView, viewState, snapshot.Pivot, out anchor);
        }

        /// <summary>
        /// カーソルの視線が、外部の面（<see cref="Omni.ExternalNavigationSurfaces"/>。Earth2 の地表など）に当たる点を、近づく先にします。
        /// 視線は Scene View の Logical の目から、カーソルの向きへ伸ばします（主観の Radial では写像の中心が目なので、向きはそのまま一致します）。
        /// </summary>
        internal static bool TryResolveExternalSurfaceAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            if (sceneView?.camera == null ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 eye) ||
                !eye.Value.X.TryToDouble(out double ox) ||
                !eye.Value.Y.TryToDouble(out double oy) ||
                !eye.Value.Z.TryToDouble(out double oz))
            {
                return false;
            }

            // GUI の点（左上が原点、論理画素）を、カメラの画素（左下が原点）へ直して視線の向きを作る（描画の途中でなくても使えるように）。
            Camera camera = sceneView.camera;
            float pixelsPerPoint = Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f);
            Vector3 pixel = new Vector3(mousePosition.x * pixelsPerPoint, camera.pixelHeight - mousePosition.y * pixelsPerPoint, 0f);
            Vector3 direction = camera.ScreenPointToRay(pixel).direction.normalized;
            if (!IsFinite(direction) ||
                !Omni.ExternalNavigationSurfaces.TryCast(
                    ox, oy, oz, direction.x, direction.y, direction.z, out double distance) ||
                !Omni.Logical.Scalar.TryFromDouble(ox + direction.x * distance, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryFromDouble(oy + direction.y * distance, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryFromDouble(oz + direction.z * distance, out Omni.Logical.Scalar z))
            {
                return false;
            }

            var position = new Omni.Logical.Position3(new Omni.Logical.Vector3(in x, in y, in z));
            if (!OmniNavigationProjection.TryProject(
                    sceneView, viewState, position,
                    out Vector3 display, out Vector2 gui, out float mappedDepth) ||
                !IsFinite(gui))
            {
                return false;
            }

            anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.PointerHit,
                position,
                Omni.Logical.Scalar.Zero,
                display,
                gui,
                mappedDepth,
                null);
            return true;
        }

        internal static bool TryResolvePivot(
            SceneView sceneView,
            OmniViewState viewState,
            in Omni.Logical.Position3 logicalPivot,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            if (!OmniNavigationProjection.TryProject(
                    sceneView, viewState, logicalPivot,
                    out Vector3 display, out Vector2 gui, out float mappedDepth) ||
                !IsFinite(gui))
            {
                return false;
            }

            anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.Pivot,
                logicalPivot,
                Omni.Logical.Scalar.Zero,
                display,
                gui,
                mappedDepth,
                null);
            return true;
        }

        internal static bool TryResolveObjectAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            UnityEngine.Object target,
            OmniNavigationAnchorSource source,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            if (target == null ||
                !OmniApproachDriver.TryResolveNavigationTarget(
                    sceneView, target, out OmniNavigationTarget navigationTarget))
            {
                return false;
            }

            return TryCreateObjectAnchor(
                sceneView, viewState, target, in navigationTarget, source, out anchor);
        }

        private static bool TryCreateObjectAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            UnityEngine.Object target,
            in OmniNavigationTarget navigationTarget,
            OmniNavigationAnchorSource source,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            Omni.Logical.Position3 logicalCenter = navigationTarget.Position;
            Omni.Logical.Scalar logicalDiameter = navigationTarget.Diameter;
            if (
                !OmniNavigationProjection.TryProject(
                    sceneView, viewState, logicalCenter,
                    out Vector3 display, out Vector2 gui, out float mappedDepth))
            {
                return false;
            }

            // Component選択は従来のSelection.activeGameObjectと同じGameObject identityへ正規化します。
            // EntitySelectionProxyなどGameObjectを持たない選択だけは、そのObject自体を固定します。
            UnityEngine.Object targetIdentity = target is Component component
                ? component.gameObject
                : target;
            anchor = new OmniNavigationAnchor(
                source,
                logicalCenter,
                logicalDiameter,
                display,
                gui,
                mappedDepth,
                targetIdentity);
            return true;
        }

        private static bool TryResolvePointerAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 mousePosition,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            float bestSampleDistance = float.PositiveInfinity;
            float bestDepth = float.PositiveInfinity;
            EntityId bestEntityId = EntityId.None;
            bool hasCandidate = false;
            var seen = new HashSet<EntityId>();

            for (int i = 0; i < PointerPickOffsets.Length; i++)
            {
                Vector2 sample = mousePosition + PointerPickOffsets[i];
                if (!IsInsideViewport(sceneView.camera, sample))
                {
                    continue;
                }

                GameObject picked = OmniNavigationProjection.IsLogOrthographic(sceneView, viewState)
                    ? OmniOrthoLogGpuPicker.TryPick(sceneView, viewState, sample)
                    : HandleUtility.PickGameObject(sample, false);
                if (picked == null)
                {
                    continue;
                }

                EntityId entityId = picked.GetEntityId();
                if (!seen.Add(entityId) ||
                    !TryResolveObjectAnchor(
                        sceneView, viewState, picked, OmniNavigationAnchorSource.PointerHit,
                        out OmniNavigationAnchor candidate) ||
                    !IsVisible(sceneView, candidate.GuiPosition, candidate.MappedDepth))
                {
                    continue;
                }

                float sampleDistance = Vector2.Distance(sample, mousePosition);
                float depth = candidate.MappedDepth;
                if (!hasCandidate ||
                    sampleDistance < bestSampleDistance ||
                    (Mathf.Approximately(sampleDistance, bestSampleDistance) &&
                     (depth < bestDepth ||
                      (Mathf.Approximately(depth, bestDepth) &&
                       entityId.CompareTo(bestEntityId) < 0))))
                {
                    anchor = candidate;
                    bestSampleDistance = sampleDistance;
                    bestDepth = depth;
                    bestEntityId = entityId;
                    hasCandidate = true;
                }
            }

            return hasCandidate;
        }

        private static bool IsVisible(
            SceneView sceneView,
            Vector2 guiPosition,
            float mappedDepth)
        {
            if (sceneView?.camera == null || !IsFinite(guiPosition) ||
                !float.IsFinite(mappedDepth) || mappedDepth <= 0f)
            {
                return false;
            }

            return guiPosition.x >= 0f && guiPosition.x <= sceneView.camera.pixelWidth &&
                guiPosition.y >= 0f && guiPosition.y <= sceneView.camera.pixelHeight;
        }

        private static bool IsInsideViewport(Camera camera, Vector2 guiPosition)
        {
            return camera != null && IsFinite(guiPosition) &&
                guiPosition.x >= 0f && guiPosition.x <= camera.pixelWidth &&
                guiPosition.y >= 0f && guiPosition.y <= camera.pixelHeight;
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }

    /// <summary>各投影方式のLogical位置→表示位置を統一する薄いアダプターです。</summary>
    internal static class OmniNavigationProjection
    {
        internal static bool IsLogOrthographic(SceneView sceneView, OmniViewState viewState)
        {
            return sceneView?.camera != null && sceneView.camera.orthographic &&
                viewState != null && viewState.OrthoLogGridEnabled;
        }

        internal static bool TryProject(
            SceneView sceneView,
            OmniViewState viewState,
            in Omni.Logical.Position3 logicalPosition,
            out Vector3 displayPosition,
            out Vector2 guiPosition,
            out float mappedDepth)
        {
            displayPosition = Vector3.zero;
            guiPosition = Vector2.zero;
            mappedDepth = 0f;
            if (IsLogOrthographic(sceneView, viewState))
            {
                return OmniOrthoNavigationFrame.TryCreate(sceneView, viewState, out OmniOrthoNavigationFrame frame) &&
                    frame.TryProject(
                        logicalPosition, out displayPosition, out guiPosition, out mappedDepth);
            }

            return Omni.Logical.SceneViewViewportController.TryProjectTrackballPosition(
                sceneView, in logicalPosition, out displayPosition, out guiPosition, out mappedDepth);
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);
    }
}
