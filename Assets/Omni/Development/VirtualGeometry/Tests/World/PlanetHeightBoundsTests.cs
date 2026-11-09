using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;
namespace VirtualGeometry.Omni.Tests{
    public sealed class PlanetHeightBoundsTests{
        private const float Radius=2439400;
        private sealed class Constant:IThreadSafePlanetHeightProvider,IPlanetHeightBoundsSource{
            public double MaximumAbsoluteHeightMeters=>10000;public double SampleHeightMeters(double x,double y,double z,double spacing)=>10000;
            public bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum){minimum=maximum=10000;return true;}
        }
        private static bool Shift(in PlanetCellFrame frame,out float shift){shift=1234.5f;return true;}
        private static PlanetCellKey Key(int face,int level){var key=PlanetCellKey.Root(face);for(int i=0;i<level;i++)key=key.Child((i*5+face)&3);return key;}
        [TestCase(8)][TestCase(16)][TestCase(64)]public void LocalNoiseBoundsContainEveryRenderedVertexIncludingSkirts(int n){
            IPlanetHeightProvider provider=PlanetNoiseShadingSource.Create(new PlanetAmplifiedHeightProvider(new PlanetAmplifiedHeightProvider(new Constant(),Radius,4000,30,.85,.1,57),Radius,32000,100,.9,2000,891),8);var ranges=(IPlanetHeightBoundsSource)provider;
            var selector=new PlanetCellSelector(Radius,12000,n,26,2,Shift);selector.HeightRange=Range;
            bool Range(in PlanetCellFrame frame,out double low,out double high)=>ranges.TryGetHeightRange(in frame,selector.QuadArc(frame.Key.Level),out low,out high);
            var builder=new PlanetCellMeshBuilder(n);var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            foreach(int face in new[]{0,1,2,3,4,5})foreach(int level in new[]{3,8,14,26}){
                var key=Key(face,level);var frame=selector.Frame(in key);Assert.That(builder.Build(in frame,Radius,provider,selector.QuadArc(level),selector.SkirtDepth(level),Vector4.zero,vertices,0,out _,out _,out _),Is.True);selector.Bounds(in key,out var center,out float radius);
                foreach(var vertex in vertices)Assert.That(Vector3.Distance(vertex.Position,center),Is.LessThanOrEqualTo(radius+1e-4f),$"N={n} face={face} L={level}");
                if(level>=14)Assert.That(radius,Is.LessThan(1200),"local radial uncertainty must not remain the global 12km amplitude");
            }
        }
        [Test]public void EquirectangularMipRangesContainDenseSamplesAtPolesAndLongitudeSeams(){
            var values=new float[128*64];for(int i=0;i<values.Length;i++)values[i]=(float)(3000*Math.Sin(i*.713)+1000*Math.Cos(i*.11));var provider=new PlanetEquirectangularHeightProvider(values,128,64,Radius);var selector=new PlanetCellSelector(Radius,4000,64,26,2);
            foreach(int face in new[]{0,1,2,3,4,5})foreach(int level in new[]{0,3,14,26})foreach(double spacing in new[]{.05,50000.0,1000000.0}){
                var key=Key(face,level);var frame=selector.Frame(in key);Assert.That(provider.TryGetHeightRange(in frame,spacing,out double low,out double high),Is.True);
                for(int j=0;j<=12;j++)for(int i=0;i<=12;i++){PlanetCellMeshBuilder.SpherePoint(in frame,64,Radius,i*64.0/12,j*64.0/12,out _,out _,out _,out double x,out double y,out double z);double h=provider.SampleHeightMeters(x,y,z,spacing);Assert.That(h,Is.InRange(low,high),$"face={face} L={level} spacing={spacing}");}
            }
        }
        [Test]public void EquirectangularRangesShrinkBelowOneSourceTexel(){
            var values=new float[64*32];for(int j=0;j<32;j++)for(int i=0;i<64;i++)values[j*64+i]=50*i+100*j;
            var provider=new PlanetEquirectangularHeightProvider(values,64,32,Radius);var selector=new PlanetCellSelector(Radius,10000,64,26,2);var key=Key(0,26);var frame=selector.Frame(in key);
            Assert.That(provider.TryGetHeightRange(in frame,.05,out double low,out double high),Is.True);
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);Assert.That(provider.SampleHeightMeters(x,y,z,.05),Is.InRange(low,high));
            Assert.That(high-low,Is.LessThan(.01),"bilinear source pixels must be restricted to the queried subpixel domain");
        }
        private sealed class Ready:IPlanetCellResidency{
            public bool IsReady(in PlanetCellKey key)=>true;public void Request(in PlanetCellKey key,float priority){}public void Touch(in PlanetCellKey key){}public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){offset=default;radius=0;return false;}
        }
        [Test]public void LocalBoundsReduceFalsePositiveSelectionForANarrowSurfaceView(){
            var global=new PlanetCellSelector(Radius,10000,64,12,2){MaximumSelectedCells=2048,TargetPixels=4};var local=new PlanetCellSelector(Radius,10000,64,12,2){MaximumSelectedCells=2048,TargetPixels=4,HeightRange=ZeroRange};
            bool ZeroRange(in PlanetCellFrame frame,out double low,out double high){low=high=0;return true;}
            L.Vector3.TryFromFloat3(new Vector3(Radius+100,0,0),out var eye);var rotation=Quaternion.LookRotation(-Vector3.right,Vector3.up);var matrix=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));var planes=GeometryUtility.CalculateFrustumPlanes(Matrix4x4.Perspective(60,1,.1f,Radius*3));
            var view=new PlanetSelectionView(in eye,global.LogicalRadius,matrix,Vector3.zero,1,planes,300,.1f,false,true);var a=new List<PlanetCellKey>();var b=new List<PlanetCellKey>();var refined=new HashSet<PlanetCellKey>();var ready=new Ready();global.Select(in view,ready,null,a,refined);local.Select(in view,ready,null,b,refined);
            TestContext.WriteLine($"global selected={a.Count}, local selected={b.Count}");Assert.That(b.Count,Is.GreaterThan(0));Assert.That(b.Count,Is.LessThan(a.Count));
        }
        [Test]public void UnknownLocalRangeKeepsOriginalBoundsExactly(){
            var selector=new PlanetCellSelector(Radius,10000,64,26,2);var key=Key(0,20);selector.Bounds(in key,out var before,out float radius);selector.HeightRange=Unknown;selector.Bounds(in key,out var after,out float afterRadius);Assert.That(after,Is.EqualTo(before));Assert.That(afterRadius,Is.EqualTo(radius));
            bool Unknown(in PlanetCellFrame frame,out double low,out double high){low=high=0;return false;}
        }
    }
}
