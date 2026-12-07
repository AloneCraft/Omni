using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>実Layerの生成/接地/再構築から作るgeometry packetとGPU recordを検証する。</summary>
    public sealed class PlanetGpuGeometrySourceTests{
        private static PlanetHeightTerrainSource Create(GameObject go,bool gpu=false){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native geometry source GPU unavailable");}
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,128);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=8;source.Configure(PlanetZeroHeightProvider.Instance,128,14,4);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;
            source.IndexedTerrain=true;source.ExactTerrainSlots=32;source.PackedTerrain=true;
            if(gpu){source.GpuGenerationShader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(source.GpuGenerationShader,Is.Not.Null);}
            go.SetActive(true);return source;
        }
        private static void Flush(PlanetHeightTerrainSource source)=>typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
        private static void Tick(PlanetHeightTerrainSource source){
            typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);Flush(source);
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,-1);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        private static PlanetGpuGeometryPatch Read(PlanetHeightTerrainSource source,int consumer=1){Assert.That(source.TryGetGpuGeometryPatch(consumer,out var patch,out string error),Is.True,error);return patch;}
        [Test] public void ActualPendingReadyParentAndContactChangesUseOnlyChangedSlots(){
            var go=new GameObject("VG geometry source metadata");try{
                var source=Create(go);var initial=Read(source);Assert.That(initial.Entries.Length,Is.EqualTo(128));int assigned=0;
                foreach(var e in initial.Entries){if(e.Geometry.Identity.x!=0){assigned++;Assert.That(e.Ready,Is.Zero);Assert.That(e.Geometry.Metrics.w,Is.EqualTo(3));}}
                Assert.That(assigned,Is.EqualTo(6));source.AcknowledgeGpuGeometryPatch(1,initial);Tick(source);
                var roots=Read(source);Assert.That(roots.Entries.Length,Is.EqualTo(6));foreach(var e in roots.Entries){Assert.That(e.Ready,Is.EqualTo(e.Geometry.Identity.x));}source.AcknowledgeGpuGeometryPatch(1,roots);
                var root=PlanetCellKey.Root(4);var rootFrame=source.Selector.Frame(in root);var drawOrigin=rootFrame.Origin;
                Assert.That(source.TryGetGpuExactOrigin(in root,in drawOrigin,17,29,out int rootSlot,out _,out string reason),Is.True,reason);
                var child=root.Child(0);source.Request(in child,1);Flush(source);var pending=Read(source);Assert.That(pending.Entries.Length,Is.EqualTo(1));var entry=pending.Entries[0];
                Assert.That(entry.Ready,Is.Zero);Assert.That(entry.Geometry.Identity.z,Is.EqualTo((uint)rootSlot+1));var childFrame=source.Selector.Frame(in child);
                LogicalVector3.TrySubtract(rootFrame.Origin,childFrame.Origin,out var delta);delta.TryToFloat3(out float3 expected);
                Assert.That(entry.Geometry.ParentOffset,Is.EqualTo(new Vector4(expected.x,expected.y,expected.z,0)));source.AcknowledgeGpuGeometryPatch(1,pending);Tick(source);
                var ready=Read(source);Assert.That(ready.Entries.Length,Is.EqualTo(1));Assert.That(ready.Entries[0].Ready,Is.EqualTo(entry.Geometry.Identity.x));source.AcknowledgeGpuGeometryPatch(1,ready);
                var point=childFrame.Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,child.Level)});
                var promoting=Read(source);Assert.That(promoting.Entries.Length,Is.EqualTo(1));Assert.That(promoting.Entries[0].Geometry.Metrics.w,Is.EqualTo(3));Assert.That(promoting.Entries[0].Ready,Is.Zero,"quantized geometry is not exact contact-ready");
                source.AcknowledgeGpuGeometryPatch(1,promoting);Tick(source);Assert.That(source.ContactRegionsReady,Is.True);
                // 接地は外側1周も先読みする。元の子だけでなく、このTickで新たに生成した固定slotも差分へ含まれる。
                var contact=Read(source);Assert.That(contact.Entries.Length,Is.EqualTo(source.PinnedCells));bool original=false;
                foreach(var fixedEntry in contact.Entries){Assert.That(fixedEntry.Geometry.Metrics.w,Is.EqualTo(3));Assert.That(fixedEntry.Ready,Is.EqualTo(fixedEntry.Geometry.Identity.x));if(fixedEntry.Slot==entry.Slot){original=true;Assert.That(fixedEntry.Ready,Is.EqualTo(entry.Geometry.Identity.x));}}
                Assert.That(original,Is.True);source.AcknowledgeGpuGeometryPatch(1,contact);Assert.That(Read(source).Entries,Is.Empty);
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test] public void IndependentConsumersAndRebuildRejectOldPoolAcknowledgements(){
            var go=new GameObject("VG geometry independent consumers");try{
                var source=Create(go);var a=Read(source,1);var b=Read(source,2);Assert.That(source.AcknowledgeGpuGeometryPatch(2,a),Is.False);
                source.AcknowledgeGpuGeometryPatch(1,a);Tick(source);var updated=Read(source,1);Assert.That(updated.Entries.Length,Is.EqualTo(6));
                source.AcknowledgeGpuGeometryPatch(2,b);Assert.That(Read(source,2).Entries.Length,Is.EqualTo(6));source.GridQuads=16;
                Assert.That(source.AcknowledgeGpuGeometryPatch(1,updated),Is.False);var rebuilt=Read(source,1);Assert.That(rebuilt.Epoch,Is.Not.EqualTo(a.Epoch));Assert.That(rebuilt.Entries.Length,Is.EqualTo(128));
                source.ReleaseGpuGeometryConsumer(1);Assert.That(source.AcknowledgeGpuGeometryPatch(1,rebuilt),Is.False);
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test] public void LateParentAllocationUpdatesTheExistingChildWithoutResendingUnchangedGeometry(){
            var go=new GameObject("VG geometry late parent");try{
                var source=Create(go);Tick(source);source.AcknowledgeGpuGeometryPatch(1,Read(source));
                var parent=PlanetCellKey.Root(4).Child(0);var child=parent.Child(1);source.Request(in child,1);Tick(source);
                var initial=Read(source);Assert.That(initial.Entries.Length,Is.EqualTo(1));var first=initial.Entries[0];Assert.That(first.Geometry.Identity.z,Is.Zero);Assert.That(first.Ready,Is.Not.Zero);source.AcknowledgeGpuGeometryPatch(1,initial);
                source.Request(in parent,1);Flush(source);var allocated=Read(source);Assert.That(allocated.Entries.Length,Is.EqualTo(2));
                PlanetGpuGeometryPatchEntry updated=default,parentEntry=default;
                foreach(var entry in allocated.Entries){if(entry.Slot==first.Slot){updated=entry;}else{parentEntry=entry;}}
                Assert.That(updated.Ready,Is.EqualTo(first.Ready));Assert.That(updated.Geometry.Identity.z,Is.EqualTo(parentEntry.Slot+1));Assert.That(updated.Geometry.Identity.w,Is.EqualTo(parentEntry.Geometry.Identity.x));Assert.That(parentEntry.Ready,Is.Zero);
                source.AcknowledgeGpuGeometryPatch(1,allocated);Tick(source);var complete=Read(source);
                Assert.That(complete.Entries.Length,Is.EqualTo(1));Assert.That(complete.Entries[0].Slot,Is.EqualTo(parentEntry.Slot));Assert.That(complete.Entries[0].Ready,Is.EqualTo(parentEntry.Geometry.Identity.x));
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        private sealed class Capture{internal bool StateDone,RecordDone,PatchDone,LifetimeDone;internal uint[] State,PatchStatus,Lifetime;internal PlanetClusterRecord[] Records;internal string Error;}
        private sealed class ReadData{internal PlanetGpuRecordOutputHandles Output;internal BufferHandle PatchStatus,LifetimeSafety;internal Capture Capture;}
        [UnityTest] public IEnumerator GpuGeneratedCellThenCpuContactFeedsTheRealRecordGraph(){
            var go=new GameObject("VG geometry source to GPU record");var buffers=new List<GraphicsBuffer>();RenderGraph graph=null;CommandBuffer command=null;
            GraphicsBuffer Buffer<T>(T[] values,int stride) where T:struct{var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,values.Length,stride);b.SetData(values);buffers.Add(b);return b;}
            try{
                var source=Create(go,true);Tick(source);var root=PlanetCellKey.Root(4);var key=root;for(int i=0;i<10;i++){key=key.Child(i%4);}source.Request(in key,1);Tick(source);
                var before=Read(source);int pending=0;foreach(var item in before.Entries){if(item.Geometry.Identity.x!=0&&item.Ready==0){pending++;}}Assert.That(pending,Is.EqualTo(1));
                double deadline=EditorApplication.timeSinceStartup+15;while(!source.IsReady(in key)&&EditorApplication.timeSinceStartup<deadline){yield return null;}
                Assert.That(source.IsReady(in key),Is.True,"real GPU height completion");Assert.That(source.GpuBuiltCells,Is.EqualTo(1));var frame=source.Selector.Frame(in key);var point=frame.Origin;
                source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,key.Level)});Tick(source);Assert.That(source.ContactRegionsReady,Is.True);
                var patch=Read(source,2);var values=new PlanetGpuSlotGeometry[128];var ready=new uint[128];
                var anchorFrame=source.Selector.Frame(in root);var drawOrigin=anchorFrame.Origin;
                Assert.That(source.TryGetGpuExactOrigin(in key,in drawOrigin,17,29,out int slot,out var exactOrigin,out string error),Is.True,error);
                LogicalVector3.TrySubtract(frame.Origin,drawOrigin,out var difference);difference.TryToFloat3(out var expected);Assert.That(exactOrigin.FromDraw,Is.EqualTo(new Vector4(expected.x,expected.y,expected.z,0)));
                Assert.That(PlanetGpuAnchor.TryCreate(in anchorFrame,128,in drawOrigin,out var sphere),Is.True);
                var identity=Buffer(new uint2[128],8);var usage=Buffer(new uint4[128],16);var safety=Buffer(new uint[4],4);
                var anchors=Buffer(new[]{new PlanetGpuDrawAnchor{Sphere=sphere,Direction=new Vector4(0,0,1,0)}},96);var geometry=Buffer(values,64);var readyBuffer=Buffer(ready,4);var exactValues=new PlanetGpuExactOrigin[128];exactValues[slot]=exactOrigin;
                var deltaPacket=Buffer(PlanetGpuGeometryGraph.EncodePatch(patch.Entries),4);var exact=Buffer(exactValues,32);var morph=Buffer(new[]{Vector4.zero},16);var cut=Buffer(new[]{new PlanetGpuFrontierNode{Key=PlanetGpuKey.FromKey(key),Slot=(uint)slot,Generation=exactOrigin.Identity.x}},48);
                var words=new uint[20];words[5]=1;words[6]=1;words[12]=patch.Epoch;words[13]=17;words[14]=31;words[15]=29;var state=Buffer(words,4);
                var shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainRecords");Assert.That(shader,Is.Not.Null);var capture=new Capture();graph=new RenderGraph("VG source geometry integration");command=new CommandBuffer{name="VG actual source to GPU record"};
                try{
                    graph.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});
                    var input=new PlanetGpuRecordInputHandles{Cut=PlanetGpuRecordBuffer.Import(graph,cut),Anchors=PlanetGpuRecordBuffer.Import(graph,anchors),Geometry=PlanetGpuRecordBuffer.Import(graph,geometry),Ready=PlanetGpuRecordBuffer.Import(graph,readyBuffer),Morph=PlanetGpuRecordBuffer.Import(graph,morph),Exact=PlanetGpuRecordBuffer.Import(graph,exact),SelectionState=PlanetGpuRecordBuffer.Import(graph,state)};
                    var patchShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainGeometryPatch");Assert.That(patchShader,Is.Not.Null);
                    var lifetimeShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySlotLifetime");Assert.That(lifetimeShader,Is.Not.Null);
                    var life=new VirtualGeometrySlotLifetimeBuffers(PlanetGpuRecordBuffer.Import(graph,identity),input.Ready,PlanetGpuRecordBuffer.Import(graph,usage),PlanetGpuRecordBuffer.Import(graph,safety));
                    VirtualGeometrySlotLifetimeGraph.Initialize(graph,lifetimeShader,in life,patch.Epoch);VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,lifetimeShader,in life,patch.Epoch,100);
                    var patchStatus=PlanetGpuGeometryGraph.Record(graph,patchShader,PlanetGpuRecordBuffer.Import(graph,deltaPacket),patch.Entries.Length,input.Geometry,input.Ready,input.SelectionState,patch.Epoch,true,life);
                    var output=PlanetGpuRecordGraph.Create(graph,2,shader);var view=new PlanetGpuDrawRecordView(2,128,1,128,8,74,0,patch.Epoch,17,31,29);PlanetGpuRecordGraph.Record(graph,shader,in input,in output,in view);
                    var references=Buffer(new[]{new uint2((uint)slot,exactOrigin.Identity.x)},8);VirtualGeometrySlotLifetimeGraph.Mark(graph,lifetimeShader,in life,patch.Epoch,100,PlanetGpuRecordBuffer.Import(graph,references),PlanetGpuRecordBuffer.Created(graph,output.State));
                    using(var builder=graph.AddUnsafePass<ReadData>("VG source record feedback",out var data)){
                        data.Output=output;data.Capture=capture;data.PatchStatus=patchStatus;data.LifetimeSafety=life.Safety;builder.UseBuffer(life.Safety,AccessFlags.Read);builder.UseBuffer(patchStatus,AccessFlags.Read);builder.UseBuffer(output.State,AccessFlags.Read);builder.UseBuffer(output.Records,AccessFlags.Read);builder.AllowPassCulling(false);
                        builder.SetRenderFunc((ReadData item,UnsafeGraphContext context)=>{
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.LifetimeSafety,r=>{if(r.hasError){item.Capture.Error="lifetime status";}else{item.Capture.Lifetime=r.GetData<uint>().ToArray();}item.Capture.LifetimeDone=true;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.PatchStatus,r=>{if(r.hasError){item.Capture.Error="patch status";}else{item.Capture.PatchStatus=r.GetData<uint>().ToArray();}item.Capture.PatchDone=true;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.Output.State,r=>{if(r.hasError){item.Capture.Error="state readback";}else{item.Capture.State=r.GetData<uint>().ToArray();}item.Capture.StateDone=true;});
                            context.cmd.RequestAsyncReadback((GraphicsBuffer)item.Output.Records,r=>{if(r.hasError){item.Capture.Error="record readback";}else{item.Capture.Records=r.GetData<PlanetClusterRecord>().ToArray();}item.Capture.RecordDone=true;});
                        });
                    }
                    graph.EndRecordingAndExecute();
                }catch(Exception e){graph.ResetGraphAndLogException(e);throw;}
                Graphics.ExecuteCommandBuffer(command);deadline=EditorApplication.timeSinceStartup+15;
                while((!capture.StateDone||!capture.RecordDone||!capture.PatchDone||!capture.LifetimeDone)&&EditorApplication.timeSinceStartup<deadline){yield return null;}
                Assert.That(capture.StateDone&&capture.RecordDone&&capture.PatchDone&&capture.LifetimeDone,Is.True,"source record readback timeout");Assert.That(capture.Error,Is.Null);Assert.That(capture.Lifetime,Is.EqualTo(new uint[]{0,100,patch.Epoch,0x56474c46u}));Assert.That(capture.PatchStatus,Is.EqualTo(new uint[]{0,128,patch.Epoch,128}));Assert.That(source.AcknowledgeGpuGeometryPatch(2,patch),Is.True);Assert.That(Read(source,2).Entries,Is.Empty);Assert.That(capture.State,Is.EqualTo(new uint[]{1,patch.Epoch,17,31,29,1}));
                for(int i=0;i<4;i++){Assert.That(BitConverter.SingleToInt32Bits(capture.Records[0].OriginPadding[i]),Is.EqualTo(BitConverter.SingleToInt32Bits(exactOrigin.FromDraw[i])));}
                graph.EndFrame();
            }finally{AsyncGPUReadback.WaitAllRequests();try{graph?.Cleanup();}finally{command?.Release();foreach(var b in buffers){b.Dispose();}UnityEngine.Object.DestroyImmediate(go);}}
        }
    }
}
