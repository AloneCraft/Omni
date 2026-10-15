using System;
using System.IO;
using NUnit.Framework;
using Omni.PlanetSurface;

namespace Omni.Asteria.Tests{
    /// <summary>空中通路の視点（AsteriaViewpoints.Walkway）が、寸法表の通路の位置・高さにあり、スパイアの方を向くことを確かめます。</summary>
    public sealed class AsteriaViewpointsTests{
        private AsteriaWorld world;
        private AsteriaLayout layout;
        private AsteriaHeightSource height;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.layout=new AsteriaLayout(this.world);
            this.height=new AsteriaHeightSource(this.world,this.layout);
        }

        [Test]
        public void WalkwayCountFollowsTheTable(){
            Assert.That(AsteriaViewpoints.WalkwayCount(this.world),Is.EqualTo(2));
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaViewpoints.Walkway(this.world,this.layout,this.height,2));
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaViewpoints.Walkway(this.world,this.layout,this.height,-1));
        }

        /// <summary>目は通路の床（名所の塔の地面から通路の高さ）の上 1.7 m、通路の真ん中（主塔の東、塔の間）にある。</summary>
        [Test]
        public void EyeStandsOnTheDeckBetweenTheTowers(){
            AsteriaNode ht=this.world.Node("landmarks","heroTower");
            AsteriaFrames.BodyFromLatLon(ht.Number("latitudeDeg"),ht.Number("longitudeDeg"),out double ux,out double uy,out double uz);
            double ground=this.height.SampleHeightMeters(new SurfaceVector(ux,uy,uz),0);
            double[] altitudes=ht.Numbers("walkwayAltitudes");
            for(int i=0;i<altitudes.Length;i++){
                AsteriaViewpoint v=AsteriaViewpoints.Walkway(this.world,this.layout,this.height,i);
                double r=Math.Sqrt(v.X*v.X+v.Y*v.Y+v.Z*v.Z);
                // 通路の真ん中は塔の中心から数百 m 東にあるので、地面の曲がりで高さが少し変わる（数 m 以内）
                Assert.That(r-this.layout.Radius-ground,Is.EqualTo(altitudes[i]+AsteriaViewpoints.EyeAboveDeck).Within(5),"通路 "+i);
                // 塔の中心から東へ通路の真ん中まで
                AsteriaFreeCameraModel.Basis(ux,uy,uz,out double ex,out double ey,out double ez,out _,out _,out _);
                double dx=v.X-ux*(this.layout.Radius+ground),dy=v.Y-uy*(this.layout.Radius+ground),dz=v.Z-uz*(this.layout.Radius+ground);
                double east=dx*ex+dy*ey+dz*ez;
                double[] footprint=ht.Numbers("footprint");
                double[] offset=ht.Child("twin").Numbers("offset"),twinFootprint=ht.Child("twin").Numbers("footprint");
                double x0=footprint[0]/2,x1=offset[0]-twinFootprint[0]/2;
                Assert.That(east,Is.InRange(x0,x1),"通路の東西の範囲");
                Assert.That(east,Is.EqualTo((x0+x1)/2).Within(2),"真ん中");
            }
        }

        /// <summary>低い通路（900 m）は主塔に遮られないよう北を向き、最も高い通路（1,600 m）はスパイアを向く。</summary>
        [Test]
        public void LowerWalkwayFacesNorthAndTheHighestFacesTheSpire(){
            AsteriaViewpoint low=AsteriaViewpoints.Walkway(this.world,this.layout,this.height,0);
            AsteriaViewpoint high=AsteriaViewpoints.Walkway(this.world,this.layout,this.height,1);
            Assert.That(low.Yaw,Is.EqualTo(0));
            Assert.That(low.Pitch,Is.LessThan(0));
            Assert.That(high.Yaw,Is.Not.EqualTo(0).Within(0.1),"スパイアは北ではない");
            Assert.That(low.Name,Does.Contain("city"));
            Assert.That(high.Name,Does.Contain("spire"));
        }

        /// <summary>最も高い通路は、前方がスパイアの中ほどへの方向と一致する。</summary>
        [Test]
        public void LooksAtTheSpire(){
            AsteriaNode cs=this.world.Node("landmarks","centralSpire");
            AsteriaFrames.BodyFromLatLon(cs.Number("latitudeDeg"),cs.Number("longitudeDeg"),out double sx,out double sy,out double sz);
            double sr=this.layout.Radius+this.height.SampleHeightMeters(new SurfaceVector(sx,sy,sz),0)+cs.Number("mainHeight")*0.5;
            AsteriaViewpoint v=AsteriaViewpoints.Walkway(this.world,this.layout,this.height,AsteriaViewpoints.WalkwayCount(this.world)-1);
            var model=new AsteriaFreeCameraModel(this.layout.Radius,AsteriaLayout.CentralCityRadius,(x,y,z)=>0,(x,y,z)=>0);
            model.Teleport(v.X,v.Y,v.Z,v.Yaw,v.Pitch);
            model.Forward(out double fx,out double fy,out double fz);
            double tx=sx*sr-v.X,ty=sy*sr-v.Y,tz=sz*sr-v.Z;
            double length=Math.Sqrt(tx*tx+ty*ty+tz*tz);
            double dot=(fx*tx+fy*ty+fz*tz)/length;
            Assert.That(dot,Is.GreaterThan(Math.Cos(0.1*Math.PI/180)),"0.1° 以内でスパイアの中ほどを向く");
            Assert.That(length,Is.InRange(50000,150000),"スパイアまでおよそ 85 km");
        }
    }
}
