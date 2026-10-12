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
        /// 何も選択していない透視投影では、Unity標準と同じくカーソル下の物体ではなく
        /// Logical Pivot（標準のsize）を基準にします。それ以外は<see cref="TryResolve"/>と同じです。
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

            if (active == null &&
                sceneView?.camera != null && !sceneView.camera.orthographic &&
                viewState != null &&
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView, out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot) &&
                TryResolvePivot(sceneView, viewState, snapshot.Pivot, out anchor))
            {
                deferToUnity = false;
                return true;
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
