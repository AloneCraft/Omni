using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace VirtualGeometry.World{
    /// <summary>GPUが公開した描画のprimary/親を、共通slot寿命追跡へ渡す。</summary>
    internal readonly struct PlanetGpuRecordUsage{
        internal readonly PlanetGpuRecordBuffer References,State;
        internal PlanetGpuRecordUsage(PlanetGpuRecordBuffer references,PlanetGpuRecordBuffer state){References=references;State=state;}
    }
    internal static class PlanetGpuRecordUsageGraph{
        private sealed class Data{
            internal ComputeShader Shader;internal int Kernel,Capacity,PoolCapacity;
            internal uint Epoch,View,AnchorRevision;
            internal PlanetGpuRecordBuffer Slots,ActiveState,Geometry;
            internal PlanetGpuRecordUsage Output;
        }
        private static void Check(PlanetGpuRecordBuffer buffer,int stride,int minimum){
            if(!buffer.Handle.IsValid()||buffer.Stride!=stride||buffer.Count<minimum){throw new ArgumentException("Invalid active terrain usage buffer");}
        }
        internal static PlanetGpuRecordUsage Record(RenderGraph graph,ComputeShader shader,PlanetGpuRecordBuffer slots,
            PlanetGpuRecordBuffer activeState,PlanetGpuRecordBuffer geometry,uint epoch,uint view,uint anchorRevision){
            if(graph==null||shader==null||epoch==0||view==0||anchorRevision==0){throw new ArgumentException("Invalid active terrain usage view");}
            Check(slots,4,1);Check(activeState,4,6);Check(geometry,64,1);
            if(slots.Count>64*65535/2||geometry.Count*64L>128L*1024*1024){throw new ArgumentOutOfRangeException(nameof(slots));}
            var references=graph.CreateBuffer(new BufferDesc(slots.Count*2,8){name="VG active terrain lifetime references"});
            var state=graph.CreateBuffer(new BufferDesc(2,4){name="VG active terrain lifetime header"});
            var output=new PlanetGpuRecordUsage(PlanetGpuRecordBuffer.Created(graph,references),PlanetGpuRecordBuffer.Created(graph,state));
            using(var builder=graph.AddComputePass<Data>("VG Terrain Protect Active Slots",out var data)){
                data.Shader=shader;data.Kernel=shader.FindKernel("Build");data.Capacity=slots.Count;data.PoolCapacity=geometry.Count;
                data.Epoch=epoch;data.View=view;data.AnchorRevision=anchorRevision;data.Slots=slots;data.ActiveState=activeState;data.Geometry=geometry;data.Output=output;
                builder.UseBuffer(slots,AccessFlags.Read);builder.UseBuffer(activeState,AccessFlags.Read);builder.UseBuffer(geometry,AccessFlags.Read);
                builder.UseBuffer(output.References,AccessFlags.Write);builder.UseBuffer(output.State,AccessFlags.Write);
                builder.SetRenderFunc((Data input,ComputeGraphContext context)=>{
                    var cmd=context.cmd;var s=input.Shader;int k=input.Kernel;
                    cmd.SetComputeIntParam(s,"_UsageCapacity",input.Capacity);cmd.SetComputeIntParam(s,"_UsagePoolCapacity",input.PoolCapacity);
                    cmd.SetComputeIntParam(s,"_UsageEpoch",unchecked((int)input.Epoch));cmd.SetComputeIntParam(s,"_UsageView",unchecked((int)input.View));
                    cmd.SetComputeIntParam(s,"_UsageAnchorRevision",unchecked((int)input.AnchorRevision));
                    cmd.SetComputeBufferParam(s,k,"_UsageSlots",(GraphicsBuffer)input.Slots);cmd.SetComputeBufferParam(s,k,"_UsageActiveState",(GraphicsBuffer)input.ActiveState);
                    cmd.SetComputeBufferParam(s,k,"_UsageGeometry",(GraphicsBuffer)input.Geometry);cmd.SetComputeBufferParam(s,k,"_UsageReferences",(GraphicsBuffer)input.Output.References);
                    cmd.SetComputeBufferParam(s,k,"_UsageState",(GraphicsBuffer)input.Output.State);cmd.DispatchCompute(s,k,(input.Capacity+63)/64,1,1);
                });
            }
            return output;
        }
    }
}
