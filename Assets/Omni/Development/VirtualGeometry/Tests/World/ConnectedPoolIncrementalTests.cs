using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// つなぎ目の公開(VirtualGeometryConnectedPool.Acquire)は、前の公開と同じ region を使い回し、新しく入った region の点だけを登録する。
    /// 点の持ち主の数え方・位置の食い違いの拒否・容量不足・GPU 完了後の解放は、使い回しても変わらない。
    /// </summary>
    public sealed class ConnectedPoolIncrementalTests{
        private const int VerticesPerSlot=300;
        private static readonly Guid Domain=new Guid("5b0c8f2e-2f43-4d0a-9a55-3f1f6e2c7d11");
        private static VirtualGeometryPage page;
        private GraphicsBuffer attributes,bounds;
        private VirtualGeometryConnectedPool pool;

        private static VirtualGeometryPage Page(){
            if(page!=null){return page;}
            var vertices=new VirtualGeometryPackedVertex[VerticesPerSlot];
            var cluster=new VirtualGeometryCluster{FirstIndex=0,IndexCount=3,Parent=-1,BoundsRadius=1};
            var node=new VirtualGeometryHierarchyNode{FirstCluster=0,ClusterCount=1,BoundsRadius=1};
            return page=new VirtualGeometryPage(vertices,new uint[]{0,1,2},new[]{cluster},new[]{node},Array.Empty<uint>(),new uint[]{0},1,new Bounds(Vector3.zero,Vector3.one));
        }
        private static VirtualGeometrySharedVertex Vertex(long id,float x){
            L.Vector3.TryFromFloat3(new Vector3(x,0,0),out var position);
            return new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(Domain,(ulong)id),1,in position);
        }
        // group の region。局所の点 k を共有の点 first + k へ結ぶ(隣の group と点を分け合える)。
        private static VirtualGeometryConnectedRegion Region(int group,long first,int count,float shift=0){
            var connections=new VirtualGeometryVertexConnection[count];
            for(int k=0;k<count;k++){connections[k]=new VirtualGeometryVertexConnection(k,Vertex(first+k,first+k+shift),Vector3.up,Vector2.zero);}
            return new VirtualGeometryConnectedRegion(group,Page(),Page(),connections,new uint[]{0,1,2},0);
        }
        private static VirtualGeometryConnectedCut Cut(params VirtualGeometryConnectedRegion[] regions){
            var groups=new int[regions.Length];for(int i=0;i<regions.Length;i++){groups[i]=regions[i].Group;}
            return new VirtualGeometryConnectedCut(1,groups,regions);
        }
        private void Create(int slots,int boundaryCapacity){
            attributes=new GraphicsBuffer(GraphicsBuffer.Target.Structured,slots*VerticesPerSlot*4,4);
            bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,slots,16);
            pool=new VirtualGeometryConnectedPool(slots,VerticesPerSlot,attributes,bounds,1,()=>1,boundaryCapacity);
        }
        [TearDown]
        public void TearDown(){pool?.Dispose();attributes?.Dispose();bounds?.Dispose();pool=null;attributes=null;bounds=null;}

        [Test]
        public void ARegionKeptByTheNextCutKeepsItsVerticesWhenTheOldCutIsReleased(){
            Create(4,1024);
            var a0=Region(0,0,2);var a1=Region(1,1,2);var a2=Region(2,2,2);
            var first=pool.Acquire(Cut(a0,a1));
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3));
            var second=pool.Acquire(Cut(a1,a2));
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(4));
            Assert.That(second.Regions[1],Is.SameAs(first.Regions[1]),"続けて公開する region は、登録をやり直さない");
            first.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3),"前の公開だけが持っていた点(0)だけが解放される");
            second.Dispose();pool.Collect(1);
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3),"GPU が使い終わるまで解放しない");
            pool.Collect(2);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
        }

        [Test]
        public void AReleasedRegionIsRegisteredAgainWhenItReturns(){
            Create(4,1024);
            var a0=Region(0,0,2);
            var first=pool.Acquire(Cut(a0));var kept=first.Regions[0];
            first.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
            var again=pool.Acquire(Cut(a0));
            Assert.That(again.Regions[0],Is.Not.SameAs(kept),"手放した region の登録は使い回さない(点はもう解放済み)");
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(2));
            again.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
        }

        [Test]
        public void AConflictingPositionIsRejectedWithoutChangingThePool(){
            Create(4,1024);
            var a0=Region(0,0,2);
            var first=pool.Acquire(Cut(a0));
            var moved=Region(5,1,2,shift:0.5f);
            Assert.Throws<InvalidDataException>(()=>pool.Acquire(Cut(a0,moved)),"生きている点と位置が違う");
            Assert.Throws<InvalidDataException>(()=>pool.Acquire(Cut(Region(6,10,2),Region(7,11,2,shift:0.5f))),"同じ公開の中で位置が違う");
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(2));
            first.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero,"拒否した公開は点を持っていない");
        }

        [Test]
        public void ACapacityShortageReturnsNullWithoutOwnership(){
            Create(4,3);
            var first=pool.Acquire(Cut(Region(0,0,2),Region(1,1,2)));
            Assert.That(pool.ResidentBoundaryVertices,Is.EqualTo(3));
            Assert.That(pool.Acquire(Cut(Region(2,2,2))),Is.Null,"新しい点(3)の置き場が無い");
            first.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
        }

        [Test]
        public void AppliedConnectionsFollowOnlyTheirOwnGroupAfterAnotherGroupIsInvalidated(){
            Create(4,1024);
            var payload=new VirtualGeometryPackedVertex[VerticesPerSlot];
            for(int i=0;i<payload.Length;i++){payload[i]=new VirtualGeometryPackedVertex(Vector3.zero,Vector3.up,Vector2.zero);}
            // group 0 は局所の頂点 0〜4 を、group 1 は 10〜11 だけを共有の点へ結ぶ。
            var first=pool.Acquire(Cut(Region(0,0,5)));
            pool.Apply(first,group=>group,group=>payload);
            pool.Invalidate(0);
            var second=pool.Acquire(Cut(RegionAt(1,100,10,2)));
            pool.Apply(second,group=>group,group=>payload);
            var words=new uint[4*VerticesPerSlot*4];attributes.GetData(words);
            bool Linked(int slot,int index)=>(words[(slot*VerticesPerSlot+index)*4+3]&0x80000000u)!=0;
            for(int i=0;i<VerticesPerSlot;i++){Assert.That(Linked(1,i),Is.EqualTo(i==10||i==11),"group 1 の頂点 "+i);}
            // group 1 を手放して、group 0 を入れ直しても、group 1 の古い接続は出ない。
            pool.Invalidate(1);
            var third=pool.Acquire(Cut(RegionAt(0,200,3,1)));
            pool.Apply(third,group=>group,group=>payload);
            attributes.GetData(words);
            for(int i=0;i<VerticesPerSlot;i++){Assert.That(Linked(0,i),Is.EqualTo(i==3),"group 0 の頂点 "+i);}
            first.Dispose();second.Dispose();third.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
        }
        // group の局所の頂点 localFirst から count 個を、共有の点 first + k へ結ぶ。
        private static VirtualGeometryConnectedRegion RegionAt(int group,long first,int localFirst,int count){
            var connections=new VirtualGeometryVertexConnection[count];
            for(int k=0;k<count;k++){connections[k]=new VirtualGeometryVertexConnection(localFirst+k,Vertex(first+k,first+k),Vector3.up,Vector2.zero);}
            return new VirtualGeometryConnectedRegion(group,Page(),Page(),connections,new uint[]{0,1,2},0);
        }

        [Test]
        public void ReplacingAFewRegionsOfALargeCutCostsFarLessThanTheFullCut(){
            const int regions=600,points=256;
            Create(regions+8,262144);
            var all=new VirtualGeometryConnectedRegion[regions];
            for(int g=0;g<regions;g++){all[g]=Region(g,(long)g*(points/2),points);}
            // 最初の公開(全部が新しい)
            var watch=Stopwatch.StartNew();var full=pool.Acquire(Cut(all));double fullMs=watch.Elapsed.TotalMilliseconds;
            Assert.That(full,Is.Not.Null);
            // 6 個だけ新しい region に入れ替えた公開(降下中の 1 フレームの入れ替わりに近い)
            var next=(VirtualGeometryConnectedRegion[])all.Clone();
            for(int i=0;i<6;i++){int g=i*97;next[g]=Region(g,(long)g*(points/2),points);}
            watch.Restart();var changed=pool.Acquire(Cut(next));double changedMs=watch.Elapsed.TotalMilliseconds;
            Assert.That(changed,Is.Not.Null);
            full.Dispose();
            watch.Restart();var again=pool.Acquire(Cut(next));double unchangedMs=watch.Elapsed.TotalMilliseconds;
            changed.Dispose();again.Dispose();pool.Collect(10);
            Assert.That(pool.ResidentBoundaryVertices,Is.Zero);
            TestContext.WriteLine(FormattableString.Invariant($"full={fullMs:F2}ms changed6={changedMs:F2}ms unchanged={unchangedMs:F2}ms regions={regions} points={points}"));
            UnityEngine.Debug.Log(FormattableString.Invariant($"[ConnectedPoolIncremental] full={fullMs:F2}ms changed6={changedMs:F2}ms unchanged={unchangedMs:F2}ms"));
            Assert.That(changedMs,Is.LessThan(fullMs*0.2),"入れ替えた region の数に見合う時間で済む");
            Assert.That(unchangedMs,Is.LessThan(fullMs*0.2));
        }
    }
}
