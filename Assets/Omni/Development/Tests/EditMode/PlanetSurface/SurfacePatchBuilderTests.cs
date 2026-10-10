using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.PlanetSurface.Tests{
    /// <summary>フレーム分割しても正本・面境界・生成結果が変わらないことを検証します。</summary>
    public sealed class SurfacePatchBuilderTests{
        private sealed class CountedHeight:IPlanetSurfaceHeightSource{
            public int Calls;
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z){this.Calls++;return 0;}
        }

        /// <summary>形状に細かい起伏(bump)を持つ帯域制限付きの源です。派生のShadingBumpHeightは、頂点法線用の高さ(ISurfaceShadingHeightSource)に起伏を入れません。</summary>
        private class BumpHeight:IBandLimitedSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>10;
            public double SampleHeightMeters(double x,double y,double z)=>this.SampleHeightMeters(new SurfaceVector(x,y,z),0);
            public double SampleHeightMeters(SurfaceVector direction,double spacingMeters)=>Smooth(direction)+Bump(direction);
            protected static double Smooth(SurfaceVector direction)=>200*direction.Normalized.X;
            protected static double Bump(SurfaceVector direction)=>3*System.Math.Sin(direction.Normalized.Z*1737400/7.0);
        }
        private sealed class ShadingBumpHeight:BumpHeight,ISurfaceShadingHeightSource{
            public double SampleShadingHeightMeters(SurfaceVector direction,double spacingMeters)=>Smooth(direction);
        }
        private sealed class SmoothHeight:IBandLimitedSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>10;
            public double SampleHeightMeters(double x,double y,double z)=>this.SampleHeightMeters(new SurfaceVector(x,y,z),0);
            public double SampleHeightMeters(SurfaceVector direction,double spacingMeters)=>200*direction.Normalized.X;
        }

        [Test]
        public void Step_EvaluatesAtMostOneVertexAndCannotPublishIncompleteMesh(){
            var source=new CountedHeight();
            var builder=new SurfacePatchBuilder(new SurfaceTileKey(0,20,500000,500000),1737400,16,source);
            Assert.Throws<System.InvalidOperationException>(()=>builder.CreateMesh());
            int steps=0;
            int completed=0;
            while(!builder.IsComplete){
                int before=source.Calls;
                Assert.That(builder.Step(),Is.True);
                Assert.That(source.Calls-before,Is.LessThanOrEqualTo(5));
                Assert.That(builder.CompletedSurfaceVertices,Is.GreaterThanOrEqualTo(completed));
                completed=builder.CompletedSurfaceVertices;
                steps++;
                Assert.That(steps,Is.LessThan(1000));
            }
            Assert.That(steps,Is.GreaterThan(500));
            Assert.That(builder.Step(),Is.False);
            Assert.That(builder.CompletedSurfaceVertices,Is.EqualTo(289));
            Mesh mesh=builder.CreateMesh();
            try{
                Assert.That(mesh.vertexCount,Is.EqualTo(357));
                Assert.That(mesh.bounds.size.magnitude,Is.LessThan(10),"全球標高のBounds拡張を行わないこと");
                Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord3),Is.True,
                    "transition時に頂点layoutを変更しないようmorph channelを事前準備します。");
                Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord4),Is.True);
                Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord3),Is.EqualTo(4));
                Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord4),Is.EqualTo(4));
                Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord1),Is.True,
                    "接写用の周期座標を、カメラやatlas slotに依存しない頂点属性として保持します。");
                Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1),Is.EqualTo(3));
                Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord2),Is.True,
                    "BRG登録後に詳細法線UVを追加して頂点layoutを変えないよう、未接続UV2を事前準備します。");
                Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord2),Is.EqualTo(4));
            }finally{Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void InvalidKey_IsRejectedBeforeHeightEvaluation(){
            var source=new CountedHeight();
            foreach(var key in new[]{new SurfaceTileKey(6,0,0,0),new SurfaceTileKey(0,21,0,0),
                new SurfaceTileKey(0,-1,0,0),new SurfaceTileKey(0,1,2,0),new SurfaceTileKey(0,1,0,-1)}){
                Assert.Throws<System.ArgumentOutOfRangeException>(()=>new SurfacePatchBuilder(key,1737400,16,source));
            }
            Assert.That(source.Calls,Is.Zero);
        }

        [Test]
        public void IndependentFaceEdges_HaveMatchingPositionsAndNormals(){
            const int last=(1<<20)-1;
            var source=new CountedHeight();
            var a=new SurfacePatchBuilder(new SurfaceTileKey(0,20,last,400000),1737400,16,source);
            var b=new SurfacePatchBuilder(new SurfaceTileKey(2,20,last,400000),1737400,16,source);
            while(a.Step()){}
            while(b.Step()){}
            for(int row=0;row<=16;row++){
                int index=row*17+16;
                Vector3 av=a.Vertices[index],bv=b.Vertices[index];
                SurfaceVector delta=(a.Origin+new SurfaceVector(av.x,av.y,av.z))-
                    (b.Origin+new SurfaceVector(bv.x,bv.y,bv.z));
                Assert.That(delta.Length,Is.LessThan(1e-6));
                Assert.That((a.Normals[index]-b.Normals[index]).magnitude,Is.LessThan(1e-6));
                Vector3 microDelta=a.MicroPosition[index]-b.MicroPosition[index];
                Assert.That(Mathf.Abs(microDelta.x/SurfacePatchBuilder.MicroPeriodMeters-
                    Mathf.Round(microDelta.x/SurfacePatchBuilder.MicroPeriodMeters)),Is.LessThan(1e-5));
                Assert.That(Mathf.Abs(microDelta.y/SurfacePatchBuilder.MicroPeriodMeters-
                    Mathf.Round(microDelta.y/SurfacePatchBuilder.MicroPeriodMeters)),Is.LessThan(1e-5));
                Assert.That(Mathf.Abs(microDelta.z/SurfacePatchBuilder.MicroPeriodMeters-
                    Mathf.Round(microDelta.z/SurfacePatchBuilder.MicroPeriodMeters)),Is.LessThan(1e-5),
                    "面ごとの原点が違っても周期noise上では同じ物理点に一致します。");
            }
        }

        [Test]
        public void ShadingHeightSource_NormalsUseShadingHeightAndPositionsUseShape(){
            var key=new SurfaceTileKey(0,16,32768,32768);
            SurfacePatchBuilder Build(IPlanetSurfaceHeightSource source){
                var builder=new SurfacePatchBuilder(key,1737400,16,source);
                while(builder.Step()){}
                return builder;
            }
            var plain=Build(new BumpHeight());
            var shading=Build(new ShadingBumpHeight());
            var smooth=Build(new SmoothHeight());
            {
                //形状(頂点位置)は、頂点法線用の高さを持つ源でも形状の高さのまま
                for(int i=0;i<289;i++){Assert.That((shading.Vertices[i]-plain.Vertices[i]).magnitude,Is.LessThan(1e-4f));}
            }
            {
                //頂点法線は頂点法線用の高さ(起伏なし)から求め、起伏のない源の法線と一致する
                float bumpDifference=0;
                for(int i=0;i<289;i++){
                    Assert.That((shading.Normals[i]-smooth.Normals[i]).magnitude,Is.LessThan(1e-5f));
                    bumpDifference=Mathf.Max(bumpDifference,(plain.Normals[i]-smooth.Normals[i]).magnitude);
                }
                Assert.That(bumpDifference,Is.GreaterThan(0.05f),"起伏が頂点法線に入る源と比べないと、確認になりません。");
            }
        }
    }
}
