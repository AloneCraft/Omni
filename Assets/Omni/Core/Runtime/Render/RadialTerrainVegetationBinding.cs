using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>元の地形・Prefab・Materialを変更せず、植生用の生成MaterialをSceneへ保持します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Terrain))]
    [AddComponentMenu("")]
    public sealed class RadialTerrainVegetationBinding : MonoBehaviour
    {
        [Serializable]
        public sealed class MaterialPair
        {
            public Material Source;
            public Material Radial;
        }

        [Serializable]
        public sealed class DetailMeshPair
        {
            public Mesh Source;
            public Mesh Readable;
        }

        [SerializeField] private TerrainData m_SourceData;
        [SerializeField] private MaterialPair[] m_Materials = Array.Empty<MaterialPair>();
        [SerializeField] private Material[] m_DetailMaterials = Array.Empty<Material>();
        [SerializeField] private DetailMeshPair[] m_DetailMeshes = Array.Empty<DetailMeshPair>();
        [NonSerialized] private int m_Revision;
        private Dictionary<Material, Material> m_Lookup;

        public TerrainData SourceData => m_SourceData;
        public int Revision => m_Revision;

        public bool TryResolve(Material source, out Material radial)
        {
            radial = null;
            if (source == null) return false;
            if (m_Lookup == null)
            {
                m_Lookup = new Dictionary<Material, Material>();
                foreach (MaterialPair item in m_Materials)
                    if (item != null && item.Source != null && item.Radial != null)
                        m_Lookup[item.Source] = item.Radial;
            }
            return m_Lookup.TryGetValue(source, out radial) && radial != null;
        }

        public Material GetDetailMaterial(int prototypeIndex)
            => prototypeIndex >= 0 && prototypeIndex < m_DetailMaterials.Length
                ? m_DetailMaterials[prototypeIndex] : null;

        internal Mesh ResolveDetailMesh(int prototypeIndex, Mesh source)
        {
            DetailMeshPair pair = prototypeIndex < m_DetailMeshes.Length ? m_DetailMeshes[prototypeIndex] : null;
            return pair != null && pair.Source == source && pair.Readable != null ? pair.Readable : source;
        }

#if UNITY_EDITOR
        public void Configure(TerrainData source, MaterialPair[] materials, Material[] details,
            DetailMeshPair[] detailMeshes = null)
        {
            m_SourceData = source;
            m_Materials = materials ?? Array.Empty<MaterialPair>();
            m_DetailMaterials = details ?? Array.Empty<Material>();
            m_DetailMeshes = detailMeshes ?? Array.Empty<DetailMeshPair>();
            MarkDirty();
        }
#endif

        public void MarkDirty()
        {
            unchecked { ++m_Revision; }
            m_Lookup = null;
        }

        private void OnEnable() => MarkDirty();
        private void OnValidate() => MarkDirty();
        private void OnDisable() => RadialTerrainVegetationBackend.Release(GetComponent<Terrain>());
        private void OnDestroy() => RadialTerrainVegetationBackend.Release(GetComponent<Terrain>());

        private void OnTerrainChanged(TerrainChangedFlags flags)
        {
            const TerrainChangedFlags relevant = TerrainChangedFlags.TreeInstances |
                TerrainChangedFlags.RemoveDirtyDetailsImmediately |
                TerrainChangedFlags.FlushEverythingImmediately |
                TerrainChangedFlags.Heightmap | TerrainChangedFlags.DelayedHeightmapUpdate |
                TerrainChangedFlags.HeightmapResolution | TerrainChangedFlags.Holes |
                TerrainChangedFlags.DelayedHolesUpdate;
            if ((flags & TerrainChangedFlags.WillBeDestroyed) != 0)
                RadialTerrainVegetationBackend.Release(GetComponent<Terrain>());
            if ((flags & relevant) != 0) MarkDirty();
        }
    }
}
