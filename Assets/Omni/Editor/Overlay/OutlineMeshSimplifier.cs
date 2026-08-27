using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>選択輪郭だけに使う簡略化済みMeshデータです。</summary>
    /// <remarks>
    /// 元のMeshアセットやRendererへは書き戻しません。OmniのScene View輪郭は論理座標・
    /// Radial変形後の頂点をCPUで処理するため、高密度Meshだけをこの軽量表現へ置き換えます。
    /// </remarks>
    internal sealed class OutlineMeshData
    {
        internal OutlineMeshData(Vector3[] vertices, int[] triangles)
        {
            Vertices = vertices ?? Array.Empty<Vector3>();
            Triangles = triangles ?? Array.Empty<int>();
        }

        /// <summary>輪郭計算に使うローカル頂点です。</summary>
        internal Vector3[] Vertices { get; }

        /// <summary>輪郭計算に使う三角形インデックスです。</summary>
        internal int[] Triangles { get; }
    }

    /// <summary>高密度Meshから選択輪郭専用の簡略表現を作ります。</summary>
    /// <remarks>
    /// 一様な3Dグリッドへ頂点をクラスタリングするため、任意形状のMeshで利用できます。
    /// 画面サイズに応じた目標頂点数ごとに結果をキャッシュします。元Meshの配列も別途
    /// キャッシュし、通常のRepaintで mesh.vertices / mesh.triangles のコピーを発生させません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OutlineMeshSimplifier
    {
        private sealed class SourceMeshData
        {
            internal SourceMeshData(Vector3[] vertices, int[] triangles)
            {
                Vertices = vertices;
                Triangles = triangles;
            }

            internal Vector3[] Vertices { get; }
            internal int[] Triangles { get; }
        }

        private static readonly Dictionary<Mesh, SourceMeshData> SourceCache = new();
        private static readonly Dictionary<(Mesh Mesh, int TargetVertices), OutlineMeshData> Cache = new();

        static OutlineMeshSimplifier()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.playModeStateChanged += _ => Clear();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => Clear();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => Clear();
        }

        /// <summary>Meshから元配列を一度だけ読み、指定した頂点数以下の輪郭データを取得します。</summary>
        internal static bool TryGet(Mesh mesh, int targetVertices, out OutlineMeshData data)
        {
            data = null;
            if (mesh == null || mesh.vertexCount == 0 || targetVertices < 3)
            {
                return false;
            }

            if (!SourceCache.TryGetValue(mesh, out SourceMeshData source))
            {
                Vector3[] vertices;
                int[] triangles;
                try
                {
                    vertices = mesh.vertices;
                    triangles = mesh.triangles;
                }
                catch (Exception)
                {
                    // Read/Write無効などでCPU配列を取得できないMeshは、呼び出し側の
                    // 8頂点Boundsフォールバックへ委譲します。元Mesh全走査へ戻さず、
                    // Scene Viewの選択輪郭だけを維持します。
                    return false;
                }
                if (vertices.Length == 0 || triangles.Length < 3)
                {
                    return false;
                }

                source = new SourceMeshData(vertices, triangles);
                SourceCache[mesh] = source;
            }

            return TryGet(mesh, source.Vertices, source.Triangles, targetVertices, out data);
        }

        /// <summary>指定した頂点数以下の輪郭専用データを取得します。</summary>
        /// <param name="mesh">元Mesh。キャッシュキーに使います。</param>
        /// <param name="sourceVertices">元Meshのローカル頂点配列。</param>
        /// <param name="sourceTriangles">元Meshの三角形インデックス配列。</param>
        /// <param name="targetVertices">目標頂点数。正の値を渡します。</param>
        /// <param name="data">生成またはキャッシュ済みの簡略データ。</param>
        /// <returns>簡略化に成功した場合はtrue。</returns>
        internal static bool TryGet(
            Mesh mesh,
            Vector3[] sourceVertices,
            int[] sourceTriangles,
            int targetVertices,
            out OutlineMeshData data)
        {
            data = null;
            if (mesh == null || sourceVertices == null || sourceTriangles == null ||
                sourceVertices.Length == 0 || sourceTriangles.Length < 3 || targetVertices < 3)
            {
                return false;
            }

            targetVertices = Mathf.Max(3, targetVertices);
            if (Cache.TryGetValue((mesh, targetVertices), out data))
            {
                return data.Triangles.Length >= 3;
            }

            data = Build(sourceVertices, sourceTriangles, targetVertices);
            if (data == null || data.Triangles.Length < 3 || data.Vertices.Length < 3)
            {
                data = null;
                return false;
            }

            Cache[(mesh, targetVertices)] = data;
            return true;
        }

        /// <summary>簡略化キャッシュを破棄します。</summary>
        internal static void Clear()
        {
            SourceCache.Clear();
            Cache.Clear();
        }

        private static OutlineMeshData Build(
            Vector3[] sourceVertices, int[] sourceTriangles, int targetVertices)
        {
            Bounds bounds = CalculateBounds(sourceVertices);
            Vector3 min = bounds.min;
            Vector3 size = bounds.size;

            int resolution = Mathf.Max(1, Mathf.FloorToInt(Mathf.Pow(targetVertices, 1.0f / 3.0f)));
            int binsX = resolution;
            int binsY = resolution;
            int binsZ = resolution;
            while ((long)binsX * binsY * binsZ > targetVertices)
            {
                if (binsX >= binsY && binsX >= binsZ && binsX > 1)
                {
                    binsX--;
                }
                else if (binsY >= binsZ && binsY > 1)
                {
                    binsY--;
                }
                else if (binsZ > 1)
                {
                    binsZ--;
                }
                else
                {
                    break;
                }
            }

            var cellToRepresentative = new Dictionary<(int X, int Y, int Z), int>();
            var sums = new List<Vector3>(Mathf.Min(targetVertices, sourceVertices.Length));
            var counts = new List<int>(sums.Capacity);
            var remappedVertices = new int[sourceVertices.Length];

            for (int i = 0; i < sourceVertices.Length; i++)
            {
                (int X, int Y, int Z) cell = GetCell(sourceVertices[i], min, size, binsX, binsY, binsZ);
                if (!cellToRepresentative.TryGetValue(cell, out int representative))
                {
                    representative = sums.Count;
                    cellToRepresentative.Add(cell, representative);
                    sums.Add(sourceVertices[i]);
                    counts.Add(1);
                }
                else
                {
                    sums[representative] += sourceVertices[i];
                    counts[representative]++;
                }

                remappedVertices[i] = representative;
            }

            var vertices = new Vector3[sums.Count];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = sums[i] / counts[i];
            }

            var triangles = new List<int>(sourceTriangles.Length);
            var uniqueTriangles = new HashSet<(int A, int B, int C)>();
            for (int i = 0; i + 2 < sourceTriangles.Length; i += 3)
            {
                int a = sourceTriangles[i];
                int b = sourceTriangles[i + 1];
                int c = sourceTriangles[i + 2];
                if ((uint)a >= (uint)remappedVertices.Length ||
                    (uint)b >= (uint)remappedVertices.Length ||
                    (uint)c >= (uint)remappedVertices.Length)
                {
                    continue;
                }

                a = remappedVertices[a];
                b = remappedVertices[b];
                c = remappedVertices[c];
                if (a == b || b == c || c == a)
                {
                    continue;
                }

                if (!uniqueTriangles.Add(SortTriangle(a, b, c)))
                {
                    continue;
                }

                // 元Meshのwinding順を保持し、簡略化時に全三角形を反転させません。
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }

            return new OutlineMeshData(vertices, triangles.ToArray());
        }

        private static Bounds CalculateBounds(Vector3[] vertices)
        {
            Bounds bounds = new Bounds(vertices[0], Vector3.zero);
            for (int i = 1; i < vertices.Length; i++)
            {
                bounds.Encapsulate(vertices[i]);
            }

            return bounds;
        }

        private static (int X, int Y, int Z) GetCell(
            Vector3 vertex, Vector3 min, Vector3 size, int binsX, int binsY, int binsZ)
        {
            return (
                GetCellCoordinate(vertex.x, min.x, size.x, binsX),
                GetCellCoordinate(vertex.y, min.y, size.y, binsY),
                GetCellCoordinate(vertex.z, min.z, size.z, binsZ));
        }

        private static int GetCellCoordinate(float value, float min, float size, int bins)
        {
            if (size <= Mathf.Epsilon)
            {
                return 0;
            }

            float normalized = Mathf.Clamp01((value - min) / size);
            return Mathf.Min(bins - 1, Mathf.FloorToInt(normalized * bins));
        }

        private static (int A, int B, int C) SortTriangle(int a, int b, int c)
        {
            if (a > b)
            {
                (a, b) = (b, a);
            }

            if (b > c)
            {
                (b, c) = (c, b);
            }

            if (a > b)
            {
                (a, b) = (b, a);
            }

            return (a, b, c);
        }
    }
}
