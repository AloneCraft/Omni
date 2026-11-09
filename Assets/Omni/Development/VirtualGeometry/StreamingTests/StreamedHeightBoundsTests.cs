using System;
using NUnit.Framework;
using VirtualGeometry.World;
namespace VirtualGeometry.Streaming.Tests{
    public sealed class StreamedHeightBoundsTests{
        [Test]public void ASubpixelCellDoesNotInheritTheWholeSourcePixelsHeightRange(){
            var values=new short[67*67];for(int j=0;j<67;j++)for(int i=0;i<67;i++)values[j*67+i]=(short)(100*(i-1)+200*(j-1));
            var grid=new CellHeightGrid(67,1,values,null);
            Assert.That(StreamedCubicHeightBounds.TryRange(grid,3.25,30.4,3.25001,30.40001,out double low,out double high),Is.True);
            Assert.That(low,Is.LessThanOrEqualTo(6405));Assert.That(high,Is.GreaterThanOrEqualTo(6405.003));
            Assert.That(high-low,Is.LessThan(.004),"a tiny cell must bound its parameter interval, not an entire source pixel");
        }
        [Test]public void RestrictedBezierRangesContainCubicExtremaPixelEdgesAndHalo(){
            var values=new short[67*67];for(int j=0;j<67;j++)for(int i=0;i<67;i++)values[j*67+i]=unchecked((short)(i*6173+j*9127));
            var sample=typeof(StreamedPlanetHeightProvider).GetMethod("Interpolate",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            foreach(float step in new[]{.01f,1f,1e20f})foreach(var r in new[]{new[]{-1.0,-.999999,64.999999,65.0},new[]{0.0,.00001,0.0,.00001},new[]{63.99999,64.00001,1.99999,2.00001},new[]{3.1,3.100001,7.3,7.300001},new[]{3.1,4.9,7.3,8.6},new[]{5.3,5.3,9.7,9.7}}){
                var grid=new CellHeightGrid(67,step,values,null);Assert.That(StreamedCubicHeightBounds.TryRange(grid,r[0],r[2],r[1],r[3],out double low,out double high),Is.True);
                for(int j=0;j<=24;j++)for(int i=0;i<=24;i++){
                    double u=r[0]+(r[1]-r[0])*i/24,v=r[2]+(r[3]-r[2])*j/24;
                    double h=(double)sample.Invoke(null,new object[]{grid,u,v,false});Assert.That(h,Is.InRange(low,high),$"step={step}, u={u}, v={v}");
                }
            }
        }
        [Test]public void LocalBezierRangesContainTheExactCpuSamplerWithoutNewRequests(){
            using(var rig=new StreamedGpuHeightInputTests.Rig()){
                foreach(int face in new[]{0,1,2,3,4,5})foreach(int level in new[]{6,14,26})foreach(bool boundary in new[]{false,true}){
                    ulong count=1UL<<level;var frame=StreamedGpuHeightInputTests.Frame(face,level,boundary?count/2:count/3,boundary?count/4:count/2+1);rig.Prepare(in frame,16);int pending=rig.Source.PendingQueries;
                    Assert.That(rig.Provider.TryGetHeightRange(in frame,1,out double low,out double high),Is.True);Assert.That(rig.Source.PendingQueries,Is.EqualTo(pending));
                    for(int j=0;j<=12;j++)for(int i=0;i<=12;i++){PlanetCellMeshBuilder.SpherePoint(in frame,64,1737400,i*64.0/12,j*64.0/12,out _,out _,out _,out double x,out double y,out double z);double h=rig.Provider.SampleHeightMeters(x,y,z,1);Assert.That(h,Is.InRange(low,high));}
                }
            }
        }
        [Test]public void UnloadedAndCubeBoundaryRangesRemainUnknown(){
            using(var rig=new StreamedGpuHeightInputTests.Rig()){
                var frame=StreamedGpuHeightInputTests.Frame(0,14,1234,2345);int pending=rig.Source.PendingQueries;Assert.That(rig.Provider.TryGetHeightRange(in frame,1,out _,out _),Is.False);Assert.That(rig.Source.PendingQueries,Is.EqualTo(pending));
                var root=PlanetCellKey.Root(0);Assert.That(rig.Source.GetHeightRange(in root,64,out _,out _),Is.EqualTo(PlanetCellHeightStatus.Pending));
                var edge=StreamedGpuHeightInputTests.Frame(0,14,0,2345);Assert.That(rig.Provider.TryGetHeightRange(in edge,1,out _,out _),Is.False);
            }
        }
    }
}
