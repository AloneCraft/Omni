using System;
using VirtualizedGeometry;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace VirtualGeometry.World{
    /// <summary>同じGPU queueでgeometry/readyの差分を検査して適用する。失敗は後続recordの公開を拒否する。</summary>
    internal static class PlanetGpuGeometryGraph{
        /// <summary>72 BのCPU packetを、明示的な4 B word列として転送する。空更新にはdummyを1件用意する。</summary>
        internal static uint[] EncodePatch(PlanetGpuGeometryPatchEntry[] entries){
            if(entries==null||entries.LongLength*72>128L*1024*1024){throw new ArgumentException("Geometry patch binding limit");}
            return entries.Length==0?new uint[18]:MemoryMarshal.Cast<PlanetGpuGeometryPatchEntry,uint>(entries.AsSpan()).ToArray();
        }
        private sealed class Data{
            internal ComputeShader Shader;internal int Reset,Validate,Apply,Seal,Count,Capacity;internal uint Epoch;internal bool Initialize;
            internal PlanetGpuRecordBuffer Patch,Geometry,Ready,Selection;
            internal BufferHandle Status;internal VirtualGeometrySlotLifetimeBuffers Lifetime;
        }
        private static void Check(PlanetGpuRecordBuffer value,int stride,int minimum){
            if(!value.Handle.IsValid()||value.Stride!=stride||value.Count<minimum){throw new ArgumentException("Invalid GPU geometry patch buffer ABI/capacity");}
        }
        /// <summary>初回は全slotのpacketを渡す。statusの成功をGPUで確認するまでjournalをackしない。</summary>
        internal static BufferHandle Record(RenderGraph graph,ComputeShader shader,PlanetGpuRecordBuffer patch,int count,
            PlanetGpuRecordBuffer geometry,PlanetGpuRecordBuffer ready,PlanetGpuRecordBuffer selection,uint epoch,bool initialize,VirtualGeometrySlotLifetimeBuffers lifetime=default){
            if(graph==null||shader==null||count<0||epoch==0||geometry.Count<1||geometry.Count*64L>128L*1024*1024||count>geometry.Count||count*72L>128L*1024*1024||(initialize&&count!=geometry.Count)){throw new ArgumentException("Invalid GPU geometry patch view");}
            Check(patch,4,Math.Max(1,count)*18);Check(geometry,64,1);Check(ready,4,geometry.Count);Check(selection,4,20);
            if(lifetime.IsValid&&(lifetime.Capacity!=geometry.Count||!lifetime.Ready.Handle.Equals(ready.Handle))){throw new ArgumentException("Tracked geometry must use the same ready handle and capacity");}
            var status=graph.CreateBuffer(new BufferDesc(4,4){name="VG geometry patch status"});
            using(var builder=graph.AddComputePass<Data>("VG Terrain Apply Geometry Delta",out var data)){
                data.Shader=shader;data.Reset=shader.FindKernel("Reset");data.Validate=shader.FindKernel(lifetime.IsValid?"ValidateTracked":"Validate");data.Apply=shader.FindKernel(lifetime.IsValid?"ApplyTracked":"Apply");data.Seal=shader.FindKernel("Seal");
                data.Patch=patch;data.Geometry=geometry;data.Ready=ready;data.Selection=selection;data.Status=status;data.Count=count;data.Capacity=geometry.Count;data.Epoch=epoch;data.Initialize=initialize;data.Lifetime=lifetime;
                builder.UseBuffer(patch,AccessFlags.Read);builder.UseBuffer(geometry,initialize?AccessFlags.Write:AccessFlags.ReadWrite);builder.UseBuffer(ready,initialize?AccessFlags.Write:AccessFlags.ReadWrite);builder.UseBuffer(selection,AccessFlags.ReadWrite);builder.UseBuffer(status,AccessFlags.Write);
                if(lifetime.IsValid){builder.UseBuffer(lifetime.Identity,AccessFlags.ReadWrite);builder.UseBuffer(lifetime.Use,AccessFlags.ReadWrite);builder.UseBuffer(lifetime.Safety,AccessFlags.Read);}
                builder.SetRenderFunc((Data d,ComputeGraphContext context)=>{
                    var cmd=context.cmd;var s=d.Shader;cmd.SetComputeIntParam(s,"_GeometryCount",d.Count);cmd.SetComputeIntParam(s,"_GeometryCapacity",d.Capacity);cmd.SetComputeIntParam(s,"_GeometryEpoch",unchecked((int)d.Epoch));cmd.SetComputeIntParam(s,"_GeometryInitialize",d.Initialize?1:0);
                    cmd.SetComputeBufferParam(s,d.Reset,"_GeometryStatus",(GraphicsBuffer)d.Status);cmd.SetComputeBufferParam(s,d.Reset,"_GeometrySelectionState",(GraphicsBuffer)d.Selection);cmd.DispatchCompute(s,d.Reset,1,1,1);
                    if(d.Lifetime.IsValid){cmd.SetComputeBufferParam(s,d.Validate,"_GeometryIdentity",(GraphicsBuffer)d.Lifetime.Identity);cmd.SetComputeBufferParam(s,d.Validate,"_GeometryLifetimeUse",(GraphicsBuffer)d.Lifetime.Use);cmd.SetComputeBufferParam(s,d.Validate,"_GeometryLifetimeSafety",(GraphicsBuffer)d.Lifetime.Safety);cmd.SetComputeBufferParam(s,d.Apply,"_GeometryIdentity",(GraphicsBuffer)d.Lifetime.Identity);cmd.SetComputeBufferParam(s,d.Apply,"_GeometryLifetimeUse",(GraphicsBuffer)d.Lifetime.Use);}
                    cmd.SetComputeBufferParam(s,d.Validate,"_GeometryPatch",(GraphicsBuffer)d.Patch);cmd.SetComputeBufferParam(s,d.Validate,"_GeometryStatus",(GraphicsBuffer)d.Status);cmd.DispatchCompute(s,d.Validate,Math.Max(1,(d.Count+63)/64),1,1);
                    cmd.SetComputeBufferParam(s,d.Apply,"_GeometryPatch",(GraphicsBuffer)d.Patch);cmd.SetComputeBufferParam(s,d.Apply,"_GeometryStatus",(GraphicsBuffer)d.Status);cmd.SetComputeBufferParam(s,d.Apply,"_GeometryValues",(GraphicsBuffer)d.Geometry);cmd.SetComputeBufferParam(s,d.Apply,"_GeometryReady",(GraphicsBuffer)d.Ready);cmd.DispatchCompute(s,d.Apply,Math.Max(1,(d.Count+63)/64),1,1);
                    cmd.SetComputeBufferParam(s,d.Seal,"_GeometryStatus",(GraphicsBuffer)d.Status);cmd.SetComputeBufferParam(s,d.Seal,"_GeometrySelectionState",(GraphicsBuffer)d.Selection);cmd.DispatchCompute(s,d.Seal,1,1,1);
                });
            }
            return status;
        }
    }
}
