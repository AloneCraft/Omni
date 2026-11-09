using UnityEngine;
using UnityEngine.Rendering.RenderGraphModule;
using VirtualGeometry.World;

namespace VirtualizedGeometry{
    /// <summary>既存VGのprovider一覧へ差し込む、Camera専用の地形batch。</summary>
    internal interface IVirtualGeometryIndexedTerrain:IVirtualGeometryDrawable{
        PlanetIndexedBatch GetIndexedBatch(bool prepass);
        bool TryPrepareGpuRecords(RenderGraph graph,bool prepass,out PlanetGpuIndexedDraw draw);
        void AbortGpuRecords(string reason);
        ComputeShader IndexedCullShader{get;}
        GraphicsBuffer TerrainVertices{get;}
        GraphicsBuffer TerrainBounds{get;}
        GraphicsBuffer TerrainWords{get;}
        GraphicsBuffer TerrainStorage{get;}
    }
}
