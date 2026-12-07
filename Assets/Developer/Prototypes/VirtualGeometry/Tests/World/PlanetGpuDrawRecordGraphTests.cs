using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools;

namespace VirtualGeometry.World.Tests{
    /// <summary>本番のGraph record APIを実行し、GPU count・接地原点・同じviewの粗いfallbackを検査する。</summary>
    public sealed class PlanetGpuDrawRecordGraphTests{
        private sealed class Capture{
            internal bool StateDone,RecordsDone,DiagnosticDone,UsageDone;internal string Error;
            internal uint[] State,Diagnostic,Usage;internal PlanetClusterRecord[] Records;
        }
        private sealed class ReadData{internal PlanetGpuRecordOutputHandles Output;internal BufferHandle Diagnostic;internal PlanetGpuRecordUsage Usage;internal Capture Capture;}
        [UnityTest] public IEnumerator GpuCountPublishesABitExactContactOrigin(){yield return Run(0);}
        [UnityTest] public IEnumerator SameViewCoarseRecordsSurviveUnreadyAndOversizedFineCandidates(){yield return Run(1);yield return Run(2);}
        private static IEnumerator Run(int fault){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Record graph GPU unavailable");}
            var shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainRecords");Assert.That(shader,Is.Not.Null);
            var usageShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainUsage");Assert.That(usageShader,Is.Not.Null);
            var buffers=new List<GraphicsBuffer>();var capture=new Capture();var graph=new RenderGraph("VG record integration");var command=new CommandBuffer{name="VG record graph test"};
            GraphicsBuffer Buffer<T>(T[] data,int stride) where T:struct{var buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,stride);buffer.SetData(data);buffers.Add(buffer);return buffer;}
            var key=PlanetGpuKey.FromKey(PlanetCellKey.Root(4));const uint epoch=11,view=17,revision=29,generation=13;
            uint[] State(uint cut){var state=new uint[20];state[5]=1;state[6]=1;state[12]=epoch;state[13]=view;state[14]=cut;state[15]=revision;return state;}
            try{
                var cut=Buffer(new[]{new PlanetGpuFrontierNode{Key=key,Slot=0,Generation=generation}},48);
                var anchors=Buffer(new[]{new PlanetGpuDrawAnchor{Sphere=new PlanetGpuAnchor{Key=key,TangentRadiusAngle=new Vector4(0,0,128,Mathf.PI*.5f)},Direction=new Vector4(0,0,1,0)}},96);
                var geometry=Buffer(new[]{new PlanetGpuSlotGeometry{Bounds=new Vector4(0,0,0,1),Metrics=new Vector4(0,1,0,3),Identity=new uint4(generation,epoch,0,0)}},64);
                var ready=Buffer(new[]{generation},4);var badReady=Buffer(new[]{0u},4);var morph=Buffer(new[]{Vector4.zero},16);
                var exactPosition=new Vector4(.25f,-.5f,.75f,0);var exact=Buffer(new[]{new PlanetGpuExactOrigin{FromDraw=exactPosition,Identity=new uint4(generation,epoch,view,revision)}},32);
                var coarseState=Buffer(State(30),4);var fineWords=State(31);if(fault==2){fineWords[5]=2;}var fineState=Buffer(fineWords,4);
                try{
                graph.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=default,generateDebugData=false});{
                    var input=new PlanetGpuRecordInputHandles{Cut=PlanetGpuRecordBuffer.Import(graph,cut),Anchors=PlanetGpuRecordBuffer.Import(graph,anchors),Geometry=PlanetGpuRecordBuffer.Import(graph,geometry),Ready=PlanetGpuRecordBuffer.Import(graph,ready),Morph=PlanetGpuRecordBuffer.Import(graph,morph),Exact=PlanetGpuRecordBuffer.Import(graph,exact),SelectionState=PlanetGpuRecordBuffer.Import(graph,coarseState)};
                    var output=PlanetGpuRecordGraph.Create(graph,2,shader);
                    var coarseView=new PlanetGpuDrawRecordView(2,1,1,1,8,74,0,epoch,view,30,revision);
                    PlanetGpuRecordGraph.Record(graph,shader,in input,in output,in coarseView);
                    if(fault!=0){
                        input.SelectionState=PlanetGpuRecordBuffer.Import(graph,fineState);if(fault==1){input.Ready=PlanetGpuRecordBuffer.Import(graph,badReady);}
                        var fineView=new PlanetGpuDrawRecordView(2,1,1,1,8,74,0,epoch,view,31,revision);PlanetGpuRecordGraph.Record(graph,shader,in input,in output,in fineView);
                    }
                    var usage=PlanetGpuRecordUsageGraph.Record(graph,usageShader,PlanetGpuRecordBuffer.Created(graph,output.Slots),PlanetGpuRecordBuffer.Created(graph,output.State),input.Geometry,epoch,view,revision);
                    using(var builder=graph.AddUnsafePass<ReadData>("VG record readback",out var data)){
                        data.Output=output;data.Diagnostic=input.SelectionState;data.Capture=capture;
                        data.Usage=usage;
                        builder.UseBuffer(usage.State,AccessFlags.Read);builder.UseBuffer(output.State,AccessFlags.Read);builder.UseBuffer(output.Records,AccessFlags.Read);builder.UseBuffer(data.Diagnostic,AccessFlags.Read);builder.AllowPassCulling(false);
                        builder.SetRenderFunc((ReadData item,UnsafeGraphContext context)=>{
                            var captured=item.Capture;context.cmd.RequestAsyncReadback((GraphicsBuffer)item.Usage.State,request=>{if(request.hasError){captured.Error="usage header readback";}else{captured.Usage=request.GetData<uint>().ToArray();}captured.UsageDone=true;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.Output.State,request=>{if(request.hasError){item.Capture.Error="active state readback";}else{item.Capture.State=request.GetData<uint>().ToArray();}item.Capture.StateDone=true;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.Output.Records,request=>{if(request.hasError){item.Capture.Error="record readback";}else{item.Capture.Records=request.GetData<PlanetClusterRecord>().ToArray();}item.Capture.RecordsDone=true;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.Diagnostic,request=>{if(request.hasError){item.Capture.Error="diagnostic readback";}else{item.Capture.Diagnostic=request.GetData<uint>().ToArray();}item.Capture.DiagnosticDone=true;});
                        });
                    }
                }
                graph.EndRecordingAndExecute();
                }catch(Exception error){graph.ResetGraphAndLogException(error);throw;}
                Graphics.ExecuteCommandBuffer(command);
                double deadline=Time.realtimeSinceStartupAsDouble+15;
                while((!capture.StateDone||!capture.RecordsDone||!capture.DiagnosticDone||!capture.UsageDone)&&Time.realtimeSinceStartupAsDouble<deadline){yield return null;}
                Assert.That(capture.StateDone&&capture.RecordsDone&&capture.DiagnosticDone&&capture.UsageDone,Is.True,"GPU Graph readback timeout");Assert.That(capture.Error,Is.Null);
                Assert.That(capture.Usage,Is.EqualTo(new uint[]{2,epoch}));
                Assert.That(capture.State,Is.EqualTo(new uint[]{1,epoch,view,30,revision,1}));
                var actual=capture.Records[0].OriginPadding;
                for(int i=0;i<4;i++){Assert.That(BitConverter.SingleToInt32Bits(actual[i]),Is.EqualTo(BitConverter.SingleToInt32Bits(exactPosition[i])),"contact coordinate "+i);}
                Assert.That(capture.Records[1].OriginPadding,Is.EqualTo(Vector4.zero),"transient tail initialized");
                Assert.That(capture.Diagnostic[18],Is.EqualTo(fault==0?1u:0u));
                if(fault!=0){Assert.That(capture.Diagnostic[16]& (fault==1?4u:2u),Is.Not.Zero);}
                graph.EndFrame();
            }finally{
                graph.Cleanup();command.Release();foreach(var buffer in buffers){buffer.Dispose();}
            }
        }
    }
}
