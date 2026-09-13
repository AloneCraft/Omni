using System;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>局所係数キャッシュでも元のC1補間・経度周期・極冠を変えないことを検証します。</summary>
    public sealed class SphericalGridSamplerTests{
        [Test]
        public void CachedSampler_ReusesCoefficientsAndRejectsNonFiniteCoordinates(){
            int reads=0;
            var grid=new SphericalHeightGrid(32,16,(x,y)=>{reads++;return x+y*32;},512);
            var sampler=grid.CreateCachedSampler();
            reads=0;
            sampler(4.1,6.2);
            Assert.That(reads,Is.EqualTo(16));
            for(int i=0;i<100;i++){sampler(4+i*0.009,6+i*0.009);}
            Assert.That(reads,Is.EqualTo(16),"同一セルでサンプルを取り直さないこと。");
            sampler(5.1,6.2);
            Assert.That(reads,Is.EqualTo(32));
            Assert.Throws<ArgumentOutOfRangeException>(()=>sampler(double.NaN,0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>sampler(0,double.PositiveInfinity));
        }

        [Test]
        public void CachedSampler_MatchesOriginalAcrossCellsWrapAndPolarCaps(){
            var grid=new SphericalHeightGrid(32,16,(x,y)=>1500*Math.Sin(x*0.43)+700*Math.Cos(y*0.37),2200);
            var cached=grid.CreateCachedSampler();var independent=grid.CreateCachedSampler();
            double maximum=0;
            foreach(double row in new[]{-1,-0.5,-0.49,-0.25,-1e-9,0,0.5,1,5.123,14.8,15,15.25,15.5,16}){
                for(int x=-80;x<=80;x++){
                    double column=x*0.417;
                    maximum=Math.Max(maximum,Math.Abs(cached(column,row)-grid.SampleGrid(column,row)));
                    Assert.That(independent(column+11.7,3.4),Is.EqualTo(grid.SampleGrid(column+11.7,3.4)).Within(1e-8));
                }
            }
            for(int y=0;y<16;y++){
                for(int x=0;x<32;x++){Assert.That(cached(x,y),Is.EqualTo(grid.SampleGrid(x,y)));}
            }
            TestContext.WriteLine($"Cached C1 sampler max error={maximum:R} m");
            Assert.That(maximum,Is.LessThan(1e-8));
        }
    }
}
