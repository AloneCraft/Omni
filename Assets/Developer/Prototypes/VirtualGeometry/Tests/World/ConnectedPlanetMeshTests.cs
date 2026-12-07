using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>Moon(汎用版)供給側の全境界pattern、面を跨ぐ異LOD、Logical正本の精度をGPU画像と独立して検証する。</summary>
    public sealed class ConnectedPlanetMeshTests{
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>true;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=Matrix4x4.identity;return false;}
        }
        private sealed class PropertyCapture:IPlanetCellPropertySource{
            public PlanetCellKey Key;public float Priority;public int Calls;
            public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){Key=key;Priority=priority;Calls++;}
        }
        private sealed class SuccessfulPlacement:IPlanetPlacement{
            public bool UsesProperties=>true;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=Matrix4x4.Translate(Vector3.right);cull=Matrix4x4.Translate(Vector3.up);return true;}
        }
        private sealed class FlatHeight:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>0;
        }
        private sealed class ReadyResidency:IVirtualGeometryGeometryResidency{
            public bool IsReady(int id)=>true;
            public void Request(int id,float priority){}
            public void Touch(int id,float priority){}
        }
        private sealed class PendingGrid:IPlanetCellHeightSource{
            public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ringHeights,double[] shadingHeights,out bool hasShading){hasShading=false;return PlanetCellHeightStatus.Pending;}
        }
        [Test]
        public void PlacedCellPropertiesReceiveViewErrorWithoutChangingPlacementOrPreparingHeight(){
            var properties=new PropertyCapture();var pending=new PendingGrid();
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,pending,properties,new SuccessfulPlacement(),1737400,30,key=>2)){
                var key=PlanetCellKey.Root(0).Child(0);int id=source.IdFor(in key);var group=source.Describe(id);var origin=group.Origin;
                var eye=L.Vector3.Zero;var cull=new VirtualGeometryCullSpace(Vector3.zero,new Plane[6],Matrix4x4.identity,0.1f,false);
                var planet=new PlanetPlacementFrame(in eye,Matrix4x4.identity,Vector3.zero,1,cull);
                var low=new VirtualGeometryGeometryView(in eye,Matrix4x4.identity,cull,1,0.25f,0.1f,true,planet);
                var high=new VirtualGeometryGeometryView(in eye,Matrix4x4.identity,cull,1,4,0.1f,true,planet);
                var block=new MaterialPropertyBlock();
                Assert.That(source.TryPlace(id,in low,block,out var first),Is.True);
                Assert.That(properties.Key,Is.EqualTo(key));Assert.That(properties.Priority,Is.EqualTo(low.ScreenError(in group)).Within(0.0001f));
                Assert.That(properties.Priority,Is.EqualTo(0.5f).Within(0.0001f));
                Assert.That(source.TryPlace(id,in high,block,out var second),Is.True);
                Assert.That(properties.Calls,Is.EqualTo(2));Assert.That(properties.Key,Is.EqualTo(key));
                Assert.That(properties.Priority,Is.EqualTo(high.ScreenError(in group)).Within(0.0001f));Assert.That(properties.Priority,Is.EqualTo(8f).Within(0.0001f));
                Assert.That(first.ObjectToWorld,Is.EqualTo(Matrix4x4.Translate(Vector3.right)));Assert.That(second.ObjectToWorld,Is.EqualTo(first.ObjectToWorld));
                Assert.That(first.ObjectToCull,Is.EqualTo(Matrix4x4.Translate(Vector3.up)));Assert.That(second.ObjectToCull,Is.EqualTo(first.ObjectToCull));
                Assert.That(source.Describe(id).Origin,Is.EqualTo(origin));Assert.That(source.Prepare(id,0.5f),Is.False);
                Assert.Throws<InvalidOperationException>(()=>source.ReadAsync(id,System.Threading.CancellationToken.None));
            }
        }
        [Test]
        public void PreparedRootCutKeepsEveryBoundaryConnectionAndReusesItsPublication(){
            using(var source=new PlanetMeshGeometrySource(new FlatHeight(),null,null,new Placement(),1737400,30,key=>1)){
                var payloads=new Dictionary<int,VirtualGeometryPackedVertex[]>();
                foreach(int id in source.Roots){
                    Assert.That(source.Prepare(id,1),Is.True);
                    var read=source.ReadAsync(id,System.Threading.CancellationToken.None);
                    Assert.That(read.IsCompleted,Is.True,"Flat non-thread-safe heights should use synchronous CPU payload generation.");
                    var payload=read.GetAwaiter().GetResult();Assert.That(payload.Vertices,Is.Not.Null);Assert.That(payload.Vertices.Length,Is.GreaterThan(0));payloads.Add(id,payload.Vertices);
                }
                var residency=new ReadyResidency();var selected=new List<int>(source.Roots);
                System.Func<int,VirtualGeometryPackedVertex[]> payloadFor=id=>payloads[id];
                long allocatedBefore=GC.GetAllocatedBytesForCurrentThread();var clock=System.Diagnostics.Stopwatch.StartNew();
                bool ready=source.TryPrepareCut(selected,residency,payloadFor,null,out var cut);clock.Stop();
                long allocated=GC.GetAllocatedBytesForCurrentThread()-allocatedBefore;
                TestContext.WriteLine("ROOT_CUT_DIAGNOSTIC elapsedMs="+clock.Elapsed.TotalMilliseconds.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" allocatedBytes="+(allocated>0?allocated.ToString():"unavailable"));
                Assert.That(ready,Is.True);
                Assert.That(cut.Regions.Length,Is.EqualTo(6));
                for(int i=0;i<cut.Regions.Length;i++){
                    var region=cut.Regions[i];int id=selected[i];Assert.That(region.Group,Is.EqualTo(id));Assert.That(region.Connections.Length,Is.EqualTo(256));
                    var cell=source.KeyFor(id);var seen=new HashSet<int>();
                    foreach(var connection in region.Connections){
                        int index=connection.LocalIndex;Assert.That(seen.Add(index),Is.True);
                        int x=index%65,y=index/65;Assert.That(x==0||x==64||y==0||y==64,Is.True);
                        var key=PlanetSharedVertexKey.Create(in cell,64,x,y);Assert.That(source.TryCanonical(in key,out var expected),Is.True);
                        Assert.That(connection.Vertex.Id,Is.EqualTo(expected.Id));Assert.That(connection.Vertex.Revision,Is.EqualTo(expected.Revision));
                        Assert.That(connection.Vertex.Position,Is.EqualTo(expected.Position));
                    }
                }
                Assert.That(source.TryPrepareCut(selected,residency,id=>payloads[id],cut,out var repeated),Is.True);
                Assert.That(cut.SamePublication(repeated),Is.True);
                for(int i=0;i<cut.Regions.Length;i++){
                    var before=cut.Regions[i].Connections;var after=repeated.Regions[i].Connections;
                    Assert.That(after.Length,Is.EqualTo(before.Length));
                    for(int j=0;j<before.Length;j++){
                        Assert.That(after[j].LocalIndex,Is.EqualTo(before[j].LocalIndex));
                        Assert.That(after[j].Vertex.Position,Is.EqualTo(before[j].Vertex.Position));
                    }
                }
            }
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
        /// <summary>
        /// 毎フレーム呼ばれる経路なので、cut が変わらない(同じ選択を再び渡す)ときは、一時の集合・並べ替え・配列を作らず、
        /// 前の cut をそのまま返す(GC.Alloc が 0 回)。結果の ID・region は前と同一。
        /// </summary>
        [Test]
        public void RepeatedUnchangedCutIsPreparedWithoutManagedAllocation(){
            using(var source=new PlanetMeshGeometrySource(new FlatHeight(),null,null,new Placement(),1737400,30,key=>1)){
                var payloads=new Dictionary<int,VirtualGeometryPackedVertex[]>();
                foreach(int id in source.Roots){
                    Assert.That(source.Prepare(id,1),Is.True);
                    payloads.Add(id,source.ReadAsync(id,System.Threading.CancellationToken.None).GetAwaiter().GetResult().Vertices);
                }
                var residency=new ReadyResidency();var selected=new List<int>(source.Roots);
                System.Func<int,VirtualGeometryPackedVertex[]> payloadFor=id=>payloads[id];
                Assert.That(source.TryPrepareCut(selected,residency,payloadFor,null,out var cut),Is.True);
                // 2 回目で使い回しの入れ物が育つので、計測は 3 回目以降。
                Assert.That(source.TryPrepareCut(selected,residency,payloadFor,cut,out var warm),Is.True);Assert.That(warm,Is.SameAs(cut));
                var recorder=AllocationProbe.Start();bool allReused=true;VirtualGeometryConnectedCut again=null;
                for(int i=0;i<64;i++){allReused&=source.TryPrepareCut(selected,residency,payloadFor,cut,out again)&&ReferenceEquals(again,cut);}
                recorder.Stop();long allocations=AllocationProbe.Count(recorder);recorder.Dispose();
                Assert.That(allReused,Is.True,"同じ選択なら前の cut を返す");Assert.That(again,Is.SameAs(cut));
                Assert.That(allocations,Is.Zero,"cut が変わらない TryPrepareCut は割り当てを出さない");
            }
        }
        [Test]
        public void SortAscendingOrdersEveryShapeLikeArraySortWithoutAllocation(){
            var rng=new System.Random(7);var cases=new List<List<int>>{new List<int>(),new List<int>{5},new List<int>{2,1},new List<int>{3,3,3,3},new List<int>{9,8,7,6,5,4,3,2,1,0,-1}};
            foreach(int size in new[]{3,17,600,2304}){var random=new List<int>();var ascending=new List<int>();var duplicates=new List<int>();for(int i=0;i<size;i++){random.Add(rng.Next(-1000000,1000000));ascending.Add(i);duplicates.Add(rng.Next(0,5));}cases.Add(random);cases.Add(ascending);cases.Add(duplicates);var descending=new List<int>(ascending);descending.Reverse();cases.Add(descending);}
            foreach(var original in cases){
                var expected=original.ToArray();System.Array.Sort(expected);var actual=new List<int>(original);VirtualGeometryIntSort.SortAscending(actual);
                Assert.That(actual,Is.EqualTo(expected));
            }
            var big=cases[cases.Count-4];var work=new List<int>(big);VirtualGeometryIntSort.SortAscending(work);
            var recorder=AllocationProbe.Start();for(int i=0;i<64;i++){work.Reverse();VirtualGeometryIntSort.SortAscending(work);}
            recorder.Stop();long allocations=AllocationProbe.Count(recorder);recorder.Dispose();
            Assert.That(allocations,Is.Zero,"並べ替えは割り当てを出さない");
        }
    }
}
