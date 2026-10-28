using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>Moon2供給側の全境界pattern、面を跨ぐ異LOD、Logical正本の精度をGPU画像と独立して検証する。</summary>
    public sealed class ConnectedPlanetMeshTests{
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>true;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=Matrix4x4.identity;return false;}
        }
        private static PlanetMeshGeometrySource Source()=>new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,null,null,new Placement(),1737400,30,key=>1);
        [Test]
        public void ReusingARegularTopologyDoesNotDuplicateTheSameLeafAndRootIndexLists(){
            using(var source=Source()){
                var page=source.TopologyFor(15);Assert.That(source.TopologyFor(15),Is.SameAs(page));
                var root=page.Nodes[page.RootNodeIndices[0]];int referenced=0;
                for(uint output=0;output<root.ClusterCount;output++){
                    var coarse=page.Clusters[root.FirstCluster+output];var fine=page.Clusters[output];
                    Assert.That(coarse.FirstIndex,Is.EqualTo(fine.FirstIndex));Assert.That(coarse.IndexCount,Is.EqualTo(fine.IndexCount));referenced+=(int)coarse.IndexCount;
                }
                Assert.That(page.Indices.Length,Is.EqualTo(referenced));
            }
        }
        [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)][TestCase(5)][TestCase(6)][TestCase(7)]
        [TestCase(8)][TestCase(9)][TestCase(10)][TestCase(11)][TestCase(12)][TestCase(13)][TestCase(14)][TestCase(15)]
        public void EveryBoundaryPatternHasOneCoverageAndItsExpectedOpenEdgeChain(int pattern){
            using(var source=Source()){
                var page=source.TopologyFor(pattern);VirtualGeometryPageCodec.ValidateHierarchy(page);
                var root=page.Nodes[page.RootNodeIndices[0]];var edges=new Dictionary<(uint,uint),int>();int triangles=0,duplicates=0;
                for(uint output=0;output<root.ClusterCount;output++){
                    var cluster=page.Clusters[root.FirstCluster+output];triangles+=(int)cluster.IndexCount/3;
                    for(uint index=cluster.FirstIndex;index<cluster.FirstIndex+cluster.IndexCount;index+=3){for(uint e=0;e<3;e++){
                        var pair=(page.Indices[index+e],page.Indices[index+(e+1)%3]);if(edges.ContainsKey(pair)){duplicates++;}else{edges.Add(pair,1);}
                    }}
                }
                int split=0;for(int edge=0;edge<4;edge++){if((pattern&(1<<edge))!=0){split++;}}
                Assert.That(duplicates,Is.Zero);Assert.That(triangles,Is.EqualTo(8192+64*split));int exterior=0;
                foreach(var edge in edges.Keys){if(!edges.ContainsKey((edge.Item2,edge.Item1))){exterior++;}}
                Assert.That(exterior,Is.EqualTo(256+64*split));
            }
        }
        private static PlanetSharedVertexKey Sample(PlanetCellKey cell,uint index){
            if(index<4225){return PlanetSharedVertexKey.Create(in cell,64,(int)index%65,(int)index/65);}
            int edge=((int)index-4225)/64,t=((int)index-4225)%64;
            int x=edge==0?0:edge==1?128:2*t+1,y=edge==2?0:edge==3?128:2*t+1;
            return PlanetSharedVertexKey.Create(in cell,128,x,y);
        }
        private static void Edges(VirtualGeometryPage page,PlanetCellKey cell,Dictionary<(PlanetSharedVertexKey,PlanetSharedVertexKey),int> result){
            var root=page.Nodes[page.RootNodeIndices[0]];
            for(uint output=0;output<root.ClusterCount;output++){
                var cluster=page.Clusters[root.FirstCluster+output];
                for(uint index=cluster.FirstIndex;index<cluster.FirstIndex+cluster.IndexCount;index+=3){for(uint e=0;e<3;e++){
                    var edge=(Sample(cell,page.Indices[index+e]),Sample(cell,page.Indices[index+(e+1)%3]));result.TryGetValue(edge,out int count);result[edge]=count+1;
                }}
            }
        }
        [Test]
        public void ACoarseFaceBoundaryAndTwoFineNeighborsReferenceEverySameBoundarySegment(){
            using(var source=Source()){
                var coarse=new PlanetCellKey(0,2,new PlanetCellCoordinate(3,0),new PlanetCellCoordinate(1,0));var neighbor=coarse.Neighbor(1);
                var chain=new HashSet<PlanetSharedVertexKey>();for(int t=0;t<=128;t++){chain.Add(PlanetSharedVertexKey.Create(in coarse,128,128,t));}
                var fine=new List<PlanetCellKey>();
                for(int child=0;child<4;child++){
                    var cell=neighbor.Child(child);int matches=0;
                    for(int t=0;t<=64;t++){foreach(var p in new[]{PlanetSharedVertexKey.Create(in cell,64,0,t),PlanetSharedVertexKey.Create(in cell,64,64,t),PlanetSharedVertexKey.Create(in cell,64,t,0),PlanetSharedVertexKey.Create(in cell,64,t,64)}){if(chain.Contains(p)){matches++;}}}
                    if(matches>4){fine.Add(cell);}
                }
                Assert.That(fine.Count,Is.EqualTo(2));var connected=new Dictionary<(PlanetSharedVertexKey,PlanetSharedVertexKey),int>();var broken=new Dictionary<(PlanetSharedVertexKey,PlanetSharedVertexKey),int>();
                Edges(source.TopologyFor(2),coarse,connected);Edges(source.TopologyFor(0),coarse,broken);
                foreach(var cell in fine){Edges(source.TopologyFor(0),cell,connected);Edges(source.TopologyFor(0),cell,broken);}
                int missing=0;
                for(int t=0;t<128;t++){
                    var a=PlanetSharedVertexKey.Create(in coarse,128,128,t);var b=PlanetSharedVertexKey.Create(in coarse,128,128,t+1);
                    Assert.That(connected[(a,b)],Is.EqualTo(1));Assert.That(connected[(b,a)],Is.EqualTo(1));
                    if(!broken.ContainsKey((a,b))||!broken.ContainsKey((b,a))){missing++;}
                }
                Assert.That(missing,Is.EqualTo(128),"The unpatched input must reproduce the T junctions.");
            }
        }
        [Test]
        public void CanonicalMoonCoordinatesAgreeAcrossFacesAndStayWithinTheLogicalPrecisionBudget(){
            using(var source=Source()){
                var shared=new Dictionary<PlanetSharedVertexKey,VirtualGeometrySharedVertex>();L.Scalar.TryFromDouble(1737400,out var radius);double maximum=0;
                for(int face=0;face<6;face++){var root=PlanetCellKey.Root(face);for(int y=0;y<=8;y++){for(int x=0;x<=8;x++){
                    var key=PlanetSharedVertexKey.Create(in root,8,x,y);Assert.That(source.TryCanonical(in key,out var vertex),Is.True);
                    if(shared.TryGetValue(key,out var prior)){Assert.That(vertex.Id,Is.EqualTo(prior.Id));Assert.That(vertex.Position,Is.EqualTo(prior.Position));}shared[key]=vertex;
                    Assert.That(key.TryDirection(out var direction),Is.True);Assert.That(L.Vector3.TryScale(in direction,in radius,out var exact),Is.True);
                    var actual=vertex.Position;L.Vector3.TrySubtract(in actual,in exact,out var error);error.X.TryToDouble(out double dx);error.Y.TryToDouble(out double dy);error.Z.TryToDouble(out double dz);maximum=Math.Max(maximum,Math.Max(Math.Abs(dx),Math.Max(Math.Abs(dy),Math.Abs(dz))));
                }}}
                Assert.That(shared.Count,Is.EqualTo(386));Assert.That(maximum,Is.LessThan(1e-7));
            }
        }
        [Test]
        public void MissingCanonicalHeightCannotPublishAZeroHeightFallback(){
            using(var source=Source()){
                source.EnsureCanonicalHeight=(x,y,z,p)=>false;var root=PlanetCellKey.Root(0);var key=PlanetSharedVertexKey.Create(in root,8,4,4);
                Assert.That(source.TryCanonical(in key,out _),Is.False);source.EnsureCanonicalHeight=(x,y,z,p)=>true;Assert.That(source.TryCanonical(in key,out _),Is.True);
            }
        }
    }
}
