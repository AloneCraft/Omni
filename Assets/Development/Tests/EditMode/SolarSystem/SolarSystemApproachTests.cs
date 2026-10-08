using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 「近づく」演出（<see cref="SolarSystemApproach"/>）の検査。止まる高さでは画像の 1 テクセルがちょうど画面の 1 画素に当たり、
    /// 降下の間はそれより近づかない（= 1 テクセルを 1 画素より大きく引き伸ばさない）ことを確かめます。
    /// </summary>
    public sealed class SolarSystemApproachTests{
        private const double MarsRadius=3396200;
        private const double Fov=50;
        private const int Height=1080;

        [Test]
        public void OneTexelFillsOnePixelAtTheStopAltitude(){
            double stop=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,Height);
            double texel=2*Math.PI*MarsRadius/8192;
            Assert.That(SolarSystemApproach.PixelFootprintMeters(stop,Fov,Height),Is.EqualTo(texel).Within(1e-9).Percent);
            Assert.That(stop,Is.InRange(2.0e6,4.0e6),"火星の 8192 画素の地図・縦 1080 画素・視野 50° では高さ約 3,000 km で 1:1");
        }

        [Test]
        public void ALowerLoadedMipStopsHigher(){
            double full=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,Height);
            double half=SolarSystemApproach.StopAltitudeMeters(MarsRadius,4096,Fov,Height);
            double quarter=SolarSystemApproach.StopAltitudeMeters(MarsRadius,2048,Fov,Height);
            Assert.That(half,Is.EqualTo(full*2).Within(1e-9).Percent);
            Assert.That(quarter,Is.EqualTo(full*4).Within(1e-9).Percent);
        }

        [Test]
        public void ANarrowerViewOrTallerScreenStopsLater(){
            double wide=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,60,Height);
            double narrow=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,30,Height);
            Assert.That(narrow,Is.GreaterThan(wide),"視野が狭いほど 1 画素の見込み角が小さく、より高い所で 1:1 になる");
            double tall=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,2160);
            Assert.That(tall,Is.EqualTo(SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,1080)*2).Within(1e-9).Percent,"4K では画素が半分の大きさなので高さが倍");
        }

        [Test]
        public void TheStopAltitudeNeverGoesBelowTheCameraFloor(){
            double stop=SolarSystemApproach.StopAltitudeMeters(MarsRadius,1<<24,Fov,Height);
            Assert.That(stop,Is.GreaterThanOrEqualTo(MarsRadius*SolarSystemApproach.MinimumAltitudeFraction*(1-1e-9)));
            Assert.That(SolarSystemApproach.MinimumAltitudeFraction,Is.GreaterThan(0.02),"カメラの最低高度（半径の 2%）より上");
        }

        [Test]
        public void TheDescentIsMonotonicEndsAtTheStopAndNeverMagnifiesBeyondOneToOne(){
            double stop=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,Height);
            double texel=2*Math.PI*MarsRadius/8192;
            Double3 center=new Double3(2.2e11,0,1.1e11);
            Double3 sunward=(-center).Normalized;
            double previous=double.MaxValue;
            double step=SolarSystemApproach.DurationSeconds/400;
            Double3 last=Double3.Zero;
            for(double t=0;t<=SolarSystemApproach.DurationSeconds+1;t+=step){
                Double3 camera=SolarSystemApproach.Evaluate(t,center,sunward,MarsRadius,stop);
                double distance=(camera-center).Length;
                Assert.That(distance,Is.LessThanOrEqualTo(previous+1e-6),"距離は単調に縮む t="+t);
                Assert.That(distance,Is.GreaterThanOrEqualTo((MarsRadius+stop)*(1-1e-9)),"止まる高さより低くならない t="+t);
                Assert.That(SolarSystemApproach.PixelFootprintMeters(distance-MarsRadius,Fov,Height),Is.GreaterThanOrEqualTo(texel*(1-1e-9)),"1 テクセルを 1 画素より大きく引き伸ばさない t="+t);
                previous=distance;last=camera;
            }
            Assert.That((last-center).Length,Is.EqualTo(MarsRadius+stop).Within(1e-9).Percent,"終点で止まる");
            Assert.That((SolarSystemApproach.Evaluate(0,center,sunward,MarsRadius,stop)-center).Length,
                Is.EqualTo(SolarSystemApproach.StartDistanceMeters(MarsRadius,stop)).Within(1e-9).Percent);
        }

        [Test]
        public void TheCameraStaysOnTheSunlitSideAndSettlesWithoutJumps(){
            double stop=SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,Height);
            Double3 center=new Double3(-1.5e11,0,0);
            Double3 sunward=(-center).Normalized;
            Double3 previous=SolarSystemApproach.Evaluate(0,center,sunward,MarsRadius,stop);
            double maxStepRatio=0;
            for(double t=0.04;t<=SolarSystemApproach.DurationSeconds;t+=0.04){
                Double3 camera=SolarSystemApproach.Evaluate(t,center,sunward,MarsRadius,stop);
                Assert.That(Double3.Dot((camera-center).Normalized,sunward),Is.GreaterThan(0.25),"太陽の側（昼の面）にいる（始めは位相角 70°・仰角 30° で cos70°·cos30° ≈ 0.30）t="+t);
                maxStepRatio=Math.Max(maxStepRatio,(camera-previous).Length/(previous-center).Length);
                previous=camera;
            }
            Assert.That(maxStepRatio,Is.LessThan(0.08),"0.04 秒あたりの移動は距離の 8% 未満（跳ばない）");
        }

        [Test]
        public void ADistantBodyStartsAtLeastTwiceAsFarAsItStops(){
            // 低解像度の天体（停止距離が半径の数倍）でも、降下の始まりは停止距離の 2.5 倍以上。
            double stop=SolarSystemApproach.StopAltitudeMeters(71492000,2048,Fov,Height);
            double start=SolarSystemApproach.StartDistanceMeters(71492000,stop);
            Assert.That(start,Is.GreaterThanOrEqualTo((71492000+stop)*SolarSystemApproach.MinimumRatio*(1-1e-9)));
        }

        [Test]
        public void InvalidArgumentsAreRejected(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarSystemApproach.StopAltitudeMeters(0,8192,Fov,Height));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarSystemApproach.StopAltitudeMeters(MarsRadius,0,Fov,Height));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,0,Height));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarSystemApproach.StopAltitudeMeters(MarsRadius,8192,Fov,0));
        }
    }
}
