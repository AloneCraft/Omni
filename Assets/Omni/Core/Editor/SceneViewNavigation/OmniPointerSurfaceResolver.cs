using System.Collections.Generic;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using Omni.Editor.Viewport;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>ポインター直下の描画表面を解決した結果です。</summary>
    internal enum OmniPointerSurfaceStatus
    {
        Hit,
        Miss,
        Unavailable,
    }

    /// <summary>
    /// Scene Viewに実際に描かれた最前面Meshと、その表面上のLogical位置を解決します。
    /// </summary>
    /// <remarks>
    /// EarthToMoonを含むOmniのScene View編集で使います。Colliderや選択状態には依存せず、
    /// GPU ID Pickingで最前面Rendererを確定してから、同じワープ済み三角形上の交点を
    /// Logical座標へ戻します。
    /// </remarks>
    internal static class OmniPointerSurfaceResolver
    {
        private const int ExactPickPixelIndex = 24;

        private static readonly List<float3> MappedVertices = new();
        private static readonly List<bool> ValidVertices = new();
        private static readonly List<Vector2> ProjectedVertices = new();
        private static readonly List<float> ProjectedDepths = new();

        /// <summary>ポインター先端にある最前面の描画対象だけを取得します。</summary>
        internal static OmniPointerSurfaceStatus TryResolveTarget(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 guiPosition,
            out GameObject target)
        {
            return ResolveTarget(sceneView, viewState, guiPosition, hoverFrame: false, out target);
        }

        /// <summary>
        /// ホバー輪郭用に、ポインター先端の最前面描画対象を取得します。
        /// 視点とSceneが変わらない間は全画面IDフレームを再利用するため、ポインター移動ごとに
        /// GPU描画しません。クリックやMMBの確定には使わず、
        /// それらは<see cref="TryResolveTarget"/>で現在フレームを再取得します。
        /// </summary>
        internal static OmniPointerSurfaceStatus TryResolveHoverTarget(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 guiPosition,
            out GameObject target)
        {
            return ResolveTarget(sceneView, viewState, guiPosition, hoverFrame: true, out target);
        }

        private static OmniPointerSurfaceStatus ResolveTarget(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 guiPosition,
            bool hoverFrame,
            out GameObject target)
        {
            target = null;
            if (sceneView?.camera == null || viewState == null || !IsFinite(guiPosition))
            {
                return OmniPointerSurfaceStatus.Unavailable;
            }

            float pixelsPerPoint = Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f);
            Vector2 pixelPosition = guiPosition * pixelsPerPoint;

            if (viewState.IsRadialSceneViewActive &&
                !viewState.ExploreFromSceneView &&
                viewState.StandardDisplayMode == OmniMeshDisplayMode.None &&
                viewState.RadialDisplayMode == OmniMeshDisplayMode.None)
            {
                // 比較対象が0件の表示契約です。投影方式を問わずGPU Pickingへ入らず、
                // Hover/MMBとも確定Missにします。
                return OmniPointerSurfaceStatus.Miss;
            }

            if (OmniNavigationProjection.IsLogOrthographic(sceneView, viewState))
            {
                OmniOrthoLogGpuPicker.PickResult orthoResult =
                    OmniOrthoLogGpuPicker.TryPickDetailed(
                        sceneView, viewState, pixelPosition);
                target = orthoResult.Hit;
                return orthoResult.Status;
            }

            OmniSelfCenteredRadialGpuPicker.PickResult result;
            if (viewState.IsRadialSceneViewActive)
            {
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(
                        sceneView.camera);
                result = hoverFrame
                    ? OmniSelfCenteredRadialGpuPicker.TryPickHover(
                        sceneView, in context, radial: true, pixelPosition)
                    : OmniSelfCenteredRadialGpuPicker.TryPickDetailed(
                        sceneView,
                        in context,
                        pixelPosition,
                        excluded: null,
                        samplePixelIndex: ExactPickPixelIndex);
            }
            else if (hoverFrame)
            {
                Omni.Logical.SceneViewRenderContext context = default;
                result = OmniSelfCenteredRadialGpuPicker.TryPickHover(
                    sceneView, in context, radial: false, pixelPosition);
            }
            else
            {
                result = OmniSelfCenteredRadialGpuPicker.TryPickUnityDetailed(
                    sceneView,
                    pixelPosition,
                    ExactPickPixelIndex);
            }

            target = result.Hit;
            return result.Status switch
            {
                OmniSelfCenteredRadialGpuPicker.PickStatus.Hit when target != null =>
                    OmniPointerSurfaceStatus.Hit,
                OmniSelfCenteredRadialGpuPicker.PickStatus.Miss =>
                    OmniPointerSurfaceStatus.Miss,
                _ => OmniPointerSurfaceStatus.Unavailable,
            };
        }

        /// <summary>
        /// ポインター先端の最前面メッシュ表面を、中ドラッグで固定するLogicalアンカーへ変換します。
        /// </summary>
        internal static OmniPointerSurfaceStatus TryResolveSurfaceAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 guiPosition,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            OmniPointerSurfaceStatus status = TryResolveTarget(
                sceneView, viewState, guiPosition, out GameObject target);
            if (status != OmniPointerSurfaceStatus.Hit)
            {
                return status;
            }

            return TryResolveSurfaceAnchor(
                sceneView, viewState, guiPosition, target, out anchor)
                ? OmniPointerSurfaceStatus.Hit
                : OmniPointerSurfaceStatus.Unavailable;
        }

        private static bool TryResolveSurfaceAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 guiPosition,
            GameObject target,
            out OmniNavigationAnchor anchor)
        {
            anchor = default;
            Camera camera = sceneView.camera;
            if (target == null ||
                !target.TryGetComponent(out Renderer renderer) ||
                !target.TryGetComponent(out MeshFilter filter) ||
                filter.sharedMesh == null ||
                !OmniMeshDataCache.TryGetData(
                    filter.sharedMesh, out Vector3[] localVertices, out int[] triangles))
            {
                return false;
            }

            bool radial = viewState.IsSelfCenteredRadialSceneViewActive;
            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(camera);
            if (!TryResolveCameraPosition(
                    sceneView, viewState, radial, in context,
                    out Omni.Logical.Position3 cameraPosition) ||
                (!Omni.Logical.RenderPose.TryResolve(
                     filter.transform, out Omni.Logical.RenderPose pose) &&
                 !global::Omni.RadialGlobalRenderSystem.TryResolveRenderPose(
                     renderer, camera, in context, out pose)))
            {
                return false;
            }

            RadialSettings curve = radial
                ? Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState)
                : RadialSettings.Default;
            Vector3 localSurface;
            Vector3 mappedSurface;
            if (OmniNavigationProjection.IsLogOrthographic(sceneView, viewState))
            {
                Vector2 pixelPosition = guiPosition *
                    Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f);
                if (!TryIntersectLogOrthographicMesh(
                        sceneView,
                        viewState,
                        in pose,
                        pixelPosition,
                        localVertices,
                        triangles,
                        out localSurface,
                        out float projectedDepth))
                {
                    return false;
                }

                mappedSurface = camera.transform.forward * projectedDepth;
            }
            else if (!OmniSelectionOutline.TryFillCameraRelativeVertices(
                         in pose,
                         cameraPosition,
                         curve,
                         radial,
                         localVertices,
                         MappedVertices,
                         ValidVertices,
                         context) ||
                     !TryCreateCameraRelativeRay(camera, guiPosition, out Ray ray) ||
                     !TryIntersectMappedMesh(
                         ray,
                         localVertices,
                         triangles,
                         MappedVertices,
                         ValidVertices,
                         out localSurface,
                         out mappedSurface))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(localSurface.x, localSurface.y, localSurface.z),
                    out Omni.Logical.Vector3 logicalLocal) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(
                    pose.Basis, logicalLocal, out Omni.Logical.Vector3 logicalOffset) ||
                !Omni.Logical.Position3.TryAdd(
                    pose.Position, logicalOffset, out Omni.Logical.Position3 logicalSurface) ||
                !OmniNavigationProjection.TryProject(
                    sceneView,
                    viewState,
                    logicalSurface,
                    out _,
                    out Vector2 projectedGui,
                    out float mappedDepth))
            {
                return false;
            }

            Vector3 displayPosition = camera.transform.position + mappedSurface;
            anchor = new OmniNavigationAnchor(
                OmniNavigationAnchorSource.PointerHit,
                logicalSurface,
                Omni.Logical.Scalar.Zero,
                displayPosition,
                projectedGui,
                mappedDepth,
                target);
            return true;
        }

        /// <summary>
        /// 対数正投影で実際にラスタライズされる投影済み三角形から表面点を復元します。
        /// </summary>
        private static bool TryIntersectLogOrthographicMesh(
            SceneView sceneView,
            OmniViewState viewState,
            in Omni.Logical.RenderPose pose,
            Vector2 pixelPosition,
            IReadOnlyList<Vector3> localVertices,
            IReadOnlyList<int> triangles,
            out Vector3 localSurface,
            out float projectedDepth)
        {
            localSurface = Vector3.zero;
            projectedDepth = 0f;
            ProjectedVertices.Clear();
            ProjectedDepths.Clear();
            ValidVertices.Clear();
            for (int index = 0; index < localVertices.Count; index++)
            {
                Vector3 local = localVertices[index];
                Vector2 projected = Vector2.zero;
                float depth = 0f;
                bool valid = Omni.Logical.Vector3.TryFromFloat3(
                        new float3(local.x, local.y, local.z),
                        out Omni.Logical.Vector3 logicalLocal) &&
                    Omni.Logical.Matrix3x3.TryMultiplyVector(
                        pose.Basis, logicalLocal, out Omni.Logical.Vector3 logicalOffset) &&
                    Omni.Logical.Position3.TryAdd(
                        pose.Position, logicalOffset, out Omni.Logical.Position3 logicalVertex) &&
                    OmniNavigationProjection.TryProject(
                        sceneView,
                        viewState,
                        logicalVertex,
                        out _,
                        out projected,
                        out depth) &&
                    IsFinite(projected) && float.IsFinite(depth);
                ProjectedVertices.Add(valid ? projected : Vector2.zero);
                ProjectedDepths.Add(valid ? depth : 0f);
                ValidVertices.Add(valid);
            }

            bool found = false;
            float closestDepth = float.PositiveInfinity;
            for (int triangleIndex = 0;
                 triangleIndex + 2 < triangles.Count;
                 triangleIndex += 3)
            {
                int ia = triangles[triangleIndex];
                int ib = triangles[triangleIndex + 1];
                int ic = triangles[triangleIndex + 2];
                if (!IsValidVertex(ia, localVertices.Count, ValidVertices) ||
                    !IsValidVertex(ib, localVertices.Count, ValidVertices) ||
                    !IsValidVertex(ic, localVertices.Count, ValidVertices) ||
                    !TryGetScreenBarycentric(
                        pixelPosition,
                        ProjectedVertices[ia],
                        ProjectedVertices[ib],
                        ProjectedVertices[ic],
                        out float wa,
                        out float wb,
                        out float wc))
                {
                    continue;
                }

                float depth =
                    (ProjectedDepths[ia] * wa) +
                    (ProjectedDepths[ib] * wb) +
                    (ProjectedDepths[ic] * wc);
                if (!float.IsFinite(depth) || depth < 0f || depth >= closestDepth)
                {
                    continue;
                }

                Vector3 candidate =
                    (localVertices[ia] * wa) +
                    (localVertices[ib] * wb) +
                    (localVertices[ic] * wc);
                if (!IsFinite(candidate))
                {
                    continue;
                }

                closestDepth = depth;
                localSurface = candidate;
                found = true;
            }

            projectedDepth = closestDepth;
            return found;
        }

        internal static bool TryGetScreenBarycentric(
            Vector2 point,
            Vector2 a,
            Vector2 b,
            Vector2 c,
            out float wa,
            out float wb,
            out float wc)
        {
            wa = 0f;
            wb = 0f;
            wc = 0f;
            float denominator =
                ((b.y - c.y) * (a.x - c.x)) +
                ((c.x - b.x) * (a.y - c.y));
            if (!float.IsFinite(denominator) || Mathf.Abs(denominator) <= 1e-8f)
            {
                return false;
            }

            wa = (((b.y - c.y) * (point.x - c.x)) +
                  ((c.x - b.x) * (point.y - c.y))) / denominator;
            wb = (((c.y - a.y) * (point.x - c.x)) +
                  ((a.x - c.x) * (point.y - c.y))) / denominator;
            wc = 1f - wa - wb;
            const float EdgeTolerance = -1e-5f;
            return float.IsFinite(wa) && float.IsFinite(wb) && float.IsFinite(wc) &&
                wa >= EdgeTolerance && wb >= EdgeTolerance && wc >= EdgeTolerance;
        }

        private static bool TryResolveCameraPosition(
            SceneView sceneView,
            OmniViewState viewState,
            bool radial,
            in Omni.Logical.SceneViewRenderContext context,
            out Omni.Logical.Position3 cameraPosition)
        {
            return radial
                ? OmniEditorSpatialBoundary.TryResolveRadialCameraPosition(
                    sceneView, viewState, in context, out cameraPosition)
                : OmniEditorSpatialBoundary.TryResolveGridCameraPosition(
                    sceneView, out cameraPosition);
        }

        private static bool TryCreateCameraRelativeRay(
            Camera camera,
            Vector2 guiPosition,
            out Ray ray)
        {
            float pixelsPerPoint = Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f);
            Vector2 pixelPosition = guiPosition * pixelsPerPoint;
            return OmniNavigationMath.TryCreatePanRay(
                pixelPosition,
                camera.pixelWidth,
                camera.pixelHeight,
                Vector3.zero,
                camera.transform.right,
                camera.transform.up,
                camera.transform.forward,
                camera.orthographic,
                camera.orthographicSize,
                camera.aspect,
                camera.fieldOfView,
                out ray);
        }

        /// <summary>ワープ後三角形との最前面交点と、その重心座標に対応するローカル点を解きます。</summary>
        internal static bool TryIntersectMappedMesh(
            Ray ray,
            IReadOnlyList<Vector3> localVertices,
            IReadOnlyList<int> triangles,
            IReadOnlyList<float3> mappedVertices,
            IReadOnlyList<bool> validVertices,
            out Vector3 localSurface,
            out Vector3 mappedSurface)
        {
            localSurface = Vector3.zero;
            mappedSurface = Vector3.zero;
            if (localVertices == null || triangles == null || mappedVertices == null ||
                validVertices == null || localVertices.Count != mappedVertices.Count ||
                localVertices.Count != validVertices.Count)
            {
                return false;
            }

            float closest = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                int ia = triangles[i];
                int ib = triangles[i + 1];
                int ic = triangles[i + 2];
                if (!IsValidVertex(ia, localVertices.Count, validVertices) ||
                    !IsValidVertex(ib, localVertices.Count, validVertices) ||
                    !IsValidVertex(ic, localVertices.Count, validVertices))
                {
                    continue;
                }

                Vector3 a = ToVector3(mappedVertices[ia]);
                Vector3 b = ToVector3(mappedVertices[ib]);
                Vector3 c = ToVector3(mappedVertices[ic]);
                if (!TryIntersectTriangle(ray, a, b, c, out float distance, out float u, out float v) ||
                    distance >= closest)
                {
                    continue;
                }

                float w = 1f - u - v;
                closest = distance;
                localSurface =
                    (localVertices[ia] * w) +
                    (localVertices[ib] * u) +
                    (localVertices[ic] * v);
                mappedSurface = (a * w) + (b * u) + (c * v);
                found = IsFinite(localSurface) && IsFinite(mappedSurface);
            }

            return found;
        }

        private static bool TryIntersectTriangle(
            Ray ray,
            Vector3 a,
            Vector3 b,
            Vector3 c,
            out float distance,
            out float u,
            out float v)
        {
            distance = 0f;
            u = 0f;
            v = 0f;
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(ray.direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (!float.IsFinite(determinant) || Mathf.Abs(determinant) <= 1e-8f)
            {
                return false;
            }

            float inverse = 1f / determinant;
            Vector3 t = ray.origin - a;
            u = Vector3.Dot(t, p) * inverse;
            if (u < 0f || u > 1f)
            {
                return false;
            }

            Vector3 q = Vector3.Cross(t, edge1);
            v = Vector3.Dot(ray.direction, q) * inverse;
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            distance = Vector3.Dot(edge2, q) * inverse;
            return float.IsFinite(distance) && distance >= 0f;
        }

        private static bool IsValidVertex(
            int index,
            int count,
            IReadOnlyList<bool> validVertices)
        {
            return index >= 0 && index < count && validVertices[index];
        }

        private static Vector3 ToVector3(float3 value) =>
            new(value.x, value.y, value.z);

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
