using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuRecordUsageTests{
        private sealed class Capture{internal int Done;internal string Error;internal uint[] Header,Safety;internal uint4[] Use;internal uint2[] References;}
        private sealed class ReadData{internal PlanetGpuRecordUsage Usage;internal PlanetGpuRecordBuffer Safety,Use;internal Capture Capture;}
        [UnityTest] public IEnumerator ActiveRecordsProtectPrimaryAndMorphParentAcrossPartialGroups(){yield return Run(0);yield return Run(1);}
        [UnityTest] public IEnumerator EmptyCutHasAValidEmptyHeaderAndNoUsedSlots(){yield return Run(2);}
        [UnityTest] public IEnumerator InvalidViewCountSlotAndParentPreventRetirement(){for(int i=3;i<=6;i++){yield return Run(i);}}

        private static IEnumerator Run(int fault){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU record usage unavailable");}
            var shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainUsage");
            var lifetime=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySlotLifetime");
            Assert.That(shader,Is.Not.Null);Assert.That(lifetime,Is.Not.Null);
            const uint epoch=11,view=17,anchors=29,frame=4,generation=7,parentGeneration=13;const int capacity=65;
            var buffers=new List<GraphicsBuffer>();var graph=new RenderGraph("VG record usage integration");var command=new CommandBuffer();var capture=new Capture();
            GraphicsBuffer Buffer<T>(T[] data,int stride) where T:struct{var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,stride);b.SetData(data);buffers.Add(b);return b;}
            try{
                var slots=new uint[capacity];if(fault==5){slots[capacity-1]=2;}
                var active=new uint[]{fault==2?0u:fault==4?66u:65u,epoch,fault==3?view+1:view,30,anchors,1};
                var geometry=new[]{
                    new PlanetGpuSlotGeometry{Identity=new uint4(generation,epoch,fault==1?0u:2u,fault==1?0u:parentGeneration)},
                    new PlanetGpuSlotGeometry{Identity=new uint4(fault==6?parentGeneration+1:parentGeneration,epoch,0,0)}};
                var slotBuffer=Buffer(slots,4);var activeBuffer=Buffer(active,4);var geometryBuffer=Buffer(geometry,64);
                var identity=Buffer(new[]{new uint2(generation,epoch),new uint2(parentGeneration,epoch)},8);
                var ready=Buffer(new[]{generation,parentGeneration},4);var use=Buffer(new uint4[2],16);var safety=Buffer(new uint[4],4);
                try{
                    graph.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=default,generateDebugData=false});
                    var packet=PlanetGpuRecordUsageGraph.Record(graph,shader,PlanetGpuRecordBuffer.Import(graph,slotBuffer),PlanetGpuRecordBuffer.Import(graph,activeBuffer),PlanetGpuRecordBuffer.Import(graph,geometryBuffer),epoch,view,anchors);
                    var tables=new VirtualGeometrySlotLifetimeBuffers(PlanetGpuRecordBuffer.Import(graph,identity),PlanetGpuRecordBuffer.Import(graph,ready),PlanetGpuRecordBuffer.Import(graph,use),PlanetGpuRecordBuffer.Import(graph,safety));
                    VirtualGeometrySlotLifetimeGraph.Initialize(graph,lifetime,in tables,epoch);VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,lifetime,in tables,epoch,frame);
                    VirtualGeometrySlotLifetimeGraph.Mark(graph,lifetime,in tables,epoch,frame,packet.References,packet.State);
                    using(var builder=graph.AddUnsafePass<ReadData>("VG usage verification",out var data)){
                        data.Usage=packet;data.Use=tables.Use;data.Safety=tables.Safety;data.Capture=capture;
                        builder.UseBuffer(packet.References,AccessFlags.Read);builder.UseBuffer(packet.State,AccessFlags.Read);builder.UseBuffer(tables.Use,AccessFlags.Read);builder.UseBuffer(tables.Safety,AccessFlags.Read);builder.AllowPassCulling(false);
                        builder.SetRenderFunc((ReadData d,UnsafeGraphContext context)=>{
                            // captureをPassDataから切り離し、次frameのpool再利用で返答先を変えない。
                            var c=d.Capture;
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)d.Usage.State,r=>{if(r.hasError){c.Error="header";}else{c.Header=r.GetData<uint>().ToArray();}c.Done++;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)d.Usage.References,r=>{if(r.hasError){c.Error="references";}else{c.References=r.GetData<uint2>().ToArray();}c.Done++;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)d.Use,r=>{if(r.hasError){c.Error="use";}else{c.Use=r.GetData<uint4>().ToArray();}c.Done++;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)d.Safety,r=>{if(r.hasError){c.Error="safety";}else{c.Safety=r.GetData<uint>().ToArray();}c.Done++;});
                        });
                    }
                    graph.EndRecordingAndExecute();
                }catch(Exception error){graph.ResetGraphAndLogException(error);throw;}
                Graphics.ExecuteCommandBuffer(command);double deadline=Time.realtimeSinceStartupAsDouble+15;
                while(capture.Done!=4&&Time.realtimeSinceStartupAsDouble<deadline){yield return null;}
                Assert.That(capture.Done,Is.EqualTo(4),"usage GPU readback timeout, fault="+fault);Assert.That(capture.Error,Is.Null);
                if(fault<=2){
                    Assert.That(capture.Header,Is.EqualTo(new uint[]{fault==2?0u:130u,epoch}));Assert.That(capture.Safety[0],Is.Zero);
                    Assert.That(capture.Use[0].x,Is.EqualTo(fault==2?0u:frame));Assert.That(capture.Use[1].x,Is.EqualTo(fault==0?frame:0u));
                    if(fault!=2){Assert.That(capture.References[128],Is.EqualTo(new uint2(0,generation)));Assert.That(capture.References[129],Is.EqualTo(fault==0?new uint2(1,parentGeneration):new uint2(0,generation)));}
                    else{Assert.That(capture.References[0],Is.EqualTo(new uint2(uint.MaxValue,0)));}
                }else{Assert.That(capture.Safety[0],Is.Not.Zero,"invalid draw input must prohibit retirement, fault="+fault);}
                graph.EndFrame();
            }finally{graph.Cleanup();command.Release();foreach(var b in buffers){b.Dispose();}}
        }
    }
}
