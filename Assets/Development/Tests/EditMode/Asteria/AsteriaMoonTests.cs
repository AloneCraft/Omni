using System;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>衛星の軌道（AsteriaMoon）と地形の規則（AsteriaMoonTerrain、AsteriaMoonHeightSource）が寸法表どおりであることを確かめます。</summary>
    public sealed class AsteriaMoonTests{
        private AsteriaWorld world;
        private AsteriaMoon[] moons;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.moons=AsteriaMoon.Read(this.world);
        }

        [Test]
        public void MoonsAreNumberedInTableOrder(){
            Assert.That(this.moons.Length,Is.EqualTo(2));
            Assert.That(this.moons[0].Id,Is.EqualTo("serena"));
            Assert.That(this.moons[0].Body,Is.EqualTo(1));
            Assert.That(this.moons[1].Id,Is.EqualTo("noctis"));
            Assert.That(this.moons[1].Body,Is.EqualTo(2));
        }

        /// <summary>円軌道: 惑星からの距離は常に軌道半径、1 周期で元の位置、軌道の面の傾きは寸法表の値。</summary>
        [Test]
        public void OrbitsAreCircularPeriodicAndInclined(){
            foreach(AsteriaMoon moon in this.moons){
                moon.Position(0,out double x0,out double y0,out double z0);
                moon.Position(moon.PeriodSeconds*0.25,out double x1,out double y1,out double z1);
                moon.Position(moon.PeriodSeconds,out double x2,out double y2,out double z2);
                Assert.That(Math.Sqrt(x0*x0+y0*y0+z0*z0),Is.EqualTo(moon.SemiMajorAxis).Within(1e-3),moon.Id);
                Assert.That(Math.Sqrt(x1*x1+y1*y1+z1*z1),Is.EqualTo(moon.SemiMajorAxis).Within(1e-3),moon.Id);
                Assert.That(x2,Is.EqualTo(x0).Within(1e-2));Assert.That(y2,Is.EqualTo(y0).Within(1e-2));Assert.That(z2,Is.EqualTo(z0).Within(1e-2));
                // 軌道の面の法線（天体座標の +Z が北）と北極のなす角が傾き
                double nx=y0*z1-z0*y1,ny=z0*x1-x0*z1,nz=x0*y1-y0*x1;
                double n=Math.Sqrt(nx*nx+ny*ny+nz*nz);
                double inclination=Math.Acos(Math.Abs(nz)/n)*180/Math.PI;
                Assert.That(inclination,Is.EqualTo(moon.InclinationDeg).Within(1e-6),moon.Id);
            }
        }

        [Test]
        public void TerrainFollowsTheTable(){
            var serena=new AsteriaMoonTerrain(this.moons[0],this.world.Seed);
            var noctis=new AsteriaMoonTerrain(this.moons[1],this.world.Seed);
            Assert.That(serena.Icy,Is.True);
            Assert.That(noctis.Icy,Is.False);
            Assert.That(serena.Moon.Radius/serena.RiftFrequency,Is.EqualTo(60000).Within(1e-6),"裂谷の間隔");
            double largest=0;
            for(int k=0;k<AsteriaMoonTerrain.BasinCount;k++){
                noctis.Basin(k,out double x,out double y,out double z,out double radius);
                Assert.That(x*x+y*y+z*z,Is.EqualTo(1).Within(1e-9));
                Assert.That(radius,Is.InRange(20000.0,80000.0),"直径は 40〜160 km");
                largest=Math.Max(largest,radius);
            }
            noctis.Basin(0,out _,out _,out _,out double first);
            Assert.That(first,Is.EqualTo(largest),"0 番が最大（採掘の段丘を置く）");
        }

        /// <summary>高さは有限で、上限（MaximumAbsoluteHeightMeters）の中。裂谷と盆地が実際に地形をへこませる。</summary>
        [Test]
        public void HeightsAreFiniteBoundedAndCarved(){
            var rng=new Random(5);
            foreach(AsteriaMoon moon in this.moons){
                var source=new AsteriaMoonHeightSource(new AsteriaMoonTerrain(moon,this.world.Seed));
                double min=double.MaxValue,max=double.MinValue;
                for(int i=0;i<4000;i++){
                    double z=rng.NextDouble()*2-1,lon=rng.NextDouble()*2*Math.PI,c=Math.Sqrt(1-z*z);
                    double h=source.SampleHeightMeters(c*Math.Cos(lon),c*Math.Sin(lon),z);
                    Assert.That(double.IsFinite(h),Is.True);
                    Assert.That(Math.Abs(h),Is.LessThanOrEqualTo(source.MaximumAbsoluteHeightMeters),moon.Id);
                    min=Math.Min(min,h);max=Math.Max(max,h);
                }
                Assert.That(min,Is.LessThan(-1800),moon.Id+" に深い谷・盆地がある");
                Assert.That(max,Is.GreaterThan(0),moon.Id);
            }
        }
    }
}
