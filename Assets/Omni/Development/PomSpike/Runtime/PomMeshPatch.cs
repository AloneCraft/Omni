using UnityEngine;
using UnityEngine.Rendering;

namespace PomSpike
{
    /// <summary>
    /// 高さ場テクスチャと同じ高さを持つ「実ジオメトリ」(テクセル間隔のメッシュ)をその場で作ります(VGのmm級Cellの代役)。
    /// 頂点はテクセル中心に置き、高さは y = -amp * (1 - h)。Shaderの双線形サンプルと同じ値になります。
    /// </summary>
    [ExecuteAlways]
    public sealed class PomMeshPatch : MonoBehaviour
    {
        public Texture2D heightMap;
        public float amplitude = 0.12f;
        public float tile = 4f;
        public float zMin = -1f;
        public float zMax = 4f;

        Mesh m_Mesh;

        void OnEnable() { Rebuild(); }

        void OnDestroy()
        {
            if (m_Mesh != null) DestroyImmediate(m_Mesh);
        }

        public static float SampleHeight(float[] heights, int n, int ix, int iy)
        {
            ix = ((ix % n) + n) % n;
            iy = ((iy % n) + n) % n;
            return heights[iy * n + ix];
        }

        public void Rebuild()
        {
            if (heightMap == null) return;
            int n = heightMap.width;
            var raw = heightMap.GetPixelData<float>(0);
            var heights = raw.ToArray();
            float ts = tile / n;
            int cols = n; // x: -tile/2 .. tile/2
            int kMin = Mathf.FloorToInt(zMin / ts);
            int kMax = Mathf.FloorToInt(zMax / ts);
            int rows = kMax - kMin + 1;
            var vertices = new Vector3[cols * rows];
            for (int r = 0; r < rows; r++)
            {
                int k = kMin + r;
                float z = (k + 0.5f) * ts;
                for (int c = 0; c < cols; c++)
                {
                    float x = (c + 0.5f) * ts - tile * 0.5f;
                    float h = SampleHeight(heights, n, c + n / 2, k);
                    vertices[r * cols + c] = new Vector3(x, -amplitude * (1f - h), z);
                }
            }
            var indices = new int[(cols - 1) * (rows - 1) * 6];
            int w = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < cols - 1; c++)
                {
                    int a = r * cols + c, b = a + 1, d = a + cols, e = d + 1;
                    indices[w++] = a; indices[w++] = d; indices[w++] = b;
                    indices[w++] = b; indices[w++] = d; indices[w++] = e;
                }
            }
            if (m_Mesh == null)
            {
                m_Mesh = new Mesh { name = "PomMeshPatch", hideFlags = HideFlags.HideAndDontSave };
            }
            m_Mesh.Clear();
            m_Mesh.indexFormat = IndexFormat.UInt32;
            m_Mesh.vertices = vertices;
            m_Mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            m_Mesh.bounds = new Bounds(new Vector3(0, -amplitude * 0.5f, (zMin + zMax) * 0.5f),
                new Vector3(tile, amplitude * 2f, zMax - zMin));
            var filter = GetComponent<MeshFilter>();
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = m_Mesh;
        }
    }
}
