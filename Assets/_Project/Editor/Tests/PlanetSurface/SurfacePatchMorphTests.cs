using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面パッチの親子補間の端点、共有辺、逐次生成を検証します。</summary>
    public sealed class SurfacePatchMorphTests{
        private sealed class Ripple:IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>3;
            public double SampleHeightMeters(double x,double y,double z)=>2*Math.Sin(z*1737400*3);
        }
        private static SurfacePatchBuilder Build(SurfaceTileKey key){
            var result=new SurfacePatchBuilder(key,1737400,16,new Ripple());
            while(result.Step()){}
            return result;
        }
        private static SurfaceVector Point(SurfacePatchBuilder patch,int index,Vector4 delta,float weight){
            Vector3 p=patch.Vertices[index]+new Vector3(delta.x,delta.y,delta.z)*weight;
            return patch.Origin+new SurfaceVector(p.x,p.y,p.z);
        }

        [Test]
        public void Step_ProducesExactParentEndpointAndConservativeBounds(){
            var parent=Build(new SurfaceTileKey(0,19,250000,250000));
            var child=Build(parent.Key.Child(0,1));
            var morph=new SurfacePatchMorph(parent,child);
            Assert.That(morph.IsComplete,Is.False);
            Mesh mesh=child.CreateMesh();
            try{
                Assert.Throws<InvalidOperationException>(()=>morph.Upload(mesh,10,0.2f));
                int steps=0;
                while(morph.Step()){
                    steps++;
                    Assert.That(morph.CompletedVertices,Is.EqualTo(steps));
                }
                Assert.That(steps,Is.EqualTo(child.Vertices.Length));
                Assert.That(morph.CpuBytes,Is.EqualTo(child.Vertices.Length*32L));
                double span=2.0/(1<<child.Key.Level);
                for(int i=0;i<17*17;i++){
                    SurfaceVector direction=SurfaceGeometry.CubeDirection(child.Key.Face,
                        -1+span*(child.Key.X+(i%17)/16.0),-1+span*(child.Key.Y+(i/17)/16.0));
                    SurfacePatchSampler.SampleSurface(parent,direction,out SurfaceVector expected,out Vector3 normal);
                    Assert.That((Point(child,i,morph.PositionDelta[i],1)-expected).Length,Is.LessThan(0.000001));
                    Vector4 nd=morph.NormalDelta[i];
                    Assert.That((child.Normals[i]+new Vector3(nd.x,nd.y,nd.z)-normal).magnitude,Is.LessThan(1e-6));
                }
                for(int i=0;i<child.Vertices.Length;i++){
                    Vector4 d=morph.PositionDelta[i];
                    Assert.That(morph.Bounds.Contains(child.Vertices[i]),Is.True);
                    Assert.That(morph.Bounds.Contains(child.Vertices[i]+new Vector3(d.x,d.y,d.z)),Is.True);
                    if(i>=17*17){
                        int slot=i-17*17,source=SurfacePatchBuilder.EdgeVertex(slot/17,slot%17,16);
                        Assert.That(morph.PositionDelta[i],Is.EqualTo(morph.PositionDelta[source]));
                    }
                }
                morph.Upload(mesh,10,-0.2f);
                var positions=new List<Vector4>();var normals=new List<Vector4>();
                mesh.GetUVs(3,positions);mesh.GetUVs(4,normals);
                Assert.That(positions.Count,Is.EqualTo(child.Vertices.Length));
                Assert.That(positions[30].w,Is.EqualTo(10));
                Assert.That(normals[30].w,Is.EqualTo(-0.2f));
                Assert.That(mesh.bounds,Is.EqualTo(morph.Bounds));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void Siblings_SharePositionsAndNormalsThroughoutTransition(){
            for(int face=0;face<6;face++){
                var parent=Build(new SurfaceTileKey(face,19,250000,250000));
                var left=Build(parent.Key.Child(0,0));var right=Build(parent.Key.Child(1,0));
                var a=new SurfacePatchMorph(parent,left);var b=new SurfacePatchMorph(parent,right);
                while(a.Step()){}while(b.Step()){}
                for(int step=0;step<=16;step++){
                    int i=step*17+16,j=step*17;
                    foreach(float weight in new[]{0f,0.25f,0.5f,0.75f,1f}){
                        Assert.That((Point(left,i,a.PositionDelta[i],weight)-Point(right,j,b.PositionDelta[j],weight)).Length,
                            Is.LessThan(0.000001),$"face={face}, step={step}, weight={weight}");
                        Vector4 da=a.NormalDelta[i],db=b.NormalDelta[j];
                        Vector3 na=(left.Normals[i]+new Vector3(da.x,da.y,da.z)*weight).normalized;
                        Vector3 nb=(right.Normals[j]+new Vector3(db.x,db.y,db.z)*weight).normalized;
                        Assert.That((na-nb).magnitude,Is.LessThan(1e-5));
                    }
                }
            }
        }

        [Test]
        public void ParentWeight_SplitAndMergeAreClampedComplements(){
            foreach(float time in new[]{8f,10f,10.25f,10.5f,10.75f,11f,12f}){
                float split=SurfacePatchMorph.ParentWeight(time,10,1);
                float merge=SurfacePatchMorph.ParentWeight(time,10,-1);
                Assert.That(split+merge,Is.EqualTo(1).Within(1e-6));
                Assert.That(split,Is.InRange(0,1));
                Assert.That(SurfacePatchMorph.ParentWeight(time,10,0),Is.Zero);
            }
            Assert.That(SurfacePatchMorph.ParentWeight(9,10,1),Is.EqualTo(1));
            Assert.That(SurfacePatchMorph.ParentWeight(11,10,1),Is.Zero);
            Assert.That(SurfacePatchMorph.ParentWeight(10.5f,10,1),Is.EqualTo(0.5f));
        }

        [Test]
        public void Constructor_RejectsUnrelatedOrUnfinishedPatches(){
            var parent=Build(new SurfaceTileKey(0,19,250000,250000));
            var unrelated=Build(new SurfaceTileKey(1,20,500000,500000));
            Assert.Throws<ArgumentException>(()=>new SurfacePatchMorph(parent,unrelated));
            var unfinished=new SurfacePatchBuilder(parent.Key.Child(0,0),1737400,16,new Ripple());
            Assert.Throws<ArgumentException>(()=>new SurfacePatchMorph(parent,unfinished));
        }
    }
}
