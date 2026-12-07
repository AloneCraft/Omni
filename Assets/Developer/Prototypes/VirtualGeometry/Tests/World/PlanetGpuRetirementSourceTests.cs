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

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuRetirementSourceTests{
        private static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        private static PlanetHeightTerrainSource Create(GameObject go){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native retirement buffers unavailable");}
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",Private).SetValue(source,128);typeof(PlanetHeightTerrainSource).GetField("workerCount",Private).SetValue(source,0);
            source.GridQuads=8;source.Configure(PlanetZeroHeightProvider.Instance,128,14,4);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;source.IndexedTerrain=true;source.ExactTerrainSlots=64;source.PackedTerrain=true;go.SetActive(true);return source;
        }
        private static void Flush(PlanetHeightTerrainSource source)=>typeof(PlanetLayerSource).GetMethod("FlushRequests",Private).Invoke(source,null);
        private static void Tick(PlanetHeightTerrainSource source){
            Flush(source);typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",Private).SetValue(source,-1);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",Private).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        // CPU時刻境界を決定的に検査するため、使用記録だけを過去frameへ置く。
        private static void Cold(PlanetHeightTerrainSource source){var frames=(int[])typeof(PlanetLayerSource).GetField("touchedFrame",Private).GetValue(source);for(int i=0;i<frames.Length;i++){frames[i]=-1;}}
        private static PlanetLayerSource.GpuRetirementTracker Begin(PlanetHeightTerrainSource source){Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out var error),Is.True,error);return tracker;}
        private static PlanetLayerSource.GpuRetirementBatch Offer(PlanetHeightTerrainSource source,PlanetLayerSource.GpuRetirementTracker tracker,int limit=16){Assert.That(source.TryCreateGpuRetirementBatch(tracker,limit,128,out var batch,out var error),Is.True,error);return batch;}
        private static uint[] Reply(PlanetLayerSource.GpuRetirementBatch batch,uint code,bool cancel=false){
            var offers=cancel?batch.Cancellations:batch.BuildOffers();var words=new uint[4+offers.Length*4];words[1]=(code==1||code==7)?(uint)offers.Length:0;words[2]=batch.Epoch;words[3]=batch.Serial;
            for(int i=0;i<offers.Length;i++){int b=4+i*4;words[b]=offers[i].x;words[b+1]=offers[i].y;words[b+2]=batch.Serial;words[b+3]=code;}return words;
        }
        [Test] public void BoundedOffersExcludeRootsParentsAndPendingAndBlockCpuEviction(){
            var go=new GameObject("VG source bounded retirement");PlanetLayerSource.GpuRetirementTracker tracker=null;
            try{
                var source=Create(go);var parent=PlanetCellKey.Root(4).Child(0);var child=parent.Child(1);var leaf=PlanetCellKey.Root(4).Child(1);source.Request(in parent,1);source.Request(in child,1);source.Request(in leaf,1);Tick(source);
                var pending=PlanetCellKey.Root(4).Child(2);source.Request(in pending,1);Flush(source);Cold(source);tracker=Begin(source);Assert.That(source.TryBeginGpuRetirementTracking(out _,out _),Is.False);
                Assert.That((bool)typeof(PlanetLayerSource).GetMethod("TryEvict",Private).Invoke(source,null),Is.False);
                var batch=Offer(source,tracker);Assert.That(batch.Count,Is.EqualTo(2));foreach(var e in batch.Entries){Assert.That(e.Key.Equals(child)||e.Key.Equals(leaf),Is.True);}
                Assert.Throws<InvalidOperationException>(()=>tracker.CloseAfterGpuFence());Assert.That(source.CompleteGpuRetirementAfterFence(batch,Reply(batch,2),false,out int released,out _,out _),Is.True);Assert.That(released,Is.Zero);
                // 窓1個の呼出しでもcursorが進み、pool全体を毎回走査しない。
                int found=0;for(int i=0;i<128;i++){if(source.TryCreateGpuRetirementBatch(tracker,1,1,out batch,out _)){found++;Assert.That(batch.Count,Is.EqualTo(1));source.CompleteGpuRetirementAfterFence(batch,Reply(batch,2),false,out _,out _,out _);}}
                Assert.That(found,Is.EqualTo(2));
            }finally{UnityEngine.Object.DestroyImmediate(go);tracker?.CloseAfterGpuFence();}
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)] [TestCase(6)]
        public void MalformedReplyCannotPartiallyReleaseEarlierAcceptedSlots(int fault){
            var go=new GameObject("VG source invalid retirement");PlanetLayerSource.GpuRetirementTracker tracker=null;
            try{
                var source=Create(go);var a=PlanetCellKey.Root(4).Child(0);var b=PlanetCellKey.Root(4).Child(1);source.Request(in a,1);source.Request(in b,1);Tick(source);Cold(source);tracker=Begin(source);var batch=Offer(source,tracker);Assert.That(batch.Count,Is.EqualTo(2));var words=Reply(batch,1);
                if(fault==0){words[8]++;}if(fault==1){words[9]++;}if(fault==2){words[2]++;}if(fault==3){words[3]++;}if(fault==4){words[1]--;}if(fault==5){Array.Resize(ref words,words.Length-1);}
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,words,fault==6,out int released,out var cancel,out _),Is.False);Assert.That(released,Is.Zero);Assert.That(cancel.Length,Is.EqualTo(2));Assert.That(source.IsReady(in a)&&source.IsReady(in b),Is.True);
                Assert.That(source.TryCreateGpuRetirementBatch(tracker,1,128,out _,out _),Is.False);Assert.That(source.CompleteGpuRetirementCancellationAfterFence(batch,Reply(batch,7,true),out _),Is.True);
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,Reply(batch,1),false,out _,out _,out _),Is.False);
            }finally{UnityEngine.Object.DestroyImmediate(go);tracker?.CloseAfterGpuFence();}
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)]
        public void NewCpuUseContactOrChildCancelsGpuPermission(int change){
            var go=new GameObject("VG source recheck retirement");PlanetLayerSource.GpuRetirementTracker tracker=null;
            try{
                var source=Create(go);var key=PlanetCellKey.Root(4).Child(0);source.Request(in key,1);Tick(source);Cold(source);tracker=Begin(source);var batch=Offer(source,tracker);Assert.That(batch.Count,Is.EqualTo(1));
                if(change==0){source.Touch(in key);}else if(change==1){var point=source.Selector.Frame(in key).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,key.Level)});}else{var child=key.Child(0);source.Request(in child,1);Flush(source);}
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,Reply(batch,1),false,out int released,out var cancel,out _),Is.True);Assert.That(released,Is.Zero);Assert.That(cancel.Length,Is.EqualTo(1));
                var malformed=Reply(batch,7,true);malformed[1]=0;Assert.That(source.CompleteGpuRetirementCancellationAfterFence(batch,malformed,out _),Is.False);Assert.That(source.CompleteGpuRetirementCancellationAfterFence(batch,Reply(batch,7,true),out _),Is.True);
            }finally{UnityEngine.Object.DestroyImmediate(go);tracker?.CloseAfterGpuFence();}
        }
        [Test] public void OldReadbackCannotReleaseRebuiltPoolAndOldBuffersSurviveUntilClose(){
            var go=new GameObject("VG source retired pool");PlanetLayerSource.GpuRetirementTracker tracker=null;
            try{
                var source=Create(go);var key=PlanetCellKey.Root(4).Child(0);source.Request(in key,1);Tick(source);Cold(source);tracker=Begin(source);var batch=Offer(source,tracker);var old=source.PoolVertices;
                typeof(PlanetLayerSource).GetMethod("Rebuild",Private).Invoke(source,null);Tick(source);var current=source.PoolVertices;Assert.That(old.IsValid(),Is.True);int evictions=source.Evictions;
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,Reply(batch,1),false,out int released,out _,out _),Is.False);Assert.That(released,Is.Zero);Assert.That(source.Evictions,Is.EqualTo(evictions));tracker.CloseAfterGpuFence();Assert.That(old.IsValid(),Is.False);Assert.That(current.IsValid(),Is.True);
            }finally{UnityEngine.Object.DestroyImmediate(go);tracker?.CloseAfterGpuFence();}
        }
        [Test] public void TrackerReplacementKeepsSerialMonotonicAndExhaustionDoesNotWrap(){
            var go=new GameObject("VG source serial ownership");PlanetLayerSource.GpuRetirementTracker tracker=null;
            try{
                var source=Create(go);var key=PlanetCellKey.Root(4).Child(0);source.Request(in key,1);Tick(source);Cold(source);tracker=Begin(source);var first=Offer(source,tracker);source.CompleteGpuRetirementAfterFence(first,Reply(first,2),false,out _,out _,out _);tracker.CloseAfterGpuFence();
                tracker=Begin(source);var next=Offer(source,tracker);Assert.That(next.Epoch,Is.EqualTo(first.Epoch));Assert.That(next.Serial,Is.GreaterThan(first.Serial));Assert.That(source.CompleteGpuRetirementAfterFence(first,Reply(first,1),false,out _,out _,out _),Is.False);
                source.CompleteGpuRetirementAfterFence(next,Reply(next,2),false,out _,out _,out _);typeof(PlanetLayerSource).GetField("gpuRetirementSerial",Private).SetValue(source,uint.MaxValue);
                Assert.That(source.TryCreateGpuRetirementBatch(tracker,1,128,out _,out string error),Is.False);Assert.That(error,Does.Contain("exhausted"));Assert.That(source.IsReady(in key),Is.True);
            }finally{UnityEngine.Object.DestroyImmediate(go);tracker?.CloseAfterGpuFence();}
        }
        private sealed class Capture{internal bool Done;internal bool Error;internal uint[] Words;}
        private sealed class Feedback{internal BufferHandle Handle;internal Capture Capture;}
        private static void Readback(RenderGraph graph,BufferHandle handle,Capture capture){
            using(var builder=graph.AddUnsafePass<Feedback>("VG source retirement readback",out var d)){
                d.Handle=handle;d.Capture=capture;builder.UseBuffer(handle,AccessFlags.Read);builder.AllowPassCulling(false);
                builder.SetRenderFunc((Feedback data,UnsafeGraphContext context)=>context.cmd.RequestAsyncReadback((GraphicsBuffer)data.Handle,q=>{data.Capture.Error=q.hasError;if(!q.hasError){data.Capture.Words=q.GetData<uint>().ToArray();}data.Capture.Done=true;}));
            }
        }
        [UnityTest] public IEnumerator RealGpuReservationReleasesOnlyColdSlotsAndRecheckCancellationRestoresReadiness(){for(int mode=0;mode<3;mode++){yield return RunGpu(mode);}}
        private static IEnumerator RunGpu(int mode){
            var go=new GameObject("VG real source retirement transaction");PlanetLayerSource.GpuRetirementTracker tracker=null;var buffers=new List<GraphicsBuffer>();var graph=new RenderGraph("VG retirement source");var cmd=new CommandBuffer{name="VG retirement source"};
            GraphicsBuffer Buffer<T>(T[] data,int stride) where T:struct{var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,stride);b.SetData(data);buffers.Add(b);return b;}
            try{
                var source=Create(go);var key=PlanetCellKey.Root(4).Child(0);source.Request(in key,1);Tick(source);Cold(source);tracker=Begin(source);var batch=Offer(source,tracker);Assert.That(batch.Count,Is.EqualTo(1));
                Assert.That(source.TryGetGpuGeometryPatch(91,out var patch,out var error),Is.True,error);
                var identity=Buffer(new uint2[128],8);var ready=Buffer(new uint[128],4);var use=Buffer(new uint4[128],16);var safety=Buffer(new uint[4],4);var geometry=Buffer(new PlanetGpuSlotGeometry[128],64);var delta=Buffer(PlanetGpuGeometryGraph.EncodePatch(patch.Entries),4);var stateWords=new uint[20];stateWords[12]=batch.Epoch;var state=Buffer(stateWords,4);var offers=Buffer(batch.BuildOffers(),16);
                var shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySlotLifetime");var geometryShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainGeometryPatch");Assert.That(shader,Is.Not.Null);Assert.That(geometryShader,Is.Not.Null);var capture=new Capture();
                PlanetGpuRecordBuffer Import(GraphicsBuffer b)=>PlanetGpuRecordBuffer.Import(graph,b);
                VirtualGeometrySlotLifetimeBuffers Life()=>new VirtualGeometrySlotLifetimeBuffers(Import(identity),Import(ready),Import(use),Import(safety));
                void Start(){cmd.Clear();graph.BeginRecording(new RenderGraphParameters{commandBuffer=cmd,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});}
                Start();var life=Life();VirtualGeometrySlotLifetimeGraph.Initialize(graph,shader,in life,batch.Epoch);VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,shader,in life,batch.Epoch,100);
                PlanetGpuGeometryGraph.Record(graph,geometryShader,Import(delta),patch.Entries.Length,Import(geometry),life.Ready,Import(state),batch.Epoch,true,life);
                if(mode==1){var refBuffer=Buffer(new[]{new uint2(batch.BuildOffers()[0].xy)},8);var header=Buffer(new[]{1u,batch.Epoch},4);VirtualGeometrySlotLifetimeGraph.Mark(graph,shader,in life,batch.Epoch,100,Import(refBuffer),Import(header));}
                var result=VirtualGeometrySlotLifetimeGraph.Query(graph,shader,in life,batch.Epoch,100,batch.Serial,1,Import(offers),batch.Count,false);Readback(graph,result,capture);graph.EndRecordingAndExecute();
                if(mode==2){source.Touch(in key);}Graphics.ExecuteCommandBuffer(cmd);double end=EditorApplication.timeSinceStartup+15;while(!capture.Done&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(capture.Done&&!capture.Error,Is.True);graph.EndFrame();
                Assert.That(source.CompleteGpuRetirementAfterFence(batch,capture.Words,false,out int released,out var cancellations,out error),Is.True,error);Assert.That(released,Is.EqualTo(mode==0?1:0));Assert.That(source.IsReady(in key),Is.EqualTo(mode!=0));
                if(mode==2){
                    Assert.That(cancellations.Length,Is.EqualTo(1));capture=new Capture();Start();life=Life();var cancel=Buffer(cancellations,16);result=VirtualGeometrySlotLifetimeGraph.Query(graph,shader,in life,batch.Epoch,100,batch.Serial,1,Import(cancel),cancellations.Length,true);Readback(graph,result,capture);graph.EndRecordingAndExecute();Graphics.ExecuteCommandBuffer(cmd);
                    end=EditorApplication.timeSinceStartup+15;while(!capture.Done&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(capture.Done&&!capture.Error,Is.True);graph.EndFrame();Assert.That(source.CompleteGpuRetirementCancellationAfterFence(batch,capture.Words,out error),Is.True,error);var readyWords=new uint[128];ready.GetData(readyWords);Assert.That(readyWords[batch.Entries[0].Slot],Is.EqualTo((uint)batch.Entries[0].Version));
                }else{Assert.That(cancellations.Length,Is.Zero);}
                if(mode==0){source.Request(in key,1);Flush(source);Assert.That(source.TryGetGpuGeometryPatch(92,out var changed,out error),Is.True,error);bool newGeneration=false;foreach(var e in changed.Entries){if(e.Slot==(uint)batch.Entries[0].Slot){newGeneration=e.Geometry.Identity.x!=(uint)batch.Entries[0].Version;}}Assert.That(newGeneration,Is.True,"retired slot capacity must be reusable with a new generation");}
                tracker.CloseAfterGpuFence();
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);tracker?.CloseAfterGpuFence();try{graph.Cleanup();}finally{cmd.Release();foreach(var b in buffers){b.Dispose();}}}
        }
    }
}
