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

namespace VirtualGeometry.World.Tests{
    /// <summary>GPU差分の全件検査・初期化・空更新・公開禁止を実Graphで確認する。</summary>
    public sealed class PlanetGpuGeometryPatchGraphTests{
        private sealed class Capture{internal int Done;internal string Error;internal uint[] Status,Ready,Selection;internal PlanetGpuSlotGeometry[] Geometry;}
        private sealed class ReadData{internal BufferHandle Status,Geometry,Ready,Selection;internal Capture Capture;}
        [UnityTest] public IEnumerator InitialSparseAndEmptyPatchesUpdateTheGpuTables(){for(int mode=0;mode<3;mode++){yield return Run(mode,0);}}
        [UnityTest] public IEnumerator AnyInvalidEntryPreservesBothTablesAndBlocksPublication(){for(int fault=1;fault<=7;fault++){yield return Run(1,fault);}}
        private static PlanetGpuSlotGeometry Value(uint generation)=>new PlanetGpuSlotGeometry{Bounds=new Vector4(generation,2,3,4),Metrics=new Vector4(0,1,0,0),Identity=new uint4(generation,17,0,0)};
        private static IEnumerator Run(int mode,int fault){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native GPU geometry patch unavailable");}
            var shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainGeometryPatch");Assert.That(shader,Is.Not.Null);
            const int capacity=65;var buffers=new List<GraphicsBuffer>();var graph=new RenderGraph("VG GPU geometry patch integration");var command=new CommandBuffer{name="VG GPU geometry transaction"};var capture=new Capture();
            GraphicsBuffer Buffer<T>(T[] data,int stride) where T:struct{var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,stride);b.SetData(data);buffers.Add(b);return b;}
            try{
                var old=new PlanetGpuSlotGeometry[capacity];var oldReady=new uint[capacity+1];for(int i=0;i<capacity;i++){old[i]=Value(9);oldReady[i]=9;}oldReady[capacity]=0x7195abcdu;
                int count=mode==0?capacity:mode==1?2:0;var entries=new PlanetGpuGeometryPatchEntry[Math.Max(1,count)];
                if(mode==0){for(int i=0;i<count;i++){entries[i].Slot=(uint)i;}entries[64].Geometry=Value(12);entries[64].Ready=12;}
                else if(mode==1){entries[0]=new PlanetGpuGeometryPatchEntry{Slot=1,Ready=11,Geometry=Value(11)};entries[1]=new PlanetGpuGeometryPatchEntry{Slot=64,Ready=12,Geometry=Value(12)};}
                switch(fault){case 1:entries[1].Geometry.Identity.y=18;break;case 2:entries[1].Slot=1;break;case 3:entries[1].Geometry.Bounds.x=float.NaN;break;case 4:entries[1].Geometry.Identity.z=65;entries[1].Geometry.Identity.w=12;break;case 6:entries[1].Ready=13;break;case 7:entries[1].Slot=65;break;}
                var selectionWords=new uint[20];selectionWords[5]=1;selectionWords[6]=1;selectionWords[7]=1;selectionWords[12]=fault==5?18u:17u;
                var patches=Buffer(PlanetGpuGeometryGraph.EncodePatch(entries),4);var geometry=Buffer(old,64);var ready=Buffer(oldReady,4);var selection=Buffer(selectionWords,4);
                try{
                    graph.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});
                    var g=PlanetGpuRecordBuffer.Import(graph,geometry);var r=PlanetGpuRecordBuffer.Import(graph,ready);var s=PlanetGpuRecordBuffer.Import(graph,selection);
                    var status=PlanetGpuGeometryGraph.Record(graph,shader,PlanetGpuRecordBuffer.Import(graph,patches),count,g,r,s,17,mode==0);
                    using(var builder=graph.AddUnsafePass<ReadData>("VG geometry transaction feedback",out var d)){
                        d.Status=status;d.Geometry=g;d.Ready=r;d.Selection=s;d.Capture=capture;builder.UseBuffer(status,AccessFlags.Read);builder.UseBuffer(g,AccessFlags.Read);builder.UseBuffer(r,AccessFlags.Read);builder.UseBuffer(s,AccessFlags.Read);builder.AllowPassCulling(false);
                        builder.SetRenderFunc((ReadData data,UnsafeGraphContext context)=>{
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)data.Status,q=>{if(q.hasError){data.Capture.Error="status";}else{data.Capture.Status=q.GetData<uint>().ToArray();}data.Capture.Done++;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)data.Geometry,q=>{if(q.hasError){data.Capture.Error="geometry";}else{data.Capture.Geometry=q.GetData<PlanetGpuSlotGeometry>().ToArray();}data.Capture.Done++;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)data.Ready,q=>{if(q.hasError){data.Capture.Error="ready";}else{data.Capture.Ready=q.GetData<uint>().ToArray();}data.Capture.Done++;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)data.Selection,q=>{if(q.hasError){data.Capture.Error="selection";}else{data.Capture.Selection=q.GetData<uint>().ToArray();}data.Capture.Done++;});
                        });
                    }
                    graph.EndRecordingAndExecute();
                }catch(Exception e){graph.ResetGraphAndLogException(e);throw;}
                Graphics.ExecuteCommandBuffer(command);double deadline=EditorApplication.timeSinceStartup+15;while(capture.Done<4&&EditorApplication.timeSinceStartup<deadline){yield return null;}
                Assert.That(capture.Done,Is.EqualTo(4),"geometry patch GPU readback timeout");Assert.That(capture.Error,Is.Null);Assert.That(capture.Ready[capacity],Is.EqualTo(0x7195abcdu));
                Assert.That(capture.Status[2],Is.EqualTo(17));Assert.That(capture.Status[3],Is.EqualTo(count));
                if(fault!=0){Assert.That(capture.Status[0],Is.Not.Zero);Assert.That(capture.Status[1],Is.Zero);Assert.That(capture.Selection[0]&32u,Is.Not.Zero);Assert.That(capture.Selection[6],Is.Zero);Assert.That(capture.Selection[7],Is.Zero);}
                else{Assert.That(capture.Status[0],Is.Zero);Assert.That(capture.Status[1],Is.EqualTo(count));Assert.That(capture.Selection[6],Is.EqualTo(1));}
                for(int i=0;i<capacity;i++){
                    var expected=old[i];uint expectedReady=oldReady[i];
                    if(fault==0&&mode==0){expected=i==64?Value(12):default;expectedReady=i==64?12u:0u;}
                    if(fault==0&&mode==1&&(i==1||i==64)){expected=Value(i==1?11u:12u);expectedReady=expected.Identity.x;}
                    Assert.That(capture.Geometry[i].Identity,Is.EqualTo(expected.Identity),"slot "+i);Assert.That(capture.Geometry[i].Bounds,Is.EqualTo(expected.Bounds),"bounds "+i);Assert.That(capture.Geometry[i].Metrics,Is.EqualTo(expected.Metrics),"metrics "+i);Assert.That(capture.Geometry[i].ParentOffset,Is.EqualTo(expected.ParentOffset),"offset "+i);Assert.That(capture.Ready[i],Is.EqualTo(expectedReady),"ready "+i);
                }
                graph.EndFrame();
            }finally{AsyncGPUReadback.WaitAllRequests();try{graph.Cleanup();}finally{command.Release();foreach(var b in buffers){b.Dispose();}}}
        }
    }
}
