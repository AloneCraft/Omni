using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>全cutをCPUへ戻さず、GPU使用・予約・取消とmetadata転送の整合を検査する。</summary>
    public sealed class VirtualGeometrySlotLifetimeTests{
        private sealed class ReadData{internal readonly List<BufferHandle> Handles=new List<BufferHandle>();internal Capture Capture;}
        private sealed class EarlyData{internal BufferHandle Ready;internal Capture Capture;}
        private sealed class Capture{internal bool EarlyDone;internal uint[] EarlyReady;internal int Done;internal string Error;internal uint[][] Words;}
        [UnityTest] public IEnumerator MultipleViewsKeepTheirSlotsAndColdSlotsBecomeUnavailable(){yield return Run(0,0);}
        [UnityTest] public IEnumerator MetadataCannotUndoReservationAndOldCancellationCannotTouchNewGeneration(){yield return Run(1,0);}
        [UnityTest] public IEnumerator RetentionExpiresAfterTheProtectedFrameWindow(){yield return Run(3,0);}
        [UnityTest] public IEnumerator InvalidMarksAndMalformedQueriesNeverAuthorizeRetirement(){for(int fault=0;fault<5;fault++){yield return Run(2,fault);}}
        private static IEnumerator Run(int mode,int fault){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native GPU lifetime unavailable");}
            const int capacity=65;const uint epoch=11;var buffers=new List<GraphicsBuffer>();var graph=new RenderGraph("VG GPU slot lifetime");var command=new CommandBuffer{name="VG GPU lifetime transaction"};var capture=new Capture();var replies=new List<BufferHandle>();
            GraphicsBuffer Buffer<T>(T[] data,int stride) where T:struct{var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,stride);b.SetData(data);buffers.Add(b);return b;}
            try{
                var identities=new uint2[capacity];var readiness=new uint[capacity+1];var geometries=new PlanetGpuSlotGeometry[capacity];
                for(int i=0;i<capacity;i++){identities[i]=new uint2(7,epoch);readiness[i]=7;geometries[i]=new PlanetGpuSlotGeometry{Bounds=new Vector4(0,0,0,1),Metrics=new Vector4(0,1,0,0),Identity=new uint4(7,epoch,0,0)};}readiness[capacity]=0x85ab19cdu;
                var identityBuffer=Buffer(identities,8);var readyBuffer=Buffer(readiness,4);var useBuffer=Buffer(new uint4[capacity],16);var safetyBuffer=Buffer(new uint[4],4);var geometryBuffer=Buffer(geometries,64);
                var shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySlotLifetime");Assert.That(shader,Is.Not.Null);
                try{
                    graph.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});
                    PlanetGpuRecordBuffer Import(GraphicsBuffer b)=>PlanetGpuRecordBuffer.Import(graph,b);
                    var life=new VirtualGeometrySlotLifetimeBuffers(Import(identityBuffer),Import(readyBuffer),Import(useBuffer),Import(safetyBuffer));VirtualGeometrySlotLifetimeGraph.Initialize(graph,shader,in life,epoch);VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,shader,in life,epoch,100);
                    void Mark(uint2[] refs,uint count,uint headerEpoch=epoch,uint frame=100){var rb=Buffer(refs,8);var header=Buffer(new[]{count,headerEpoch},4);VirtualGeometrySlotLifetimeGraph.Mark(graph,shader,in life,epoch,frame,Import(rb),Import(header));}
                    BufferHandle Query(uint4[] offers,uint serial,bool cancel=false,uint frame=100,uint retain=1){var b=Buffer(offers,16);var output=VirtualGeometrySlotLifetimeGraph.Query(graph,shader,in life,epoch,frame,serial,retain,Import(b),offers.Length,cancel);replies.Add(output);return output;}
                    if(mode==0){
                        Mark(new[]{new uint2(1,7),new uint2(64,7)},2);Mark(new[]{new uint2(2,7),new uint2(64,7)},2);
                        var all=new uint4[capacity];for(int i=0;i<capacity;i++){all[i]=new uint4((uint)i,7,0,0);}Query(all,41);Query(all,41);
                    }else if(mode==1){
                        Query(new[]{new uint4(0,7,0,0)},41);
                        var patchShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainGeometryPatch");Assert.That(patchShader,Is.Not.Null);
                        var stateWords=new uint[20];stateWords[12]=epoch;stateWords[6]=1;var state=Import(Buffer(stateWords,4));var geometry=Import(geometryBuffer);
                        void Patch(uint generation){var value=geometries[0];value.Identity.x=generation;var packet=new[]{new PlanetGpuGeometryPatchEntry{Slot=0,Ready=generation,Geometry=value}};var data=Import(Buffer(PlanetGpuGeometryGraph.EncodePatch(packet),4));PlanetGpuGeometryGraph.Record(graph,patchShader,data,1,geometry,life.Ready,state,epoch,false,life);}
                        Patch(7);
                        using(var early=graph.AddUnsafePass<EarlyData>("VG reserved ready snapshot",out var e)){
                            e.Ready=life.Ready;e.Capture=capture;early.UseBuffer(life.Ready,AccessFlags.Read);early.AllowPassCulling(false);
                            early.SetRenderFunc((EarlyData d,UnsafeGraphContext ctx)=>ctx.cmd.RequestAsyncReadback((GraphicsBuffer)d.Ready,q=>{if(q.hasError){d.Capture.Error="reserved ready snapshot";}else{d.Capture.EarlyReady=q.GetData<uint>().ToArray();}d.Capture.EarlyDone=true;}));
                        }
                        Query(new[]{new uint4(0,7,7,0)},42,true);
                        Query(new[]{new uint4(0,7,0,0)},41,true);Query(new[]{new uint4(0,7,0,0)},43);
                        Patch(8);Query(new[]{new uint4(0,7,7,0)},41,true);
                    }else if(mode==3){
                        Mark(new[]{new uint2(0,7)},1);VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,shader,in life,epoch,101);Query(new[]{new uint4(0,7,0,0)},41,false,101);
                        VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,shader,in life,epoch,102);Query(new[]{new uint4(0,7,0,0)},42,false,102);
                    }else{
                        if(fault==1){Mark(new[]{new uint2(0,8)},1);}if(fault==2){Mark(new[]{new uint2(0,7)},2);}if(fault==3){VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,shader,in life,epoch,101);Mark(new[]{new uint2(0,7)},1,epoch,101);}if(fault==4){Mark(new[]{new uint2(0,7)},1,12);}
                        Query(fault==0?new[]{new uint4(0,7,0,0),new uint4(0,7,0,0)}:new[]{new uint4(0,7,0,0)},41);
                    }
                    using(var builder=graph.AddUnsafePass<ReadData>("VG slot lifetime feedback",out var data)){
                        data.Handles.Clear();data.Handles.Add(life.Ready);data.Handles.Add(life.Use);data.Handles.Add(life.Safety);data.Handles.Add(life.Identity);data.Handles.AddRange(replies);data.Capture=capture;capture.Words=new uint[data.Handles.Count][];
                        foreach(var handle in data.Handles){builder.UseBuffer(handle,AccessFlags.Read);}builder.AllowPassCulling(false);
                        builder.SetRenderFunc((ReadData d,UnsafeGraphContext context)=>{for(int i=0;i<d.Handles.Count;i++){int index=i;context.cmd.RequestAsyncReadback((GraphicsBuffer)d.Handles[i],q=>{if(q.hasError){d.Capture.Error="GPU lifetime feedback "+index;}else{d.Capture.Words[index]=q.GetData<uint>().ToArray();}d.Capture.Done++;});}});
                    }
                    graph.EndRecordingAndExecute();
                }catch(Exception e){graph.ResetGraphAndLogException(e);throw;}
                Graphics.ExecuteCommandBuffer(command);double end=EditorApplication.timeSinceStartup+15;while((capture.Done<capture.Words.Length||(mode==1&&!capture.EarlyDone))&&EditorApplication.timeSinceStartup<end){yield return null;}
                Assert.That(mode!=1||capture.EarlyDone,Is.True);Assert.That(capture.Done,Is.EqualTo(capture.Words.Length),"GPU lifetime callback timeout");Assert.That(capture.Error,Is.Null);var ready=capture.Words[0];var use=capture.Words[1];var safety=capture.Words[2];Assert.That(ready[capacity],Is.EqualTo(0x85ab19cdu));
                uint Result(int query,int index=0)=>capture.Words[4+query][7+index*4];
                if(mode==0){
                    Assert.That(safety[0],Is.Zero);Assert.That(capture.Words[4][1],Is.EqualTo(62));Assert.That(capture.Words[5][1],Is.EqualTo(62));
                    for(int i=0;i<capacity;i++){bool hot=i==1||i==2||i==64;Assert.That(Result(1,i),Is.EqualTo(Result(0,i)),"idempotent reply");Assert.That(Result(0,i),Is.EqualTo(hot?2u:1u),"slot "+i);Assert.That(ready[i],Is.EqualTo(hot?7u:0u));Assert.That(use[i*4],Is.EqualTo(hot?100u:0u));}
                }else if(mode==1){
                    Assert.That(capture.EarlyReady[0],Is.Zero,"metadata must not restore reserved ready");Assert.That(Result(0),Is.EqualTo(1));Assert.That(Result(1),Is.EqualTo(8),"wrong serial must not cancel");Assert.That(Result(2),Is.EqualTo(7));Assert.That(Result(3),Is.EqualTo(3),"cancel-to-pending keeps ready=0");Assert.That(Result(4),Is.EqualTo(4),"old generation must not touch new slot");Assert.That(ready[0],Is.EqualTo(8));Assert.That(capture.Words[3][0],Is.EqualTo(8));Assert.That(use[1],Is.Zero);Assert.That(use[2],Is.Zero);
                }else if(mode==3){Assert.That(Result(0),Is.EqualTo(2));Assert.That(Result(1),Is.EqualTo(1));Assert.That(ready[0],Is.Zero);Assert.That(use[0],Is.EqualTo(100));}
                else{Assert.That(Result(0),Is.EqualTo(6));for(int i=0;i<capacity;i++){Assert.That(ready[i],Is.EqualTo(7));Assert.That(use[i*4+1],Is.Zero);}if(fault==0){Assert.That(capture.Words[4][0],Is.Not.Zero);}else if(fault!=3){Assert.That(safety[0],Is.Not.Zero);}}
                graph.EndFrame();
            }finally{AsyncGPUReadback.WaitAllRequests();try{graph.Cleanup();}finally{command.Release();foreach(var b in buffers){b.Dispose();}}}
        }
    }
}
