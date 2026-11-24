using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace VirtualizedGeometry
{
    public sealed partial class VirtualGeometryRenderFeature
    {
        private sealed partial class DrawPass
        {
            /// <summary>URPの一描画のContextContainerが所有する。別camera/同frame再描画へhandleを保存しない。</summary>
            private sealed class PairedGraph : ContextItem
            {
                internal readonly Dictionary<GraphicsBuffer, BufferHandle> Imports = new Dictionary<GraphicsBuffer, BufferHandle>();
                internal readonly Dictionary<VirtualGeometryGpuPage, List<DrawData>> Surfaces = new Dictionary<VirtualGeometryGpuPage, List<DrawData>>();
                internal Camera Camera;
                internal bool Normals;
                internal int Selections,PrepassDraws,ForwardDraws;
                public override void Reset() { Imports.Clear(); Surfaces.Clear(); Camera = null; Normals = false; Selections=PrepassDraws=ForwardDraws=0; }
            }
            /// <summary>同じcamera・同じgraphで選択済みの氷岩だけをvelocityへ描く。再選択しない。</summary>
            internal sealed class PairedMotionPass : ScriptableRenderPass
            {
                private sealed class MotionData {internal List<DrawData> Items;}
                public PairedMotionPass(){renderPassEvent=RenderPassEvent.AfterRenderingTransparents;ConfigureInput(ScriptableRenderPassInput.Motion);}
                public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData){
                    VirtualGeometryDiagnostics.LastPairedMotionDraws=0;
                    var resources=frameData.Get<UniversalResourceData>();
                    if(!resources.motionVectorColor.IsValid())return;
                    var surfaces=frameData.GetOrCreate<PairedGraph>();var items=new List<DrawData>();
                    foreach(var group in surfaces.Surfaces.Values)foreach(var frozen in group){
                        if(!frozen.Motion)continue;int pass=frozen.Material.FindPass("MotionVectors");if(pass<0)continue;
                        var item=frozen.Snapshot();item.Pass=pass;items.Add(item);
                    }
                    if(items.Count==0)return;
                    VirtualGeometryDiagnostics.LastPairedMotionDraws=items.Count;
                    using(var builder=graph.AddRasterRenderPass<MotionData>("Virtual Geometry Paired Motion",out var data)){
                        data.Items=items;var declared=new HashSet<GraphicsBuffer>();
                        foreach(var item in items){
                            if(declared.Add(item.Page.VertexBuffer))builder.UseBuffer(item.Vertices,AccessFlags.Read);
                            builder.UseBuffer(item.Indices,AccessFlags.Read);builder.UseBuffer(item.Arguments,AccessFlags.Read);
                        }
                        builder.SetRenderAttachment(resources.motionVectorColor,0,AccessFlags.ReadWrite);
                        builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.ReadWrite);
                        builder.SetRenderFunc(static(MotionData input,RasterGraphContext context)=>{
                            foreach(var item in input.Items)ExecuteDraw(item,context,item.Properties,false);
                        });
                    }
                    if(VirtualGeometryDiagnostics.MotionEvidenceCamera==surfaces.Camera&&VirtualGeometryDiagnostics.MotionEvidenceTarget!=null){
                        var destination=graph.ImportTexture(VirtualGeometryDiagnostics.MotionEvidenceTarget);
                        var copy=new RenderGraphUtils.BlitMaterialParameters(resources.motionVectorColor,destination,Blitter.GetBlitMaterial(TextureDimension.Tex2D),0);
                        graph.AddBlitPass(copy,"Saturn motion evidence");
                    }
                }
            }
            private PairedGraph pairedGraph;
            private BufferHandle ImportSurfaceBuffer(RenderGraph graph, GraphicsBuffer buffer)
            {
                if (pairedGraph == null) { return graph.ImportBuffer(buffer); }
                if (!pairedGraph.Imports.TryGetValue(buffer, out var handle))
                { handle = graph.ImportBuffer(buffer); pairedGraph.Imports.Add(buffer, handle); }
                return handle;
            }
            private static bool PairedMaterial(IVirtualGeometryDrawable instance)
            {
                if (!(instance is IVirtualGeometryPairedDrawable paired)) { return false; }
                return instance.TryResolveDrawMaterial(0, out var material, out _) &&
                    VirtualGeometryMaterials.TryResolvePairedSource(material, true, paired.ApprovedShader,
                        VirtualGeometryMaterials.PairedRequirements.Depth | VirtualGeometryMaterials.PairedRequirements.Normals, out _, out _);
            }
        }
    }
}
