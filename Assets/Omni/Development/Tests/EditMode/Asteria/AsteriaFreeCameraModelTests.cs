using System;
using System.IO;
using NUnit.Framework;
using Omni.PlanetSurface;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>自由カメラの計算（AsteriaFreeCameraModel）が、速度・下限の高さ・向きの約束どおりであることを確かめます。</summary>
    public sealed class AsteriaFreeCameraModelTests{
        private const double Radius=6500000;
        private AsteriaWorld world;
        private AsteriaLayout layout;
        private AsteriaHeightSource height;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.layout=new AsteriaLayout(this.world);
            this.height=new AsteriaHeightSource(this.world,this.layout);
        }

        private AsteriaFreeCameraModel Real()=>new(Radius,AsteriaLayout.CentralCityRadius,
            (x,y,z)=>this.height.SampleHeightMeters(new SurfaceVector(x,y,z),0),
            (x,y,z)=>{AsteriaFrames.BodyToLayout(x,y,z,out double lx,out double ly,out double lz);return this.layout.Distance(lx,ly,lz,this.layout.Spire);});

        /// <summary>平らな惑星（地面 0）で、都市までの距離が一定のモデル。</summary>
        private static AsteriaFreeCameraModel Flat(double cityDistance)=>new(Radius,150000,(x,y,z)=>0,(x,y,z)=>cityDistance);

        private static void PlaceAt(AsteriaFreeCameraModel m,double latitude,double longitude,double height,double yawDeg,double pitchDeg){
            AsteriaFrames.BodyFromLatLon(latitude,longitude,out double ux,out double uy,out double uz);
            AsteriaShading.DirectionFor(latitude,longitude,pitchDeg,yawDeg,out double fx,out double fy,out double fz);
            m.SyncFrom(ux*(Radius+height),uy*(Radius+height),uz*(Radius+height),fx,fy,fz);
        }

        /// <summary>向き（方位・仰角）は AsteriaShading.DirectionFor と同じ約束: SyncFrom で取り込んだ方位・仰角から、前方が同じ向きに戻る。</summary>
        [Test]
        public void ForwardMatchesTheDirectionConvention(){
            foreach((double lat,double lon,double yaw,double pitch) in new[]{(10.0,20.0,0.0,0.0),(-35.0,120.0,90.0,30.0),(60.0,-170.0,225.0,-45.0),(0.0,0.0,300.0,10.0)}){
                var m=Flat(1e9);
                PlaceAt(m,lat,lon,1000,yaw,pitch);
                m.Forward(out double x,out double y,out double z);
                AsteriaShading.DirectionFor(lat,lon,pitch,yaw,out double ex,out double ey,out double ez);
                Assert.That(x,Is.EqualTo(ex).Within(1e-9));Assert.That(y,Is.EqualTo(ey).Within(1e-9));Assert.That(z,Is.EqualTo(ez).Within(1e-9));
                Assert.That(m.Yaw*180/Math.PI,Is.EqualTo(yaw>180?yaw-360:yaw).Within(1e-6),"方位 "+lat+","+lon);
                Assert.That(m.Pitch*180/Math.PI,Is.EqualTo(pitch).Within(1e-6));
            }
        }

        /// <summary>右への入力は、北を向いていれば東へ動く（東は経度の増える向き）。</summary>
        [Test]
        public void RightMovesEastWhenFacingNorth(){
            var m=Flat(1e9);
            PlaceAt(m,0,0,100000,0,0);
            double x0=m.X,y0=m.Y,z0=m.Z;
            m.Step(1,new Vector3(1,0,0),Vector2.zero);
            AsteriaShading.DirectionFor(0,0,0,90,out double ex,out double ey,out double ez);
            double dx=m.X-x0,dy=m.Y-y0,dz=m.Z-z0;
            double len=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            Assert.That(len,Is.GreaterThan(1));
            Assert.That((dx*ex+dy*ey+dz*ez)/len,Is.EqualTo(1).Within(1e-3));
        }

        /// <summary>速度は地面からの高さに比例し、最小と最大に収まる。</summary>
        [Test]
        public void SpeedScalesWithHeightWithinLimits(){
            var m=Flat(1e9);
            Assert.That(m.Speed(0),Is.EqualTo(AsteriaFreeCameraModel.MinimumSpeed));
            Assert.That(m.Speed(1.7),Is.EqualTo(AsteriaFreeCameraModel.MinimumSpeed));
            Assert.That(m.Speed(1000),Is.EqualTo(800).Within(1e-9));
            Assert.That(m.Speed(1e6),Is.EqualTo(8e5).Within(1e-6));
            Assert.That(m.Speed(1e12),Is.EqualTo(AsteriaFreeCameraModel.MaximumSpeed));
            Assert.That(m.Speed(-5),Is.EqualTo(AsteriaFreeCameraModel.MinimumSpeed));
        }

        /// <summary>都市の外では地面から OrbitFloor（20 km）より下へ降りられない。真下への入力を続けても、その高さで止まる。</summary>
        [Test]
        public void StopsAtTheOrbitFloorOutsideTheCity(){
            var m=Flat(1e7);
            PlaceAt(m,10,20,500000,0,-89);
            for(int i=0;i<2000;i++){m.Step(0.1,new Vector3(0,-1,0),Vector2.zero,1);}
            Assert.That(m.HeightAboveGround,Is.EqualTo(AsteriaFreeCameraModel.OrbitFloor).Within(1e-3));
        }

        /// <summary>都市の中（スパイアの上）では目の高さ（1.7 m）まで降りられる。</summary>
        [Test]
        public void DescendsToEyeHeightInsideTheCity(){
            var m=Flat(1000);
            PlaceAt(m,0,0,20000,0,-89);
            for(int i=0;i<2000;i++){m.Step(0.1,new Vector3(0,-1,0),Vector2.zero,1);}
            Assert.That(m.HeightAboveGround,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-3));
        }

        /// <summary>下限は都市の縁から CityFade の幅でなめらかにつながる（途中の値、単調）。</summary>
        [Test]
        public void FloorBlendsMonotonicallyAcrossTheCityEdge(){
            double previous=-1;
            for(double d=0;d<=400000;d+=5000){
                var m=new AsteriaFreeCameraModel(Radius,150000,(x,y,z)=>0,(x,y,z)=>d);
                double f=m.FloorHeight(1,0,0);
                Assert.That(f,Is.GreaterThanOrEqualTo(previous),"距離 "+d);
                previous=f;
            }
            Assert.That(new AsteriaFreeCameraModel(Radius,150000,(x,y,z)=>0,(x,y,z)=>150000).FloorHeight(1,0,0),Is.EqualTo(AsteriaFreeCameraModel.EyeHeight));
            Assert.That(new AsteriaFreeCameraModel(Radius,150000,(x,y,z)=>0,(x,y,z)=>150000+AsteriaFreeCameraModel.CityFade).FloorHeight(1,0,0),Is.EqualTo(AsteriaFreeCameraModel.OrbitFloor));
        }

        /// <summary>地面の高さが場所で違っても、下限より下へは入らない（実際の高さ源で、都市から遠い所を水平に飛び続ける）。</summary>
        [Test]
        public void NeverGoesBelowTheFloorOverTheRealGround(){
            var m=this.Real();
            AsteriaFrames.BodyFromLatLon(10,20,out double ux,out double uy,out double uz);
            double ground=this.height.SampleHeightMeters(new SurfaceVector(ux,uy,uz),0);
            AsteriaShading.DirectionFor(10,20,0,90,out double fx,out double fy,out double fz);
            m.SyncFrom(ux*(Radius+ground+25000),uy*(Radius+ground+25000),uz*(Radius+ground+25000),fx,fy,fz);
            for(int i=0;i<3000;i++){
                m.Step(0.1,new Vector3(0,0,1),Vector2.zero,1);
                Assert.That(m.HeightAboveGround,Is.GreaterThanOrEqualTo(AsteriaFreeCameraModel.OrbitFloor-1e-3),"step "+i);
                Assert.That(double.IsFinite(m.X)&&double.IsFinite(m.Y)&&double.IsFinite(m.Z),Is.True);
            }
        }

        /// <summary>仰角は限界で止まり、方位は ±180° に巻き付く。dt 0 以下・非有限は何もしない。</summary>
        [Test]
        public void LookIsClampedAndWrapped(){
            var m=Flat(1e9);
            PlaceAt(m,0,0,100000,0,0);
            m.Step(0.01,Vector3.zero,new Vector2(0,10));
            Assert.That(m.Pitch,Is.EqualTo(AsteriaFreeCameraModel.PitchLimit));
            m.Step(0.01,Vector3.zero,new Vector2(0,-20));
            Assert.That(m.Pitch,Is.EqualTo(-AsteriaFreeCameraModel.PitchLimit));
            for(int i=0;i<100;i++){m.Step(0.01,Vector3.zero,new Vector2(0.3f,0));}
            Assert.That(Math.Abs(m.Yaw),Is.LessThanOrEqualTo(Math.PI+1e-9));
            double x=m.X;
            m.Step(0,new Vector3(0,0,1),Vector2.zero);m.Step(-1,new Vector3(0,0,1),Vector2.zero);m.Step(double.NaN,new Vector3(0,0,1),Vector2.zero);
            Assert.That(m.X,Is.EqualTo(x));
        }

        /// <summary>
        /// フレーム率によらない: 同じ水平飛行を 1 ステップと 60 ステップで進めると、ほぼ同じ位置になる。
        /// 1 回の移動が惑星の半径に比べて小さい（高さ 1 km、毎秒 800 m）場合。都市の中（下限 1.7 m）に置く（都市の外だと下限 20 km へ押し上げられて速度が変わる）。1 回の移動が大きいと、直線の 1 歩は球から離れる（接線方向）。
        /// </summary>
        [Test]
        public void MotionDoesNotDependOnTheFrameRate(){
            var a=Flat(0);var b=Flat(0);
            PlaceAt(a,0,0,1000,90,0);PlaceAt(b,0,0,1000,90,0);
            a.Step(1,new Vector3(0,0,1),Vector2.zero);
            for(int i=0;i<60;i++){b.Step(1.0/60,new Vector3(0,0,1),Vector2.zero);}
            double dx=a.X-b.X,dy=a.Y-b.Y,dz=a.Z-b.Z;
            Assert.That(Math.Sqrt(dx*dx+dy*dy+dz*dz),Is.LessThan(0.01*800),"移動距離の 1% 以内");
        }

        /// <summary>極の真上でも向きが有限で、東と北が直交する単位ベクトル。</summary>
        [Test]
        public void BasisIsDefinedAtThePoles(){
            foreach(double z in new[]{1.0,-1.0}){
                AsteriaFreeCameraModel.Basis(0,0,z,out double ex,out double ey,out double ez,out double nx,out double ny,out double nz);
                Assert.That(Math.Sqrt(ex*ex+ey*ey+ez*ez),Is.EqualTo(1).Within(1e-9));
                Assert.That(Math.Sqrt(nx*nx+ny*ny+nz*nz),Is.EqualTo(1).Within(1e-9));
                Assert.That(ex*nx+ey*ny+ez*nz,Is.EqualTo(0).Within(1e-9));
            }
        }
    }
}
