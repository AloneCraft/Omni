using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>実snapshotのGPU誤差/分割/生成要求と、現在世代の公開拒否を検査する。</summary>
    public sealed class PlanetGpuSelectionRoundTests{
        private sealed class Capture{public bool Done;public PlanetGpuSelectionRound Round;public string Error;}
        private sealed class BusyMapping:IPlanetDisplayMapping{
            public int Calls;public float NearPlane=>.01f;public Plane[] ViewerPlanes=>null;
            public bool TryMap(Vector3 center,float radius,out Vector3 mapped,out float scale,out float cull,out float error){Calls++;mapped=default;scale=cull=error=0;throw new InvalidOperationException("A pending GPU round must not evaluate Display");}
        }
        private static void RequireGpu(){if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU selection/readback unavailable; native round unverified.");}}
        private static PlanetHeightTerrainSource Create(GameObject go,int n=8){
            RequireGpu();go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,128);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=n;source.Configure(PlanetZeroHeightProvider.Instance,128,14,4);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;
            source.IndexedTerrain=true;source.ExactTerrainSlots=32;source.PackedTerrain=true;
            source.GpuGenerationShader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(source.GpuGenerationShader,Is.Not.Null);go.SetActive(true);Tick(source);return source;
        }
        private static void Tick(PlanetHeightTerrainSource source){
            typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,-1);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        private static PlanetSelectionView View(PlanetCellSelector selector,bool ortho=false,bool horizon=false,IPlanetDisplayMapping display=null,Plane[] planes=null){
            LogicalVector3.TryFromFloat3(new Unity.Mathematics.float3(0,0,129),out var camera);
            return new PlanetSelectionView(in camera,selector.LogicalRadius,Matrix4x4.identity,Vector3.zero,1,planes,1000,.01f,ortho,horizon,display);
        }
        private static IEnumerator Await(Func<bool> done){double end=EditorApplication.timeSinceStartup+15;while(!done()&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(done(),Is.True,"GPU selection callback timeout");}
        private static Capture Start(PlanetHeightTerrainSource source,PlanetCellKey key,int budget=4,int requests=1,PlanetGpuSelectionControl control=PlanetGpuSelectionControl.SeamsAllow){
            var capture=new Capture();var view=View(source.Selector);
            Assert.That(source.TryRefineGpuSelection(1,new[]{key},new[]{control},in view,budget,requests,(round,error)=>{capture.Round=round;capture.Error=error;capture.Done=true;},out string reason),Is.True,reason);return capture;
        }
        private static void Good(Capture capture){Assert.That(capture.Error,Is.Null);Assert.That(capture.Round,Is.Not.Null);Assert.That(capture.Round.CanPublish,Is.True,capture.Round.RejectionReason);}
        private static void Destroy(GameObject go){AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        private static IEnumerator SourceRound(int n){
            var go=new GameObject("VG real GPU round and generation");
            try{
                var source=Create(go,n);var root=PlanetCellKey.Root(4);Assert.That(source.GpuBuiltCells,Is.Zero);
                var missing=Start(source,root);Assert.That(source.GpuResidencyReaders,Is.EqualTo(1));
                var blocked=new BusyMapping();var busyView=View(source.Selector,display:blocked);
                Assert.That(source.TryRefineGpuSelection(1,new[]{root},new[]{PlanetGpuSelectionControl.SeamsAllow},in busyView,4,1,(_,__)=>Assert.Fail("Pending round must not callback"),out string busy),Is.False);StringAssert.Contains("pending",busy);Assert.That(blocked.Calls,Is.Zero);
                yield return Await(()=>missing.Done);Good(missing);
                Assert.That(missing.Round.Frontier.Candidate.Length,Is.EqualTo(1));Assert.That(missing.Round.Frontier.Candidate[0].Key.ToKey(),Is.EqualTo(root));
                Assert.That(missing.Round.Frontier.Requests.Length,Is.EqualTo(1));Assert.That(missing.Round.Frontier.Requests[0].MissingMask,Is.EqualTo(15));
                var children=new List<PlanetCellKey>();for(int i=0;i<4;i++){children.Add(root.Child(i));}
                Tick(source);Assert.That(source.GpuSubmittedCells,Is.EqualTo(4));yield return Await(()=>children.TrueForAll(key=>source.IsReady(in key)));
                Assert.That(source.GpuBuiltCells,Is.EqualTo(4));Assert.That(source.BuiltCells,Is.EqualTo(6));Assert.That(source.GpuFailedCells,Is.Zero);
                var refined=Start(source,root);yield return Await(()=>refined.Done);Good(refined);Assert.That(refined.Round.Frontier.AcceptedSplits,Is.EqualTo(1));Assert.That(refined.Round.Frontier.Candidate.Length,Is.EqualTo(4));
                for(int i=0;i<4;i++){Assert.That(refined.Round.Frontier.Candidate[i].Key.ToKey(),Is.EqualTo(root.Child(i)));}
                var limited=Start(source,root,1);yield return Await(()=>limited.Done);Good(limited);Assert.That(limited.Round.Frontier.EligibleSplits,Is.EqualTo(1));Assert.That(limited.Round.Frontier.AcceptedSplits,Is.Zero);Assert.That(limited.Round.Frontier.Candidate.Length,Is.EqualTo(1));
                var cell=root.Child(0);var point=source.Selector.Frame(in cell).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,1)});
                for(int i=0;i<4&&!source.ContactRegionsReady;i++){Tick(source);}Assert.That(source.ContactRegionsReady,Is.True);
                var locked=Start(source,cell);yield return Await(()=>locked.Done);Good(locked);Assert.That(locked.Round.Decisions[0].Hint&4u,Is.Not.Zero);Assert.That(locked.Round.Frontier.Requests,Is.Empty);Assert.That(locked.Round.Frontier.Candidate[0].Key.ToKey(),Is.EqualTo(cell));
                Assert.That(source.GpuResidencyReaders,Is.Zero);Assert.That(source.LastError,Is.Null);Assert.That(source.LastGpuGenerationFailure,Is.Null);
            }finally{Destroy(go);}
        }
        [UnityTest] public IEnumerator EightQuadGpuRoundRequestsGeneratesAndRefinesRealPackedChildren(){yield return SourceRound(8);}
        [UnityTest] public IEnumerator SixteenQuadGpuRoundRequestsGeneratesAndRefinesRealPackedChildren(){yield return SourceRound(16);}
        [UnityTest]
        public IEnumerator RebuildRejectsTheEarlierRoundAndDoesNotApplyItsRequests(){
            var go=new GameObject("VG round rebuild rejection");try{var source=Create(go);var old=Start(source,PlanetCellKey.Root(4));source.GridQuads=16;yield return Await(()=>old.Done);StringAssert.Contains("retired",old.Error);Assert.That(old.Round==null||!old.Round.CanPublish,Is.True);Tick(source);Assert.That(source.UsedSlots,Is.EqualTo(6));Assert.That(source.GpuResidencyReaders,Is.Zero);}finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator ContactRegistrationRejectsTheEarlierRoundEvenWhenTheRootStaysReady(){
            var go=new GameObject("VG round contact rejection");try{var source=Create(go);var root=PlanetCellKey.Root(4);var old=Start(source,root);var point=source.Selector.Frame(in root).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.001f,0)});Assert.That(source.IsReady(in root),Is.True);yield return Await(()=>old.Done);StringAssert.Contains("contact",old.Error);Assert.That(old.Round.CanPublish,Is.False);Tick(source);Assert.That(source.UsedSlots,Is.EqualTo(6));}finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator ThresholdChangeRejectsTheEarlierRoundBeforeApplyingRequests(){
            var go=new GameObject("VG round settings rejection");try{var source=Create(go);var old=Start(source,PlanetCellKey.Root(4));source.TargetPixels=1;yield return Await(()=>old.Done);StringAssert.Contains("settings",old.Error);Assert.That(old.Round.CanPublish,Is.False);Tick(source);Assert.That(source.UsedSlots,Is.EqualTo(6));}finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator RequestOverflowKeepsTheParentAndReportsTheMissingCapacity(){
            var go=new GameObject("VG round request overflow");try{var source=Create(go);var root=PlanetCellKey.Root(4);var result=Start(source,root,4,0);yield return Await(()=>result.Done);Good(result);Assert.That(result.Round.Frontier.Status.HasFlag(PlanetGpuFrontierStatus.RequestOverflow),Is.True);Assert.That(result.Round.Frontier.RawRequestCount,Is.EqualTo(1));Assert.That(result.Round.Frontier.Requests,Is.Empty);Assert.That(result.Round.Frontier.Candidate[0].Key.ToKey(),Is.EqualTo(root));Tick(source);Assert.That(source.UsedSlots,Is.EqualTo(6));}finally{Destroy(go);}
        }
        [UnityTest]
        public IEnumerator MissingSeamPermissionDoesNotRequestOrSplitTheParent(){
            var go=new GameObject("VG round seam permission");try{var source=Create(go);var root=PlanetCellKey.Root(4);var result=Start(source,root,4,1,PlanetGpuSelectionControl.None);yield return Await(()=>result.Done);Good(result);Assert.That(result.Round.Decisions[0].Error,Is.GreaterThan(source.TargetPixels));Assert.That(result.Round.Frontier.Requests,Is.Empty);Assert.That(result.Round.Frontier.Candidate.Length,Is.EqualTo(1));Tick(source);Assert.That(source.UsedSlots,Is.EqualTo(6));}finally{Destroy(go);}
        }
        private sealed class MappedView:IPlanetDisplayMapping{
            public float NearPlane=>.02f;
            public Plane[] ViewerPlanes{get;}=new[]{new Plane(Vector3.forward,3)};
            public bool TryMap(Vector3 center,float radius,out Vector3 mapped,out float scale,out float cullRadius,out float errorRadius){mapped=center*.25f+new Vector3(0,1,-2);scale=.125f;cullRadius=radius*.25f+1;errorRadius=radius*.125f;return true;}
        }
        private static IEnumerator Parity(PlanetErrorMetric metric,bool ortho,bool mapped,bool horizon){
            RequireGpu();var selector=new PlanetCellSelector(128,0,8,14,2){ErrorMetric=metric,TargetPixels=4,Hysteresis=.1f};var view=View(selector,ortho,horizon,mapped?new MappedView():null,new[]{new Plane(Vector3.right,20)});
            using(var mirror=new PlanetGpuResidencyMirror(32,83)){
                var nodes=new PlanetGpuFrontierNode[6];var samples=new PlanetGpuSelectionSample[6];var centers=new[]{new Vector3(0,0,5),new Vector3(100,0,.1f),new Vector3(-100,0,20),new Vector3(0,0,500),new Vector3(0,0,-20),new Vector3(0,10,30)};
                for(int i=0;i<6;i++){
                    var key=PlanetCellKey.Root(i).Child(0);var frame=selector.Frame(in key);Vector3 up=frame.ApproximateOrigin.normalized;float radius=i==0?1:0;
                    var gpuKey=PlanetGpuKey.FromKey(key);mirror.Update(i,gpuKey,1,true);nodes[i]=new PlanetGpuFrontierNode{Key=gpuKey,Slot=(uint)i,Generation=1};
                    samples[i]=new PlanetGpuSelectionSample{CenterRadius=new Vector4(centers[i].x,centers[i].y,centers[i].z,radius),UpQuad=new Vector4(up.x,up.y,up.z,selector.QuadArc(key.Level)),Control=new Unity.Mathematics.uint4((uint)(PlanetGpuSelectionControl.SeamsAllow|(i==1?PlanetGpuSelectionControl.PreviouslyRefined:0)),0,(uint)i,0)};
                    if(view.Display!=null&&view.Display.TryMap(centers[i],radius,out var position,out float scale,out float cull,out float error)){samples[i].DisplayPositionScale=new Vector4(position.x,position.y,position.z,scale);samples[i].DisplayRadii=new Vector4(cull,error,view.Display.NearPlane,0);samples[i].Control.y=1;}
                }
                var input=new PlanetGpuSelectionRoundInput(nodes,samples,new PlanetGpuSelectionView(selector,in view),24,24,6,1,14);var capture=new Capture();Assert.That(mirror.TryRefine(input,(r,e)=>{capture.Round=r;capture.Error=e;capture.Done=true;},out string reason),Is.True,reason);yield return Await(()=>capture.Done);Good(capture);
                double maximum=0;
                for(int i=0;i<6;i++){
                    var key=nodes[i].Key.ToKey();float expected=selector.ScreenError(in view,in key,centers[i],samples[i].CenterRadius.w);bool visible=!selector.IsCulled(in view,centers[i],samples[i].CenterRadius.w);var actual=capture.Round.Decisions[i];
                    maximum=Math.Max(maximum,Math.Abs(actual.Error-expected)/Math.Max(1,expected));Assert.That(actual.Error,Is.EqualTo(expected).Within(Math.Max(1e-5f,expected*2e-5f)));Assert.That(actual.Visible,Is.EqualTo(visible?1u:0u));
                    float threshold=selector.TargetPixels*(i==1?1-selector.Hysteresis:1+selector.Hysteresis);Assert.That((actual.Hint&1u)!=0,Is.EqualTo(visible&&expected>threshold));
                }
                TestContext.WriteLine("GPU round error metric="+metric+" ortho="+ortho+" mapped="+mapped+" horizon="+horizon+" maxRelativeError="+maximum);
            }
        }
        [UnityTest] public IEnumerator PerspectiveE1AndE2WithHorizonMatchTheCpuSelector(){yield return Parity(PlanetErrorMetric.QuadSize,false,false,false);yield return Parity(PlanetErrorMetric.ProjectedArea,false,false,true);}
        [UnityTest] public IEnumerator OrthographicAndDisplayInputsMatchTheCpuSelector(){yield return Parity(PlanetErrorMetric.ProjectedArea,true,false,false);yield return Parity(PlanetErrorMetric.ProjectedArea,false,true,false);yield return Parity(PlanetErrorMetric.ProjectedArea,true,true,false);}
        [UnityTest]
        public IEnumerator InvalidGeometryStaleGenerationAndInvalidBudgetCannotPublish(){
            RequireGpu();var selector=new PlanetCellSelector(128,0,8,14,2){TargetPixels=4};var view=View(selector);var key=PlanetGpuKey.FromKey(PlanetCellKey.Root(4));
            using(var mirror=new PlanetGpuResidencyMirror(16,17)){
                mirror.Update(0,key,1,true);
                for(int fault=0;fault<3;fault++){
                    var node=new PlanetGpuFrontierNode{Key=key,Slot=0,Generation=fault==1?2u:1u};var sample=new PlanetGpuSelectionSample{CenterRadius=new Vector4(0,0,10,1),UpQuad=new Vector4(0,0,1,1),Control=new Unity.Mathematics.uint4(2,0,0,0)};
                    if(fault==0){sample.CenterRadius.x=float.NaN;}
                    var input=new PlanetGpuSelectionRoundInput(new[]{node},new[]{sample},new PlanetGpuSelectionView(selector,in view),fault==2?0:4,4,1,1,14);var capture=new Capture();Assert.That(mirror.TryRefine(input,(r,e)=>{capture.Round=r;capture.Error=e;capture.Done=true;},out string reason),Is.True,reason);
                    yield return Await(()=>capture.Done);Assert.That(capture.Error,Is.Null);Assert.That(capture.Round.CanPublish,Is.False);Assert.That(capture.Round.Frontier.Status.HasFlag(fault==0?PlanetGpuFrontierStatus.InvalidGeometry:fault==1?PlanetGpuFrontierStatus.InvalidParent:PlanetGpuFrontierStatus.InvalidCapacity),Is.True);
                }
            }
        }
        [Test]
        public void CpuRoundInputRejectsOverlapAndPreservesTheWireLayout(){
            Assert.That(Marshal.SizeOf<PlanetGpuSelectionSample>(),Is.EqualTo(80));Assert.That(Marshal.SizeOf<PlanetGpuSelectionDecision>(),Is.EqualTo(16));
            var selector=new PlanetCellSelector(128,0,8,14,2);var view=View(selector);var gpuView=new PlanetGpuSelectionView(selector,in view);var root=PlanetGpuKey.FromKey(PlanetCellKey.Root(4));
            var a=new PlanetGpuFrontierNode{Key=root,Generation=1};var b=a;b.Key=root.Child(0);
            Assert.Throws<ArgumentException>(()=>new PlanetGpuSelectionRoundInput(new[]{a,a},new PlanetGpuSelectionSample[2],gpuView,8,8,2,1,14));
            Assert.Throws<ArgumentException>(()=>new PlanetGpuSelectionRoundInput(new[]{a,b},new PlanetGpuSelectionSample[2],gpuView,8,8,2,1,14));
            Assert.Throws<ArgumentException>(()=>new PlanetGpuSelectionRoundInput(new[]{a},new PlanetGpuSelectionSample[1],gpuView,4,4,2,1,14));
        }
    }
}
