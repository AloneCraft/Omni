using System;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// とても長い三角形(世界の辺が <see cref="LongEdge"/> を超える)を持つ物に付けます。描くたびに、視点を中心とした箱
    /// (一辺 2 × <see cref="Reach"/>)に入る部分を CPU が double で切り出し、視点を原点にした小さな Mesh として描きます。
    /// float の頂点ではラスタの被覆が本当の三角形から外れ、視点の近くで欠ける(D06 の段 3)のを補います。
    /// 元の物はそのまま描きます(同じ面なので重なっても同じ見え方)。
    /// 設計: DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
    /// <para>
    /// 三角形は Editor で写して保存します(<see cref="Bake"/>)。Player で Mesh の Read/Write が無くても動きます。
    /// LogicalTransform の Inspector で大きな倍率を入れると、自動で付きます。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [AddComponentMenu("Omni/Near Patch (Long Triangles)")]
    public sealed class OmniNearPatch : MonoBehaviour
    {
        /// <summary>保存できる三角形の数の上限(多すぎる Mesh は対象にしない)。</summary>
        public const int MaxTriangles = 65536;

        [Tooltip("視点からこの距離(m)の箱に入る部分を作り直します。")]
        [SerializeField] private float m_Reach = 100000f;
        [Tooltip("世界の辺の長さがこれ(m)を超える三角形だけを作り直します。")]
        [SerializeField] private float m_LongEdge = 1.0e5f;

        [SerializeField, HideInInspector] private Mesh m_SourceMesh;
        [SerializeField, HideInInspector] private Vector3[] m_Positions = Array.Empty<Vector3>();
        [SerializeField, HideInInspector] private Vector3[] m_Normals = Array.Empty<Vector3>();
        [SerializeField, HideInInspector] private Vector4[] m_Tangents = Array.Empty<Vector4>();
        [SerializeField, HideInInspector] private Vector2[] m_Uvs = Array.Empty<Vector2>();
        [SerializeField, HideInInspector] private int[] m_Triangles = Array.Empty<int>();
        [SerializeField, HideInInspector] private int[] m_TriangleSubmesh = Array.Empty<int>();

        public float Reach { get => m_Reach; set => m_Reach = Mathf.Max(1f, value); }
        public float LongEdge { get => m_LongEdge; set => m_LongEdge = Mathf.Max(1f, value); }

        internal Mesh SourceMesh => m_SourceMesh;
        internal Vector3[] Positions => m_Positions;
        internal Vector3[] Normals => m_Normals;
        internal Vector4[] Tangents => m_Tangents;
        internal Vector2[] Uvs => m_Uvs;
        internal int[] Triangles => m_Triangles;
        internal int[] TriangleSubmesh => m_TriangleSubmesh;
        internal int TriangleCount => m_Triangles.Length / 3;

        /// <summary>保存した三角形が、今の MeshFilter の Mesh のものか。</summary>
        public bool IsBaked
        {
            get
            {
                MeshFilter filter = GetComponent<MeshFilter>();
                return filter != null && filter.sharedMesh != null && filter.sharedMesh == m_SourceMesh && m_Triangles.Length > 0;
            }
        }

        /// <summary>
        /// MeshFilter の Mesh の三角形を写して保存します。Editor では Read/Write の無い Mesh も読めます。
        /// Player で読めない Mesh、三角形が多すぎる Mesh は写さず false を返します。
        /// </summary>
        public bool Bake()
        {
            MeshFilter filter = GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) return false;
            if (!Application.isEditor && !mesh.isReadable) return false;
            int count = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                count += (int)mesh.GetIndexCount(s) / 3;
            }
            if (count == 0 || count > MaxTriangles) return false;
            m_Positions = mesh.vertices;
            Vector3[] normals = mesh.normals;
            m_Normals = normals != null && normals.Length == m_Positions.Length ? normals : Array.Empty<Vector3>();
            Vector4[] tangents = mesh.tangents;
            m_Tangents = tangents != null && tangents.Length == m_Positions.Length ? tangents : Array.Empty<Vector4>();
            Vector2[] uvs = mesh.uv;
            m_Uvs = uvs != null && uvs.Length == m_Positions.Length ? uvs : Array.Empty<Vector2>();
            var triangles = new int[count * 3];
            var submesh = new int[count];
            int t = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                int[] indices = mesh.GetTriangles(s);
                for (int i = 0; i + 2 < indices.Length; i += 3, t++)
                {
                    triangles[t * 3] = indices[i];
                    triangles[t * 3 + 1] = indices[i + 1];
                    triangles[t * 3 + 2] = indices[i + 2];
                    submesh[t] = s;
                }
            }
            m_Triangles = triangles;
            m_TriangleSubmesh = submesh;
            m_SourceMesh = mesh;
            return true;
        }

        /// <summary>この Renderer が、視点の近くを作り直した Patch(Omni が作る隠れた物)か。</summary>
        public static bool IsPatchRenderer(Renderer renderer) => OmniNearPatchSystem.IsPatchRenderer(renderer);

        /// <summary>Patch の Renderer なら、元の物を返します(選択で Patch ではなく元の物を選ぶため)。</summary>
        public static bool TryGetPatchOwner(Renderer renderer, out GameObject owner) => OmniNearPatchSystem.TryGetOwner(renderer, out owner);

        /// <summary>今ある Patch の Renderer(隠れた物なので、選択の候補を集める時に足す)。</summary>
        public static System.Collections.Generic.IReadOnlyList<Renderer> PatchRenderers => OmniNearPatchSystem.Renderers;

        private void OnEnable()
        {
            if (!IsBaked) Bake();
            OmniNearPatchSystem.Register(this);
        }

        private void OnDisable() => OmniNearPatchSystem.Unregister(this);
    }
}
