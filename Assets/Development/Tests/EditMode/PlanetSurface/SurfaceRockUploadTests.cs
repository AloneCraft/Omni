using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>岩の背面Mesh転送が有界・完成後公開・再生成可能であることを検証します。</summary>
    public sealed class SurfaceRockUploadTests{
        private sealed class Height:IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z)=>0;
        }
        private static SurfaceRockMeshBuilder Builder(int count){
            var rocks=new SurfaceRockCandidate[count];
            for(int i=0;i<count;i++){
                rocks[i]=new SurfaceRockCandidate(new SurfaceTileKey(0,20,i,0),
                    new SurfaceVector(1,i*0.000001,0).Normalized,0.5,0.3,(uint)(123+i));
            }
            var builder=new SurfaceRockMeshBuilder(rocks,1737400,new Height(),new SurfaceVector(1737400,0,0));
            while(!builder.IsComplete){builder.Step();}
            return builder;
        }

        [Test]
        public void UploadStep_BoundsEachTransferAndPreservesAllAttributes(){
            var builder=Builder(20);var reference=Builder(20);
            var mesh=new Mesh();var expected=new Mesh();
            try{
                reference.ApplyTo(expected);
                Assert.That(builder.IsUploadComplete,Is.False);
                int steps=0,total=0;
                while(!builder.IsUploadComplete){
                    bool complete=builder.UploadStep(mesh,127);
                    Assert.That(builder.LastUploadElementCount,Is.InRange(0,127));
                    total+=builder.LastUploadElementCount;steps++;
                    Assert.That(complete,Is.EqualTo(builder.IsUploadComplete));
                    Assert.That(steps,Is.LessThan(50));
                }
                Assert.That(steps,Is.GreaterThan(20));
                Assert.That(total,Is.EqualTo(2400));
                CollectionAssert.AreEqual(expected.vertices,mesh.vertices);
                CollectionAssert.AreEqual(expected.normals,mesh.normals);
                CollectionAssert.AreEqual(expected.tangents,mesh.tangents);
                CollectionAssert.AreEqual(expected.uv,mesh.uv);
                CollectionAssert.AreEqual(expected.triangles,mesh.triangles);
                foreach(var vertex in mesh.vertices){Assert.That(mesh.bounds.Contains(vertex),Is.True);}
                for(int channel=2;channel<=4;channel++){
                    var values=new List<Vector4>();mesh.GetUVs(channel,values);
                    Assert.That(values.Count,Is.EqualTo(1200));
                    foreach(var value in values){Assert.That(value,Is.EqualTo(Vector4.zero));}
                }
                Assert.That(builder.UploadStep(mesh,127),Is.True);
                Assert.That(builder.LastUploadElementCount,Is.Zero);
            }finally{UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(expected);}
        }

        [Test]
        public void UploadStep_RejectsInvalidOwnershipAndUnfinishedGeometry(){
            var mesh=new Mesh();var other=new Mesh();
            try{
                var incomplete=new SurfaceRockMeshBuilder(new[]{new SurfaceRockCandidate(default,new SurfaceVector(1,0,0),0.5,0,1)},
                    1737400,new Height(),new SurfaceVector(1737400,0,0));
                Assert.Throws<InvalidOperationException>(()=>incomplete.UploadStep(mesh));
                var builder=Builder(2);
                Assert.Throws<ArgumentNullException>(()=>builder.UploadStep(null));
                Assert.Throws<ArgumentOutOfRangeException>(()=>builder.UploadStep(mesh,0));
                Assert.That(builder.UploadStep(mesh,31),Is.False);
                Assert.Throws<InvalidOperationException>(()=>builder.UploadStep(other,31));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(other);}
        }

        [Test]
        public void UploadStep_CanceledBackBufferCanBeReplacedAndEmptyResultClearsIt(){
            var mesh=new Mesh();var expected=new Mesh();
            try{
                var canceled=Builder(20);
                for(int i=0;i<4;i++){Assert.That(canceled.UploadStep(mesh,31),Is.False);}
                var replacement=Builder(2);
                int steps=0;
                while(!replacement.UploadStep(mesh,31)){Assert.That(++steps,Is.LessThan(20));}
                Builder(2).ApplyTo(expected);
                CollectionAssert.AreEqual(expected.vertices,mesh.vertices);
                CollectionAssert.AreEqual(expected.triangles,mesh.triangles);
                var empty=Builder(0);steps=0;
                while(!empty.UploadStep(mesh,31)){Assert.That(++steps,Is.LessThan(10));}
                Assert.That(mesh.vertexCount,Is.Zero);
                Assert.That(mesh.triangles,Is.Empty);
            }finally{UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(expected);}
        }
    }
}
