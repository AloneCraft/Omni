using System;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 平面の Cell の頂点(<see cref="PlanarCellMeshBuilder"/>)の契約。高さ 0 の平面は、旧 GPU 生成(PlaneTerrainGenerate.compute)と同じ式の値になる:
    /// 位置 ((i−N/2)·q, 0, (j−N/2)·q)、法線 +Y(符号付きの 0 を含めて bit 単位)、skirt は y を下げるだけ、UV は faceRange.xy + (i, j)·(faceRange.z/N)。
    /// </summary>
    public sealed class PlanarCellMeshBuilderTests{
        private const int Quads=64;

        private sealed class Slope:IPlanarHeightField{
            public double Gradient;
            public float MaximumAbsoluteHeightMeters=>10000;
            public double SampleHeightMeters(double x,double z,double spacing)=>Gradient*x+0.5*z;
        }

        private sealed class Broken:IPlanarHeightField{
            public float MaximumAbsoluteHeightMeters=>1;
            public double SampleHeightMeters(double x,double z,double spacing)=>double.NaN;
        }

        [Test]
        public void FlatPlaneMatchesTheClosedForm(){
            var builder=new PlanarCellMeshBuilder(Quads);
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount+7];
            const float q=256f;const float skirt=3f*q;
            var faceRange=new Vector4(0.25f,0.5f,0.125f,0);
            Assert.That(builder.Build(null,1234.0,-5678.0,q,skirt,faceRange,vertices,7,out Vector4 bounds),Is.True);
            int side=Quads+1;
            for(int j=0;j<side;j++){
                for(int i=0;i<side;i++){
                    VirtualGeometryPackedVertex v=vertices[7+j*side+i];
                    Assert.That(v.Position,Is.EqualTo(new Vector3((i-Quads*0.5f)*q,0,(j-Quads*0.5f)*q)),"position "+i+","+j);
                    Assert.That(BitConverter.SingleToInt32Bits(v.Normal.x),Is.EqualTo(0),"normal.x bits");
                    Assert.That(BitConverter.SingleToInt32Bits(v.Normal.z),Is.EqualTo(0),"normal.z bits");
                    Assert.That(v.Normal.y,Is.EqualTo(1f));
                    Assert.That(v.UV,Is.EqualTo(new Vector2(faceRange.x+i*(faceRange.z/Quads),faceRange.y+j*(faceRange.z/Quads))));
                }
            }
            // skirt: 4 辺(下、右、上、左の順)。同じ位置で y だけ下がり、法線と UV は縁の頂点と同じ。
            int grid=side*side;
            for(int t=0;t<side;t++){
                AssertSkirt(vertices,7,grid+0*side+t,t,0,side,skirt);
                AssertSkirt(vertices,7,grid+1*side+t,Quads,t,side,skirt);
                AssertSkirt(vertices,7,grid+2*side+t,t,Quads,side,skirt);
                AssertSkirt(vertices,7,grid+3*side+t,0,t,side,skirt);
            }
            float half=Quads*0.5f*q;
            Assert.That(bounds.x,Is.EqualTo(0f).Within(1e-3f));
            Assert.That(bounds.y,Is.EqualTo(-skirt*0.5f).Within(1e-3f));
            Assert.That(bounds.z,Is.EqualTo(0f).Within(1e-3f));
            Assert.That(bounds.w,Is.EqualTo(new Vector3(half,skirt*0.5f,half).magnitude).Within(1e-2f));
        }

        private static void AssertSkirt(VirtualGeometryPackedVertex[] vertices,int offset,int index,int i,int j,int side,float skirt){
            VirtualGeometryPackedVertex top=vertices[offset+j*side+i];
            VirtualGeometryPackedVertex s=vertices[offset+index];
            Assert.That(s.Position,Is.EqualTo(new Vector3(top.Position.x,top.Position.y-skirt,top.Position.z)));
            Assert.That(s.Normal,Is.EqualTo(top.Normal));
            Assert.That(s.UV,Is.EqualTo(top.UV));
        }

        [Test]
        public void SlopedPlaneHasTheAnalyticNormalAndHeights(){
            var builder=new PlanarCellMeshBuilder(Quads);
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            const float q=4f;
            var field=new Slope{Gradient=0.25};
            Assert.That(builder.Build(field,100.0,200.0,q,q,new Vector4(0,0,1,0),vertices,0,out Vector4 bounds),Is.True);
            int side=Quads+1;
            // h = 0.25·x + 0.5·z、法線 = normalize(−0.25, 1, −0.5)。
            Vector3 expected=new Vector3(-0.25f,1f,-0.5f).normalized;
            for(int j=0;j<side;j+=7){
                for(int i=0;i<side;i+=5){
                    VirtualGeometryPackedVertex v=vertices[j*side+i];
                    double x=100.0+(i-Quads*0.5)*q,z=200.0+(j-Quads*0.5)*q;
                    Assert.That(v.Position.y,Is.EqualTo((float)(0.25*x+0.5*z)).Within(1e-3f));
                    Assert.That(Vector3.Distance(v.Normal,expected),Is.LessThan(1e-5f),"normal "+i+","+j);
                }
            }
            Assert.That(bounds.w,Is.GreaterThan(0f));
        }

        [Test]
        public void NonFiniteHeightFailsTheCell(){
            var builder=new PlanarCellMeshBuilder(Quads);
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            Assert.That(builder.Build(new Broken(),0,0,1f,1f,new Vector4(0,0,1,0),vertices,0,out Vector4 _),Is.False);
        }
    }
}
