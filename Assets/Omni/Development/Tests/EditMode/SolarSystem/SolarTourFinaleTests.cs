using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 8惑星ツアーの土星の区間と最後の演出（全景 → 拡大したまま太陽へ寄る → 実寸へ縮む）の純粋な計算。
    /// 拡大しても天体の大小関係が入れ替わらないこと（2026-11-12 のユーザー指示）、実寸へ正確に戻ること、衛星が親に埋もれないこと、
    /// 土星の区間が環の面を横切って始点へ戻ること、全景が軌道を画面に収めること、ツアーの基準尺が以前の2倍であることを確かめる。
    /// </summary>
    public sealed class SolarTourFinaleTests{
        private static readonly double SunRadius=SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X;
        private static readonly double Au=PlanetEphemeris.AstronomicalUnitMeters;

        [Test]
        public void TourIsTwiceTheFormerReferenceLength(){
            // 以前は 8 惑星 × (4 + 7 + 1 + 3) − 3 = 117 秒。
            Assert.That(SolarSystemDirector.ExplorationTourSeconds,Is.EqualTo(2*117).Within(1e-9));
        }

        [Test]
        public void EnlargementKeepsTheSizeOrderOfEveryBody(
            [Values(1e11,3e12,9e12)]double distance,[Values(0,.01,.3,.7,1)]double weight){
            double tanHalf=Math.Tan(30*Math.PI/180);
            double sunTarget=SolarTourFinale.SunDisplayRadius(distance,tanHalf);
            foreach(SolarBody a in SolarBodies.All){
                foreach(SolarBody b in SolarBodies.All){
                    double ra=SolarSystemEphemeris.RadiiMeters(a).X,rb=SolarSystemEphemeris.RadiiMeters(b).X;
                    if(!(ra>rb)){continue;}
                    double da=SolarTourFinale.Blend(ra,SolarTourFinale.DisplayRadius(ra,SunRadius,sunTarget),weight);
                    double db=SolarTourFinale.Blend(rb,SolarTourFinale.DisplayRadius(rb,SunRadius,sunTarget),weight);
                    Assert.That(da,Is.GreaterThan(db),a+" must stay larger than "+b);
                    Assert.That(db,Is.GreaterThanOrEqualTo(rb),b+" must never shrink below its true radius");
                }
            }
        }

        [Test]
        public void WeightZeroIsExactlyTheTrueRadius(){
            foreach(SolarBody body in SolarBodies.All){
                double radius=SolarSystemEphemeris.RadiiMeters(body).X;
                Assert.That(SolarTourFinale.Blend(radius,radius*5000,0),Is.EqualTo(radius));
                Assert.That(SolarTourFinale.Blend(radius,radius*5000,-1),Is.EqualTo(radius));
            }
        }

        [Test]
        public void EnlargedBodiesBecomeVisibleInTheOverviewWithoutTheSunSwallowingMercury(){
            double tanHalf=Math.Tan(30*Math.PI/180);
            double distance=SolarTourFinale.FitDistance(30.07*Au,60,16.0/9.0);
            double sunTarget=SolarTourFinale.SunDisplayRadius(distance,tanHalf);
            Assert.That(sunTarget,Is.LessThanOrEqualTo(SolarTourFinale.SunMercuryOrbitFraction*SolarTourFinale.MercurySemiMajorAxisMeters*(1+1e-12)));
            // 縦 1080 画素の画面で、最も小さい惑星（水星）も直径 2 画素以上になる。
            double pixel=distance*tanHalf/540;
            double mercury=SolarTourFinale.DisplayRadius(SolarSystemEphemeris.RadiiMeters(SolarBody.Mercury).X,SunRadius,sunTarget);
            Assert.That(2*mercury/pixel,Is.GreaterThan(2));
        }

        [Test]
        public void SatellitesStayOutsideTheirEnlargedParent(){
            double tanHalf=Math.Tan(30*Math.PI/180);
            double sunTarget=SolarTourFinale.SunDisplayRadius(5e12,tanHalf);
            foreach(SolarBody moon in SolarBodies.All){
                if(!SolarBodies.IsSatellite(moon)){continue;}
                SolarBody parent=SolarBodies.Parent(moon);
                double parentRadius=SolarSystemEphemeris.RadiiMeters(parent).X,moonRadius=SolarSystemEphemeris.RadiiMeters(moon).X;
                double parentDisplay=SolarTourFinale.DisplayRadius(parentRadius,SunRadius,sunTarget),moonDisplay=SolarTourFinale.DisplayRadius(moonRadius,SunRadius,sunTarget);
                // 実際の距離は親の半径の数倍〜数十倍。最も近いもの(フォボス約2.8倍)から遠いもの(カリスト約26倍)まで。
                foreach(double ratio in new[]{2.8,6.0,26.0,60.0}){
                    double distance=parentRadius*ratio;
                    Assert.That(SolarTourFinale.SatelliteDistance(distance,parentRadius,parentRadius),Is.EqualTo(distance),"no spread at true size");
                    double spread=SolarTourFinale.SatelliteDistance(distance,parentRadius,parentDisplay);
                    Assert.That(spread,Is.GreaterThanOrEqualTo(distance));
                    Assert.That(spread,Is.GreaterThan(parentDisplay+moonDisplay),moon+" must not be buried in "+parent);
                }
            }
        }

        [Test]
        public void SaturnRingPassReturnsToItsStartAndCrossesTheRingPlane(){
            double radius=SolarSystemEphemeris.RadiiMeters(SolarBody.Saturn).X;
            var start=new Double3(.4,.3,1).Normalized*(9*radius);
            Assert.That((SolarTourFinale.SaturnRingOffset(start,0)-start).Length,Is.EqualTo(0));
            Assert.That((SolarTourFinale.SaturnRingOffset(start,1)-start).Length,Is.EqualTo(0));
            bool above=false,below=false;double nearest=double.MaxValue;Double3 previous=start;
            for(int i=1;i<=500;i++){
                Double3 p=SolarTourFinale.SaturnRingOffset(start,i/500.0);
                above|=p.Y>radius;below|=p.Y<-radius;nearest=Math.Min(nearest,p.Length);
                // 連続(1/500 の刻みで半径の半分より大きく飛ばない)。
                Assert.That((p-previous).Length,Is.LessThan(.5*radius));previous=p;
            }
            Assert.That(above&&below,"the pass must show the rings from above and below");
            // 環の外縁(約 2.3R)より外を回る。
            Assert.That(nearest,Is.GreaterThan(5*radius));
        }

        [Test]
        public void OverviewFramesTheWholeOrbit([Values(40,60,75)]double fov,[Values(1.0,16.0/9.0,2.4)]double aspect){
            double orbit=30.07*Au;
            double distance=SolarTourFinale.FitDistance(orbit,fov,aspect);
            double elevation=SolarTourFinale.ElevationDegrees*Math.PI/180;
            var camera=new Double3(0,Math.Sin(elevation),Math.Cos(elevation))*distance;
            Double3 forward=(-camera).Normalized,right=Double3.Cross(new Double3(0,1,0),forward).Normalized,up=Double3.Cross(forward,right);
            double tanV=Math.Tan(fov*Math.PI/360),tanH=tanV*aspect;
            for(int i=0;i<360;i++){
                double a=i*Math.PI/180;
                Double3 v=new Double3(Math.Cos(a)*orbit,0,Math.Sin(a)*orbit)-camera;
                double z=Double3.Dot(v,forward);
                Assert.That(z,Is.GreaterThan(0));
                Assert.That(Math.Abs(Double3.Dot(v,right)/z),Is.LessThan(tanH));
                Assert.That(Math.Abs(Double3.Dot(v,up)/z),Is.LessThan(tanV));
            }
        }
    }
}
