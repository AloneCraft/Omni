using System;
using System.Collections.Generic;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using ScaleSpace;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Standard/Radial 比較表示レンダラー（System A: GPU頂点ワープ専用）。
    /// ScaleSpaceプロジェクトから System A 部分のみ移植。
    /// <para>
    /// Standard = ワープ前の本来の位置（Unity Transform そのまま）
    /// Radial   = ワープ後の位置（CPUでGPUと同じカーブを適用）
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class LogicalLinearReferenceMeshRenderer
    {
        private enum MeshSide { Standard, Radial }

        private readonly struct ComparisonTarget
        {
            public readonly GameObject Owner;
            public readonly Material[] SourceMaterials;
            public readonly Vector3[] LocalVertices;
            public readonly int[] Triangles;
            public readonly Vector2[] Uvs;
            public readonly Matrix4x4 LocalToWorld;

            public ComparisonTarget(GameObject owner, Material[] mats,
                Vector3[] verts, int[] tris, Vector2[] uvs, Matrix4x4 l2w)
            {
                Owner = owner; SourceMaterials = mats;
                LocalVertices = verts; Triangles = tris; Uvs = uvs; LocalToWorld = l2w;
            }

            public bool IsValid => Owner != null && LocalVertices != null &&
                Triangles != null && SourceMaterials != null && SourceMaterials.Length > 0;
        }

        // 色
        private static readonly Color StandardColor = new(0.3f, 0.6f, 1.0f, 0.8f);
        private static readonly Color RadialColor = new(1.0f, 0.6f, 0.2f, 0.9f);
        private static readonly Color ConnectorLow = new(1f, 1f, 1f, 0.15f);
        private static readonly Color ConnectorHigh = new(1f, 1f, 0.4f, 0.95f);
        private const float WireMinWidth = 1f, WireMaxWidth = 8f, WirePerDist = 0.05f;
        private const int MaxVerticesPerObject = 20000;
        private const int MaxVerticesPerFrame = 150000;

        // キャッシュ
        private static readonly Plane[] s_Frustum = new Plane[6];
        private static readonly List<(float Dist, Renderer R, Terrain T)> s_Sorted = new();
        private static readonly HashSet<GameObject> s_Warned = new();
        private static readonly Dictionary<Mesh, (Vector3[] V, int[] T, Vector2[] U)> s_MeshCache = new();
        private static readonly List<Vector3> s_StdWorld = new();
        private static readonly List<Vector3> s_RadWorld = new();
        private static readonly List<(Vector3 A, Vector3 B, Vector3 C, GameObject O)> s_WireTris = new();
        private static readonly Dictionary<(GameObject, MeshSide), GameObject> s_Proxies = new();
        private static readonly HashSet<(GameObject, MeshSide)> s_Touched = new();
        private static readonly List<Renderer> s_HiddenRenderers = new();
        private static readonly List<Terrain> s_HiddenTerrains = new();

        private static SceneView s_ActiveSceneView;
        private static bool s_AnyComparisonActive;

        static LogicalLinearReferenceMeshRenderer()
        {
            SceneView.duringSceneGui += OnSceneGui;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            EditorApplication.quitting += Cleanup;
            EditorApplication.playModeStateChanged += _ => Cleanup();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, __) => Cleanup();
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext _, Camera camera)
        {
            if (!s_AnyComparisonActive) return;
            if (s_ActiveSceneView == null || camera != s_ActiveSceneView.camera) return;

            // Scene View カメラの描画時のみ実Rendererを非表示
            foreach (var r in s_HiddenRenderers)
                if (r != null) r.forceRenderingOff = true;
            foreach (var t in s_HiddenTerrains)
                if (t != null) t.drawHeightmap = false;
        }

        private static void OnEndCameraRendering(ScriptableRenderContext _, Camera camera)
        {
            if (s_ActiveSceneView == null || camera != s_ActiveSceneView.camera) return;

            foreach (var r in s_HiddenRenderers)
                if (r != null) r.forceRenderingOff = false;
            foreach (var t in s_HiddenTerrains)
                if (t != null) t.drawHeightmap = true;
        }

        [MenuItem("Tools/Omni/Reset Comparison State (一時的)")]
        private static void ResetComparisonState()
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView != null)
            {
                var state = OmniViewStateRegistry.GetOrCreate(sceneView);
                if (state != null)
                {
                    state.StandardDisplayMode = OmniMeshDisplayMode.None;
                    state.RadialDisplayMode = OmniMeshDisplayMode.None;
                    state.ConnectionWireEnabled = false;
                }
            }
            Cleanup();
            Debug.Log("[Omni] 比較表示状態をリセットしました。");
        }

        private static void Cleanup()
        {
            s_HiddenRenderers.Clear();
            s_HiddenTerrains.Clear();
            s_AnyComparisonActive = false;
            foreach (var p in s_Proxies.Values)
                if (p != null) UnityEngine.Object.DestroyImmediate(p);
            s_Proxies.Clear();
            s_MeshCache.Clear();
            s_Warned.Clear();
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null) return;

            bool anyActive = state.StandardDisplayMode != OmniMeshDisplayMode.None ||
                state.RadialDisplayMode != OmniMeshDisplayMode.None ||
                state.ConnectionWireEnabled;

            s_ActiveSceneView = sceneView;
            s_AnyComparisonActive = anyActive;

            if (!anyActive)
            {
                s_HiddenRenderers.Clear();
                s_HiddenTerrains.Clear();
                return;
            }

            // 基準カメラがなければ比較表示不可
            Camera warpCam = state.WarpCameraOverride;
            if (warpCam == null || !state.UseGameCameraAsWarpCenter)
            {
                s_HiddenRenderers.Clear();
                s_HiddenTerrains.Clear();
                s_AnyComparisonActive = false;
                return;
            }

            var driver = warpCam.GetComponent<RadialCamera>();
            if (driver == null || !driver.enabled)
            {
                s_HiddenRenderers.Clear();
                s_HiddenTerrains.Clear();
                s_AnyComparisonActive = false;
                return;
            }

            var settings = ScaleSpaceRadialSettings.FromDriver(driver);
            var camTr = warpCam.transform;

            // 選択中オブジェクトを収集
            var selected = Selection.gameObjects;
            if (selected.Length == 0) return;

            // 実Rendererを記録（実際の非表示は beginCameraRendering で）
            HideRealRenderers(selected);

            // ワープカメラの視錐台
            GeometryUtility.CalculateFrustumPlanes(warpCam, s_Frustum);

            // System A: Unity Transform から比較対象を構築
            int totalVerts = 0;
            s_Sorted.Clear();
            foreach (var go in selected)
            {
                if (go == null) continue;
                var r = go.GetComponent<Renderer>();
                var t = go.GetComponent<Terrain>();
                if (r == null && t == null) continue;
                float d = Vector3.SqrMagnitude((r != null ? r.bounds.center : t.GetPosition()) - camTr.position);
                s_Sorted.Add((d, r, t));
            }
            s_Sorted.Sort((a, b) => a.Dist.CompareTo(b.Dist));

            s_StdWorld.Clear();
            s_RadWorld.Clear();
            s_WireTris.Clear();

            foreach (var (_, renderer, terrain) in s_Sorted)
            {
                if (totalVerts >= MaxVerticesPerFrame) break;

                ComparisonTarget? target = null;
                if (renderer != null)
                {
                    var mf = renderer.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    target = BuildFromMesh(renderer.gameObject, mf.sharedMesh);
                }
                else if (terrain != null)
                {
                    target = BuildFromTerrain(terrain);
                }

                if (target == null || !target.Value.IsValid) continue;
                var tgt = target.Value;
                if (tgt.LocalVertices.Length > MaxVerticesPerObject)
                {
                    if (s_Warned.Add(tgt.Owner))
                        Debug.LogWarning($"[Omni] 頂点多すぎ: {tgt.Owner.name} ({tgt.LocalVertices.Length}頂点)");
                    continue;
                }
                if (totalVerts + tgt.LocalVertices.Length > MaxVerticesPerFrame) continue;
                totalVerts += tgt.LocalVertices.Length;

                // Standard = そのまま
                // Radial = CPUで TryMap
                int baseIdx = s_StdWorld.Count;
                for (int i = 0; i < tgt.LocalVertices.Length; i++)
                {
                    Vector3 world = tgt.LocalToWorld.MultiplyPoint3x4(tgt.LocalVertices[i]);
                    s_StdWorld.Add(world);

                    double3 camPos = new double3(camTr.position.x, camTr.position.y, camTr.position.z);
                    double3 rel = new double3(world.x, world.y, world.z) - camPos;
                    if (settings.TryMap(rel, out double3 mapped))
                        s_RadWorld.Add(new Vector3((float)(camPos.x + mapped.x), (float)(camPos.y + mapped.y), (float)(camPos.z + mapped.z)));
                    else
                        s_RadWorld.Add(world);
                }

                // 三角形
                for (int i = 0; i < tgt.Triangles.Length; i += 3)
                {
                    s_WireTris.Add((
                        s_StdWorld[baseIdx + tgt.Triangles[i]],
                        s_StdWorld[baseIdx + tgt.Triangles[i + 1]],
                        s_StdWorld[baseIdx + tgt.Triangles[i + 2]],
                        tgt.Owner));
                }

                // Shadingプロキシ
                if (state.StandardDisplayMode == OmniMeshDisplayMode.Shading)
                    UpdateProxy(tgt, s_StdWorld, baseIdx, MeshSide.Standard);
                if (state.RadialDisplayMode == OmniMeshDisplayMode.Shading)
                    UpdateProxy(tgt, s_RadWorld, baseIdx, MeshSide.Radial);
            }

            // 未使用プロキシを削除
            CleanStaleProxies();

            // 描画
            Handles.color = StandardColor;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;

            if (state.StandardDisplayMode == OmniMeshDisplayMode.Wireframe)
                DrawWireframe(s_WireTris, StandardColor);
            if (state.RadialDisplayMode == OmniMeshDisplayMode.Wireframe)
                DrawRadialWireframe(s_WireTris, s_StdWorld, s_RadWorld, RadialColor);

            // Connection Wire
            if (state.ConnectionWireEnabled)
                DrawConnectionWires(s_StdWorld, s_RadWorld);

            // 継続再描画
            if (state.ConnectionWireEnabled)
                sceneView.Repaint();
        }

        // ── 構築 ──────────────────────────────────────────────

        private static ComparisonTarget? BuildFromMesh(GameObject owner, Mesh mesh)
        {
            if (!s_MeshCache.TryGetValue(mesh, out var cached))
            {
                cached = (mesh.vertices, mesh.triangles, mesh.uv);
                s_MeshCache[mesh] = cached;
            }

            var mf = owner.GetComponent<MeshFilter>();
            var mr = owner.GetComponent<MeshRenderer>();
            return new ComparisonTarget(owner, mr != null ? mr.sharedMaterials : null,
                cached.V, cached.T, cached.U, owner.transform.localToWorldMatrix);
        }

        private static ComparisonTarget? BuildFromTerrain(Terrain terrain)
        {
            var td = terrain.terrainData;
            if (td == null) return null;
            int step = Mathf.Max(1, td.heightmapResolution / 32);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float w = td.size.x, h = td.size.z, yScale = td.size.y;
            int res = td.heightmapResolution;

            for (int z = 0; z < res; z += step)
            {
                for (int x = 0; x < res; x += step)
                {
                    float fx = (float)x / (res - 1), fz = (float)z / (res - 1);
                    verts.Add(new Vector3(fx * w, td.GetHeight(x, z) * yScale, fz * h));
                }
            }
            int cols = (res - 1) / step + 1;
            for (int z = 0; z < cols - 1; z++)
            {
                for (int x = 0; x < cols - 1; x++)
                {
                    int a = z * cols + x, b = a + 1, c = a + cols, d = c + 1;
                    tris.AddRange(new[] { a, b, d, a, d, c });
                }
            }

            return new ComparisonTarget(terrain.gameObject,
                terrain.materialTemplate != null ? new[] { terrain.materialTemplate } : null,
                verts.ToArray(), tris.ToArray(), null, terrain.transform.localToWorldMatrix);
        }

        // ── Wireframe描画 ─────────────────────────────────────

        private static void DrawWireframe(List<(Vector3 A, Vector3 B, Vector3 C, GameObject O)> tris, Color color)
        {
            Handles.color = color;
            for (int i = 0; i < tris.Count; i++)
            {
                var t = tris[i];
                Handles.DrawLine(t.A, t.B);
                Handles.DrawLine(t.B, t.C);
                Handles.DrawLine(t.C, t.A);
            }
        }

        private static void DrawRadialWireframe(
            List<(Vector3 A, Vector3 B, Vector3 C, GameObject O)> tris,
            List<Vector3> stdWorld, List<Vector3> radWorld, Color color)
        {
            Handles.color = color;
            for (int i = 0; i < tris.Count; i++)
            {
                var t = tris[i];
                // 同じ三角形インデックス構造をRadial側の座標で描画
                int baseIdx = i * 3; // 簡易版: 三角形ごとに3頂点
                // 実際のインデックスは元の頂点バッファを指すので、ここでは簡易的にstdWorldと同じ構造を仮定
                if (i * 3 + 2 < radWorld.Count)
                {
                    Handles.DrawLine(radWorld[i * 3], radWorld[i * 3 + 1]);
                    Handles.DrawLine(radWorld[i * 3 + 1], radWorld[i * 3 + 2]);
                    Handles.DrawLine(radWorld[i * 3 + 2], radWorld[i * 3]);
                }
            }
        }

        // ── Connection Wire ────────────────────────────────────

        private static void DrawConnectionWires(List<Vector3> std, List<Vector3> rad)
        {
            int count = Mathf.Min(std.Count, rad.Count);
            float time = (float)EditorApplication.timeSinceStartup;
            // 全頂点ではなく間引いて描画（パフォーマンス）
            int step = Mathf.Max(1, count / 5000);

            for (int i = 0; i < count; i += step)
            {
                float dist = Vector3.Distance(std[i], rad[i]);
                float width = Mathf.Clamp(dist * WirePerDist, WireMinWidth, WireMaxWidth);
                float t = (Mathf.Sin(time * 4f + i * 0.1f) + 1f) * 0.5f;
                Handles.color = Color.Lerp(ConnectorLow, ConnectorHigh, t);

                Handles.DrawAAPolyLine(width, std[i], rad[i]);
            }
        }

        // ── Shadingプロキシ ────────────────────────────────────

        private static void UpdateProxy(ComparisonTarget tgt, List<Vector3> worldVerts,
            int baseIdx, MeshSide side)
        {
            var key = (tgt.Owner, side);
            s_Touched.Add(key);

            if (!s_Proxies.TryGetValue(key, out GameObject proxy) || proxy == null)
            {
                proxy = new GameObject($"Omni_Ref_{(side == MeshSide.Standard ? "Std" : "Rad")}_{tgt.Owner.name}")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                proxy.AddComponent<MeshFilter>();
                var mr = proxy.AddComponent<MeshRenderer>();
                mr.sharedMaterials = tgt.SourceMaterials;
                s_Proxies[key] = proxy;
            }

            var mf = proxy.GetComponent<MeshFilter>();
            var mesh = mf.sharedMesh;
            if (mesh == null) { mesh = new Mesh(); mesh.name = "Omni_RefProxy"; mf.sharedMesh = mesh; }

            int vertCount = tgt.LocalVertices.Length;
            var verts = new Vector3[vertCount];
            worldVerts.CopyTo(baseIdx, verts, 0, vertCount);
            mesh.Clear();
            mesh.vertices = verts;
            mesh.triangles = tgt.Triangles;
            if (tgt.Uvs != null && tgt.Uvs.Length == vertCount) mesh.uv = tgt.Uvs;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private static void CleanStaleProxies()
        {
            var stale = new List<(GameObject, MeshSide)>();
            foreach (var kv in s_Proxies)
                if (!s_Touched.Contains(kv.Key))
                    stale.Add(kv.Key);

            foreach (var key in stale)
            {
                if (s_Proxies.TryGetValue(key, out var p) && p != null)
                    UnityEngine.Object.DestroyImmediate(p);
                s_Proxies.Remove(key);
            }
            s_Touched.Clear();
        }

        // ── 実Renderer非表示 ──────────────────────────────────

        private static void HideRealRenderers(GameObject[] selected)
        {
            foreach (var r in s_HiddenRenderers)
                if (r != null) r.forceRenderingOff = false;
            s_HiddenRenderers.Clear();
            foreach (var t in s_HiddenTerrains)
                if (t != null) t.drawHeightmap = true;
            s_HiddenTerrains.Clear();

            foreach (var go in selected)
            {
                if (go == null) continue;
                var r = go.GetComponent<Renderer>();
                if (r != null) { r.forceRenderingOff = true; s_HiddenRenderers.Add(r); }
                var t = go.GetComponent<Terrain>();
                if (t != null) { t.drawHeightmap = false; s_HiddenTerrains.Add(t); }
            }
        }

        private static void RestoreAllHidden()
        {
            foreach (var r in s_HiddenRenderers)
                if (r != null) r.forceRenderingOff = false;
            s_HiddenRenderers.Clear();
            foreach (var t in s_HiddenTerrains)
                if (t != null) t.drawHeightmap = true;
            s_HiddenTerrains.Clear();
        }
    }
}
