using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// Cell の頂点配列(約 143 KB)の使い回し。持ち主(streaming controller の控え、GPU pool の CPU 側の控え)が全員手放した配列だけを再利用し、
    /// 誰かが持っている間は決して渡さないこと。手放された配列は試験中 NaN で潰すので、手放した後に読む持ち主がいれば値が壊れて分かる。
    /// </summary>
    public sealed class PlanetVertexRecyclingTests{
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>false;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=Matrix4x4.identity;return false;}
        }
        // スレッドに安全でない高さ: 同じスレッドで同期して頂点を作る経路を通る。
        private sealed class FlatHeight:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>0;
        }
        [SetUp]public void SetUp(){PlanetMeshGeometrySource.PoisonRecycledVertices=true;}
        [TearDown]public void TearDown(){PlanetMeshGeometrySource.PoisonRecycledVertices=false;}
        private static PlanetMeshGeometrySource Create()=>new PlanetMeshGeometrySource(new FlatHeight(),null,null,new Placement(),1737400,30,key=>1);
        private static VirtualGeometryPackedVertex[] Read(PlanetMeshGeometrySource source,int page){
            Assert.That(source.Prepare(page,1),Is.True);var task=source.ReadAsync(page,CancellationToken.None);
            Assert.That(task.IsCompleted,Is.True,"同期の経路");return task.GetAwaiter().GetResult().Vertices;
        }
        private static bool AllFinite(VirtualGeometryPackedVertex[] vertices){foreach(var v in vertices){if(!float.IsFinite(v.Position.x)||!float.IsFinite(v.Position.y)||!float.IsFinite(v.Position.z)||!float.IsFinite(v.Normal.x)){return false;}}return true;}

        [Test]
        public void AnArrayIsReusedOnlyAfterEveryHolderLetGo(){
            using(var source=Create()){
                var a=Read(source,0);Assert.That(AllFinite(a),Is.True);
                source.Retain(a);               // 持ち主 2 人(controller の控えと pool の控え)
                source.Release(a);              // 1 人手放しても、まだ 1 人持っている
                var b=Read(source,1);
                Assert.That(b,Is.Not.SameAs(a),"持ち主がいる間は渡さない");Assert.That(AllFinite(a),Is.True,"持ち主がいる間は値を壊さない");Assert.That(source.VerticesRecycled,Is.Zero);
                source.Release(a);              // 最後の持ち主が手放した
                Assert.That(float.IsNaN(a[0].Position.x),Is.True,"手放した配列は試験中 NaN になる(手放した後に読むと分かる)");
                var c=Read(source,2);
                Assert.That(c,Is.SameAs(a),"全員が手放した配列を再利用する");Assert.That(source.VerticesRecycled,Is.EqualTo(1));
                Assert.That(AllFinite(c),Is.True,"再利用した配列は頂点を全部書き直す(NaN が残らない)");
            }
        }
        [Test]
        public void RecycledArrayHoldsExactlyTheSameVerticesAsAFreshBuild(){
            using(var source=Create()){
                var first=Read(source,0);var expected=(VirtualGeometryPackedVertex[])first.Clone();
                source.Release(first);
                var again=Read(source,0);Assert.That(again,Is.SameAs(first),"再利用された");
                Assert.That(again.Length,Is.EqualTo(expected.Length));
                for(int i=0;i<expected.Length;i++){Assert.That(again[i].Position,Is.EqualTo(expected[i].Position),"vertex="+i);Assert.That(again[i].Normal,Is.EqualTo(expected[i].Normal));Assert.That(again[i].UV,Is.EqualTo(expected[i].UV));}
            }
        }
        [Test]
        public void UnknownArraysAndExtraReleasesAreIgnored(){
            using(var source=Create()){
                var stranger=new VirtualGeometryPackedVertex[10];
                Assert.DoesNotThrow(()=>{source.Retain(stranger);source.Release(stranger);source.Release(stranger);source.Retain(null);source.Release(null);});
                var a=Read(source,0);source.Release(a);
                Assert.DoesNotThrow(()=>source.Release(a),"数が 0 の配列をもう一度手放しても何も起きない");
                var b=Read(source,1);Assert.That(b,Is.SameAs(a));
                var c=Read(source,2);Assert.That(c,Is.Not.SameAs(b),"余分な Release で、使っている配列が入れ物に入らない");
                Assert.That(AllFinite(b),Is.True);Assert.That(AllFinite(c),Is.True);
            }
        }
    }
}
