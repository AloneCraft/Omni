using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>親子だけでなく既存隣接パッチも動くLOD遷移の共有辺を検証します。</summary>
    public sealed class SurfacePatchTransitionTests{
        private sealed class Ripple:IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>3;
            public double SampleHeightMeters(double x,double y,double z)=>2*Math.Sin(z*23)+Math.Cos(x*17);
        }
        private sealed class Fixture{
            internal readonly SurfaceLodTopology Topology=new(512);
            internal readonly Dictionary<SurfaceTileKey,SurfacePatchBuilder> Geometry=new();
            internal readonly SurfaceTileKey ParentKey=new(0,1,0,0);
            internal readonly SurfaceTileKey NeighbourKey=new(0,1,1,0);
            internal Fixture(bool cubeFace=false){
                if(cubeFace){this.ParentKey=new SurfaceTileKey(0,1,1,0);this.NeighbourKey=new SurfaceTileKey(2,1,1,0);}
                this.Setup();
            }
            private void Setup(){
                Assert.That(this.Topology.TrySplit(new SurfaceTileKey(0,0,0,0)),Is.True);
                if(this.NeighbourKey.Face!=0){Assert.That(this.Topology.TrySplit(new SurfaceTileKey(this.NeighbourKey.Face,0,0,0)),Is.True);}
                while(true){
                    SurfaceTileKey dependency=this.Topology.FirstSplitDependency(this.NeighbourKey);
                    Assert.That(this.Topology.TrySplit(dependency),Is.True);
                    if(dependency.Equals(this.NeighbourKey)){break;}
                }
                while(true){
                    SurfaceTileKey dependency=this.Topology.FirstSplitDependency(this.ParentKey);
                    if(dependency.Equals(this.ParentKey)){break;}
                    Assert.That(this.Topology.TrySplit(dependency),Is.True);
                }
                var leaves=new List<SurfaceTileKey>(this.Topology.Leaves);
                leaves.Sort((a,b)=>a.Level.CompareTo(b.Level));
                foreach(var key in leaves){this.Get(key);}
                foreach(var key in leaves){
                    for(int edge=0;edge<4;edge++){
                        var neighbour=this.Topology.Neighbour(key,edge,0);
                        if(neighbour.Level<key.Level){SurfacePatchSampler.StitchEdge(this.Get(key),this.Get(neighbour),edge);}
                    }
                }
            }
            internal SurfacePatchBuilder Get(SurfaceTileKey key){
                if(this.Geometry.TryGetValue(key,out var found)){return found;}
                var patch=new SurfacePatchBuilder(key,1000,4,new Ripple());
                while(patch.Step()){}
                this.Geometry.Add(key,patch);return patch;
            }
            internal SurfacePatchBuilder[] Children(){
                var result=new SurfacePatchBuilder[4];
                for(int i=0;i<4;i++){result[i]=this.Get(this.ParentKey.Child(i%2,i/2));}
                return result;
            }
        }

        private static SurfacePatchTransition.Patch Find(SurfacePatchTransition work,SurfaceTileKey key){
            foreach(var patch in work.Patches){if(patch.Geometry.Key.Equals(key)){return patch;}}
            Assert.Fail($"遷移対象に必要なパッチがありません: {key}");return null;
        }
        private static SurfaceVector Position(SurfacePatchTransition.Patch patch,int vertex,float t){
            float weight=1-t;if(patch.Reverse){weight=t;}
            Vector3 delta=Vector3.zero;if(patch.Morph!=null){delta=patch.Morph.PositionDelta[vertex];}
            Vector3 p=patch.Geometry.Vertices[vertex]+delta*weight;
            return patch.Geometry.Origin+new SurfaceVector(p.x,p.y,p.z);
        }
        private static void AssertEdge(SurfacePatchTransition work,SurfaceTileKey left,SurfaceTileKey right,bool cubeFace){
            var a=Find(work,left);var b=Find(work,right);
            for(int row=0;row<=4;row++){
                foreach(float t in new[]{0f,0.25f,0.5f,0.75f,1f}){
                    int other=row*5;if(cubeFace){other+=4;}
                    Assert.That((Position(a,row*5+4,t)-Position(b,other,t)).Length,Is.LessThan(0.001),
                        $"row={row}, t={t}");
                }
            }
        }

        [TestCase(false),TestCase(true)]
        public void Split_PreservesDisplayedTopologyWhilePreparingAndMovesNeighbourInSync(bool cubeFace){
            var f=new Fixture(cubeFace);int oldCount=f.Topology.Leaves.Count;
            var work=new SurfacePatchTransition(f.Topology,f.Get(f.ParentKey),f.Children(),f.Get,false);
            Assert.That(work.IsComplete,Is.False);
            int previous=0;
            while(work.Step()){
                Assert.That(work.CompletedMorphVertices-previous,Is.InRange(0,1));previous=work.CompletedMorphVertices;
                Assert.That(f.Topology.Leaves.Count,Is.EqualTo(oldCount));
            }
            Assert.That(work.FutureTopology,Is.Not.SameAs(f.Topology));
            Assert.That(work.FutureTopology.Leaves.Count,Is.EqualTo(oldCount+3));
            int x=0;if(cubeFace){x=1;}
            AssertEdge(work,f.ParentKey.Child(1,0),f.NeighbourKey.Child(x,0),cubeFace);
            AssertEdge(work,f.ParentKey.Child(1,1),f.NeighbourKey.Child(x,1),cubeFace);
        }

        [TestCase(false),TestCase(true)]
        public void Merge_KeepsChildrenUntilTheyMatchParentAndNeighbourEndpoint(bool cubeFace){
            var f=new Fixture(cubeFace);var children=f.Children();
            var split=new SurfacePatchTransition(f.Topology,f.Get(f.ParentKey),children,f.Get,false);
            while(split.Step()){}
            int oldCount=split.FutureTopology.Leaves.Count;
            var merge=new SurfacePatchTransition(split.FutureTopology,f.Get(f.ParentKey),children,f.Get,true);
            while(merge.Step()){}
            Assert.That(split.FutureTopology.Leaves.Count,Is.EqualTo(oldCount));
            Assert.That(merge.FutureTopology.Leaves.Count,Is.EqualTo(oldCount-3));
            Assert.That(Find(merge,children[0].Key).Reverse,Is.True);
            int x=0;if(cubeFace){x=1;}
            AssertEdge(merge,f.ParentKey.Child(1,0),f.NeighbourKey.Child(x,0),cubeFace);
            AssertEdge(merge,f.ParentKey.Child(1,1),f.NeighbourKey.Child(x,1),cubeFace);
        }

        [Test]
        public void Workspace_ReturnsAndReusesEveryFixedBufferAcrossTransitions(){
            var f=new Fixture();var children=f.Children();
            var workspace=new SurfacePatchTransitionWorkspace(children[0].Vertices.Length);
            int vector3Capacity=workspace.AvailableVector3BufferCount;
            int vector4Capacity=workspace.AvailableVector4BufferCount;

            var split=new SurfacePatchTransition(f.Topology,f.Get(f.ParentKey),children,f.Get,false,workspace);
            while(split.Step()){}
            Assert.That(workspace.AvailableVector3BufferCount,Is.EqualTo(vector3Capacity),
                "完成済みスナップショットは遷移準備中に返却します。");
            Assert.That(workspace.AvailableVector4BufferCount,Is.LessThan(vector4Capacity),
                "GPU補間が終わるまではモーフ差分を保持します。");
            split.Release();
            Assert.That(workspace.AvailableVector3BufferCount,Is.EqualTo(vector3Capacity));
            Assert.That(workspace.AvailableVector4BufferCount,Is.EqualTo(vector4Capacity));
            split.Release();

            var merge=new SurfacePatchTransition(split.FutureTopology,f.Get(f.ParentKey),children,f.Get,true,workspace);
            while(merge.Step()){}
            merge.Release();
            Assert.That(workspace.AvailableVector3BufferCount,Is.EqualTo(vector3Capacity));
            Assert.That(workspace.AvailableVector4BufferCount,Is.EqualTo(vector4Capacity));
        }

        [TestCase(512,516)]
        [TestCase(2048,2052)]
        public void WorkspaceCapacity_CoversFutureLeavesAndFourRetiringChildren(
            int maximumVisiblePatches,int expected){
            Assert.That(SurfacePatchTransitionWorkspace.RequiredPatchCapacity(maximumVisiblePatches),
                Is.EqualTo(expected));
            Assert.Throws<ArgumentOutOfRangeException>(()=>
                SurfacePatchTransitionWorkspace.RequiredPatchCapacity(5));
        }
    }
}
