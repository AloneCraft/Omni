using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>不規則なmeshを供給する任意arityのfixtureで、準備/予算/世代に対する完全cutを検証する。</summary>
    public sealed class GeometrySourceContractTests{
        private sealed class Source:IVirtualGeometryGeometrySource{
            public int Epoch{get;set;}=1;
            public int CatalogCapacity=>16;
            public IReadOnlyList<int> Roots=>new[]{0};
            // 実gridを使わない三角形mesh。cutは形や四分木の知識を持たない。
            public VirtualGeometryPage Topology=>new VirtualGeometryPage(
                new[]{new VirtualGeometryPackedVertex(new Vector3(-2,0,0),Vector3.up,Vector2.zero),
                    new VirtualGeometryPackedVertex(new Vector3(3,0,1),Vector3.up,Vector2.right),
                    new VirtualGeometryPackedVertex(new Vector3(0,0,4),Vector3.up,Vector2.up)},
                new uint[]{0,1,2},
                new[]{new VirtualGeometryCluster{BoundsCenter=new Vector3(0.5f,0,2),BoundsRadius=4,FirstIndex=0,IndexCount=3,PageId=0,MaterialSlot=0,Parent=-1,ChildStart=0}},
                new[]{new VirtualGeometryHierarchyNode{BoundsCenter=new Vector3(0.5f,0,2),BoundsRadius=4,FirstCluster=0,ClusterCount=1,PageId=0,MaterialSlot=0,Level=0}},
                new uint[0],new uint[]{0},1,new Bounds(new Vector3(0.5f,0,2),new Vector3(5,1,4)));
            public VirtualGeometryGeometryGroup Describe(int id){
                L.Scalar.TryFromDouble(10,out var z);var origin=new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,in z);
                return new VirtualGeometryGeometryGroup(id,id==0?-1:0,id==0?0:1,in origin,Vector3.zero,1,id==0?1:0,id==0);
            }
            public IReadOnlyList<int> Inputs(int id)=>new[]{1,2,3,4,5};
            public bool Prepare(int id,float priority)=>true;
            public Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token)=>Task.FromResult(new VirtualGeometryPagePayload(Topology.Vertices,Topology.Indices));
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out VirtualGeometryGeometryView frame){frame=default;return false;}
            public bool TryPlace(int id,in VirtualGeometryGeometryView frame,MaterialPropertyBlock properties,out VirtualGeometryInstancePose pose){pose=default;return false;}
            public bool IsVisible(int id,in VirtualGeometryGeometryView frame)=>true;
            public void Dispose(){}
        }
        private sealed class Residency:IVirtualGeometryGeometryResidency{
            public readonly HashSet<int> Ready=new HashSet<int>{0};
            public readonly HashSet<int> Requested=new HashSet<int>();
            public bool IsReady(int id)=>Ready.Contains(id);
            public void Request(int id,float priority){Requested.Add(id);}
            public void Touch(int id,float priority){}
        }
        private static VirtualGeometryGeometryView View(){
            var eye=L.Vector3.Zero;
            var cull=new VirtualGeometryCullSpace(Vector3.zero,new Plane[6],Matrix4x4.identity,0.1f,false);
            return new VirtualGeometryGeometryView(in eye,Matrix4x4.identity,cull,1,1000,0.1f,false);
        }
        [Test]
        public void AReplacementWithFiveInputsPublishesOnlyAfterEveryInputIsReady(){
            var source=new Source();var residency=new Residency();var cut=new VirtualGeometryGeometryCut();var view=View();
            cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Selected,Is.EquivalentTo(new[]{0}));Assert.That(residency.Requested,Is.EquivalentTo(new[]{0,1,2,3,4,5}));
            for(int i=1;i<=4;i++){residency.Ready.Add(i);}cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Selected,Is.EquivalentTo(new[]{0}));
            residency.Ready.Add(5);cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Selected,Is.EquivalentTo(new[]{1,2,3,4,5}));
        }
        [Test]
        public void BudgetPressureAndANewEpochKeepTheCompleteParent(){
            var source=new Source();var residency=new Residency();for(int i=1;i<=5;i++){residency.Ready.Add(i);}
            var cut=new VirtualGeometryGeometryCut();var view=View();cut.Select(source,in view,residency,2,0.1f,3);
            Assert.That(cut.Selected,Is.EquivalentTo(new[]{0}));
            cut.Select(source,in view,residency,2,0.1f,16);Assert.That(cut.Selected.Count,Is.EqualTo(5));
            source.Epoch++;residency.Ready.Remove(2);cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Selected,Is.EquivalentTo(new[]{0}));
        }
        [Test]
        public void AllCameraReceiptsMustCompleteBeforeResourcesAreReleased(){
            var lifetime=new VirtualGeometrySourceLifetime();long a=lifetime.Begin(),b=lifetime.Begin();bool released=false;
            lifetime.Complete(b,true);lifetime.Stop(()=>released=true);Assert.That(released,Is.False);Assert.That(lifetime.Completed,Is.Zero);
            lifetime.Complete(a,true);Assert.That(released,Is.True);Assert.That(lifetime.Completed,Is.EqualTo(2));
        }
        [Test]
        public void AFailedReceiptDoesNotAuthorizeResourceReuse(){
            var lifetime=new VirtualGeometrySourceLifetime();long id=lifetime.Begin();bool released=false;
            lifetime.Complete(id,false);lifetime.Stop(()=>released=true);Assert.That(lifetime.Failed,Is.True);Assert.That(released,Is.False);
        }
        [Test]
        public void ExplicitDrainAndALateCallbackReleaseTheResourcesOnlyOnce(){
            var lifetime=new VirtualGeometrySourceLifetime();long id=lifetime.Begin();int releases=0;
            lifetime.Stop(()=>releases++);Assert.That(releases,Is.Zero);
            lifetime.Complete(id,true);lifetime.Complete(id,true);Assert.That(releases,Is.EqualTo(1));
        }
        [Test]
        public void AnIrregularTriangleUsesTheExistingMeshPageCodec(){
            var source=new Source();var expected=source.Topology;
            var decoded=VirtualGeometryPageCodec.Read(VirtualGeometryPageCodec.Write(expected));
            Assert.That(decoded.Vertices.Length,Is.EqualTo(3));Assert.That(decoded.Clusters.Length,Is.EqualTo(1));
            Assert.That(decoded.Indices,Is.EqualTo(new uint[]{0,1,2}));
            for(int i=0;i<3;i++){Assert.That(decoded.Vertices[i].Position,Is.EqualTo(expected.Vertices[i].Position));}
        }
    }
}
