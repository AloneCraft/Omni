using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// D01～D04の各描画対象に、改善段階ごとの検証Materialを割り当てます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DepthVerificationTarget : MonoBehaviour
    {
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private Material[] stageMaterials = new Material[4];
        [SerializeField] private int drawOrderBias;

        /// <summary>Builderが対象Rendererと4段階のMaterialを配線します。</summary>
        public void Configure(Renderer renderer, Material[] materials, int orderBias)
        {
            targetRenderer = renderer;
            stageMaterials = materials;
            drawOrderBias = orderBias;
        }

        /// <summary>選択中の計算段階と描画順をRendererへ適用します。</summary>
        public void Apply(DepthVerificationStage stage, bool reverseDrawOrder)
        {
            if (targetRenderer == null || stageMaterials == null)
            {
                return;
            }

            int index = Mathf.Clamp((int)stage, 0, stageMaterials.Length - 1);
            if (stageMaterials[index] != null)
            {
                targetRenderer.sharedMaterial = stageMaterials[index];
            }

            targetRenderer.rendererPriority = reverseDrawOrder ? -drawOrderBias : drawOrderBias;
        }
    }

    /// <summary>D04の分割数ごとの床を排他的に切り替えるマーカーです。</summary>
    [DisallowMultipleComponent]
    public sealed class DepthVerificationSubdivisionGroup : MonoBehaviour
    {
        [SerializeField] private int subdivisions = 1;

        /// <summary>このGameObjectが表す1辺あたりの分割数です。</summary>
        public int Subdivisions => Mathf.Max(1, subdivisions);

        /// <summary>Builderが分割数を保存します。</summary>
        public void Configure(int value)
        {
            subdivisions = Mathf.Max(1, value);
        }
    }

    /// <summary>補助線へ含めるMeshと表示上限を保持する検証マーカーです。</summary>
    [DisallowMultipleComponent]
    public sealed class DepthVerificationMeshMarker : MonoBehaviour
    {
        [SerializeField] private MeshFilter meshFilter;
        [SerializeField] private int maximumEdges = 192;

        /// <summary>対象MeshFilterです。</summary>
        public MeshFilter MeshFilter => meshFilter;

        /// <summary>Scene Viewを読みやすく保つための辺数上限です。</summary>
        public int MaximumEdges => Mathf.Max(3, maximumEdges);

        /// <summary>Builderが可視化対象を配線します。</summary>
        public void Configure(MeshFilter filter, int edgeLimit)
        {
            meshFilter = filter;
            maximumEdges = Mathf.Max(3, edgeLimit);
        }
    }
}
