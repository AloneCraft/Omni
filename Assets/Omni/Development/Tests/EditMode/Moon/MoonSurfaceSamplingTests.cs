using System;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace Omni.Moon.Tests{
    /// <summary>接地の問い合わせを、独立に生成した描画メッシュの三角形と照合する。</summary>
    public sealed class MoonSurfaceSamplingTests{
        private sealed class Heights:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>3000;
            public double SampleHeightMeters(double x,double y,double z,double spacingMeters)=>-2000+30*Math.Sin(177*x+91*z)+spacingMeters*0.02;
        }

        [TestCase(0)] [TestCase(5)] [TestCase(22)] [TestCase(30)]
        public void TheSampleMatchesTheRenderedTriangleAcrossAllFaces(int level){
            const int n=8;const double radius=MoonDefinition.RadiusMeters;
            var heights=new Heights();var builder=new PlanetCellMeshBuilder(n);
            L.Scalar.TryFromDouble(radius,out L.Scalar r);
            for(int face=0;face<6;face++){
                PlanetCellKey key=PlanetCellKey.Root(face);
                for(int i=0;i<level;i++){key=key.Child((i*3+face)&3);}
                Assert.That(PlanetCellFrame.TryCreate(in key,in r,out PlanetCellFrame frame),Is.True);
                Assert.That(frame.TryWithHeightShift(-2000,out PlanetCellFrame shifted),Is.True);
                frame=shifted;
                var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                double spacing=radius*Math.PI*0.5*Math.Pow(2,-level)/n;
                Assert.That(builder.Build(in frame,radius,heights,spacing,0,Vector4.zero,vertices,0,out _,out _,out _),Is.True);
                PlanetCellMeshBuilder.SpherePoint(in frame,n,radius,2.2,3.3,out _,out _,out _,out double nx,out double ny,out double nz);
                L.Scalar.TryFromDouble(nx*radius,out L.Scalar px);L.Scalar.TryFromDouble(ny*radius,out L.Scalar py);L.Scalar.TryFromDouble(nz*radius,out L.Scalar pz);
                var point=new L.Vector3(in px,in py,in pz);
                Assert.That(PlanetMeshSurfaceSampler.TrySample(in frame,radius,n,heights,default,in point,out double actual),Is.True,"face "+face);
                // 生成済み全meshの当該三角形に対して、原点からのplane交点を別の表現で計算する。
                frame.Origin.X.TryToDouble(out double ox);frame.Origin.Y.TryToDouble(out double oy);frame.Origin.Z.TryToDouble(out double oz);
                Vector3 a=vertices[3*(n+1)+2].Position,b=vertices[4*(n+1)+2].Position,c=vertices[3*(n+1)+3].Position;
                var ab=new PlanetDouble3(b.x-a.x,b.y-a.y,b.z-a.z);var ac=new PlanetDouble3(c.x-a.x,c.y-a.y,c.z-a.z);
                PlanetDouble3 normal=PlanetDouble3.Cross(ab,ac);
                double expected=PlanetDouble3.Dot(normal,new PlanetDouble3(ox+a.x,oy+a.y,oz+a.z))/PlanetDouble3.Dot(normal,new PlanetDouble3(nx,ny,nz))-radius;
                Assert.That(actual,Is.EqualTo(expected).Within(2e-6),"face "+face);
            }
        }

        [Test]
        public void ACoarseMeshAndTheFullBandwidthFieldAreDifferentSurfaces(){
            const double radius=MoonDefinition.RadiusMeters;
            L.Scalar.TryFromDouble(radius,out L.Scalar r);PlanetCellKey key=PlanetCellKey.Root(0);
            Assert.That(PlanetCellFrame.TryCreate(in key,in r,out PlanetCellFrame frame),Is.True);
            PlanetCellMeshBuilder.SpherePoint(in frame,8,radius,2.2,3.3,out _,out _,out _,out double nx,out double ny,out double nz);
            L.Scalar.TryFromDouble(nx*radius,out L.Scalar x);L.Scalar.TryFromDouble(ny*radius,out L.Scalar y);L.Scalar.TryFromDouble(nz*radius,out L.Scalar z);
            var point=new L.Vector3(in x,in y,in z);
            Assert.That(PlanetMeshSurfaceSampler.TrySample(in frame,radius,8,PlanetZeroHeightProvider.Instance,default,in point,out double meshHeight),Is.True);
            Assert.That(meshHeight,Is.LessThan(-1),"曲面の間を結ぶ実三角形は、解析的な球面の内側にある");
        }
    }
}
