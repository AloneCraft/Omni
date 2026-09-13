using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>細LODの辺が粗LODの実メッシュと一致することを検証します。</summary>
    public sealed class SurfacePatchSamplerTests{
        private sealed class RippleHeight:IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>3;
            public double SampleHeightMeters(double x,double y,double z)=>
                2*Math.Sin(z*1737400*3)+0.1*Math.Cos(x*1737400*2);
        }

        [Test]
        public void NeighbourRefinement_RestoresNaturalEdgesWithoutAccumulatedDeformation(){
            var source=new RippleHeight();
            var fine=new SurfacePatchBuilder(new SurfaceTileKey(0,20,500000,500000),1737400,16,source);
            var coarse=new SurfacePatchBuilder(new SurfaceTileKey(0,19,249999,250000),1737400,16,source);
            while(fine.Step()){}
            while(coarse.Step()){}
            var vertices=(Vector3[])fine.Vertices.Clone();
            var normals=(Vector3[])fine.Normals.Clone();
            var tangents=(Vector4[])fine.Tangents.Clone();
            SurfacePatchSampler.StitchEdge(fine,coarse,3);
            fine.RestoreEdges();
            Assert.That(fine.Vertices,Is.EqualTo(vertices));
            Assert.That(fine.Normals,Is.EqualTo(normals));
            Assert.That(fine.Tangents,Is.EqualTo(tangents));
        }

        [Test]
        public void CubeFaceEdge_MatchesCoarseNeighbourAcrossFaceBoundary(){
            var source=new RippleHeight();
            var fine=new SurfacePatchBuilder(new SurfaceTileKey(0,20,(1<<20)-1,500000),1737400,16,source);
            var coarse=new SurfacePatchBuilder(new SurfaceTileKey(2,19,(1<<19)-1,250000),1737400,16,source);
            while(fine.Step()){}
            while(coarse.Step()){}
            SurfacePatchSampler.StitchEdge(fine,coarse,1);
            for(int step=0;step<=16;step++){
                int index=SurfacePatchBuilder.EdgeVertex(1,step,16);
                double row=step*0.5;
                int a=(int)Math.Floor(row)*17+16,b=a+17;
                float weight=(float)(row-Math.Floor(row));
                Vector3 point=Vector3.Lerp(coarse.Vertices[a],coarse.Vertices[b],weight);
                Vector3 actual=fine.Vertices[index];
                SurfaceVector difference=coarse.Origin+new SurfaceVector(point.x,point.y,point.z)-
                    fine.Origin-new SurfaceVector(actual.x,actual.y,actual.z);
                Assert.That(difference.Length,Is.LessThan(1e-6),$"cube edge vertex {step}");
            }
        }

        [Test]
        public void FineWestEdge_MatchesCoarseEastPolylineIncludingNormals(){
            var source=new RippleHeight();
            var fine=new SurfacePatchBuilder(new SurfaceTileKey(0,20,500000,500000),1737400,16,source);
            var coarse=new SurfacePatchBuilder(new SurfaceTileKey(0,19,249999,250000),1737400,16,source);
            while(fine.Step()){}
            while(coarse.Step()){}
            SurfacePatchSampler.StitchEdge(fine,coarse,3);
            for(int step=0;step<=16;step++){
                int index=SurfacePatchBuilder.EdgeVertex(3,step,16);
                double row=(16-step)*0.5;
                int a=(int)Math.Floor(row)*17+16,b=a+17;
                float weight=(float)(row-Math.Floor(row));
                Vector3 point=Vector3.Lerp(coarse.Vertices[a],coarse.Vertices[b],weight);
                Vector3 actual=fine.Vertices[index];
                SurfaceVector difference=coarse.Origin+new SurfaceVector(point.x,point.y,point.z)-
                    fine.Origin-new SurfaceVector(actual.x,actual.y,actual.z);
                Assert.That(difference.Length,Is.LessThan(1e-6),$"edge vertex {step}");
                Vector3 normal=Vector3.Lerp(coarse.Normals[a],coarse.Normals[b],weight).normalized;
                Assert.That((normal-fine.Normals[index]).magnitude,Is.LessThan(1e-5));
            }
        }
    }
}
