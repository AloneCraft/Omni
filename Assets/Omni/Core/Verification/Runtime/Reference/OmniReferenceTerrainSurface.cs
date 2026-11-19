using System;
using UnityEngine;

namespace Omni.Verification.Reference
{
    /// <summary>CPU の高さメッシュに、同じ形状の対数 Terrain を対応付けます。</summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class OmniReferenceTerrainSurface : MonoBehaviour
    {
        [SerializeField] private Terrain m_Terrain;

        internal Terrain Source => m_Terrain;

        internal void Configure(Terrain terrain) => m_Terrain = terrain;
    }

    /// <summary>Terrain のレイヤーと重みを CPU ワーカー用に写し取ったものです。</summary>
    internal sealed class OmniReferenceTerrainLayers
    {
        private readonly struct Layer
        {
            internal readonly OmniReferenceScene.TextureData Texture;
            internal readonly D3 Remap;
            internal readonly Vector2 Tiling, Offset;
            internal readonly double Metallic, Smoothness;
            internal readonly TerrainLayerSmoothnessSource SmoothnessSource;

            internal Layer(TerrainLayer source, OmniReferenceScene.TextureData texture)
            {
                Texture = texture;
                Vector4 remap = source.diffuseRemapMax;
                Remap = new D3(remap.x, remap.y, remap.z);
                Tiling = new Vector2(1 / source.tileSize.x, 1 / source.tileSize.y);
                Offset = Vector2.Scale(source.tileOffset, Tiling);
                Metallic = source.metallic;
                Smoothness = source.smoothness;
                SmoothnessSource = source.smoothnessSource;
            }
        }

        private readonly Layer[] m_Layers;
        private readonly float[,,] m_Weights;
        private readonly double m_SizeX, m_SizeZ;

        private OmniReferenceTerrainLayers(Layer[] layers, float[,,] weights, Vector3 size)
        {
            m_Layers = layers;
            m_Weights = weights;
            m_SizeX = size.x;
            m_SizeZ = size.z;
        }

        /// <summary>メインスレッドで通常のアルファブレンドを使う Terrain レイヤーを取得します。</summary>
        internal static OmniReferenceTerrainLayers Capture(Terrain source, Func<Texture2D, OmniReferenceScene.TextureData> captureTexture)
        {
            if (source == null || !source.isActiveAndEnabled || source.terrainData == null) return null;
            TerrainData data = source.terrainData;
            Material material = source.materialTemplate;
            if (material != null && material.HasProperty("_EnableHeightBlend") &&
                material.GetFloat("_EnableHeightBlend") != 0) return null;
            TerrainLayer[] definitions = data.terrainLayers;
            if (definitions.Length == 0 || data.size.x <= 0 || data.size.z <= 0) return null;
            var layers = new Layer[definitions.Length];
            for (int i = 0; i < definitions.Length; i++)
            {
                TerrainLayer layer = definitions[i];
                if (layer == null || layer.diffuseTexture == null || layer.normalMapTexture != null ||
                    layer.maskMapTexture != null || layer.tileSize.x <= 0 || layer.tileSize.y <= 0) return null;
                Vector4 min = layer.diffuseRemapMin;
                if (min.x != 0 || min.y != 0 || min.z != 0 || layer.diffuseRemapMax.w != 1) return null;
                layers[i] = new Layer(layer, captureTexture(layer.diffuseTexture));
            }
            float[,,] weights = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
            return new OmniReferenceTerrainLayers(layers, weights, data.size);
        }

        /// <summary>高さメッシュのローカル座標から表面の色と材質値を補間します。</summary>
        internal (D3 Albedo, double Metallic, double Smoothness) Sample(D3 position)
        {
            int lastX = m_Weights.GetLength(1) - 1, lastZ = m_Weights.GetLength(0) - 1;
            // TerrainLit の Control UV は両端をテクセル中心に写します。
            double x = Math.Clamp(position.X / m_SizeX, 0, 1) * lastX;
            double z = Math.Clamp(position.Z / m_SizeZ, 0, 1) * lastZ;
            int left = (int)x, bottom = (int)z;
            int right = Math.Min(left + 1, lastX), top = Math.Min(bottom + 1, lastZ);
            double fx = x - left, fz = z - bottom;
            D3 albedo = D3.Zero;
            double metallic = 0, smoothness = 0, total = 0;
            for (int i = 0; i < m_Layers.Length; i++)
            {
                double lower = m_Weights[bottom, left, i] * (1 - fx) + m_Weights[bottom, right, i] * fx;
                double upper = m_Weights[top, left, i] * (1 - fx) + m_Weights[top, right, i] * fx;
                double weight = lower * (1 - fz) + upper * fz;
                if (weight <= 0) continue;
                Layer layer = m_Layers[i];
                double[] texel = layer.Texture.Sample(position.X * layer.Tiling.x + layer.Offset.x,
                    position.Z * layer.Tiling.y + layer.Offset.y, 0);
                double layerSmoothness = layer.SmoothnessSource switch
                {
                    TerrainLayerSmoothnessSource.ConstantMultipliedByDiffuseAlpha => layer.Smoothness * texel[3],
                    TerrainLayerSmoothnessSource.DiffuseAlphaChannel => texel[3],
                    _ => layer.Smoothness,
                };
                albedo += D3.Mul(new D3(texel[0], texel[1], texel[2]), layer.Remap) * weight;
                metallic += layer.Metallic * weight;
                smoothness += layerSmoothness * weight;
                total += weight;
            }
            if (total <= 0) return (D3.Zero, 0, 0);
            return (albedo * (1 / total), metallic / total, smoothness / total);
        }
    }
}
