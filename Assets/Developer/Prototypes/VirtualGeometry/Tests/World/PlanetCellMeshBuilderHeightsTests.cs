using System;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// <see cref="PlanetCellMeshBuilder.BuildFromHeights"/>(格子の高さを配列で渡す入口)が、従来の <see cref="PlanetCellMeshBuilder.Build"/>
    /// (供給元を格子の各点でサンプルする入口)と bit 単位で同じ頂点・bounds を作ること。ストリーミングで届いた高さ、焼いた高さで Cell を作っても、
    /// 供給元から作った Cell(接地の問い合わせが使う)と食い違わない、という契約の根拠。
    /// </summary>
    public sealed class PlanetCellMeshBuilderHeightsTests{
        private const double Radius=1737400;

        /// <summary>解析的で決定的な高さ(方向だけの関数)。陰影用の高さを別に持てる版もある。</summary>
        private class AnalyticHeights:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>5000;
            public double SampleHeightMeters(double x,double y,double z,double spacingMeters){
                return 2000*Math.Sin(37.0*x+11.0*y)+1500*Math.Cos(23.0*z-5.0*x)+spacingMeters*0.001;
            }
        }

        private sealed class ShadingHeights:AnalyticHeights,IPlanetShadingHeightProvider{
            public double SampleShadingHeightMeters(double x,double y,double z,double spacingMeters)=>this.SampleHeightMeters(x,y,z,spacingMeters)+300*Math.Sin(401.0*x+3.0*z);
        }

        private static PlanetCellFrame FrameOf(PlanetCellKey key){
            Assert.That(LogicalScalar.TryFromFloat((float)Radius,out LogicalScalar radius),Is.True);
            Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out PlanetCellFrame frame),Is.True);
            return frame;
        }

        private static PlanetCellKey[] Keys(){
            PlanetCellKey deep=PlanetCellKey.Root(3);
            for(int i=0;i<12;i++){deep=deep.Child((i*5+1)&3);}
            return new[]{PlanetCellKey.Root(0),PlanetCellKey.Root(5).Child(2),PlanetCellKey.Root(2).Child(1).Child(2).Child(3),deep};
        }

        private static void AssertSame(VirtualGeometryPackedVertex[] a,VirtualGeometryPackedVertex[] b){
            Assert.That(a.Length,Is.EqualTo(b.Length));
            for(int i=0;i<a.Length;i++){
                Assert.That(a[i].Position,Is.EqualTo(b[i].Position),"position "+i);
                Assert.That(a[i].Normal,Is.EqualTo(b[i].Normal),"normal "+i);
                Assert.That(a[i].UV,Is.EqualTo(b[i].UV),"uv "+i);
            }
        }

        private static void CompareBuilds(IPlanetHeightProvider provider,bool shading){
            var builder=new PlanetCellMeshBuilder(64);
            var reference=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            foreach(PlanetCellKey key in Keys()){
                PlanetCellFrame frame=FrameOf(key);
                double spacing=Math.PI*0.5*Radius*Math.Pow(2.0,-key.Level)/64;
                var faceRange=new Vector4(0.25f,0.5f,0.125f,0);
                var viaProvider=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                Assert.That(builder.Build(in frame,Radius,provider,spacing,2.5f,faceRange,viaProvider,0,out Vector4 boundsA,out double minA,out double maxA),Is.True);

                var x=new double[count];var y=new double[count];var z=new double[count];
                reference.GridDirections(in frame,Radius,x,y,z);
                var heights=new double[count];
                var shades=shading?new double[count]:Array.Empty<double>();
                var shadingProvider=provider as IPlanetShadingHeightProvider;
                for(int i=0;i<count;i++){
                    heights[i]=provider.SampleHeightMeters(x[i],y[i],z[i],spacing);
                    if(shading){shades[i]=shadingProvider.SampleShadingHeightMeters(x[i],y[i],z[i],spacing);}
                }
                var viaHeights=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                Assert.That(reference.BuildFromHeights(in frame,Radius,heights,shades,2.5f,faceRange,viaHeights,0,out Vector4 boundsB,out double minB,out double maxB),Is.True);

                AssertSame(viaProvider,viaHeights);
                Assert.That(boundsB,Is.EqualTo(boundsA));
                Assert.That(minB,Is.EqualTo(minA));
                Assert.That(maxB,Is.EqualTo(maxA));
            }
        }

        [Test]
        public void BuildFromHeightsIsBitIdenticalToBuild(){CompareBuilds(new AnalyticHeights(),false);}

        [Test]
        public void BuildFromHeightsIsBitIdenticalToBuildWithShadingHeights(){CompareBuilds(new ShadingHeights(),true);}

        [Test]
        public void GridDirectionsAreTheDirectionsBuildAsksAbout(){
            var builder=new PlanetCellMeshBuilder(64);
            PlanetCellFrame frame=FrameOf(PlanetCellKey.Root(1).Child(3).Child(0));
            var recording=new RecordingHeights();
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            Assert.That(builder.Build(in frame,Radius,recording,100,1,new Vector4(0,0,1,0),vertices,0,out Vector4 _,out double _,out double _),Is.True);
            int count=builder.RingSide*builder.RingSide;
            Assert.That(recording.Directions.Count,Is.EqualTo(count));
            Assert.That(builder.LastSamples,Is.EqualTo(count));
            var x=new double[count];var y=new double[count];var z=new double[count];
            new PlanetCellMeshBuilder(64).GridDirections(in frame,Radius,x,y,z);
            for(int i=0;i<count;i++){
                Assert.That(recording.Directions[i].x,Is.EqualTo(x[i]));
                Assert.That(recording.Directions[i].y,Is.EqualTo(y[i]));
                Assert.That(recording.Directions[i].z,Is.EqualTo(z[i]));
            }
            Assert.That(builder.RingSide,Is.EqualTo(67));
        }

        private sealed class RecordingHeights:IPlanetHeightProvider{
            public readonly System.Collections.Generic.List<(double x,double y,double z)> Directions=new System.Collections.Generic.List<(double,double,double)>();
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z,double spacingMeters){this.Directions.Add((x,y,z));return 0;}
        }

        [Test]
        public void NonFiniteHeightsFailAndWrongSizesAreRejected(){
            var builder=new PlanetCellMeshBuilder(64);
            PlanetCellFrame frame=FrameOf(PlanetCellKey.Root(0));
            int count=builder.RingSide*builder.RingSide;
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            var heights=new double[count];
            heights[500]=double.NaN;
            Assert.That(builder.BuildFromHeights(in frame,Radius,heights,ReadOnlySpan<double>.Empty,1,Vector4.zero,vertices,0,out Vector4 _,out double _,out double _),Is.False);
            heights[500]=double.PositiveInfinity;
            Assert.That(builder.BuildFromHeights(in frame,Radius,heights,ReadOnlySpan<double>.Empty,1,Vector4.zero,vertices,0,out Vector4 _,out double _,out double _),Is.False);
            heights[500]=0;
            var shades=new double[count];shades[3]=double.NaN;
            Assert.That(builder.BuildFromHeights(in frame,Radius,heights,shades,1,Vector4.zero,vertices,0,out Vector4 _,out double _,out double _),Is.False);
            Assert.Throws<ArgumentException>(()=>builder.BuildFromHeights(in frame,Radius,new double[count-1],ReadOnlySpan<double>.Empty,1,Vector4.zero,vertices,0,out Vector4 _,out double _,out double _));
            Assert.Throws<ArgumentException>(()=>builder.BuildFromHeights(in frame,Radius,heights,new double[5],1,Vector4.zero,vertices,0,out Vector4 _,out double _,out double _));
            Assert.Throws<ArgumentOutOfRangeException>(()=>builder.BuildFromHeights(in frame,Radius,heights,ReadOnlySpan<double>.Empty,1,Vector4.zero,new VirtualGeometryPackedVertex[10],0,out Vector4 _,out double _,out double _));
        }
    }
}
