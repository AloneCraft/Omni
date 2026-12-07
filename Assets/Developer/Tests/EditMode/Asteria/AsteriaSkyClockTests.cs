using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 時刻と季節（AsteriaCelestial）: 自転の回転（時角）で主星・ブラックホール・星空が一緒に回ること、デモの日の時刻表が設計書 §13 と脚本の値になること、
    /// ブラックホールが黄道の上にあり帯が黄道に沿うこと、既存の主星の置き方（SubsolarFor・探検の時刻）が保たれること。Unity を要しない。
    /// </summary>
    public sealed class AsteriaSkyClockTests{
        private AsteriaWorld world;
        private AsteriaCelestial sky;
        private double lat,lon;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.sky=new AsteriaCelestial(this.world);
            AsteriaNode hero=this.world.Node("landmarks","heroTower");
            this.lat=hero.Number("latitudeDeg");
            this.lon=hero.Number("longitudeDeg");
        }

        private static double Dot(double ax,double ay,double az,double bx,double by,double bz)=>ax*bx+ay*by+az*bz;

        /// <summary>デモの日の時刻 hours の、名所の塔から見た主星とブラックホールの中心の高度・方位（度）。主星は直下点、ブラックホールは慣性の空から回した向き。</summary>
        private void At(double hours,out double sunElevation,out double sunAzimuth,out double holeElevation,out double holeAzimuth){
            this.sky.SubsolarAtLocalTime(hours,out double sLat,out double sLon);
            AsteriaFrames.BodyFromLatLon(sLat,sLon,out double sx,out double sy,out double sz);
            AsteriaCelestial.Horizontal(this.lat,this.lon,sx,sy,sz,out sunElevation,out sunAzimuth);
            this.sky.BlackHoleInertial(out double ix,out double iy,out double iz);
            AsteriaCelestial.BodyFromInertial(this.sky.RotationDegrees(sLon),ix,iy,iz,out double bx,out double by,out double bz);
            AsteriaCelestial.Horizontal(this.lat,this.lon,bx,by,bz,out holeElevation,out holeAzimuth);
        }

        private double HoleElevation(double hours){
            this.At(hours,out _,out _,out double e,out _);
            return e;
        }

        private double SunElevation(double hours){
            this.At(hours,out double e,out _,out _,out _);
            return e;
        }

        /// <summary>f(h) が target を横切る時刻（二分法、h0 で下・h1 で上）。</summary>
        private static double Crossing(Func<double,double> f,double target,double h0,double h1){
            bool rising=f(h1)>f(h0);
            for(int i=0;i<60;i++){
                double mid=0.5*(h0+h1);
                if((f(mid)>target)==rising){h1=mid;}else{h0=mid;}
            }
            return 0.5*(h0+h1);
        }

        [Test]
        public void SunBlackHoleAndStarsTurnTogether(){
            this.sky.SunInertial(out double six,out double siy,out double siz);
            this.sky.BlackHoleInertial(out double bix,out double biy,out double biz);
            double separation=Math.Acos(Dot(six,siy,siz,bix,biy,biz));
            // 慣性の空の 1 つの星（任意の向き）
            var star=new Vector3(0.3f,-0.5f,0.81f).normalized;
            for(double hours=0;hours<24;hours+=1.75){
                this.sky.SubsolarAtLocalTime(hours,out double sLat,out double sLon);
                double rotation=this.sky.RotationDegrees(sLon);
                AsteriaFrames.BodyFromLatLon(sLat,sLon,out double sx,out double sy,out double sz);
                // 主星の天体座標の向きを慣性の空へ戻すと、時刻によらずデモの日の主星
                AsteriaCelestial.InertialFromBody(rotation,sx,sy,sz,out double ix,out double iy,out double iz);
                Assert.That(Math.Abs(ix-six)+Math.Abs(iy-siy)+Math.Abs(iz-siz),Is.LessThan(1e-9),"主星 "+hours);
                // ブラックホールの天体座標の向きと主星の離角は一定（一緒に回る）
                AsteriaCelestial.BodyFromInertial(rotation,bix,biy,biz,out double bx,out double by,out double bz);
                Assert.That(Math.Acos(Math.Clamp(Dot(sx,sy,sz,bx,by,bz),-1.0,1.0)),Is.EqualTo(separation).Within(1e-9),"離角 "+hours);
                // シェーダーの行列（天体座標 → 慣性座標）は同じ回転: 主星・ブラックホール・星を同じ角度で回す
                Matrix4x4 m=AsteriaCelestial.SkyRotation(rotation);
                Vector3 sunInertial=m.MultiplyVector(new Vector3((float)sx,(float)sy,(float)sz));
                Assert.That((sunInertial-new Vector3((float)six,(float)siy,(float)siz)).magnitude,Is.LessThan(2e-6f),"行列 "+hours);
                Vector3 holeInertial=m.MultiplyVector(new Vector3((float)bx,(float)by,(float)bz));
                Assert.That((holeInertial-new Vector3((float)bix,(float)biy,(float)biz)).magnitude,Is.LessThan(2e-6f));
                AsteriaCelestial.BodyFromInertial(rotation,star.x,star.y,star.z,out double tx,out double ty,out double tz);
                Assert.That((m.MultiplyVector(new Vector3((float)tx,(float)ty,(float)tz))-star).magnitude,Is.LessThan(2e-6f));
            }
            // 1 時間で 15° 回る（東向き。直下点は西へ動く）
            this.sky.SubsolarAtLocalTime(19.0,out _,out double lon19);
            this.sky.SubsolarAtLocalTime(20.0,out _,out double lon20);
            Assert.That(this.sky.RotationDegrees(lon20)-this.sky.RotationDegrees(lon19),Is.EqualTo(15.0).Within(1e-9));
            Assert.That(this.sky.LocalSolarTime(lon20),Is.EqualTo(20.0).Within(1e-9));
        }

        [Test]
        public void DemoDayFollowsTheScriptAndTheDesign(){
            // 主星（脚本の仮定、赤緯 +5°）: 14:00 に 60°、15:00 に 45°、16:30 に 22°、日没 18:00
            Assert.That(this.SunElevation(14.0),Is.EqualTo(60.0).Within(1.0));
            Assert.That(this.SunElevation(15.0),Is.EqualTo(45.0).Within(1.0));
            Assert.That(this.SunElevation(16.5),Is.EqualTo(22.0).Within(1.0));
            double sunset=Crossing(this.SunElevation,0.0,16.0,20.0);
            Assert.That(sunset,Is.EqualTo(18.0).Within(2.0/60.0),"日没");
            // ブラックホール（設計書 §13）: 昼は地平線の下、帯の上の端（中心から 14.8°）が 17:10 ごろ、中心が 18:10 ごろ東に昇り、19:30 に高度 約 20°
            Assert.That(this.HoleElevation(14.0),Is.EqualTo(-62.5).Within(1.5));
            Assert.That(this.HoleElevation(16.5),Is.EqualTo(-25.0).Within(1.5));
            double upperEdge=Crossing(this.HoleElevation,-14.8,15.0,20.0);
            Assert.That(upperEdge,Is.EqualTo(17.0+10.0/60.0).Within(5.0/60.0),"帯の上の端の出");
            double rise=Crossing(this.HoleElevation,0.0,15.0,21.0);
            Assert.That(rise,Is.EqualTo(18.0+10.0/60.0).Within(3.0/60.0),"中心の出");
            this.At(19.5,out double sunAt1930,out _,out double holeAt1930,out double holeAzimuth);
            Assert.That(holeAt1930,Is.EqualTo(20.0).Within(1.0),"19:30 の中心の高度");
            Assert.That(holeAzimuth,Is.InRange(90.0,100.0),"東（設計書 §17.4 の 95°）");
            Assert.That(sunAt1930,Is.LessThan(-18.0),"19:30 は主星の薄明の後");
            // 真夜中は天頂の近く（設計書の 85°）
            Assert.That(this.HoleElevation(24.0),Is.GreaterThan(80.0));
        }

        [Test]
        public void BlackHoleLiesOnTheEclipticAndTheBandFollowsIt(){
            this.sky.EclipticPole(out double px,out double py,out double pz);
            this.sky.BlackHoleInertial(out double nx,out double ny,out double nz);
            this.sky.SunInertial(out double sx,out double sy,out double sz);
            Assert.That(Dot(px,py,pz,nx,ny,nz),Is.EqualTo(0.0).Within(1e-12),"ブラックホールは黄道の上");
            Assert.That(Dot(px,py,pz,sx,sy,sz),Is.EqualTo(0.0).Within(1e-12),"主星も黄道の上");
            // 黄道の極は自転軸から 12°（寸法表 planet.axialTiltDeg）
            Assert.That(Math.Acos(pz)*180.0/Math.PI,Is.EqualTo(this.world.Node("planet").Number("axialTiltDeg")).Within(1e-9));
            // 反対側の季節: 反太陽点から 2〜13°（設計書 §13 の 2.5〜12.3°）
            double fromAntisun=180.0-Math.Acos(Dot(sx,sy,sz,nx,ny,nz))*180.0/Math.PI;
            Assert.That(fromAntisun,Is.InRange(2.0,13.0));
            Assert.That(Math.Asin(sz)*180.0/Math.PI,Is.EqualTo(AsteriaCelestial.DemoSunDeclinationDegrees).Within(1e-9));
            // 円盤の軸の像の向き: n に垂直な単位ベクトルで、黄道の極の射影（帯は黄道に沿う）
            this.sky.BlackHoleImageUp(out double ux,out double uy,out double uz);
            Assert.That(Math.Sqrt(ux*ux+uy*uy+uz*uz),Is.EqualTo(1.0).Within(1e-12));
            Assert.That(Dot(ux,uy,uz,nx,ny,nz),Is.EqualTo(0.0).Within(1e-12));
            Assert.That(Dot(ux,uy,uz,px,py,pz),Is.EqualTo(1.0).Within(1e-12));
            // 19:30 の東では帯はほぼ縦（地平線から 72° 以上。設計書 §13）。帯の向き = cross(up, n)（像の右）
            this.sky.SubsolarAtLocalTime(19.5,out _,out double sLon);
            double rotation=this.sky.RotationDegrees(sLon);
            double rx=uy*nz-uz*ny,ry=uz*nx-ux*nz,rz=ux*ny-uy*nx;
            AsteriaCelestial.BodyFromInertial(rotation,rx,ry,rz,out double bx,out double by,out double bz);
            AsteriaFrames.BodyFromLatLon(this.lat,this.lon,out double zx,out double zy,out double zz);
            // 像の中の鉛直（天頂を n に垂直な面へ射影した向き）と帯の向きの角から、像の中で帯が地平線となす角を求める
            AsteriaCelestial.BodyFromInertial(rotation,nx,ny,nz,out double hx,out double hy,out double hz);
            double zn=Dot(zx,zy,zz,hx,hy,hz);
            double vx=zx-zn*hx,vy=zy-zn*hy,vz=zz-zn*hz;
            double vl=Math.Sqrt(vx*vx+vy*vy+vz*vz);
            double bandFromHorizon=Math.Asin(Math.Abs(Dot(bx,by,bz,vx,vy,vz))/vl)*180.0/Math.PI;
            Assert.That(bandFromHorizon,Is.GreaterThan(72.0),"19:30 の帯の地平線からの角");
        }

        [Test]
        public void ExplorationTimesKeepTheSunAndTurnTheSky(){
            foreach(AsteriaTimeOfDay time in Enum.GetValues(typeof(AsteriaTimeOfDay))){
                AsteriaShading.TimeOfDaySun(time,out double elevation,out double azimuth);
                AsteriaShading.SubsolarFor(this.lat,this.lon,elevation,azimuth,out double sLat,out double sLon);
                AsteriaFrames.BodyFromLatLon(sLat,sLon,out double sx,out double sy,out double sz);
                AsteriaCelestial.Horizontal(this.lat,this.lon,sx,sy,sz,out double e,out double a);
                Assert.That(e,Is.EqualTo(elevation).Within(1e-9),time+" の主星の高度は変わらない");
                Assert.That(a,Is.EqualTo(azimuth).Within(1e-9),time+" の主星の方位は変わらない");
                this.sky.BlackHoleInertial(out double ix,out double iy,out double iz);
                AsteriaCelestial.BodyFromInertial(this.sky.RotationDegrees(sLon),ix,iy,iz,out double bx,out double by,out double bz);
                AsteriaCelestial.Horizontal(this.lat,this.lon,bx,by,bz,out double holeElevation,out _);
                // 昼はブラックホールが地平線の下、夜（主星 −20°、西北西）は東の空に昇っている
                if(time==AsteriaTimeOfDay.Day){Assert.That(holeElevation,Is.LessThan(-30.0));}
                if(time==AsteriaTimeOfDay.Night){Assert.That(holeElevation,Is.InRange(10.0,30.0));}
            }
        }
    }
}
