using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace VirtualGeometry.World{
    /// <summary>共有index描画のGraph部分。placement・材質・lightingは呼び出し元の既存契約で準備する。</summary>
    public static partial class PlanetIndexedGraph{
        private static readonly ProfilingSampler CullSampler=new ProfilingSampler("VG Terrain Indexed Cull");
        private static readonly ProfilingSampler DrawSampler=new ProfilingSampler("VG Terrain Indexed Draw");
        private sealed class CullData{
            public ComputeShader Shader;
            public int Reset,Cull,SelectedCount,GridClusters,Clusters;
            public BufferHandle Slots,Records,Bounds,Visible,Arguments;
            public Matrix4x4 AnchorToCull;
            public Vector4[] Planes;
            public float MaximumScale;
            public bool Frustum;
        }
        private sealed class DiagnosticsData{
            public PlanetIndexedBatch Batch;
            public int Selected,Frame;
        }
        private sealed class DrawData{
            public Material Material;
            public int Pass,N,SkirtBase,StorageMode;
            public BufferHandle TerrainWords,TerrainStorage;
            public Matrix4x4 AnchorToWorld;
            public MaterialPropertyBlock Properties;
            public BufferHandle Vertices,Slots,Records,Visible,Arguments,GridIndices,SkirtIndices;
            public bool InvertCulling;
        }

        /// <summary>
        /// 頂点とboundsは上位Graphでimport済みの同一handleを渡す。
        /// propertiesはこのCamera専用で、Graph実行完了まで他Cameraが変更してはならない。
        /// source shaderにSV_InstanceID対応のVG adapterが必要。未対応材質からは呼ばない。
        /// </summary>
        public static void Record(RenderGraph graph,PlanetIndexedBatch batch,ComputeShader cullShader,
            BufferHandle vertices,BufferHandle bounds,TextureHandle color,TextureHandle depth,
            Material material,int pass,MaterialPropertyBlock properties,Matrix4x4 anchorToWorld,
            Matrix4x4 anchorToCull,Vector4[] planes,float maximumScale,bool frustum,bool invertCulling,bool readGlobalTextures=true,GraphicsBuffer terrainWords=null,GraphicsBuffer terrainStorage=null){
            if(batch.SelectedCount==0){return;}
            BufferHandle slots=graph.ImportBuffer(batch.SelectedSlots),records=graph.ImportBuffer(batch.CellRecords);
            BufferHandle visible=graph.ImportBuffer(batch.VisibleClusters),arguments=graph.ImportBuffer(batch.Arguments);
            BufferHandle grid=graph.ImportBuffer(batch.GridIndices),skirt=graph.ImportBuffer(batch.SkirtIndices);
            if((terrainWords==null)!=(terrainStorage==null)){throw new System.ArgumentException("Incomplete packed terrain bindings.");}
            int storageMode=terrainWords!=null?1:0;
            BufferHandle words=graph.ImportBuffer(terrainWords??batch.DummyTerrainWords),storage=graph.ImportBuffer(terrainStorage??batch.DummyTerrainStorage);
            using(var builder=graph.AddComputePass<CullData>("VG Terrain Indexed Cull",out var data,CullSampler)){
                data.Shader=cullShader;data.Reset=cullShader.FindKernel("Reset");data.Cull=cullShader.FindKernel("Cull");
                data.SelectedCount=batch.SelectedCount;data.GridClusters=batch.Topology.GridClusterCount;data.Clusters=batch.Topology.ClusterCount;
                data.Slots=slots;data.Records=records;data.Bounds=bounds;data.Visible=visible;data.Arguments=arguments;
                data.AnchorToCull=anchorToCull;data.Planes=planes;data.MaximumScale=maximumScale;data.Frustum=frustum;
                builder.UseBuffer(slots,AccessFlags.Read);builder.UseBuffer(records,AccessFlags.Read);builder.UseBuffer(bounds,AccessFlags.Read);
                builder.UseBuffer(visible,AccessFlags.Write);builder.UseBuffer(arguments,AccessFlags.Write);
                builder.SetRenderFunc((CullData input,ComputeGraphContext context)=>{
                    var cmd=context.cmd;ComputeShader shader=input.Shader;
                    cmd.SetComputeBufferParam(shader,input.Reset,"_DrawArguments",(GraphicsBuffer)input.Arguments);
                    cmd.DispatchCompute(shader,input.Reset,1,1,1);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_SelectedSlots",(GraphicsBuffer)input.Slots);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_CellRecords",(GraphicsBuffer)input.Records);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_ClusterBounds",(GraphicsBuffer)input.Bounds);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_VisibleClusters",(GraphicsBuffer)input.Visible);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_DrawArguments",(GraphicsBuffer)input.Arguments);
                    cmd.SetComputeIntParam(shader,"_SelectedCount",input.SelectedCount);
                    cmd.SetComputeIntParam(shader,"_GridClusterCount",input.GridClusters);
                    cmd.SetComputeIntParam(shader,"_ClustersPerCell",input.Clusters);
                    cmd.SetComputeIntParam(shader,"_FrustumEnabled",input.Frustum?1:0);
                    cmd.SetComputeMatrixParam(shader,"_AnchorToCull",input.AnchorToCull);
                    if(input.Frustum){cmd.SetComputeVectorArrayParam(shader,"_CullPlanes",input.Planes);}
                    cmd.SetComputeFloatParam(shader,"_MaximumScale",input.MaximumScale);
                    int candidates=checked(input.SelectedCount*input.Clusters);
                    PlanetIndexedBatch.CullDispatchGroups(candidates,out int groupsX,out int groupsY);
                    cmd.SetComputeIntParam(shader,"_CullDispatchWidth",groupsX*64);
                    cmd.DispatchCompute(shader,input.Cull,groupsX,groupsY,1);
                });
            }
            using(var builder=graph.AddRasterRenderPass<DrawData>("VG Terrain Indexed Draw",out var data,DrawSampler)){
                if(readGlobalTextures){builder.UseAllGlobalTextures(true);}
                data.TerrainWords=words;data.TerrainStorage=storage;data.StorageMode=storageMode;
                builder.UseBuffer(words,AccessFlags.Read);builder.UseBuffer(storage,AccessFlags.Read);
                data.Material=material;data.Pass=pass;data.Properties=properties;data.AnchorToWorld=anchorToWorld;
                data.Vertices=vertices;data.Slots=slots;data.Records=records;data.Visible=visible;data.Arguments=arguments;
                data.GridIndices=grid;data.SkirtIndices=skirt;data.N=batch.Topology.CellQuads;data.SkirtBase=batch.SkirtVisibleBase;data.InvertCulling=invertCulling;
                builder.UseBuffer(vertices,AccessFlags.Read);builder.UseBuffer(slots,AccessFlags.Read);builder.UseBuffer(records,AccessFlags.Read);builder.UseBuffer(visible,AccessFlags.Read);
                builder.UseBuffer(arguments,AccessFlags.Read);builder.UseBuffer(grid,AccessFlags.Read);builder.UseBuffer(skirt,AccessFlags.Read);
                if(color.IsValid()){builder.SetRenderAttachment(color,0,AccessFlags.ReadWrite);}
                builder.SetRenderAttachmentDepth(depth,AccessFlags.ReadWrite);
                builder.SetRenderFunc((DrawData input,RasterGraphContext context)=>{
                    MaterialPropertyBlock block=input.Properties;
                    block.SetBuffer("_VGVertices",(GraphicsBuffer)input.Vertices);
                    block.SetBuffer("_VGTerrainWords",(GraphicsBuffer)input.TerrainWords);block.SetBuffer("_VGTerrainStorage",(GraphicsBuffer)input.TerrainStorage);
                    block.SetInt("_VGTerrainStorageMode",input.StorageMode);block.SetInt("_VGTerrainStorageQuads",input.N);
                    block.SetBuffer("_VGTerrainCells",(GraphicsBuffer)input.Records);
                    block.SetBuffer("_VGTerrainSlots",(GraphicsBuffer)input.Slots);
                    block.SetBuffer("_VGTerrainVisible",(GraphicsBuffer)input.Visible);
                    block.SetInt("_VGTerrainQuads",input.N);
                    block.SetInt("_VGTerrainVisibleBase",0);
                    context.cmd.SetInvertCulling(input.InvertCulling);
                    context.cmd.DrawProceduralIndirect((GraphicsBuffer)input.GridIndices,input.AnchorToWorld,input.Material,input.Pass,
                        MeshTopology.Triangles,(GraphicsBuffer)input.Arguments,0,block);
                    block.SetInt("_VGTerrainVisibleBase",input.SkirtBase);
                    context.cmd.DrawProceduralIndirect((GraphicsBuffer)input.SkirtIndices,input.AnchorToWorld,input.Material,input.Pass,
                        MeshTopology.Triangles,(GraphicsBuffer)input.Arguments,20,block);
                    context.cmd.SetInvertCulling(false);
                });
            }
            if(batch.CollectDrawDiagnostics&&SystemInfo.supportsAsyncGPUReadback){
                using(var builder=graph.AddUnsafePass<DiagnosticsData>("VG Terrain Indexed Diagnostics",out var data)){
                    data.Batch=batch;data.Selected=batch.SelectedCount;data.Frame=Time.frameCount;
                    // drawの引数Readより後へ並べる。実際の値は変更せず、write-after-read依存だけを保守的に宣言する。
                    builder.UseBuffer(arguments,AccessFlags.ReadWrite);builder.AllowPassCulling(false);
                    builder.SetRenderFunc((DiagnosticsData input,UnsafeGraphContext context)=>{
                        input.Batch.RecordDrawDiagnosticsForGraph(context.cmd,input.Selected,input.Frame);
                    });
                }
            }
        }
    }
}
