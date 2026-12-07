using System;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>実際のword bufferの容量、接地のbit保持、移動時の枠再利用を検査する。</summary>
    public sealed class PlanetTerrainVertexPoolGpuTests{
        private static void Gpu(){if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Graphics buffers unavailable; mixed terrain pool unverified.");}}
        private static VirtualGeometryPackedVertex[] Vertices(int n){
            int side=n+1;var vertices=new VirtualGeometryPackedVertex[side*(n+5)];
            for(int i=0;i<vertices.Length;i++){vertices[i]=new VirtualGeometryPackedVertex(new Vector3(i*.01937f-3,(i%7)*.00359f,i*.000127f),new Vector3(.2f,1,.3f).normalized,new Vector2(i*.012345f,-i*.000123f));}return vertices;
        }
        private static void SameBits(VirtualGeometryPackedVertex[] a,VirtualGeometryPackedVertex[] b){
            for(int i=0;i<a.Length;i++){
                for(int axis=0;axis<3;axis++){Assert.That(BitConverter.SingleToInt32Bits(a[i].Position[axis]),Is.EqualTo(BitConverter.SingleToInt32Bits(b[i].Position[axis])));Assert.That(BitConverter.SingleToInt32Bits(a[i].Normal[axis]),Is.EqualTo(BitConverter.SingleToInt32Bits(b[i].Normal[axis])));}
                for(int axis=0;axis<2;axis++){Assert.That(BitConverter.SingleToInt32Bits(a[i].UV[axis]),Is.EqualTo(BitConverter.SingleToInt32Bits(b[i].UV[axis])));}
            }
        }
        [TestCase(8)] [TestCase(16)]
        public void MixedPoolStoresContactBitsAndUsesItsAllocatedByteBudget(int n){
            Gpu();using(var pool=new PlanetTerrainVertexPool(n,256,16,128L*1024*1024)){
                var input=Vertices(n);Assert.That(pool.TryStore(2,input,true,new Vector4(.25f,.5f,.125f,0),7,out _,out string reason),Is.True,reason);
                SameBits(input,pool.Readback(2));Assert.That(pool.ExactUsed,Is.EqualTo(1));
                Assert.That(pool.TryStore(199,input,false,new Vector4(.25f,.5f,.125f,0),8,out _,out reason),Is.True,reason);
                var decoded=pool.Readback(199);float padding=pool.QuantizationPadding(199);
                for(int i=0;i<input.Length;i++){Assert.That(Vector3.Distance(decoded[i].Position,input[i].Position),Is.LessThanOrEqualTo(padding));Assert.That(Vector3.Angle(decoded[i].Normal,input[i].Normal),Is.LessThan(.1f));}
                Assert.That(pool.Words.count*4L+pool.Records.count*64L,Is.EqualTo(pool.GpuBytes));
                Assert.That(pool.GpuBytes,Is.LessThan(256L*input.Length*32));Assert.That(pool.ExactCpuBytes,Is.EqualTo(input.Length*32L));
                pool.Release(2);Assert.That(pool.ExactUsed,Is.Zero);
            }
        }
        [Test]
        public void ContactCapacityCannotDemoteProtectedSlotsAndCanReuseAnUnprotectedOne(){
            Gpu();using(var pool=new PlanetTerrainVertexPool(8,3,1,128L*1024*1024)){
                var input=Vertices(8);Assert.That(pool.TryStore(0,input,true,Vector4.zero,1,out _,out _),Is.True);
                Assert.That(pool.TryStore(1,input,true,Vector4.zero,2,out _,out string reason),Is.False);StringAssert.Contains("capacity",reason);
                Assert.That(pool.TryDemoteOne(_=>true),Is.False);SameBits(input,pool.Readback(0));
                Assert.That(pool.TryDemoteOne(slot=>slot==1),Is.True);Assert.That(pool.IsExact(0),Is.False);
                Assert.That(pool.TryStore(1,input,true,Vector4.zero,2,out _,out _),Is.True);SameBits(input,pool.Readback(1));
                Assert.That(pool.ExactUsed,Is.EqualTo(1));Assert.That(pool.ExactCpuBytes,Is.EqualTo(input.Length*32L));
            }
        }
        [Test]
        public void InvalidUploadLeavesTheOldExactSlotAndItsBudgetIntact(){
            Gpu();using(var pool=new PlanetTerrainVertexPool(8,3,1,128L*1024*1024)){
                var input=Vertices(8);Assert.That(pool.TryStore(0,input,true,Vector4.zero,1,out _,out _),Is.True);var original=(VirtualGeometryPackedVertex[])input.Clone();
                input[12]=new VirtualGeometryPackedVertex(new Vector3(float.NaN,0,0),Vector3.up,Vector2.zero);
                Assert.That(pool.TryStore(0,input,false,Vector4.zero,2,out _,out string reason),Is.False);Assert.That(reason,Is.Not.Null);
                SameBits(original,pool.Readback(0));Assert.That(pool.ExactUsed,Is.EqualTo(1));
            }
        }
    }
}
