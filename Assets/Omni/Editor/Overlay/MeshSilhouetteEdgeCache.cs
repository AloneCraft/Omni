using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// シルエット輪郭の判定単位。1 本の辺と、それを共有する三角形（最大 2 つ）です。
    /// </summary>
    /// <remarks>
    /// <see cref="TriangleB"/> が負なら境界辺（隣接三角形が 1 つだけ）で、常に輪郭として
    /// 描きます。2 つ揃っている辺は、カメラに対する表裏が食い違うときだけ輪郭になります。
    /// </remarks>
    internal struct SilhouetteEdge
    {
        public int VertexA;
        public int VertexB;
        public int TriangleA;
        public int TriangleB;
    }

    /// <summary>
    /// メッシュの辺トポロジー（どの辺をどの三角形が共有しているか）をメッシュ単位でキャッシュします。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 比較表示のシルエット輪郭（<see cref="LogicalLinearReferenceMeshRenderer"/>）と、
    /// Scene View の自前選択輪郭（<c>OmniSelectionOutline</c>）の 2 か所から使います。
    /// 辺の同一視規則と非多様体メッシュの扱いが食い違うと、同じメッシュで輪郭の本数が
    /// 場所によって変わるため、構築はここ 1 か所へ集約します。
    /// </para>
    /// <para>
    /// 表裏判定と線分詰めは共有しません。比較表示は 3D ワールド座標で <c>Handles.DrawLines</c>
    /// へ渡し、自前選択輪郭はカメラ相対 double から GUI 座標へ落とすため、扱う空間が違います。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class MeshSilhouetteEdgeCache
    {
        private static readonly Dictionary<Mesh, SilhouetteEdge[]> Cache = new();

        /// <remarks>
        /// 破棄の契機はこのクラスが自分で持ちます。利用側に任せると、比較表示レンダラーが
        /// duringSceneGui のたびに呼ぶ後始末（自己中心表示では毎イベント走ります）へ巻き込まれ、
        /// 選択輪郭を描いている最中に毎フレーム辺リストを組み直すことになります。
        /// メッシュの形が変わらない限り作り直す必要はないので、シーン切り替え・
        /// ドメインリロード・Play モード遷移だけで捨てます。
        /// </remarks>
        static MeshSilhouetteEdgeCache()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.playModeStateChanged += _ => Clear();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => Clear();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => Clear();
        }

        /// <summary>
        /// シルエット輪郭の判定に使う辺リストを作って返します（メッシュ単位でキャッシュ）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 各辺について「その辺を共有する三角形」を最大2つ持ちます。表裏が食い違う辺、および
        /// 隣接三角形が1つしかない境界辺がシルエット（＝輪郭）です。
        /// </para>
        /// <para>
        /// <b>辺の同一視は頂点インデックスではなく頂点“位置”で行います。</b>UV継ぎ目や極では
        /// 同じ位置に別インデックスの頂点が複製されており、インデックスで見ると継ぎ目が
        /// すべて境界辺（＝無条件に描く辺）になります。Unity標準のSphere（515頂点・768三角形）
        /// では偽の境界辺が252本生まれ、シルエット35本に対して1桁多い線が内側に出て
        /// 「輪郭ではなくワイヤーフレーム」に見えます。位置で溶接すれば閉じたメッシュの
        /// 境界辺は0本になります。
        /// </para>
        /// <para>
        /// 隣接関係はメッシュの形だけで決まりカメラにも変換にも依存しないため、ここで一度作れば
        /// 使い回せます。毎フレーム辞書を組み直すと、三角形数に比例したハッシュ計算が
        /// そのまま毎フレームのコストになります。
        /// </para>
        /// <para>
        /// 3つ以上の三角形が同じ辺を共有する非多様体メッシュでは、3つ目以降を捨てて2つだけで
        /// 判定します。輪郭表示は目で見る補助なので、厳密さより「破綻しないこと」を優先します。
        /// </para>
        /// </remarks>
        internal static SilhouetteEdge[] GetOrCache(Mesh mesh, Vector3[] vertices, int[] triangles)
        {
            if (mesh == null || vertices == null || triangles == null)
            {
                return System.Array.Empty<SilhouetteEdge>();
            }

            if (Cache.TryGetValue(mesh, out SilhouetteEdge[] cached))
            {
                return cached;
            }

            int[] welded = BuildWeldMap(vertices);
            var edges = new Dictionary<(int A, int B), int>();
            var list = new List<SilhouetteEdge>(triangles.Length);

            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int triangle = t / 3;
                AddEdge(edges, list, welded, triangles[t], triangles[t + 1], triangle);
                AddEdge(edges, list, welded, triangles[t + 1], triangles[t + 2], triangle);
                AddEdge(edges, list, welded, triangles[t + 2], triangles[t], triangle);
            }

            SilhouetteEdge[] result = list.ToArray();
            Cache[mesh] = result;
            return result;
        }

        /// <summary>
        /// 同じ位置の頂点を1つの代表インデックスへまとめた対応表を作ります。
        /// </summary>
        /// <remarks>
        /// 位置は完全一致で比較します。UV継ぎ目の複製頂点は<b>まったく同じ座標</b>を持つので、
        /// 許容誤差は要りません。近傍をまとめる実装にすると、意図的に分けてある薄い形状まで
        /// 溶接してしまいます。
        /// </remarks>
        private static int[] BuildWeldMap(Vector3[] vertices)
        {
            var representatives = new Dictionary<Vector3, int>(vertices.Length);
            var welded = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!representatives.TryGetValue(vertices[i], out int representative))
                {
                    representative = i;
                    representatives[vertices[i]] = representative;
                }

                welded[i] = representative;
            }

            return welded;
        }

        /// <summary>
        /// キャッシュを空にします。通常は静的コンストラクタが登録した契機で自動的に呼ばれます
        /// （テストが状態を持ち越さないためにも使います）。
        /// </summary>
        internal static void Clear()
        {
            Cache.Clear();
        }

        private static void AddEdge(
            Dictionary<(int A, int B), int> edges, List<SilhouetteEdge> list, int[] welded,
            int vertexA, int vertexB, int triangle)
        {
            // 同一視は溶接後のインデックスで行い、描画には元のインデックスを残します
            // （位置が同じなので線の形は変わらず、呼び出し側の頂点バッファをそのまま引けます）。
            int weldedA = welded[vertexA];
            int weldedB = welded[vertexB];
            (int A, int B) key = weldedA < weldedB ? (weldedA, weldedB) : (weldedB, weldedA);

            if (edges.TryGetValue(key, out int index))
            {
                SilhouetteEdge existing = list[index];
                if (existing.TriangleB < 0)
                {
                    existing.TriangleB = triangle;
                    list[index] = existing;
                }

                return;
            }

            edges[key] = list.Count;
            list.Add(new SilhouetteEdge
            {
                VertexA = key.A,
                VertexB = key.B,
                TriangleA = triangle,
                TriangleB = -1,
            });
        }
    }
}
