using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    public sealed class SharedVertexConnectionTests{
        private static readonly Guid Domain=new Guid("3ba187b9-dc67-4d92-b3e2-0b8c9227c196");
        private static VirtualGeometrySharedVertexId Id(ulong value)=>new VirtualGeometrySharedVertexId(Domain,value);
        private static VirtualGeometrySharedVertex V(ulong id,double x,double y,ulong revision=1){
            L.Scalar.TryFromDouble(x,out var sx);L.Scalar.TryFromDouble(y,out var sy);var p=new L.Vector3(in sx,in sy,L.Scalar.Zero);
            return new VirtualGeometrySharedVertex(Id(id),revision,in p);
        }
        private static VirtualGeometrySharedRegion Region(string page,int lod,VirtualGeometrySharedVertex[] vertices,uint[] indices,bool ready=true,bool cancelled=false)=>new VirtualGeometrySharedRegion(page,lod,ready,cancelled,vertices,indices);
        private static VirtualGeometrySharedRegion Left(bool ready=true,ulong revision=1)=>Region("left",0,new[]{V(0,0,0,revision),V(1,0,1,revision),V(2,-1,.2,revision)},new uint[]{0,1,2},ready);
        private static VirtualGeometrySharedRegion Right(ulong revision=1)=>Region("right",0,new[]{V(0,0,0,revision),V(1,0,1,revision),V(3,1,.3,revision)},new uint[]{1,0,2});
        private static VirtualGeometrySharedVertexId[][] Seam()=>new[]{new[]{Id(0),Id(1)}};
        [Test]
        public void TwoIrregularRegionsUseTheSameVertexSlotsAndOppositeBoundaryIndices(){
            var pool=new VirtualGeometrySharedVertexPool(8);
            Assert.That(pool.TryPublish(new[]{Left(),Right()},Seam(),out var mesh),Is.True);
            Assert.That(mesh.VertexCount,Is.EqualTo(4));Assert.That(mesh.IndexCount,Is.EqualTo(6));
            Assert.That(mesh.TryGetTriangle("left",0,out var a),Is.True);Assert.That(mesh.TryGetTriangle("right",0,out var b),Is.True);
            Assert.That(a.A,Is.EqualTo(b.B));Assert.That(a.B,Is.EqualTo(b.A));Assert.That(a.Generation,Is.EqualTo(b.Generation));
            Assert.That(a.PositionA.X,Is.EqualTo(b.PositionB.X));mesh.Dispose();Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
        [Test]
        public void ACoarseBoundaryIsReplacedByTheFineSidesExactIndexChain(){
            var coarse=VirtualGeometrySharedEdgeSplit.Replace(new uint[]{0,1,2},new uint[]{0,3,1});
            var left=Region("left",0,new[]{V(0,0,0),V(1,0,1),V(2,-1,.2),V(4,0,.37)},coarse);
            var right=Region("right",1,new[]{V(0,0,0),V(1,0,1),V(3,1,.3),V(4,0,.37)},new uint[]{1,3,2,3,0,2});
            var pool=new VirtualGeometrySharedVertexPool(8);
            Assert.That(pool.TryPublish(new[]{left,right},new[]{new[]{Id(0),Id(4),Id(1)}},out var mesh),Is.True);
            Assert.That(mesh.VertexCount,Is.EqualTo(5));Assert.That(mesh.IndexCount,Is.EqualTo(12));Assert.That(mesh.Lod("left"),Is.EqualTo(0));Assert.That(mesh.Lod("right"),Is.EqualTo(1));
            mesh.TryGetTriangle("left",0,out var coarseTriangle);mesh.TryGetTriangle("right",0,out var fineTriangle);
            Assert.That(coarseTriangle.Lod,Is.EqualTo(0));Assert.That(fineTriangle.Lod,Is.EqualTo(1));Assert.That(coarseTriangle.Generation,Is.EqualTo(fineTriangle.Generation));
            mesh.Dispose();
        }
        [Test]
        public void AnUnsplitCoarseSideIsRejectedAsATJunction(){
            var right=Region("right",1,new[]{V(0,0,0),V(1,0,1),V(3,1,.3),V(4,0,.37)},new uint[]{1,3,2,3,0,2});
            var pool=new VirtualGeometrySharedVertexPool(8);
            Assert.Throws<InvalidDataException>(()=>pool.TryPublish(new[]{Left(),right},new[]{new[]{Id(0),Id(4),Id(1)}},out _));
            Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
        [Test]
        public void AnArbitraryNumberOfBoundarySplitsPreservesEveryFineVertex(){
            var split=VirtualGeometrySharedEdgeSplit.Replace(new uint[]{7,9,8},new uint[]{7,10,11,12,13,9});
            Assert.That(split,Is.EqualTo(new uint[]{7,10,8,10,11,8,11,12,8,12,13,8,13,9,8}));
        }
        [Test]
        public void AnInternalEdgeAndAnEmptyPreparedRegionCannotReplaceCoverage(){
            Assert.Throws<InvalidDataException>(()=>VirtualGeometrySharedEdgeSplit.Replace(new uint[]{0,1,2,1,0,3},new uint[]{0,4,1}));
            Assert.Throws<ArgumentException>(()=>new VirtualGeometrySharedRegion("empty",0,true,false,Array.Empty<VirtualGeometrySharedVertex>(),Array.Empty<uint>()));
        }
        [Test]
        public void SeveralRegionsShareOneCornerWithoutDuplicatingItsPosition(){
            var center=V(0,0,0);var ring=new[]{V(1,-1,-1),V(2,1,-1),V(3,1,1),V(4,-1,1)};
            var regions=new VirtualGeometrySharedRegion[4];var seams=new VirtualGeometrySharedVertexId[4][];
            for(int i=0;i<4;i++){regions[i]=Region("r"+i,0,new[]{ring[i],ring[(i+1)%4],center},new uint[]{0,1,2});seams[i]=new[]{ring[i].Id,center.Id};}
            var pool=new VirtualGeometrySharedVertexPool(5);Assert.That(pool.TryPublish(regions,seams,out var mesh),Is.True);Assert.That(mesh.VertexCount,Is.EqualTo(5));
            uint slot=mesh.Indices[2];for(int i=1;i<4;i++){Assert.That(mesh.Indices[i*3+2],Is.EqualTo(slot));}mesh.Dispose();
        }
        [Test]
        public void MissingPagesAndBudgetPressureDoNotConsumeSlotsOrReplaceTheCurrentCut(){
            var pool=new VirtualGeometrySharedVertexPool(4);Assert.That(pool.TryPublish(new[]{Left(),Right()},Seam(),out var current),Is.True);
            Assert.That(pool.TryPublish(new[]{Left(false),Right()},Seam(),out _),Is.False);
            Assert.That(pool.TryPublish(new[]{Left(true,2),Right(2)},Seam(),out _),Is.False);
            Assert.That(current.TryGetTriangle("left",0,out _),Is.True);Assert.That(pool.ResidentVertexCount,Is.EqualTo(4));current.Dispose();
        }
        [Test]
        public void AllCameraDrawsMustCompleteBeforeSharedSlotsCanBeReused(){
            var pool=new VirtualGeometrySharedVertexPool(4);pool.TryPublish(new[]{Left(),Right()},Seam(),out var old);
            var a=old.BeginDraw(41,1);var b=old.BeginDraw(42,2);old.Dispose();b.Complete(true);b.Complete(true);
            Assert.That(old.Released,Is.False);Assert.That(pool.TryPublish(new[]{Left(true,2),Right(2)},Seam(),out _),Is.False);
            a.Complete(true);Assert.That(old.Released,Is.True);Assert.That(pool.TryPublish(new[]{Left(true,2),Right(2)},Seam(),out var updated),Is.True);updated.Dispose();
        }
        [Test]
        public void AnActiveNeighbourRetainsTheSharedVertexAfterOnePageRetires(){
            var pool=new VirtualGeometrySharedVertexPool(4);pool.TryPublish(new[]{Left()},null,out var left);pool.TryPublish(new[]{Right()},null,out var right);
            left.Dispose();Assert.That(pool.ResidentVertexCount,Is.EqualTo(3));Assert.That(right.TryGetTriangle("right",0,out _),Is.True);right.Dispose();Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
        [Test]
        public void FailedDrawCompletionQuarantinesTheSharedPositions(){
            var pool=new VirtualGeometrySharedVertexPool(4);pool.TryPublish(new[]{Left(),Right()},Seam(),out var old);var draw=old.BeginDraw(41,1);old.Dispose();draw.Complete(false);
            Assert.That(old.Quarantined,Is.True);Assert.That(old.Released,Is.False);Assert.That(pool.TryPublish(new[]{Left(true,2),Right(2)},Seam(),out _),Is.False);
        }
        [Test]
        public void ConflictingCanonicalCoordinatesAndDuplicateFacesAreRejected(){
            var pool=new VirtualGeometrySharedVertexPool(8);
            var wrong=Region("right",0,new[]{V(0,.01,0),V(1,0,1),V(3,1,.3)},new uint[]{1,0,2});
            Assert.Throws<InvalidDataException>(()=>pool.TryPublish(new[]{Left(),wrong},Seam(),out _));
            var duplicate=Region("duplicate",0,new[]{V(0,0,0),V(1,0,1),V(2,-1,.2)},new uint[]{2,1,0});
            Assert.Throws<InvalidDataException>(()=>pool.TryPublish(new[]{Left(),duplicate},null,out _));Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
        [Test]
        public void ANewRevisionCannotOverwritePositionsReferencedByAnOldCamera(){
            var pool=new VirtualGeometrySharedVertexPool(6);pool.TryPublish(new[]{Left()},null,out var old);old.TryGetTriangle("left",0,out var before);
            var receipt=old.BeginDraw(55,4);
            var changed=Region("left",0,new[]{V(0,.1,0,2),V(1,.1,1,2),V(2,-.9,.2,2)},new uint[]{0,1,2});
            Assert.That(pool.TryPublish(new[]{changed},null,out var next),Is.True);next.TryGetTriangle("left",0,out var after);
            Assert.That(before.A,Is.Not.EqualTo(after.A));Assert.That(before.PositionA.X,Is.Not.EqualTo(after.PositionA.X));
            old.Dispose();Assert.That(pool.ResidentVertexCount,Is.EqualTo(6));receipt.Complete(true);Assert.That(pool.ResidentVertexCount,Is.EqualTo(3));next.Dispose();
        }
        [Test]
        public void CancelledPagesAndCollinearTrianglesCannotBePublished(){
            var pool=new VirtualGeometrySharedVertexPool(8);
            var cancelled=Region("cancelled",0,new[]{V(0,0,0),V(1,0,1),V(2,-1,.2)},new uint[]{0,1,2},true,true);
            Assert.That(pool.TryPublish(new[]{cancelled},null,out _),Is.False);
            var degenerate=Region("line",0,new[]{V(0,0,0),V(1,0,1),V(4,0,.5)},new uint[]{0,1,2});
            Assert.Throws<InvalidDataException>(()=>pool.TryPublish(new[]{degenerate},null,out _));Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
        [Test]
        public void HugeLogicalOriginsAreSubtractedOnceForSharedGpuPositions(){
            L.Scalar.TryFromDouble(1e20,out var huge);var origin=new L.Vector3(in huge,in huge,in huge);
            var local=new[]{V(0,0,0),V(1,0,1),V(2,-1,.2),V(3,1,.3)};var absolute=new VirtualGeometrySharedVertex[4];
            for(int i=0;i<4;i++){L.Vector3.TryAdd(in origin,local[i].Position,out var p);absolute[i]=new VirtualGeometrySharedVertex(local[i].Id,1,in p);}
            var left=Region("left",0,new[]{absolute[0],absolute[1],absolute[2]},new uint[]{0,1,2});var right=Region("right",0,new[]{absolute[0],absolute[1],absolute[3]},new uint[]{1,0,2});
            var pool=new VirtualGeometrySharedVertexPool(4);pool.TryPublish(new[]{left,right},Seam(),out var mesh);mesh.TryGetTriangle("left",0,out var a);mesh.TryGetTriangle("right",0,out var b);
            Assert.That(pool.TryRelativePosition(a.B,in origin,out Vector3 one),Is.True);Assert.That(pool.TryRelativePosition(b.A,in origin,out Vector3 two),Is.True);
            Assert.That(VirtualGeometryConnection.Same(one,two),Is.True);Assert.That(one,Is.EqualTo(new Vector3(0,1,0)));mesh.Dispose();
        }
    }
}
