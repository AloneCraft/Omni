using System;
using Omni.PlanetSurface;
using Unity.Collections;
using UnityEngine;
using L = Omni.Logical;

namespace Omni.EarthToMoon
{
    /// <summary>
    /// EarthToMoonのNASA標高を惑星共通LODへ接続します。
    /// EarthToMoon.unityのMoonRootに付き、全球LOLAと0N/0EのSLDEMを合成します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonLunarSurface : MonoBehaviour
    {
        [SerializeField] private PlanetSurfaceDefinition m_Definition;
        [SerializeField] private Material m_Material;
        [SerializeField] private L.Transform m_Viewer;
        [SerializeField] private TextAsset m_GlobalHeight;
        [SerializeField] private TextAsset m_RegionalHeight;
        [SerializeField] private MeshRenderer[] m_LegacyRenderers = Array.Empty<MeshRenderer>();
        private PlanetSurfaceLod m_Lod;

        /// <summary>現在の共通LOD診断値を返します。</summary>
        public PlanetSurfaceDiagnostics Diagnostics =>
            m_Lod != null ? m_Lod.Diagnostics : default;

        /// <summary>
        /// Editor Builderから、月面LODに必要なAsset参照を設定します。
        /// </summary>
        public void Configure(
            PlanetSurfaceDefinition definition,
            Material material,
            L.Transform viewer,
            TextAsset globalHeight,
            TextAsset regionalHeight,
            MeshRenderer[] legacyRenderers)
        {
            m_Definition = definition;
            m_Material = material;
            m_Viewer = viewer;
            m_GlobalHeight = globalHeight;
            m_RegionalHeight = regionalHeight;
            m_LegacyRenderers = legacyRenderers ?? Array.Empty<MeshRenderer>();
        }

        private void Start()
        {
            if (m_Definition == null || m_Material == null || m_Viewer == null ||
                m_GlobalHeight == null || m_RegionalHeight == null)
            {
                Debug.LogError("[EarthToMoon] 月面LODの参照が不足しています。", this);
                enabled = false;
                return;
            }
            float[] global = DecodeFloat32(
                m_GlobalHeight, 5760 * 2880, "LOLA全球標高");
            float[] regional = DecodeFloat32(
                m_RegionalHeight, 344 * 344, "SLDEM局所標高");
            var source = new EquirectangularHeightSource(
                global,
                5760,
                2880,
                regional,
                344,
                344,
                512.0,
                m_Definition.RadiusMeters,
                EarthToMoonRideModel.MoonAnchorElevation);
            m_Lod = GetComponent<PlanetSurfaceLod>();
            if (m_Lod == null)
            {
                m_Lod = gameObject.AddComponent<PlanetSurfaceLod>();
            }
            m_Lod.Initialize(
                m_Definition,
                m_Material,
                m_Viewer,
                source,
                m_LegacyRenderers,
                Vector3.up,
                true);
        }

        private static float[] DecodeFloat32(TextAsset asset, int count, string label)
        {
            NativeArray<float> values = asset.GetData<float>();
            if (values.Length != count)
            {
                throw new InvalidOperationException(
                    $"{label}のサイズが不正です。expected={count}, actual={values.Length}");
            }
            return values.ToArray();
        }
    }
}
