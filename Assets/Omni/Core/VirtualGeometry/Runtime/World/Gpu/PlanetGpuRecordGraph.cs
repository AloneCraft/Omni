using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace VirtualGeometry.World{
    /// <summary>importしたbufferにはGraph descriptorがないため、実資源の容量とstrideを境界で保持する。</summary>
    internal readonly struct PlanetGpuRecordBuffer{
        internal readonly BufferHandle Handle;
        internal readonly int Count,Stride;
        private PlanetGpuRecordBuffer(BufferHandle handle,int count,int stride){Handle=handle;Count=count;Stride=stride;}
        internal static PlanetGpuRecordBuffer Import(RenderGraph graph,GraphicsBuffer buffer){
            if(graph==null||buffer==null||!buffer.IsValid()||(buffer.target&GraphicsBuffer.Target.Structured)==0){throw new ArgumentException("Invalid imported GPU record buffer");}
            return new PlanetGpuRecordBuffer(graph.ImportBuffer(buffer),buffer.count,buffer.stride);
        }
        internal static PlanetGpuRecordBuffer Created(RenderGraph graph,BufferHandle handle){
            if(graph==null||!handle.IsValid()){throw new ArgumentException("Invalid created GPU record buffer");}
            var desc=graph.GetBufferDesc(handle);return new PlanetGpuRecordBuffer(handle,desc.count,desc.stride);
        }
        public static implicit operator BufferHandle(PlanetGpuRecordBuffer value)=>value.Handle;
        public static explicit operator GraphicsBuffer(PlanetGpuRecordBuffer value)=>(GraphicsBuffer)value.Handle;
    }
    /// <summary>同じsnapshotから渡すGPU cut/geometry/morph。通常frameの全件CPU配列は持たない。</summary>
    internal struct PlanetGpuRecordInputHandles{
        internal PlanetGpuRecordBuffer Cut,Anchors,Geometry,Ready,Morph,Exact,SelectionState;
    }
    /// <summary>Camera/frame内で粗いcut→細かいcutの順に公開するtransient record資源。</summary>
    internal readonly struct PlanetGpuRecordOutputHandles{
        internal readonly int Capacity;
        internal readonly BufferHandle Candidate,Records,Slots,State;
        internal readonly PlanetGpuRecordBuffer RecordsBuffer,SlotsBuffer,StateBuffer;
        internal PlanetGpuRecordOutputHandles(int capacity,BufferHandle candidate,PlanetGpuRecordBuffer records,PlanetGpuRecordBuffer slots,PlanetGpuRecordBuffer state){Capacity=capacity;Candidate=candidate;RecordsBuffer=records;SlotsBuffer=slots;StateBuffer=state;Records=records;Slots=slots;State=state;}
    }
    /// <summary>GPU cutから既存64 B recordへ変換するGraph境界。source側のslot/親の描画寿命は別途必要。</summary>
    internal static class PlanetGpuRecordGraph{
        private static readonly ProfilingSampler Sampler=new ProfilingSampler("VG Terrain GPU Records");
        private sealed class ClearData{internal ComputeShader Shader;internal int Kernel,Capacity;internal BufferHandle State,Records,Slots;}
        private sealed class RecordData{
            internal ComputeShader Shader;internal int Reset,Write,FinalizeKernel,Commit,InputCapacity;
            internal PlanetGpuDrawRecordView View;
            internal PlanetGpuRecordInputHandles Input;
            internal PlanetGpuRecordOutputHandles Output;
        }
        internal static PlanetGpuRecordOutputHandles Create(RenderGraph graph,int capacity,ComputeShader shader){
            if(graph==null||shader==null||capacity<1||capacity*64L>128L*1024*1024){throw new ArgumentException("Invalid GPU record output");}
            var output=new PlanetGpuRecordOutputHandles(capacity,
                graph.CreateBuffer(new BufferDesc(capacity,64){name="VG candidate terrain records"}),
                PlanetGpuRecordBuffer.Created(graph,graph.CreateBuffer(new BufferDesc(capacity,64){name="VG active terrain records"})),
                PlanetGpuRecordBuffer.Created(graph,graph.CreateBuffer(new BufferDesc(capacity,4){name="VG active terrain slots"})),
                PlanetGpuRecordBuffer.Created(graph,graph.CreateBuffer(new BufferDesc(6,4){name="VG active terrain view and count"})));
            using(var builder=graph.AddComputePass<ClearData>("VG Terrain Initialize GPU Records",out var data,Sampler)){
                data.Shader=shader;data.Kernel=shader.FindKernel("ClearActive");data.State=output.State;data.Records=output.Records;data.Slots=output.Slots;data.Capacity=capacity;
                builder.UseBuffer(output.State,AccessFlags.Write);builder.UseBuffer(output.Records,AccessFlags.Write);builder.UseBuffer(output.Slots,AccessFlags.Write);
                builder.SetRenderFunc((ClearData input,ComputeGraphContext context)=>{
                    context.cmd.SetComputeIntParam(input.Shader,"_RecordCapacity",input.Capacity);context.cmd.SetComputeBufferParam(input.Shader,input.Kernel,"_RecordActiveState",(GraphicsBuffer)input.State);
                    context.cmd.SetComputeBufferParam(input.Shader,input.Kernel,"_RecordActive",(GraphicsBuffer)input.Records);context.cmd.SetComputeBufferParam(input.Shader,input.Kernel,"_RecordActiveSlots",(GraphicsBuffer)input.Slots);context.cmd.DispatchCompute(input.Shader,input.Kernel,(input.Capacity+63)/64,1,1);
                });
            }
            return output;
        }
        private static int Check(RenderGraph graph,BufferHandle handle,int stride,int minimum){
            if(!handle.IsValid()){throw new ArgumentException("Missing GPU record input");}var desc=graph.GetBufferDesc(handle);
            if(desc.stride!=stride||desc.count<minimum){throw new ArgumentException("GPU record input ABI/capacity mismatch");}return desc.count;
        }
        private static int Check(RenderGraph graph,PlanetGpuRecordBuffer buffer,int stride,int minimum){
            if(!buffer.Handle.IsValid()||buffer.Stride!=stride||buffer.Count<minimum){throw new ArgumentException("GPU record input ABI/capacity mismatch");}
            return buffer.Count;
        }
        /// <summary>最初に現在viewの粗い被覆を渡し、その後に同じviewの細かい候補を渡す。Commit失敗でも粗い出力を保つ。</summary>
        internal static void Record(RenderGraph graph,ComputeShader shader,in PlanetGpuRecordInputHandles inputs,in PlanetGpuRecordOutputHandles outputs,in PlanetGpuDrawRecordView view){
            if(graph==null||shader==null||view.Capacity!=outputs.Capacity||view.PoolCapacity<1||view.AnchorCount<1||view.ExactCapacity<0||view.ExactCapacity>view.PoolCapacity||
                view.Epoch==0||view.View==0||view.Cut==0||view.AnchorRevision==0){throw new ArgumentException("Invalid GPU record view");}
            int inputCapacity=Math.Min(Check(graph,inputs.Cut,48,1),Check(graph,inputs.Morph,16,1));
            Check(graph,inputs.Anchors,96,view.AnchorCount);Check(graph,inputs.Geometry,64,view.PoolCapacity);Check(graph,inputs.Ready,4,view.PoolCapacity);
            Check(graph,inputs.Exact,32,Math.Max(1,view.ExactCapacity));Check(graph,inputs.SelectionState,4,20);
            Check(graph,outputs.Candidate,64,view.Capacity);Check(graph,outputs.RecordsBuffer,64,view.Capacity);Check(graph,outputs.SlotsBuffer,4,view.Capacity);Check(graph,outputs.StateBuffer,4,6);
            using(var builder=graph.AddComputePass<RecordData>("VG Terrain Publish GPU Records",out var data,Sampler)){
                data.Shader=shader;data.Reset=shader.FindKernel("Reset");data.Write=shader.FindKernel("Write");data.FinalizeKernel=shader.FindKernel("Finalize");data.Commit=shader.FindKernel("Commit");
                data.Input=inputs;data.Output=outputs;data.View=view;data.InputCapacity=inputCapacity;
                builder.UseBuffer(inputs.Cut,AccessFlags.Read);builder.UseBuffer(inputs.Anchors,AccessFlags.Read);builder.UseBuffer(inputs.Geometry,AccessFlags.Read);builder.UseBuffer(inputs.Ready,AccessFlags.Read);
                builder.UseBuffer(inputs.Morph,AccessFlags.Read);builder.UseBuffer(inputs.Exact,AccessFlags.Read);builder.UseBuffer(inputs.SelectionState,AccessFlags.ReadWrite);
                builder.UseBuffer(outputs.Candidate,AccessFlags.Write);builder.UseBuffer(outputs.Records,AccessFlags.ReadWrite);builder.UseBuffer(outputs.Slots,AccessFlags.ReadWrite);builder.UseBuffer(outputs.State,AccessFlags.ReadWrite);
                builder.SetRenderFunc((RecordData input,ComputeGraphContext context)=>{
                    var cmd=context.cmd;var v=input.View;var source=input.Input;var target=input.Output;var shader=input.Shader;
                    cmd.SetComputeIntParam(shader,"_RecordCapacity",v.Capacity);cmd.SetComputeIntParam(shader,"_RecordInputCapacity",input.InputCapacity);cmd.SetComputeIntParam(shader,"_RecordPoolCapacity",v.PoolCapacity);
                    cmd.SetComputeIntParam(shader,"_RecordAnchorCount",v.AnchorCount);cmd.SetComputeIntParam(shader,"_RecordExactCapacity",v.ExactCapacity);
                    cmd.SetComputeIntParam(shader,"_RecordEpoch",unchecked((int)v.Epoch));cmd.SetComputeIntParam(shader,"_RecordView",unchecked((int)v.View));cmd.SetComputeIntParam(shader,"_RecordCutStamp",unchecked((int)v.Cut));cmd.SetComputeIntParam(shader,"_RecordAnchorRevision",unchecked((int)v.AnchorRevision));
                    cmd.SetComputeIntParam(shader,"_RecordGridQuads",v.GridQuads);cmd.SetComputeIntParam(shader,"_RecordSlotVertices",(v.GridQuads+1)*(v.GridQuads+5));cmd.SetComputeIntParam(shader,"_RecordShape",v.Shape);cmd.SetComputeIntParam(shader,"_RecordMaximumLevel",v.MaximumLevel);
                    cmd.SetComputeBufferParam(shader,input.Reset,"_RecordState",(GraphicsBuffer)source.SelectionState);cmd.DispatchCompute(shader,input.Reset,1,1,1);
                    cmd.SetComputeBufferParam(shader,input.Write,"_RecordCut",(GraphicsBuffer)source.Cut);cmd.SetComputeBufferParam(shader,input.Write,"_RecordAnchors",(GraphicsBuffer)source.Anchors);cmd.SetComputeBufferParam(shader,input.Write,"_RecordGeometry",(GraphicsBuffer)source.Geometry);
                    cmd.SetComputeBufferParam(shader,input.Write,"_RecordReady",(GraphicsBuffer)source.Ready);cmd.SetComputeBufferParam(shader,input.Write,"_RecordMorph",(GraphicsBuffer)source.Morph);cmd.SetComputeBufferParam(shader,input.Write,"_RecordExact",(GraphicsBuffer)source.Exact);
                    cmd.SetComputeBufferParam(shader,input.Write,"_RecordCandidate",(GraphicsBuffer)target.Candidate);cmd.SetComputeBufferParam(shader,input.Write,"_RecordState",(GraphicsBuffer)source.SelectionState);cmd.DispatchCompute(shader,input.Write,(v.Capacity+63)/64,1,1);
                    cmd.SetComputeBufferParam(shader,input.FinalizeKernel,"_RecordState",(GraphicsBuffer)source.SelectionState);cmd.DispatchCompute(shader,input.FinalizeKernel,1,1,1);
                    cmd.SetComputeBufferParam(shader,input.Commit,"_RecordCut",(GraphicsBuffer)source.Cut);cmd.SetComputeBufferParam(shader,input.Commit,"_RecordCandidate",(GraphicsBuffer)target.Candidate);cmd.SetComputeBufferParam(shader,input.Commit,"_RecordState",(GraphicsBuffer)source.SelectionState);
                    cmd.SetComputeBufferParam(shader,input.Commit,"_RecordActive",(GraphicsBuffer)target.Records);cmd.SetComputeBufferParam(shader,input.Commit,"_RecordActiveSlots",(GraphicsBuffer)target.Slots);cmd.SetComputeBufferParam(shader,input.Commit,"_RecordActiveState",(GraphicsBuffer)target.State);cmd.DispatchCompute(shader,input.Commit,(v.Capacity+63)/64,1,1);
                });
            }
        }
    }
}
