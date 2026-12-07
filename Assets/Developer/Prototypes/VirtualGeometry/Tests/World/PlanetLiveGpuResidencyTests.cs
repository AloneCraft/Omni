using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>実Layerの割当/ready/接地昇格をGPU表へ差分転送し、snapshotの寿命と再利用を検査する。</summary>
    public sealed class PlanetLiveGpuResidencyTests{
        private sealed class Capture{public bool Done;public PlanetGpuResidentProbeResult[] Data;public string Error;}
        private static PlanetHeightTerrainSource Create(GameObject go,int n=8,int capacity=128,bool packed=true,bool gpu=false){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU resident snapshot unavailable; native Layer integration unverified.");}
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,capacity);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=n;source.Configure(PlanetZeroHeightProvider.Instance,128,14,4);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;
            if(packed){source.IndexedTerrain=true;source.ExactTerrainSlots=32;source.PackedTerrain=true;}
            if(gpu){source.GpuGenerationShader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(source.GpuGenerationShader,Is.Not.Null);}
            go.SetActive(true);return source;
        }
        private static void Flush(PlanetHeightTerrainSource source)=>typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
        private static void Tick(PlanetHeightTerrainSource source){
            typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);Flush(source);
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,-1);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        private static Capture Start(PlanetHeightTerrainSource source,int consumer,params PlanetCellKey[] queries){
            var capture=new Capture();Assert.That(source.TryProbeGpuResidency(consumer,queries,(data,error)=>{capture.Data=data;capture.Error=error;capture.Done=true;},out string reason),Is.True,reason);return capture;
        }
        private static IEnumerator Await(Func<bool> done){double end=EditorApplication.timeSinceStartup+15;while(!done()&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(done(),Is.True,"GPU residency callback timeout");}
        private static void Good(Capture capture){Assert.That(capture.Error,Is.Null);Assert.That(capture.Data,Is.Not.Null);}
        private static void Destroy(GameObject go){AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        private static IEnumerator PendingReadyAndContact(int n){
            var go=new GameObject("VG resident pending/ready/contact");
            try{
                var source=Create(go,n);var root=PlanetCellKey.Root(4);var child=root.Child(0);
                var first=Start(source,1,root,child);Assert.That(source.GpuResidencyReaders,Is.EqualTo(1));Assert.That(source.LastGpuResidencyTablePatchEntries,Is.EqualTo(256));
                yield return Await(()=>first.Done);Good(first);Assert.That(first.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Pending));Assert.That(first.Data[1].Residency,Is.EqualTo(PlanetGpuResidency.Absent));
                Tick(source);var roots=Start(source,1,root);Assert.That(source.LastGpuResidencyTablePatchEntries,Is.Zero);Assert.That(source.LastGpuResidencyReadyPatchEntries,Is.EqualTo(6));
                yield return Await(()=>roots.Done);Good(roots);Assert.That(roots.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));
                source.Request(in child,1);Flush(source);var pending=Start(source,1,child);Assert.That(source.LastGpuResidencyTablePatchEntries,Is.EqualTo(1));
                yield return Await(()=>pending.Done);Good(pending);Assert.That(pending.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Pending));
                Tick(source);var ready=Start(source,1,child);Assert.That(source.LastGpuResidencyTablePatchEntries,Is.Zero);Assert.That(source.LastGpuResidencyReadyPatchEntries,Is.EqualTo(1));
                yield return Await(()=>ready.Done);Good(ready);Assert.That(ready.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));uint version=ready.Data[0].Generation;
                var point=source.Selector.Frame(in child).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,child.Level)});Assert.That(source.ContactRegionsReady,Is.False);
                var promoting=Start(source,1,child);yield return Await(()=>promoting.Done);Good(promoting);Assert.That(promoting.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Pending));
                for(int i=0;i<4&&!source.ContactRegionsReady;i++){Tick(source);}Assert.That(source.ContactRegionsReady,Is.True);
                var promoted=Start(source,1,child);yield return Await(()=>promoted.Done);Good(promoted);Assert.That(promoted.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));Assert.That(promoted.Data[0].Generation,Is.EqualTo(version));
                var unchanged=Start(source,1,root,child);Assert.That(source.LastGpuResidencyTablePatchEntries,Is.Zero);Assert.That(source.LastGpuResidencyReadyPatchEntries,Is.Zero);
                yield return Await(()=>unchanged.Done);Good(unchanged);Assert.That(source.GpuResidencyReaders,Is.Zero);Assert.That(source.LastError,Is.Null);
            }finally{Destroy(go);}
        }
        [UnityTest] public IEnumerator EightQuadLiveMirrorTracksPendingReadyAndExactContact(){yield return PendingReadyAndContact(8);}
        [UnityTest] public IEnumerator SixteenQuadLiveMirrorTracksPendingReadyAndExactContact(){yield return PendingReadyAndContact(16);}
        [UnityTest]
        public IEnumerator EachConsumerRetainsChangesMadeWhileItsOlderSnapshotIsInFlight(){
            var go=new GameObject("VG resident two consumers");
            try{
                var source=Create(go);Tick(source);var root=PlanetCellKey.Root(4);var child=root.Child(0);
                var a=Start(source,1,child);var b=Start(source,2,child);Assert.That(source.GpuResidencyReaders,Is.EqualTo(2));
                source.Request(in child,1);Tick(source);
                Assert.That(source.TryProbeGpuResidency(1,new[]{child},(_,__)=>Assert.Fail("A busy snapshot must not callback"),out string busy),Is.False);StringAssert.Contains("pending",busy);
                yield return Await(()=>a.Done&&b.Done);Good(a);Good(b);Assert.That(a.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Absent));Assert.That(b.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Absent));
                var nextA=Start(source,1,child);Assert.That(source.LastGpuResidencyTablePatchEntries,Is.EqualTo(1));var nextB=Start(source,2,child);Assert.That(source.LastGpuResidencyTablePatchEntries,Is.EqualTo(1));yield return Await(()=>nextA.Done&&nextB.Done);Good(nextA);Good(nextB);
                Assert.That(nextA.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));Assert.That(nextB.Data[0].Generation,Is.EqualTo(nextA.Data[0].Generation));
                source.ReleaseGpuResidencyConsumer(1);Assert.That(source.GpuResidencyConsumerCount,Is.EqualTo(1));source.ReleaseGpuResidencyConsumer(2);Assert.That(source.GpuResidencyStorageBytes,Is.Zero);
            }finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator ReaderProtectionDefersFullPoolRequestsAndReusesOnlyAfterCompletion(){
            var go=new GameObject("VG resident full pool protection");
            try{
                var source=Create(go,8,7,false);Tick(source);var root=PlanetCellKey.Root(4);var first=root.Child(0);var second=root.Child(1);
                source.Request(in first,1);Tick(source);Assert.That(source.IsReady(in first),Is.True);Assert.That(source.UsedSlots,Is.EqualTo(7));
                var read=Start(source,1,first);
                var touched=(int[])typeof(PlanetLayerSource).GetField("touchedFrame",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);Array.Fill(touched,-10);
                source.Request(in second,2);Flush(source);Assert.That(source.StarvedRequests,Is.Zero);Assert.That(source.Evictions,Is.Zero);Assert.That(source.GpuResidencyReaders,Is.EqualTo(1));
                yield return Await(()=>read.Done);Good(read);Assert.That(source.GpuResidencyReaders,Is.Zero);
                Flush(source);Assert.That(source.Evictions,Is.EqualTo(1));Assert.That(source.IsReady(in first),Is.False);
                var pending=Start(source,1,first,second);yield return Await(()=>pending.Done);Good(pending);
                Assert.That(pending.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Absent));Assert.That(pending.Data[1].Residency,Is.EqualTo(PlanetGpuResidency.Pending));
                Assert.That(pending.Data[1].Slot,Is.EqualTo(read.Data[0].Slot));Assert.That(pending.Data[1].Generation,Is.GreaterThan(read.Data[0].Generation));
                Tick(source);var ready=Start(source,1,second);yield return Await(()=>ready.Done);Good(ready);Assert.That(ready.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));
            }finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator RebuildCancelsTheOldConsumerWithoutPublishingIntoTheNewPool(){
            var go=new GameObject("VG resident rebuild");
            try{
                var source=Create(go);Tick(source);var root=PlanetCellKey.Root(4);var old=Start(source,1,root);source.GridQuads=16;
                Assert.That(source.GpuResidencyReaders,Is.Zero);Assert.That(source.GpuResidencyConsumerCount,Is.Zero);
                // 新poolの未生成snapshotはyield前に取る。待機中のEditor描画で生成が進んでも、このsnapshotの世代と状態は変わらない。
                var pending=Start(source,1,root);
                yield return Await(()=>old.Done&&pending.Done);StringAssert.Contains("retired",old.Error);
                Good(pending);Assert.That(pending.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Pending));
                Tick(source);var ready=Start(source,1,root);yield return Await(()=>ready.Done);Good(ready);Assert.That(ready.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));Assert.That(ready.Data[0].Status.z,Is.Not.EqualTo(old.Data[0].Status.z));
            }finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator AThrowingConsumerStillReleasesReaderProtection(){
            var go=new GameObject("VG resident callback cleanup");
            try{
                var source=Create(go);Tick(source);var root=PlanetCellKey.Root(4);bool called=false;LogAssert.Expect(LogType.Exception,new Regex("Expected resident consumer failure"));
                Assert.That(source.TryProbeGpuResidency(1,new[]{root},(_,__)=>{called=true;throw new InvalidOperationException("Expected resident consumer failure");},out string error),Is.True,error);
                yield return Await(()=>called);Assert.That(source.GpuResidencyReaders,Is.Zero);var next=Start(source,1,root);yield return Await(()=>next.Done);Good(next);
            }finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator ReentrantProbeAndConsumerReleaseDoNotDisposeTheNewReadbackBuffers(){
            var go=new GameObject("VG resident reentrant cleanup");
            try{
                var source=Create(go);Tick(source);var root=PlanetCellKey.Root(4);Capture inner=null;bool outer=false;string outerError=null;
                Assert.That(source.TryProbeGpuResidency(1,new[]{root},(_,error)=>{outerError=error;outer=true;inner=Start(source,1,root);source.ReleaseGpuResidencyConsumer(1);},out string reason),Is.True,reason);
                yield return Await(()=>outer&&inner!=null&&inner.Done);Assert.That(outerError,Is.Null);StringAssert.Contains("retired",inner.Error);Assert.That(source.GpuResidencyReaders,Is.Zero);
                var next=Start(source,1,root);yield return Await(()=>next.Done);Good(next);
            }finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator PackedGpuGenerationUpdatesTheLiveReadyGenerationOnlyAfterCompletion(){
            var go=new GameObject("VG resident real GPU generation");
            try{
                var source=Create(go,8,128,true,true);Tick(source);var key=new PlanetCellKey(4,10,new PlanetCellCoordinate(341,0),new PlanetCellCoordinate(512,0));source.Request(in key,1);Tick(source);
                Assert.That(source.GpuSubmittedCells,Is.EqualTo(1));var pending=Start(source,1,key);yield return Await(()=>pending.Done);Good(pending);Assert.That(pending.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Pending));
                yield return Await(()=>source.IsReady(in key));var ready=Start(source,1,key);yield return Await(()=>ready.Done);Good(ready);Assert.That(ready.Data[0].Residency,Is.EqualTo(PlanetGpuResidency.Ready));Assert.That(source.GpuBuiltCells,Is.EqualTo(1));Assert.That(source.GpuFailedCells,Is.Zero);
            }finally{Destroy(go);}
        }
    }
}
