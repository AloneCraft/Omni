using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>再訪時の配列再確保、古い岩の残留、背面転送の世代混在を検出します。</summary>
    public sealed class SurfaceRockReuseTests{
        private sealed class Height:IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z)=>0;
        }
        private static readonly SurfaceVector Origin=new(1737400,0,0);
        private static SurfaceRockCandidate[] Candidates(int count,int seed){
            var result=new SurfaceRockCandidate[count];
            for(int i=0;i<count;i++){
                result[i]=new SurfaceRockCandidate(new SurfaceTileKey(0,20,i,0),
                    new SurfaceVector(1,i*0.000001,0).Normalized,0.1+0.001*seed,0.3,(uint)(seed+i));
            }
            return result;
        }
        private static void Build(SurfaceRockMeshBuilder builder){
            while(!builder.IsComplete){builder.Step();}
        }
        private static void Upload(SurfaceRockMeshBuilder builder,Mesh mesh,bool mustReuse){
            int steps=0;
            while(!builder.IsUploadComplete){
                builder.UploadStep(mesh,127);
                if(mustReuse){
                    Assert.That(builder.LastUploadStage,Is.Not.EqualTo("upload-clear"));
                    Assert.That(builder.LastUploadStage,Is.Not.EqualTo("upload-vertex-buffer"));
                    Assert.That(builder.LastUploadStage,Is.Not.EqualTo("upload-index-buffer"));
                }
                Assert.That(++steps,Is.LessThan(100));
            }
        }

        [Test]
        public void Reset_ReusesCpuStorageWithoutManagedAllocationAndRejectsInvalidResetAtomically(){
            var initial=Candidates(20,1);var next=Candidates(3,100);
            var builder=new SurfaceRockMeshBuilder(initial,1737400,new Height(),Origin);
            var storage=builder.GroundPositions;Build(builder);
            builder.Reset(next,Origin);
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<100;i++){builder.Reset(next,Origin);Build(builder);}
            long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            Assert.That(allocated,Is.Zero);
            Assert.That(builder.GroundPositions,Is.SameAs(storage));
            Assert.That(builder.CompletedRocks,Is.EqualTo(3));
            Assert.Throws<ArgumentNullException>(()=>builder.Reset(null,Origin));
            Assert.Throws<ArgumentOutOfRangeException>(()=>builder.Reset(initial,new SurfaceVector(double.NaN,0,0)));
            Assert.Throws<ArgumentOutOfRangeException>(()=>builder.Reset(Candidates(21,1),Origin));
            Assert.That(builder.CompletedRocks,Is.EqualTo(3));
        }

        [Test]
        public void Reset_ReusesBothBackBuffersAndDrawsOnlyCurrentCandidateCount(){
            var builder=new SurfaceRockMeshBuilder(Candidates(20,1),1737400,new Height(),Origin);
            var a=new Mesh();var b=new Mesh();var expected=new Mesh();
            try{
                Build(builder);Upload(builder,a,false);
                builder.Reset(Candidates(20,2),Origin);Build(builder);Upload(builder,b,false);
                foreach(int count in new[]{3,0,19,1,20}){
                    var candidates=Candidates(count,100+count);
                    SurfaceVector shifted=Origin+new SurfaceVector(0,3.25,-2.1);
                    builder.Reset(candidates,shifted);Build(builder);
                    Upload(builder,a,true);
                    var reference=new SurfaceRockMeshBuilder(candidates,1737400,new Height(),shifted);
                    Build(reference);reference.ApplyTo(expected);
                    Assert.That(a.vertexCount,Is.EqualTo(1200),"GPU容量は縮めず再利用する。");
                    CollectionAssert.AreEqual(expected.triangles,a.triangles);
                    CollectionAssert.AreEqual(expected.vertices,a.vertices.Take(count*60).ToArray());
                    CollectionAssert.AreEqual(expected.normals,a.normals.Take(count*60).ToArray());
                    CollectionAssert.AreEqual(expected.uv,a.uv.Take(count*60).ToArray());
                    Assert.That(a.GetSubMesh(0).vertexCount,Is.EqualTo(count*60));
                    (a,b)=(b,a);
                }
                Assert.That(builder.BufferPreparationCount,Is.EqualTo(2),"2つのMeshは初回だけ確保する。");
            }finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(expected);}
        }

        [Test]
        public void Reset_CancelsPartialUploadAndDoesNotTouchPreviouslyDisplayedMesh(){
            var initial=Candidates(20,1);
            var builder=new SurfaceRockMeshBuilder(initial,1737400,new Height(),Origin);
            var front=new Mesh();var back=new Mesh();var expected=new Mesh();
            try{
                Build(builder);Upload(builder,front,false);
                var originalVertices=front.vertices;var originalIndices=front.triangles;
                builder.Reset(initial,Origin);Build(builder);Upload(builder,back,false);
                builder.Reset(Candidates(10,20),Origin);Build(builder);
                for(int i=0;i<3;i++){Assert.That(builder.UploadStep(back,31),Is.False);}
                var final=Candidates(2,50);
                builder.Reset(final,Origin);Build(builder);Upload(builder,back,true);
                var reference=new SurfaceRockMeshBuilder(final,1737400,new Height(),Origin);
                Build(reference);reference.ApplyTo(expected);
                CollectionAssert.AreEqual(expected.vertices,back.vertices.Take(120).ToArray());
                CollectionAssert.AreEqual(expected.triangles,back.triangles);
                CollectionAssert.AreEqual(originalVertices,front.vertices);
                CollectionAssert.AreEqual(originalIndices,front.triangles);
            }finally{UnityEngine.Object.DestroyImmediate(front);UnityEngine.Object.DestroyImmediate(back);UnityEngine.Object.DestroyImmediate(expected);}
        }
    }
}
