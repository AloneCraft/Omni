using System;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    public sealed class SharedVertexViewPrecisionTests{
        private static VirtualGeometrySharedSnapshot Triangle(VirtualGeometrySharedVertexPool pool,in L.Vector3 origin){
            var domain=new Guid("4df6ef27-edba-45ba-b1b6-f5e6157e4a88");var vertices=new VirtualGeometrySharedVertex[3];
            for(int i=0;i<3;i++){
                L.Vector3.TryFromFloat3(i==1?Vector3.right:i==2?Vector3.up:Vector3.zero,out var offset);L.Vector3.TryAdd(in origin,in offset,out var absolute);
                vertices[i]=new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(domain,(ulong)i),1,in absolute);
            }
            Assert.That(pool.TryPublish(new[]{new VirtualGeometrySharedRegion("triangle",0,true,false,vertices,new uint[]{0,1,2})},null,out var snapshot),Is.True);return snapshot;
        }
        [Test]
        public void AnAbsoluteFloatFrameThatExceedsThePrecisionBudgetIsRejectedBeforeAllocation(){
            var pool=new VirtualGeometrySharedVertexPool(3);L.Scalar.TryFromDouble(1e20,out var huge);var absolute=new L.Vector3(in huge,in huge,in huge);var zero=L.Vector3.Zero;
            using(var snapshot=Triangle(pool,in absolute)){
                var slots=snapshot.Indices.ToArray();var attributes=Array.ConvertAll(slots,s=>new VirtualGeometrySharedAttribute(s,Vector3.back,Vector2.zero));
                Assert.Throws<InvalidOperationException>(()=>VirtualGeometrySharedGpuView.Create(pool,snapshot,in zero,41,1,attributes,new uint[]{0,1,2},1024,1e-6));
                Assert.That(pool.ResidentVertexCount,Is.EqualTo(3));
            }
            Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
        [Test]
        public void ADrawIndexThatDiffersFromTheContactSnapshotCannotBeSubmitted(){
            var pool=new VirtualGeometrySharedVertexPool(3);var origin=L.Vector3.Zero;
            using(var snapshot=Triangle(pool,in origin)){
                var slots=snapshot.Indices.ToArray();var attributes=Array.ConvertAll(slots,s=>new VirtualGeometrySharedAttribute(s,Vector3.back,Vector2.zero));
                Assert.Throws<ArgumentException>(()=>VirtualGeometrySharedGpuView.Create(pool,snapshot,in origin,41,1,attributes,new uint[]{1,0,2},1024,1e-6));
                Assert.That(pool.ResidentVertexCount,Is.EqualTo(3));
            }
            Assert.That(pool.ResidentVertexCount,Is.Zero);
        }
    }
}
