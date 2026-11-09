using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using VirtualGeometry.World;

namespace VirtualizedGeometry{
    /// <summary>面/XYに依存しないslotの世代・ready・使用状態。描画の全viewで同じhandleを使う。</summary>
    internal readonly struct VirtualGeometrySlotLifetimeBuffers{
        internal readonly PlanetGpuRecordBuffer Identity,Ready,Use,Safety;
        internal int Capacity=>Identity.Count;
        internal bool IsValid=>Identity.Handle.IsValid();
        internal VirtualGeometrySlotLifetimeBuffers(PlanetGpuRecordBuffer identity,PlanetGpuRecordBuffer ready,PlanetGpuRecordBuffer use,PlanetGpuRecordBuffer safety){
            Check(identity,8,1);Check(ready,4,identity.Count);Check(use,16,identity.Count);Check(safety,4,4);Identity=identity;Ready=ready;Use=use;Safety=safety;
        }
        internal static void Check(PlanetGpuRecordBuffer buffer,int stride,int minimum){
            if(!buffer.Handle.IsValid()||buffer.Stride!=stride||buffer.Count<minimum){throw new ArgumentException("Invalid GPU slot lifetime buffer ABI/capacity");}
        }
    }
    /// <summary>GPU使用の記録と世代付き退避予約。CPU解放の許可は描画後queueの完了確認と供給元の再検査が別途必要。</summary>
    internal static class VirtualGeometrySlotLifetimeGraph{
        private sealed class Data{
            internal ComputeShader Shader;internal VirtualGeometrySlotLifetimeBuffers Buffers;internal uint Epoch,Frame,Serial,Retain;
            internal int Mode,Count,Kernel,Reset,Validate;internal bool Cancel;
            internal PlanetGpuRecordBuffer Input,ReferenceState;internal BufferHandle Replies;
        }
        private static void Require(RenderGraph graph,ComputeShader shader,in VirtualGeometrySlotLifetimeBuffers buffers,uint epoch){
            if(graph==null||shader==null||!buffers.IsValid||epoch==0||buffers.Capacity*16L>128L*1024*1024||buffers.Capacity>64*65535){throw new ArgumentException("Invalid slot lifetime view");}
        }
        internal static void Initialize(RenderGraph graph,ComputeShader shader,in VirtualGeometrySlotLifetimeBuffers buffers,uint epoch){Require(graph,shader,in buffers,epoch);Record(graph,shader,in buffers,epoch,0,0,0,0,default,default,0,false);}
        internal static void BeginFrame(RenderGraph graph,ComputeShader shader,in VirtualGeometrySlotLifetimeBuffers buffers,uint epoch,uint frame){Require(graph,shader,in buffers,epoch);if(frame==0){throw new ArgumentOutOfRangeException(nameof(frame));}Record(graph,shader,in buffers,epoch,frame,0,0,1,default,default,0,false);}
        /// <summary>GPU count/epoch headerが示す参照を記録する。CPUへ全cutを戻さない。</summary>
        internal static void Mark(RenderGraph graph,ComputeShader shader,in VirtualGeometrySlotLifetimeBuffers buffers,uint epoch,uint frame,PlanetGpuRecordBuffer references,PlanetGpuRecordBuffer referenceState){
            Require(graph,shader,in buffers,epoch);VirtualGeometrySlotLifetimeBuffers.Check(references,8,1);VirtualGeometrySlotLifetimeBuffers.Check(referenceState,4,2);if(frame==0||references.Count>64*65535){throw new ArgumentOutOfRangeException(nameof(frame));}
            Record(graph,shader,in buffers,epoch,frame,0,0,2,references,referenceState,references.Count,false);
        }
        /// <summary>全cameraのdraw後に記録し、返答readbackの完了までCPUのslotを解放しない。取消は同じserialを使う。</summary>
        internal static BufferHandle Query(RenderGraph graph,ComputeShader shader,in VirtualGeometrySlotLifetimeBuffers buffers,uint epoch,uint frame,uint serial,uint retainFrames,PlanetGpuRecordBuffer offers,int count,bool cancel){
            Require(graph,shader,in buffers,epoch);VirtualGeometrySlotLifetimeBuffers.Check(offers,16,Math.Max(1,count));
            if(frame==0||serial==0||count<0||count>buffers.Capacity||count>4096){throw new ArgumentOutOfRangeException(nameof(count));}
            return Record(graph,shader,in buffers,epoch,frame,serial,retainFrames,3,offers,default,count,cancel);
        }
        private static BufferHandle Record(RenderGraph graph,ComputeShader shader,in VirtualGeometrySlotLifetimeBuffers buffers,uint epoch,uint frame,uint serial,uint retain,int mode,PlanetGpuRecordBuffer input,PlanetGpuRecordBuffer referenceState,int count,bool cancel){
            BufferHandle replies=mode==3?graph.CreateBuffer(new BufferDesc(4+count*4,4){name="VG slot retirement replies"}):default;
            using(var builder=graph.AddComputePass<Data>("VG GPU Slot Lifetime",out var d)){
                d.Shader=shader;d.Buffers=buffers;d.Epoch=epoch;d.Frame=frame;d.Serial=serial;d.Retain=retain;d.Mode=mode;d.Input=input;d.ReferenceState=referenceState;d.Count=count;d.Cancel=cancel;d.Replies=replies;
                d.Kernel=shader.FindKernel(mode==0?"Initialize":mode==1?"BeginFrame":mode==2?"Mark":cancel?"Cancel":"Reserve");
                builder.UseBuffer(buffers.Use,mode==0?AccessFlags.Write:AccessFlags.ReadWrite);builder.UseBuffer(buffers.Safety,mode==0?AccessFlags.Write:AccessFlags.ReadWrite);
                if(mode>=2){builder.UseBuffer(buffers.Identity,AccessFlags.Read);builder.UseBuffer(input,AccessFlags.Read);}
                if(mode==2){builder.UseBuffer(referenceState,AccessFlags.Read);}
                if(mode==3){d.Reset=shader.FindKernel("ResetQuery");d.Validate=shader.FindKernel("ValidateQuery");builder.UseBuffer(buffers.Ready,AccessFlags.ReadWrite);builder.UseBuffer(replies,AccessFlags.Write);}
                builder.SetRenderFunc((Data data,ComputeGraphContext context)=>{
                    var cmd=context.cmd;var s=data.Shader;var b=data.Buffers;
                    cmd.SetComputeIntParam(s,"_LifetimeCapacity",b.Capacity);cmd.SetComputeIntParam(s,"_LifetimeEpoch",unchecked((int)data.Epoch));cmd.SetComputeIntParam(s,"_LifetimeFrame",unchecked((int)data.Frame));cmd.SetComputeIntParam(s,"_LifetimeSerial",unchecked((int)data.Serial));cmd.SetComputeIntParam(s,"_LifetimeRetainFrames",unchecked((int)data.Retain));
                    cmd.SetComputeIntParam(s,"_LifetimeCount",data.Count);cmd.SetComputeIntParam(s,"_LifetimeReferenceCapacity",data.Mode==2?data.Input.Count:0);cmd.SetComputeIntParam(s,"_LifetimeCancel",data.Cancel?1:0);
                    if(data.Mode==3){
                        cmd.SetComputeBufferParam(s,data.Reset,"_LifetimeReplies",(GraphicsBuffer)data.Replies);cmd.DispatchCompute(s,data.Reset,1,1,1);
                        cmd.SetComputeBufferParam(s,data.Validate,"_LifetimeOffers",(GraphicsBuffer)data.Input);cmd.SetComputeBufferParam(s,data.Validate,"_LifetimeReplies",(GraphicsBuffer)data.Replies);cmd.DispatchCompute(s,data.Validate,Math.Max(1,(data.Count+63)/64),1,1);
                    }
                    int k=data.Kernel;
                    if(data.Mode!=1){cmd.SetComputeBufferParam(s,k,"_LifetimeUse",(GraphicsBuffer)b.Use);}
                    if(data.Mode<=2||!data.Cancel){cmd.SetComputeBufferParam(s,k,"_LifetimeSafety",(GraphicsBuffer)b.Safety);}
                    if(data.Mode>=2){cmd.SetComputeBufferParam(s,k,"_LifetimeIdentity",(GraphicsBuffer)b.Identity);}
                    if(data.Mode==2){cmd.SetComputeBufferParam(s,k,"_LifetimeReferences",(GraphicsBuffer)data.Input);cmd.SetComputeBufferParam(s,k,"_LifetimeReferenceState",(GraphicsBuffer)data.ReferenceState);}
                    if(data.Mode==3){cmd.SetComputeBufferParam(s,k,"_LifetimeOffers",(GraphicsBuffer)data.Input);cmd.SetComputeBufferParam(s,k,"_LifetimeReplies",(GraphicsBuffer)data.Replies);cmd.SetComputeBufferParam(s,k,"_LifetimeReady",(GraphicsBuffer)b.Ready);}
                    int groups=data.Mode==0?(b.Capacity+63)/64:data.Mode==1?1:Math.Max(1,(data.Count+63)/64);cmd.DispatchCompute(s,k,groups,1,1);
                });
            }
            return replies;
        }
    }
}
