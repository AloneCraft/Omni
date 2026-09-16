using System;
using Omni.PlanetSurface;
using UnityEngine;
using L = Omni.Logical;

namespace Omni.EarthToMoon
{
    /// <summary>
    /// EarthToMoonのNASA標高を惑星共通LODへ接続します。
    /// EarthToMoon.unityのMoonRootに付き、全球LOLAと0N/0EのSLDEMを合成します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class EarthToMoonLunarSurface : MonoBehaviour, Omni.BatchRendering.IRadialBatchMaterialDependencyProvider
    {
        [SerializeField] private PlanetSurfaceDefinition m_Definition;
        [SerializeField] private Material m_Material;
        [SerializeField] private L.Transform m_Viewer;
        [SerializeField] private TextAsset m_GlobalHeight;
        [SerializeField] private TextAsset m_RegionalHeight;
        [SerializeField] private ComputeShader m_DetailShader;
        [SerializeField] private string m_RegionalDataHash;
        [SerializeField] private MeshRenderer[] m_LegacyRenderers = Array.Empty<MeshRenderer>();
        private PlanetSurfaceLod m_Lod;

        /// <summary>実行時に生成するLOD/岩の材質をビルド時BRG依存収集へ公開します。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination)
        {
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }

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
            this.m_HeightSource = null;
            m_LegacyRenderers = legacyRenderers ?? Array.Empty<MeshRenderer>();
        }

        private void Start()
        {
            if (m_Definition == null || m_Material == null || m_Viewer == null ||
                m_Definition.BaseHeight == null || m_RegionalHeight == null || m_DetailShader == null)
            {
                SurfaceVerificationLog.Error("[EarthToMoon] 月面LODの参照が不足しています。新方式の移行Builderを実行してください。");
                enabled = false;
                return;
            }
            var source = this.HeightSource;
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
                null,
                false,
                SurfaceQualityProfile.Current(),
                this.m_DetailShader,
                (long)344*344*4);
            SurfaceVerificationLog.Info("[EarthToMoonSurface] measured base + procedural detail + regional/facility overrides; viewer-following LOD.");
        }

    }
}
