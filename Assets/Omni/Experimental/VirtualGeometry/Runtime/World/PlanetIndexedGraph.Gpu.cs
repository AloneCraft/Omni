using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace VirtualGeometry.World{
    public static partial class PlanetIndexedGraph{
        private sealed class GpuCullData{
            internal ComputeShader Shader;internal int Reset,Cull,Capacity,Grid,Clusters;
            internal BufferHandle Slots,Records,State,Bounds,Visible,Arguments;
            internal uint Epoch,View,AnchorRevision;internal Matrix4x4 AnchorToCull;internal Vector4[] Planes;internal float Scale;internal bool Frustum;
        }
        private sealed class GpuDiagnosticsData{
            internal PlanetIndexedBatch Batch;internal BufferHandle State;internal int Frame;internal uint Epoch,View,Anchors;
        }
        /// <summary>GPU countのrecordを共有indexの既存Forward/Depth/Normalsへ渡す。record producerと同じGraph handleを使う。</summary>
        internal static void RecordGpuCut(RenderGraph graph,PlanetIndexedBatch batch,in PlanetGpuRecordOutputHandles records,in PlanetGpuDrawRecordView view,
            ComputeShader cullShader,BufferHandle vertices,BufferHandle bounds,TextureHandle color,TextureHandle depth,Material material,int pass,MaterialPropertyBlock properties,
            Matrix4x4 anchorToWorld,Matrix4x4 anchorToCull,Vector4[] planes,float maximumScale,bool frustum,bool invertCulling,bool readGlobalTextures=true,GraphicsBuffer terrainWords=null,GraphicsBuffer terrainStorage=null){
            if(graph==null||batch==null||cullShader==null||records.Capacity!=batch.SelectedCapacity||records.Capacity!=view.Capacity||material==null||properties==null||
                !float.IsFinite(maximumScale)||maximumScale<=0||(frustum&&(planes==null||planes.Length!=6))){throw new ArgumentException("Invalid GPU indexed draw");}
            if((terrainWords==null)!=(terrainStorage==null)){throw new ArgumentException("Incomplete packed terrain bindings");}
            BufferHandle visible=graph.ImportBuffer(batch.VisibleClusters),arguments=graph.ImportBuffer(batch.Arguments);
            BufferHandle grid=graph.ImportBuffer(batch.GridIndices),skirt=graph.ImportBuffer(batch.SkirtIndices);
            BufferHandle words=graph.ImportBuffer(terrainWords??batch.DummyTerrainWords),storage=graph.ImportBuffer(terrainStorage??batch.DummyTerrainStorage);
            using(var builder=graph.AddComputePass<GpuCullData>("VG Terrain GPU Cut Cull",out var data,CullSampler)){
                data.Shader=cullShader;data.Reset=cullShader.FindKernel("Reset");data.Cull=cullShader.FindKernel("CullGpuCut");
                data.Capacity=records.Capacity;data.Grid=batch.Topology.GridClusterCount;data.Clusters=batch.Topology.ClusterCount;
                data.Slots=records.Slots;data.Records=records.Records;data.State=records.State;data.Bounds=bounds;data.Visible=visible;data.Arguments=arguments;
                data.Epoch=view.Epoch;data.View=view.View;data.AnchorRevision=view.AnchorRevision;data.AnchorToCull=anchorToCull;data.Planes=planes;data.Scale=maximumScale;data.Frustum=frustum;
                builder.UseBuffer(data.Slots,AccessFlags.Read);builder.UseBuffer(data.Records,AccessFlags.Read);builder.UseBuffer(data.State,AccessFlags.Read);builder.UseBuffer(bounds,AccessFlags.Read);
                builder.UseBuffer(visible,AccessFlags.Write);builder.UseBuffer(arguments,AccessFlags.Write);
                builder.SetRenderFunc((GpuCullData input,ComputeGraphContext context)=>{
                    var cmd=context.cmd;var shader=input.Shader;
                    cmd.SetComputeBufferParam(shader,input.Reset,"_DrawArguments",(GraphicsBuffer)input.Arguments);cmd.DispatchCompute(shader,input.Reset,1,1,1);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_SelectedSlots",(GraphicsBuffer)input.Slots);cmd.SetComputeBufferParam(shader,input.Cull,"_CellRecords",(GraphicsBuffer)input.Records);cmd.SetComputeBufferParam(shader,input.Cull,"_ActiveCutState",(GraphicsBuffer)input.State);
                    cmd.SetComputeBufferParam(shader,input.Cull,"_ClusterBounds",(GraphicsBuffer)input.Bounds);cmd.SetComputeBufferParam(shader,input.Cull,"_VisibleClusters",(GraphicsBuffer)input.Visible);cmd.SetComputeBufferParam(shader,input.Cull,"_DrawArguments",(GraphicsBuffer)input.Arguments);
                    cmd.SetComputeIntParam(shader,"_GpuSelectedCapacity",input.Capacity);cmd.SetComputeIntParam(shader,"_GpuRequiredEpoch",unchecked((int)input.Epoch));cmd.SetComputeIntParam(shader,"_GpuRequiredView",unchecked((int)input.View));cmd.SetComputeIntParam(shader,"_GpuRequiredAnchors",unchecked((int)input.AnchorRevision));
                    cmd.SetComputeIntParam(shader,"_GridClusterCount",input.Grid);cmd.SetComputeIntParam(shader,"_ClustersPerCell",input.Clusters);cmd.SetComputeIntParam(shader,"_FrustumEnabled",input.Frustum?1:0);
                    cmd.SetComputeMatrixParam(shader,"_AnchorToCull",input.AnchorToCull);cmd.SetComputeFloatParam(shader,"_MaximumScale",input.Scale);if(input.Frustum){cmd.SetComputeVectorArrayParam(shader,"_CullPlanes",input.Planes);}
                    PlanetIndexedBatch.CullDispatchGroups(checked(input.Capacity*input.Clusters),out int x,out int y);cmd.SetComputeIntParam(shader,"_CullDispatchWidth",x*64);cmd.DispatchCompute(shader,input.Cull,x,y,1);
                });
            }
            using(var builder=graph.AddRasterRenderPass<DrawData>("VG Terrain GPU Cut Draw",out var data,DrawSampler)){
                if(readGlobalTextures){builder.UseAllGlobalTextures(true);}
                data.Material=material;data.Pass=pass;data.Properties=properties;data.AnchorToWorld=anchorToWorld;data.Vertices=vertices;data.Slots=records.Slots;data.Records=records.Records;data.Visible=visible;data.Arguments=arguments;
                data.GridIndices=grid;data.SkirtIndices=skirt;data.N=batch.Topology.CellQuads;data.SkirtBase=checked(records.Capacity*batch.Topology.GridClusterCount);data.InvertCulling=invertCulling;
                data.TerrainWords=words;data.TerrainStorage=storage;data.StorageMode=terrainWords!=null?1:0;
                builder.UseBuffer(vertices,AccessFlags.Read);builder.UseBuffer(data.Slots,AccessFlags.Read);builder.UseBuffer(data.Records,AccessFlags.Read);builder.UseBuffer(visible,AccessFlags.Read);builder.UseBuffer(arguments,AccessFlags.Read);
                builder.UseBuffer(grid,AccessFlags.Read);builder.UseBuffer(skirt,AccessFlags.Read);builder.UseBuffer(words,AccessFlags.Read);builder.UseBuffer(storage,AccessFlags.Read);
                if(color.IsValid()){builder.SetRenderAttachment(color,0,AccessFlags.ReadWrite);}builder.SetRenderAttachmentDepth(depth,AccessFlags.ReadWrite);
                builder.SetRenderFunc((DrawData input,RasterGraphContext context)=>{
                    var block=input.Properties;block.SetBuffer("_VGVertices",(GraphicsBuffer)input.Vertices);block.SetBuffer("_VGTerrainWords",(GraphicsBuffer)input.TerrainWords);block.SetBuffer("_VGTerrainStorage",(GraphicsBuffer)input.TerrainStorage);
                    block.SetInt("_VGTerrainStorageMode",input.StorageMode);block.SetInt("_VGTerrainStorageQuads",input.N);block.SetBuffer("_VGTerrainCells",(GraphicsBuffer)input.Records);block.SetBuffer("_VGTerrainSlots",(GraphicsBuffer)input.Slots);block.SetBuffer("_VGTerrainVisible",(GraphicsBuffer)input.Visible);
                    block.SetInt("_VGTerrainQuads",input.N);block.SetInt("_VGTerrainVisibleBase",0);context.cmd.SetInvertCulling(input.InvertCulling);
                    context.cmd.DrawProceduralIndirect((GraphicsBuffer)input.GridIndices,input.AnchorToWorld,input.Material,input.Pass,MeshTopology.Triangles,(GraphicsBuffer)input.Arguments,0,block);
                    block.SetInt("_VGTerrainVisibleBase",input.SkirtBase);context.cmd.DrawProceduralIndirect((GraphicsBuffer)input.SkirtIndices,input.AnchorToWorld,input.Material,input.Pass,MeshTopology.Triangles,(GraphicsBuffer)input.Arguments,20,block);context.cmd.SetInvertCulling(false);
                });
            }
            if(batch.CollectDrawDiagnostics&&SystemInfo.supportsAsyncGPUReadback){
                using(var builder=graph.AddUnsafePass<GpuDiagnosticsData>("VG Terrain GPU Cut Diagnostics",out var data)){
                    data.Batch=batch;data.State=records.State;data.Frame=Time.frameCount;data.Epoch=view.Epoch;data.View=view.View;data.Anchors=view.AnchorRevision;
                    builder.UseBuffer(arguments,AccessFlags.ReadWrite);builder.UseBuffer(data.State,AccessFlags.ReadWrite);builder.AllowPassCulling(false);
                    builder.SetRenderFunc((GpuDiagnosticsData input,UnsafeGraphContext context)=>input.Batch.RecordGpuDrawDiagnosticsForGraph(context.cmd,(GraphicsBuffer)input.State,input.Frame,input.Epoch,input.View,input.Anchors));
                }
            }
        }
    }
}
