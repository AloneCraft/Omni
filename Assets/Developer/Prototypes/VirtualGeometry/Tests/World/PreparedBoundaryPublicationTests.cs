using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    public sealed class PreparedBoundaryPublicationTests{
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>false;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=Matrix4x4.identity;return false;}
        }
        private sealed class Resident:IVirtualGeometryGeometryResidency{
            public bool IsReady(int id)=>true;
            public void Request(int id,float priority){}
            public void Touch(int id,float priority){}
        }
        [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)][TestCase(5)]
        public void APreparedFineBoundaryRemainsAvailableAfterMemoAndNativeInputEviction(int coarseFace){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,null,null,new Placement(),1737400,30,key=>1)){
                var groups=(IList)typeof(PlanetMeshGeometrySource).GetField("groups",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                var prepare=typeof(PlanetMeshGeometrySource).GetMethod("PrepareBoundary",BindingFlags.Instance|BindingFlags.NonPublic);
                var active=new List<int>();
                foreach(int root in source.Roots){
                    Assert.That(prepare.Invoke(source,new[]{groups[root],(object)1f}),Is.True);
                    foreach(int child in source.Inputs(root)){
                        Assert.That(prepare.Invoke(source,new[]{groups[child],(object)1f}),Is.True);
                        if(root!=coarseFace){active.Add(child);}
                    }
                }
                active.Add(coarseFace);
                // The bounded memo may evict entries while their resident source pages still own them.
                var memo=typeof(PlanetMeshGeometrySource).GetField("canonicalMemo",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                memo.GetType().GetMethod("Clear").Invoke(memo,null);
                int inputRequests=0;source.EnsureCanonicalHeight=(x,y,z,priority)=>{inputRequests++;return false;};
                var payload=source.Topology.Vertices;
                bool ready=source.TryPrepareCut(active,new Resident(),id=>payload,null,out var cut);
                Assert.That(ready,Is.True,"A ready coarse/fine cut must reuse the exact canonical points retained by its fine source pages: "+source.ConnectionWaitReason);
                Assert.That(inputRequests,Is.Zero,"Publishing already prepared boundary vertices must not require native tiles again.");
                var coarse=Array.Find(cut.Regions,region=>region.Group==coarseFace);
                Assert.That(coarse.Connections.Length,Is.EqualTo(512));
                var finePositions=new Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertex>();
                var fineShared=new Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexReference>();
                foreach(var region in cut.Regions){if(region.Group!=coarseFace){foreach(var connection in region.Connections){finePositions[connection.Vertex.Id]=connection.Vertex;fineShared[connection.Vertex.Id]=connection.SharedVertex;}}}
                foreach(var connection in coarse.Connections){
                    Assert.That(finePositions.TryGetValue(connection.Vertex.Id,out var fine),Is.True);
                    Assert.That(fine.Revision,Is.EqualTo(connection.Vertex.Revision));
                    Assert.That(fine.Position,Is.EqualTo(connection.Vertex.Position));
                    // 同じ頂点は写さず、同じ入れ物を指す(接続ごとに頂点を写すと、新しい region ごとに数十 KB を確保した。2026-11-22)
                    Assert.That(connection.SharedVertex,Is.SameAs(fineShared[connection.Vertex.Id]),"粗い側と細かい側の接続が、同じ頂点の入れ物を共有する");
                }
            }
        }
        [Test]
        public void MissingFineBoundaryCannotPublishOrMutateThePreparedCoarseCut(){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,null,null,new Placement(),1737400,30,key=>1)){
                var groups=(IList)typeof(PlanetMeshGeometrySource).GetField("groups",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                var prepare=typeof(PlanetMeshGeometrySource).GetMethod("PrepareBoundary",BindingFlags.Instance|BindingFlags.NonPublic);
                var active=new List<int>();
                foreach(int root in source.Roots){
                    Assert.That(prepare.Invoke(source,new[]{groups[root],(object)1f}),Is.True);
                    foreach(int child in source.Inputs(root)){if(root!=0){active.Add(child);}}
                }
                active.Add(0);var payload=source.Topology.Vertices;var resident=new Resident();
                Assert.That(source.TryPrepareCut(source.Roots,resident,id=>payload,null,out var previous),Is.True);
                var original=(int[])previous.Groups.Clone();
                var memo=typeof(PlanetMeshGeometrySource).GetField("canonicalMemo",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                memo.GetType().GetMethod("Clear").Invoke(memo,null);
                source.EnsureCanonicalHeight=(x,y,z,priority)=>false;
                Assert.That(source.TryPrepareCut(active,resident,id=>payload,previous,out var missing),Is.False);
                Assert.That(missing,Is.Null);
                Assert.That(previous.Groups,Is.EqualTo(original));
                Assert.That(previous.Regions.Length,Is.EqualTo(6));
            }
        }
        private sealed class DelayedResident:IVirtualGeometryGeometryResidency{
            internal readonly HashSet<int> Ready=new HashSet<int>();
            internal readonly HashSet<int> Requested=new HashSet<int>();
            public bool IsReady(int id)=>Ready.Contains(id);
            public void Request(int id,float priority){Requested.Add(id);}
            public void Touch(int id,float priority){}
        }
        [Test]
        public void FixedCompleteCut_WaitsForBalanceChildrenAndPublishesAfterSupply(){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,null,null,new Placement(),1737400,2,key=>1)){
                var resident=new DelayedResident();var payload=source.Topology.Vertices;
                var vertices=new HashSet<int>();
                void Supply(int id){Assert.That(source.Prepare(id,1f),Is.True);resident.Ready.Add(id);vertices.Add(id);}
                VirtualGeometryPackedVertex[] Vertices(int id)=>vertices.Contains(id)?payload:null;
                foreach(int root in source.Roots){Supply(root);}
                Assert.That(source.TryPrepareCut(source.Roots,resident,Vertices,null,out var previous),Is.True);
                var old=(int[])previous.Groups.Clone();
                var selected=new List<int>(source.Roots);selected.Remove(0);
                var level1=source.Inputs(0);foreach(int id in level1){Supply(id);selected.Add(id);}
                int refined=level1[0];selected.Remove(refined);
                foreach(int id in source.Inputs(refined)){Supply(id);selected.Add(id);}
                var complete=selected.ToArray();
                // L2の外側辺にある別面L0の4子が、balance要求の対象になる。
                int coarse=-1;
                foreach(int id in source.Inputs(refined)){
                    var key=source.KeyFor(id);
                    for(int edge=0;edge<4;edge++){
                        var neighbor=key.Neighbor(edge);
                        if(neighbor.Face==key.Face){continue;}
                        while(neighbor.Level>0){neighbor=neighbor.Parent();}
                        coarse=source.IdFor(in neighbor);break;
                    }
                    if(coarse>=0){break;}
                }
                Assert.That(coarse,Is.GreaterThanOrEqualTo(0));
                var required=source.Inputs(coarse);
                Assert.That(source.TryPrepareCut(complete,resident,Vertices,previous,out var waiting),Is.False);
                Assert.That(waiting,Is.Null);Assert.That(source.ConnectionWaitReason,Does.StartWith("balance-page:"));
                foreach(int id in required){Assert.That(resident.Requested.Contains(id),Is.True);}
                TestContext.WriteLine("wait="+source.ConnectionWaitReason+" requested="+string.Join(",",resident.Requested)+" ready="+string.Join(",",resident.Ready)+" vertices="+string.Join(",",vertices));
                Assert.That(previous.Groups,Is.EqualTo(old));
                // Readyのみでは不十分。CPU頂点が揃うまでは旧cutを保持する。
                foreach(int id in resident.Requested){resident.Ready.Add(id);}
                Assert.That(source.TryPrepareCut(complete,resident,Vertices,previous,out waiting),Is.False);
                Assert.That(waiting,Is.Null);Assert.That(previous.Groups,Is.EqualTo(old));
                TestContext.WriteLine("ready-without-vertices wait="+source.ConnectionWaitReason+" ready="+string.Join(",",resident.Ready)+" vertices="+string.Join(",",vertices));
                VirtualGeometryConnectedCut published=null;
                for(int pass=0;pass<12;pass++){
                    foreach(int id in new List<int>(resident.Requested)){Supply(id);}
                    resident.Requested.Clear();
                    bool success=source.TryPrepareCut(complete,resident,Vertices,previous,out published);
                    TestContext.WriteLine("pass="+pass+" success="+success+" wait="+source.ConnectionWaitReason+" requested="+string.Join(",",resident.Requested)+" ready="+string.Join(",",resident.Ready)+" vertices="+string.Join(",",vertices));
                    if(success){break;}
                    Assert.That(source.ConnectionWaitReason,Does.StartWith("balance-page:"));
                    Assert.That(resident.Requested.Count,Is.GreaterThan(0));
                }
                Assert.That(published,Is.Not.Null,"供給保証後も有限回で公開できない: "+source.ConnectionWaitReason);
                Assert.That(previous.Groups,Is.EqualTo(old));
                var keys=new HashSet<PlanetCellKey>();foreach(int id in published.Groups){keys.Add(source.KeyFor(id));}
                foreach(var key in keys){for(int edge=0;edge<4;edge++){
                    var neighbor=key.Neighbor(edge);while(!keys.Contains(neighbor)&&neighbor.Level>0){neighbor=neighbor.Parent();}
                    if(keys.Contains(neighbor)){Assert.That(key.Level-neighbor.Level,Is.LessThanOrEqualTo(1));}
                }}
                TestContext.WriteLine("complete="+string.Join(",",complete)+" old="+string.Join(",",old)+" published="+string.Join(",",published.Groups));
            }
        }

        [Test]
        public void Prepare_PropagatesPriorityToBoundaryInputAndReusesPreparedData(){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,null,null,new Placement(),1737400,30,key=>1)){
                var observed=new List<float>();
                source.EnsureCanonicalHeight=(x,y,z,priority)=>{observed.Add(priority);return priority>=13f;};
                int root=source.Roots[0];
                Assert.That(source.Prepare(root,.25f),Is.False,"低優先度を勝手に昇格させず入力不足を返す");
                int lowCalls=observed.Count;Assert.That(lowCalls,Is.GreaterThan(0));
                Assert.That(source.Prepare(root,13f),Is.True,"要求優先度で境界入力の準備を再試行する");
                int preparedCalls=observed.Count;Assert.That(preparedCalls,Is.GreaterThan(lowCalls));
                Assert.That(observed.GetRange(0,lowCalls),Is.All.EqualTo(.25f));
                Assert.That(observed.GetRange(lowCalls,preparedCalls-lowCalls),Is.All.EqualTo(13f));
                Assert.That(source.Prepare(root,13f),Is.True);
                Assert.That(observed.Count,Is.EqualTo(preparedCalls),"準備済み境界へ追加の入力要求を行わない");
            }
        }

    }
}
