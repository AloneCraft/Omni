using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Viewport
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
        private static bool s_CameraContextRepaintRequested;

        static HighDensitySelectionOutline()
        {
            // 描画入口はOmniSelectionOutlineへ一本化し、境界面・グリッドより後に確定します。
            // 自前のduringSceneGui購読は順序が不定になり、選択直後の輪郭欠落を生むため持ちません。
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.playModeStateChanged += _ => ClearCaches();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => ClearCaches();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => ClearCaches();
        }

        /// <summary>
        /// SceneViewイベントから呼ばれる高密度選択輪郭を描きます。
        /// </summary>
        internal static int Draw(SceneView sceneView, OmniViewState state)
        {
            bool projectable = false;
            return Draw(sceneView, state, ref projectable);
        }

        /// <summary>
        /// 高密度選択輪郭を描き、対象の頂点がカメラ前方へ投影できたかを<paramref name="projectable"/>へ加えます。
        /// </summary>
        internal static int Draw(SceneView sceneView, OmniViewState state, ref bool projectable)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint ||
                sceneView == null || sceneView.camera == null)
            {
                return 0;
            }

            IReadOnlyList<MeshFilter> filters =
                OmniSelectionOutline.SelectedMeshFiltersForDrawing;
            if (filters.Count == 0)
            {
                return 0;
            }

            state ??= OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null)
            {
                return 0;
            }
            // OverlayHiddenを最優先で見ます。RadialGlobalEditorDriver.ResolveDriverと同じ
            // ゲートで、非表示中は画面がUnity標準描画のため輪郭も未ワープ座標で描きます。
            bool radial = state.IsRadialSceneViewActive;
            if (radial && !state.ExploreFromSceneView)
            {
                // 比較表示の通常輪郭は比較レンダラーが描きます。ただし20,000頂点超は
                // そのCPU頂点予算から除外されるため、Radial Shading側だけここで簡略化して補います。
                if (!radial || state.RadialDisplayMode != OmniMeshDisplayMode.Shading)
                {
                    return 0;
                }
            }

            if (!TryResolveCameraPosition(sceneView, state, radial, out Omni.Logical.Position3 cameraPosition))
            {
                return 0;
            }

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);

            RadialSettings curve = radial
                ? Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state)
                : RadialSettings.Default;
            Rect guiRect = new Rect(
                0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            Color color = OmniSelectionOutline.ResolveOutlineColor(SceneView.selectedOutlineColor);
            int budget = MaxVerticesPerFrame;
            int segmentCount = 0;
            OmniSceneHover.TryGetTarget(sceneView, out GameObject hoverTarget);

            Handles.BeginGUI();
            try
            {
                for (int i = 0; i < filters.Count && budget > 0; i++)
                {
                    if (hoverTarget != null && filters[i] != null &&
                        filters[i].gameObject == hoverTarget)
                    {
                        continue;
                    }

                    segmentCount += DrawTarget(
                        sceneView, guiRect, filters[i], cameraPosition, curve, radial,
                        in context,
                        color, ref budget, ref projectable);
                }
            }
            finally
            {
                Handles.EndGUI();
            }

            return segmentCount;
        }

        private static int DrawTarget(
            SceneView sceneView,
            Rect guiRect,
            MeshFilter filter,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            in Omni.Logical.SceneViewRenderContext context,
            Color color,
            ref int budget,
            ref bool projectable)
        {
            if (filter == null || !OmniSelectionOutline.IsVisibleForTesting(filter) ||
                !filter.TryGetComponent(out Renderer renderer) ||
                filter.sharedMesh == null ||
                filter.sharedMesh.vertexCount <= DirectOutlineVertexLimit)
            {
                return 0;
            }

            Mesh mesh = filter.sharedMesh;
            // 高密度輪郭は、以前から動作していた選択経路と同じく対象Transformから
            // 論理姿勢を直接解決します。描画コンテキスト依存のプロバイダーは通常の
            // 描画対象（TMP等）に限られるため、MoonのようなLogicalTransform配下で
            // 一時的なフレーム状態が未生成でも輪郭を失わないようにします。
            if (!Omni.Logical.RenderPose.TryResolve(filter.transform, out Omni.Logical.RenderPose pose) &&
                !RadialGlobalRenderSystem.TryResolveRenderPose(
                    renderer, sceneView.camera, in context, out pose))
            {
                // 姿勢解決の失敗は、見えるはずの輪郭を失った本物の破れとして監視へ残します。
                projectable = true;
                return 0;
            }

            int targetVertexLimit = ResolveLodVertexLimit(sceneView.camera, renderer);
            if (!OutlineMeshSimplifier.TryGet(mesh, targetVertexLimit, out OutlineMeshData data))
            {
                return TryDrawBoundsFallback(
                    sceneView, guiRect, mesh, in pose, cameraPosition, curve, radial, color,
                    ref projectable) ? 4 : 0;
            }

            if (data.Vertices.Length > budget)
            {
                return TryDrawBoundsFallback(
                    sceneView, guiRect, mesh, in pose, cameraPosition, curve, radial, color,
                    ref projectable) ? 4 : 0;
            }

            budget -= data.Vertices.Length;
            if (!OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, cameraPosition, curve, radial, data.Vertices, Mapped, Valid, context))
            {
                projectable = true;
                return 0;
            }

            ProjectVertices(sceneView.camera, guiRect);
            if (OmniSelectionOutline.AnyProjectedVertex(Valid))
            {
                projectable = true;
            }
            SilhouetteEdge[] edges = GetOrCreateEdges(data);
            FillTriangleFacing(data.Triangles);

            int segmentCount = 0;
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
                    segmentCount++;
                }
            }

            // 簡略化された球では、クラスタリング後に隣接三角形が同一向きへ潰れ、
            // 厳密なシルエット辺がゼロになることがあります。輪郭を完全に失わないよう、
            // その場合だけ投影済み頂点の画面外接矩形を4辺へ落とします（元の高密度Meshは走査しません）。
            if (segmentCount == 0 && TryGetProjectedBounds(out Rect projectedBounds))
            {
                DrawProjectedBounds(guiRect, projectedBounds, color);
                segmentCount = 4;
            }

            return segmentCount;
        }

        private static bool TryDrawBoundsFallback(
            SceneView sceneView,
            Rect guiRect,
            Mesh mesh,
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            Color color,
            ref bool projectable)
        {
            if (mesh == null)
            {
                return false;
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
                    BoundsVertices, Mapped, Valid,
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera)))
            {
                projectable = true;
                return false;
            }

            ProjectVertices(sceneView.camera, guiRect);
            if (OmniSelectionOutline.AnyProjectedVertex(Valid))
            {
                projectable = true;
            }

            if (TryGetProjectedBounds(out Rect projectedBounds))
            {
                DrawProjectedBounds(guiRect, projectedBounds, color);
                return true;
            }

            return false;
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
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.Position3 cameraPosition,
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

        internal static int ResolveLodVertexLimit(Camera camera, Renderer renderer)
        {
            // Renderer.bounds はRadialがカメラごとに書き換える保守Boundsなので、元Meshから物理の範囲を作る。
            RadialPhysicalBounds.TryGet(renderer, out Bounds physicalBounds);
            if (!TryEstimateProjectedDiameter(camera, physicalBounds, out float diameter))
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
            out Omni.Logical.Position3 cameraPosition)
        {
            if (!radial)
            {
                return OmniEditorSpatialBoundary.TryResolveGridCameraPosition(
                    sceneView, out cameraPosition);
            }

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            if (state != null && !state.ExploreFromSceneView)
            {
                // 基準カメラ圧縮では、物理Scene View座標ではなく、表示時と同じ基準カメラの
                // 論理ワープ中心を使います。物理座標へフォールバックすると輪郭だけがずれます。
                if (OmniEditorSpatialBoundary.TryResolveRadialCameraPosition(
                        sceneView, state, in context, out cameraPosition))
                {
                    s_CameraContextRepaintRequested = false;
                    return true;
                }

                RequestCameraContextRepaint(sceneView);
                cameraPosition = Omni.Logical.Position3.Zero;
                return false;
            }

            if (context.TryGetCameraPosition(
                    sceneView.camera.transform, out cameraPosition))
            {
                s_CameraContextRepaintRequested = false;
                return true;
            }

            // 自己中心Radialの物理Scene View座標は、巨大論理座標の代用品にすぎません。
            // ここへフォールバックすると、画面に描かれた月とは別の位置へ輪郭を投影します。
            // 描画中に直接Repaintすると、コンテキストが未生成の間は無限に再描画を
            // 要求し続けます。次のEditor更新で一度だけ再描画を要求し、同じ失敗中は
            // 再要求しません。
            RequestCameraContextRepaint(sceneView);
            cameraPosition = Omni.Logical.Position3.Zero;
            return false;
        }

        /// <summary>
        /// カメラ文脈が無いときの再描画要求を一度に制限する判定です。
        /// </summary>
        internal static bool ShouldRequestCameraContextRepaint(
            bool cameraContextResolved,
            bool repaintAlreadyRequested)
        {
            return !cameraContextResolved && !repaintAlreadyRequested;
        }

        private static void RequestCameraContextRepaint(SceneView sceneView)
        {
            if (!ShouldRequestCameraContextRepaint(
                    cameraContextResolved: false,
                    repaintAlreadyRequested: s_CameraContextRepaintRequested))
            {
                return;
            }

            s_CameraContextRepaintRequested = true;
            EditorApplication.delayCall += () =>
            {
                if (sceneView != null)
                {
                    sceneView.Repaint();
                }
            };
        }

        /// <summary>
        /// アセンブリ再読み込み前にScene Viewイベントと簡略化キャッシュを解放します。
        /// </summary>
        private static void Dispose()
        {
            ClearCaches();
        }

        private static void ClearCaches()
        {
            s_CameraContextRepaintRequested = false;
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
