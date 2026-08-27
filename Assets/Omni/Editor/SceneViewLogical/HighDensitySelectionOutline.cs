using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>
    /// 高密度Meshを簡略化してScene Viewの選択輪郭を描きます。
    /// </summary>
    /// <remarks>
    /// <see cref="OmniSelectionOutline"/> は低密度Meshを従来どおり処理します。
    /// 20,000頂点を超えるMeshだけをこちらで受け持ち、元Meshの全頂点を毎Repaintで
    /// CPUワープすることを避けます。GalaxyシーンのMoonなどの輪郭専用経路です。
    /// </remarks>
    [InitializeOnLoad]
    internal static class HighDensitySelectionOutline
    {
        private const int DirectOutlineVertexLimit = 20000;
        private const int SmallLodVertexLimit = 1024;
        private const int MediumLodVertexLimit = 2048;
        private const int LargeLodVertexLimit = 4096;
        private const int MaximumLodVertexLimit = 8192;
        private const int MaxVerticesPerFrame = 150000;
        private const float SmallLodDiameterPixels = 256.0f;
        private const float MediumLodDiameterPixels = 512.0f;
        private const float LargeLodDiameterPixels = 1024.0f;
        private const float OutlineWidth = 2.0f;

        private static readonly List<float3> Mapped = new();
        private static readonly List<bool> Valid = new();
        private static readonly List<Vector2> Projected = new();
        private static readonly Dictionary<OutlineMeshData, SilhouetteEdge[]> EdgeCache = new();
        private static readonly Vector3[] BoundsVertices = new Vector3[8];
        private static bool[] TriangleFacing = new bool[64];
        private static bool[] TriangleFacingValid = new bool[64];
        static HighDensitySelectionOutline()
        {
            Selection.selectionChanged += SceneView.RepaintAll;
            AssemblyReloadEvents.beforeAssemblyReload += ClearCaches;
            EditorApplication.playModeStateChanged += _ => ClearCaches();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => ClearCaches();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => ClearCaches();
        }

        /// <summary>
        /// SceneViewイベントから呼ばれる高密度選択輪郭を描きます。
        /// </summary>
        internal static void Draw(SceneView sceneView, OmniViewState state)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint ||
                sceneView == null || sceneView.camera == null)
            {
                return;
            }

            GameObject[] selected = Selection.gameObjects;
            if (selected == null || selected.Length == 0)
            {
                return;
            }

            state ??= OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null)
            {
                return;
            }
            if (state.UseGameCameraAsWarpCenter)
            {
                // 比較表示では既存の比較レンダラーが輪郭を担当します。
                return;
            }

            bool radial = state.SceneViewMode == SceneViewWarpMode.Radial;
            if (!TryResolveCameraPosition(sceneView, state, radial, out LogicalPosition3 cameraPosition))
            {
                return;
            }

            SceneViewLogicalRenderContext context =
                SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);

            RadialSettings curve = radial
                ? LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state)
                : RadialSettings.Default;
            Rect guiRect = new Rect(
                0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            Color color = OmniSelectionOutline.ResolveOutlineColor(SceneView.selectedOutlineColor);
            int budget = MaxVerticesPerFrame;

            Handles.BeginGUI();
            try
            {
                for (int i = 0; i < selected.Length && budget > 0; i++)
                {
                    if (selected[i] == null)
                    {
                        continue;
                    }

                    MeshFilter[] filters = OmniSelectionOutline.GetSelectionMeshFilters(selected[i]);
                    for (int f = 0; f < filters.Length && budget > 0; f++)
                    {
                        DrawTarget(
                            sceneView, guiRect, filters[f], cameraPosition, curve, radial,
                            in context,
                            color, ref budget);
                    }
                }
            }
            finally
            {
                Handles.EndGUI();
            }
        }

        private static void DrawTarget(
            SceneView sceneView,
            Rect guiRect,
            MeshFilter filter,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            in SceneViewLogicalRenderContext context,
            Color color,
            ref int budget)
        {
            if (filter == null || !filter.gameObject.activeInHierarchy ||
                !filter.TryGetComponent(out Renderer renderer) || !renderer.enabled ||
                filter.sharedMesh == null ||
                filter.sharedMesh.vertexCount <= DirectOutlineVertexLimit)
            {
                return;
            }

            Mesh mesh = filter.sharedMesh;
            // 高密度輪郭は、以前から動作していた選択経路と同じく対象Transformから
            // 論理姿勢を直接解決します。描画コンテキスト依存のプロバイダーは通常の
            // 描画対象（TMP等）に限られるため、MoonのようなLogicalTransform配下で
            // 一時的なフレーム状態が未生成でも輪郭を失わないようにします。
            if (!LogicalRenderPose.TryResolve(filter.transform, out LogicalRenderPose pose) &&
                !RadialGlobalRenderSystem.TryResolveLogicalRenderPose(
                    renderer, sceneView.camera, in context, out pose))
            {
                return;
            }

            int targetVertexLimit = ResolveLodVertexLimit(sceneView.camera, renderer);
            if (!OutlineMeshSimplifier.TryGet(mesh, targetVertexLimit, out OutlineMeshData data))
            {
                TryDrawBoundsFallback(
                    sceneView, guiRect, mesh, in pose, cameraPosition, curve, radial, color);
                return;
            }

            if (data.Vertices.Length > budget)
            {
                TryDrawBoundsFallback(
                    sceneView, guiRect, mesh, in pose, cameraPosition, curve, radial, color);
                return;
            }

            budget -= data.Vertices.Length;
            if (!OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, cameraPosition, curve, radial, data.Vertices, Mapped, Valid))
            {
                return;
            }

            ProjectVertices(sceneView.camera, guiRect);
            SilhouetteEdge[] edges = GetOrCreateEdges(data);
            FillTriangleFacing(data.Triangles);

            bool drewSegment = false;
            for (int i = 0; i < edges.Length; i++)
            {
                SilhouetteEdge edge = edges[i];
                if (!Valid[edge.VertexA] || !Valid[edge.VertexB])
                {
                    continue;
                }

                bool silhouette = edge.TriangleB < 0 ||
                    (TriangleFacingValid[edge.TriangleA] &&
                     TriangleFacingValid[edge.TriangleB] &&
                     TriangleFacing[edge.TriangleA] != TriangleFacing[edge.TriangleB]);
                if (silhouette)
                {
                    OmniEditorSpatialBoundary.DrawGuiLineSegment(
                        guiRect, Projected[edge.VertexA], Projected[edge.VertexB], color, OutlineWidth);
                    drewSegment = true;
                }
            }

            // 簡略化された球では、クラスタリング後に隣接三角形が同一向きへ潰れ、
            // 厳密なシルエット辺がゼロになることがあります。輪郭を完全に失わないよう、
            // その場合だけ投影済み頂点の画面外接矩形を4辺へ落とします（元の高密度Meshは走査しません）。
            if (!drewSegment && TryGetProjectedBounds(out Rect projectedBounds))
            {
                DrawProjectedBounds(guiRect, projectedBounds, color);
            }
        }

        private static void TryDrawBoundsFallback(
            SceneView sceneView,
            Rect guiRect,
            Mesh mesh,
            in LogicalRenderPose pose,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            Color color)
        {
            if (mesh == null)
            {
                return;
            }

            Bounds bounds = mesh.bounds;
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;
            for (int i = 0; i < BoundsVertices.Length; i++)
            {
                BoundsVertices[i] = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
            }

            if (!OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, cameraPosition, curve, radial,
                    BoundsVertices, Mapped, Valid))
            {
                return;
            }

            ProjectVertices(sceneView.camera, guiRect);
            if (TryGetProjectedBounds(out Rect projectedBounds))
            {
                DrawProjectedBounds(guiRect, projectedBounds, color);
            }
        }

        /// <summary>
        /// 高密度輪郭の投影結果をテスト用に取得します。
        /// </summary>
        /// <remarks>
        /// 実描画と同じ簡略Mesh、LogicalRenderPose、Radial写像、シルエット判定を通ります。
        /// HandlesやSceneViewイベントへ依存せず、線分数と画面範囲だけを検証できます。
        /// </remarks>
        internal static bool TryBuildProjectedOutlineStatsForTesting(
            Mesh mesh,
            int targetVertexLimit,
            Camera camera,
            Rect guiRect,
            in LogicalRenderPose pose,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            out int segmentCount,
            out Rect projectedBounds)
        {
            segmentCount = 0;
            projectedBounds = default;
            if (mesh == null || camera == null || guiRect.width <= 0.0f ||
                guiRect.height <= 0.0f || targetVertexLimit < 3 ||
                !OutlineMeshSimplifier.TryGet(mesh, targetVertexLimit, out OutlineMeshData data) ||
                !OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, cameraPosition, curve, radial, data.Vertices, Mapped, Valid))
            {
                return false;
            }

            ProjectVertices(camera, guiRect);
            SilhouetteEdge[] edges = GetOrCreateEdges(data);
            FillTriangleFacing(data.Triangles);

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            for (int i = 0; i < edges.Length; i++)
            {
                SilhouetteEdge edge = edges[i];
                if (!Valid[edge.VertexA] || !Valid[edge.VertexB])
                {
                    continue;
                }

                bool silhouette = edge.TriangleB < 0 ||
                    (TriangleFacingValid[edge.TriangleA] &&
                     TriangleFacingValid[edge.TriangleB] &&
                     TriangleFacing[edge.TriangleA] != TriangleFacing[edge.TriangleB]);
                if (!silhouette)
                {
                    continue;
                }

                segmentCount++;
                Vector2 a = Projected[edge.VertexA];
                Vector2 b = Projected[edge.VertexB];
                minX = Mathf.Min(minX, a.x, b.x);
                minY = Mathf.Min(minY, a.y, b.y);
                maxX = Mathf.Max(maxX, a.x, b.x);
                maxY = Mathf.Max(maxY, a.y, b.y);
            }

            if (segmentCount == 0 && TryGetProjectedBounds(out Rect fallbackBounds))
            {
                segmentCount = 4;
                projectedBounds = fallbackBounds;
                return true;
            }

            if (segmentCount == 0 || !float.IsFinite(minX) || !float.IsFinite(minY) ||
                !float.IsFinite(maxX) || !float.IsFinite(maxY))
            {
                return true;
            }

            projectedBounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return true;
        }

        private static int ResolveLodVertexLimit(Camera camera, Renderer renderer)
        {
            if (!TryEstimateProjectedDiameter(camera, renderer.bounds, out float diameter))
            {
                return MaximumLodVertexLimit;
            }

            if (diameter <= SmallLodDiameterPixels)
            {
                return SmallLodVertexLimit;
            }

            if (diameter <= MediumLodDiameterPixels)
            {
                return MediumLodVertexLimit;
            }

            return diameter <= LargeLodDiameterPixels
                ? LargeLodVertexLimit
                : MaximumLodVertexLimit;
        }

        private static bool TryEstimateProjectedDiameter(
            Camera camera,
            Bounds bounds,
            out float diameter)
        {
            diameter = 0.0f;
            if (camera == null)
            {
                return false;
            }

            Vector3 min = bounds.min;
            Vector3 max = bounds.max;
            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            bool projectedAny = false;

            for (int i = 0; i < 8; i++)
            {
                Vector3 world = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
                Vector3 screen = camera.WorldToScreenPoint(world);
                if (!float.IsFinite(screen.x) || !float.IsFinite(screen.y))
                {
                    continue;
                }

                projectedAny = true;
                minX = Mathf.Min(minX, screen.x);
                minY = Mathf.Min(minY, screen.y);
                maxX = Mathf.Max(maxX, screen.x);
                maxY = Mathf.Max(maxY, screen.y);
            }

            if (!projectedAny)
            {
                return false;
            }

            diameter = Mathf.Max(maxX - minX, maxY - minY);
            return float.IsFinite(diameter);
        }

        private static void ProjectVertices(Camera camera, Rect guiRect)
        {
            Projected.Clear();
            for (int i = 0; i < Mapped.Count; i++)
            {
                if (!Valid[i] || !OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                        camera, guiRect, Mapped[i], out Vector2 projected, out float _))
                {
                    Valid[i] = false;
                    Projected.Add(Vector2.zero);
                    continue;
                }

                Projected.Add(projected);
            }
        }

        private static bool TryGetProjectedBounds(out Rect bounds)
        {
            bounds = default;
            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            bool any = false;
            for (int i = 0; i < Projected.Count && i < Valid.Count; i++)
            {
                if (!Valid[i])
                {
                    continue;
                }

                Vector2 point = Projected[i];
                if (!float.IsFinite(point.x) || !float.IsFinite(point.y))
                {
                    continue;
                }

                any = true;
                minX = Mathf.Min(minX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxX = Mathf.Max(maxX, point.x);
                maxY = Mathf.Max(maxY, point.y);
            }

            if (!any || !float.IsFinite(minX) || !float.IsFinite(minY) ||
                !float.IsFinite(maxX) || !float.IsFinite(maxY) ||
                maxX <= minX || maxY <= minY)
            {
                return false;
            }

            bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return true;
        }

        private static void DrawProjectedBounds(Rect guiRect, Rect bounds, Color color)
        {
            Vector2 topLeft = new(bounds.xMin, bounds.yMin);
            Vector2 topRight = new(bounds.xMax, bounds.yMin);
            Vector2 bottomRight = new(bounds.xMax, bounds.yMax);
            Vector2 bottomLeft = new(bounds.xMin, bounds.yMax);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(guiRect, topLeft, topRight, color, OutlineWidth);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(guiRect, topRight, bottomRight, color, OutlineWidth);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(guiRect, bottomRight, bottomLeft, color, OutlineWidth);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(guiRect, bottomLeft, topLeft, color, OutlineWidth);
        }

        private static void FillTriangleFacing(int[] triangles)
        {
            int triangleCount = triangles.Length / 3;
            EnsureFacingBuffer(triangleCount);
            for (int t = 0; t < triangleCount; t++)
            {
                int index = t * 3;
                int a = triangles[index];
                int b = triangles[index + 1];
                int c = triangles[index + 2];
                if (!Valid[a] || !Valid[b] || !Valid[c])
                {
                    TriangleFacingValid[t] = false;
                    TriangleFacing[t] = false;
                    continue;
                }

                float3 normal = math.cross(Mapped[b] - Mapped[a], Mapped[c] - Mapped[a]);
                float towardViewer = math.dot(normal, -Mapped[a]);
                TriangleFacingValid[t] = float.IsFinite(towardViewer);
                TriangleFacing[t] = towardViewer > 0.0f;
            }
        }

        private static void EnsureFacingBuffer(int triangleCount)
        {
            if (TriangleFacing.Length >= triangleCount)
            {
                return;
            }

            int size = Mathf.NextPowerOfTwo(Mathf.Max(triangleCount, 64));
            TriangleFacing = new bool[size];
            TriangleFacingValid = new bool[size];
        }

        private static SilhouetteEdge[] GetOrCreateEdges(OutlineMeshData data)
        {
            if (EdgeCache.TryGetValue(data, out SilhouetteEdge[] cached))
            {
                return cached;
            }

            int[] welded = BuildWeldMap(data.Vertices);
            var edgeIndices = new Dictionary<(int A, int B), int>();
            var edges = new List<SilhouetteEdge>(data.Triangles.Length);
            for (int i = 0; i + 2 < data.Triangles.Length; i += 3)
            {
                int triangle = i / 3;
                AddEdge(edgeIndices, edges, welded, data.Triangles[i], data.Triangles[i + 1], triangle);
                AddEdge(edgeIndices, edges, welded, data.Triangles[i + 1], data.Triangles[i + 2], triangle);
                AddEdge(edgeIndices, edges, welded, data.Triangles[i + 2], data.Triangles[i], triangle);
            }

            cached = edges.ToArray();
            EdgeCache[data] = cached;
            return cached;
        }

        private static int[] BuildWeldMap(Vector3[] vertices)
        {
            var representatives = new Dictionary<Vector3, int>(vertices.Length);
            var welded = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!representatives.TryGetValue(vertices[i], out int representative))
                {
                    representative = i;
                    representatives.Add(vertices[i], representative);
                }

                welded[i] = representative;
            }

            return welded;
        }

        private static void AddEdge(
            Dictionary<(int A, int B), int> edgeIndices,
            List<SilhouetteEdge> edges,
            int[] welded,
            int vertexA,
            int vertexB,
            int triangle)
        {
            int weldedA = welded[vertexA];
            int weldedB = welded[vertexB];
            (int A, int B) key = weldedA < weldedB ? (weldedA, weldedB) : (weldedB, weldedA);
            if (edgeIndices.TryGetValue(key, out int index))
            {
                SilhouetteEdge existing = edges[index];
                if (existing.TriangleB < 0)
                {
                    existing.TriangleB = triangle;
                    edges[index] = existing;
                }

                return;
            }

            edgeIndices.Add(key, edges.Count);
            edges.Add(new SilhouetteEdge
            {
                VertexA = key.A,
                VertexB = key.B,
                TriangleA = triangle,
                TriangleB = -1,
            });
        }

        private static bool TryResolveCameraPosition(
            SceneView sceneView,
            OmniViewState state,
            bool radial,
            out LogicalPosition3 cameraPosition)
        {
            if (!radial)
            {
                return OmniEditorSpatialBoundary.TryResolveGridCameraPosition(
                    sceneView, out cameraPosition);
            }

            SceneViewLogicalRenderContext context =
                SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);
            if (OmniEditorSpatialBoundary.TryResolveRadialCameraPosition(
                    sceneView, state, context, out cameraPosition))
            {
                return true;
            }

            // Repaint直後の一時的な論理コンテキスト未生成時でも、自己中心Radialの
            // ワープ中心はScene Viewカメラ自身です。物理カメラ位置をLogicalへ取り込む
            // フォールバックを許可し、Hierarchy選択直後の輪郭欠落を防ぎます。
            return sceneView.camera != null &&
                OmniEditorSpatialBoundary.TryCreateGridCameraPosition(
                    sceneView.camera.transform.position, out cameraPosition);
        }

        private static void ClearCaches()
        {
            OutlineMeshSimplifier.Clear();
            EdgeCache.Clear();
            Mapped.Clear();
            Valid.Clear();
            Projected.Clear();
            TriangleFacing = new bool[64];
            TriangleFacingValid = new bool[64];
        }
    }
}
