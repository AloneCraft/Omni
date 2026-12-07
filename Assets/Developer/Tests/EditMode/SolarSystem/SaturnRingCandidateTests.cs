using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using L=Omni.Logical;
namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystem土星2回目の環経由候補を外部位置・状態で検証する。</summary>
    public sealed class SaturnRingCandidateTests{
        [SetUp]public void BeginDeterministicAppearance(){SaturnRingAppearance.Reset();}
        [TearDown]public void RestoreAppearance(){SaturnRingAppearance.Reset();}
        private sealed class Fixture:SolarSystemCameraController.IBodyState,ISolarBodyFrames{
            public double Angle;
            public L.Vector3 Position(SolarBody body)=>SolarSystemMath.Vector((int)body*1e11,0,0);
            public double BodyRadius=1e6;
            public double Radius(SolarBody body)=>BodyRadius;
            public Matrix3 BodyToWorld(SolarBody body){double c=Math.Cos(Angle),s=Math.Sin(Angle);return new Matrix3(c,0,s,0,1,0,-s,0,c);}
        }
        [Test]
        public void ExplicitGasCloudPoseSurvivesIdleUpdateAndRestore(){
            var fixture=new Fixture{BodyRadius=60000000};var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(60030000,0,0),fixture);
            var before=camera.Position;var saved=camera.Save();camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/60},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,before).Length,Is.LessThan(.1),"cloud-top placement moved on idle");
            camera.Restore(saved);camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/60},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,before).Length,Is.LessThan(.1),"restored cloud-top placement moved");
        }
        [TestCase(30)][TestCase(60)][TestCase(120)]
        public void RingAndGasEachUseFifteenSecondsAndFinishInsideClouds(int fps){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,fixture.BodyToWorld(SolarBody.Saturn)*new Double3(0,0,-7e6),fixture);
            var start=camera.Position;var rotation=camera.Rotation;
            var trace=new List<string>{"fps,time,x,y,z,vx,vy,vz,ax,ay,az"};var tracePosition=new Double3(0,0,-7e6);var traceVelocity=Double3.Zero;
            camera.TravelViaSaturnRing(1e8,fixture);
            Assert.That(camera.Position,Is.EqualTo(start));Assert.That(camera.Rotation,Is.EqualTo(rotation));
            Double3 previous=default,last=default;double total=0;bool have=false,hasLast=false;
            for(int i=1;i<=30*fps;i++){
                camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/fps},fixture);
                Double3 local=fixture.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn));
                var velocity=(local-tracePosition)*fps;var acceleration=(velocity-traceVelocity)*fps;
                trace.Add(FormattableString.Invariant($"{fps},{(double)i/fps:R},{local.X:R},{local.Y:R},{local.Z:R},{velocity.X:R},{velocity.Y:R},{velocity.Z:R},{acceleration.X:R},{acceleration.Y:R},{acceleration.Z:R}"));tracePosition=local;traceVelocity=velocity;
                Assert.That(double.IsFinite(local.Length),Is.True);Assert.That(local.Length,Is.GreaterThanOrEqualTo(.94e6-.01));
                double t=(double)i/fps;
                if(hasLast&&t>=7.1&&t<=10.9)
                    Assert.That((local-last).Length*fps,Is.InRange(29.5,30.5),$"near-ring speed at {t}");
                last=local;hasLast=true;
                if(t>=7.1&&t<=10.9){
                    if(have){double distance=(local-previous).Length;total+=distance;}
                    previous=local;have=true;
                    Assert.That(local.Y,Is.EqualTo(24).Within(.1));
                }
            }
            Assert.That(total,Is.InRange(110,120));
            Directory.CreateDirectory("TestResults/SaturnRingDistance/Trajectories");File.WriteAllLines("TestResults/SaturnRingDistance/Trajectories/ring-"+fps+".csv",trace);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=.01f},fixture);
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Follow));
            Assert.That(SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn)).Length,Is.EqualTo(.95e6).Within(.1));
        }
        [Test]public void FreeFlightSlowsNearRingAndRemainsFastAwayFromIt(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(1e8,24,0),fixture);
            camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);
            var before=camera.Position;
            camera.Update(new SolarSystemInputSnapshot{Move=Vector3.forward,DeltaTime=1},fixture);
            double nearby=SolarSystemMath.Difference(camera.Position,before).Length;
            Assert.That(nearby,Is.InRange(.1,5.1));
            camera.PlaceRelative(SolarBody.Saturn,new Double3(1e8,100000,0),fixture);
            camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);before=camera.Position;
            camera.Update(new SolarSystemInputSnapshot{Move=Vector3.forward,DeltaTime=.01f},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,before).Length,Is.GreaterThan(10));
        }
        [TestCase(30)][TestCase(60)][TestCase(120)]
        public void DistantArrivalBrakesBeforeFourSecondBoundary(int fps){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(0,0,-7e6),fixture);camera.TravelViaSaturnRing(1e8,fixture);
            var last=camera.Position;double previousSpeed=double.NaN;
            for(int i=1;i<=4*fps;i++){
                camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/fps},fixture);
                double speed=SolarSystemMath.Difference(camera.Position,last).Length*fps;last=camera.Position;
                if((double)i/fps>=3.9){
                    Assert.That(speed,Is.InRange(70,110),$"near-boundary speed at {(double)i/fps:F3}s");
                    if(double.IsFinite(previousSpeed))Assert.That(Math.Abs(speed-previousSpeed),Is.LessThan(5),"visible frame-to-frame speed jump");
                    previousSpeed=speed;
                }
            }
        }
        [TestCase(7)][TestCase(11)][TestCase(12)][TestCase(15)][TestCase(18)][TestCase(26)]
        public void PhaseBoundariesKeepPositionAndVelocityContinuous(double time){
            const double epsilon=.0001,radius=60000000,ring=100000000;
            Double3 Sample(double t)=>SolarGasCinematicPath.AfterEntry(t,radius,ring,.3);
            var p=Sample(time);var left=(p-Sample(time-epsilon))*(1/epsilon);var right=(Sample(time+epsilon)-p)*(1/epsilon);
            Assert.That((Sample(time+epsilon)-Sample(time-epsilon)).Length,Is.LessThan(100));
            Assert.That((right-left).Length,Is.LessThan(4),"Boundary velocity discontinuity");
        }
        [TestCase(30)][TestCase(60)][TestCase(120)]
        public void FastOrbitCompletesHalfTurnBeforeEnteringGasAndDoesNotExtendWithQuality(int fps){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(0,0,-7e6),fixture);camera.TravelViaSaturnRing(1e8,fixture);
            Double3 begin=default,end=default;
            SaturnRingAppearance.MotionRate=.5f;
            for(int i=1;i<=30*fps;i++){
                camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/fps},fixture);
                var local=camera.SaturnRingCameraLocalOffset;
                if(i==11*fps)begin=local;
                if(i==15*fps){end=local;Assert.That(local.Length-fixture.Radius(SolarBody.Saturn),Is.EqualTo(80000).Within(1));}
                if(i==18*fps)Assert.That(local.Length,Is.EqualTo(fixture.Radius(SolarBody.Saturn)).Within(1));
            }
            Assert.That(begin.X*end.X+begin.Z*end.Z,Is.LessThan(0));
            Assert.That(Math.Abs(Math.Atan2(begin.X*end.Z-begin.Z*end.X,begin.X*end.X+begin.Z*end.Z)),Is.EqualTo(Math.PI).Within(.001));
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Follow));
            var inside=camera.Position;var saved=camera.Save();camera.Restore(saved);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/fps},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,inside).Length,Is.LessThan(.01),"Follow or restore must not eject the camera from gas");
        }
        [Test]public void GasObservationKeepsItsBodyRelativePoseAfterTheGuide(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(0,0,-7e6),fixture);camera.TravelViaSaturnRing(1e8,fixture);
            for(int i=0;i<1801;i++)camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/60},fixture);
            var before=fixture.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn));
            fixture.Angle=.02;camera.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},fixture);
            var after=fixture.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn));
            Assert.That((after-before).Length,Is.LessThan(.01));
        }
        [Test]public void GasPermissionDoesNotAllowEntryIntoRockyBodies(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture,CloudApproachEnabled=true};
            camera.PlaceRelative(SolarBody.Earth,new Double3(.9e6,0,0),fixture);camera.Update(new SolarSystemInputSnapshot{DeltaTime=.01f},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Earth)).Length,Is.GreaterThanOrEqualTo(1.02e6-.01));
        }
        [UnityEngine.TestTools.UnityTest]public System.Collections.IEnumerator DeepGasContinuesBelowTheBillowLayerOnGpu(){
            float transmission=-1;
            var probe=GasGiantDensityProbe.Measure(Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/SaturnGasCloud"),60268000,value=>transmission=value);
            while(probe.MoveNext())yield return probe.Current;
            Assert.That(transmission,Is.InRange(0,.000999f));
        }
        [UnityEngine.TestTools.UnityTest]public System.Collections.IEnumerator GasAdvectionPreservesPlanetFixedCoordinatesOnGpu(){
            var profile=Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/SaturnGasCloud");float error=-1;
            var probe=GasGiantDensityProbe.Measure(profile,60268000,value=>error=value,"AdvectionProbe");
            while(probe.MoveNext())yield return probe.Current;
            Assert.That(error,Is.InRange(0,.001999f),"Weather transport error in kilometres at 30/60/120 FPS");
        }
        [Test]public void FractalGasProfilesHaveBakedLinearPeriodicNoiseAndFixedStormAxis(){
            foreach(string body in new[]{"Saturn","Jupiter","Uranus","Neptune"}){
                var p=Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/"+body+"GasCloud");
                Assert.That(p,Is.Not.Null);Assert.That(p.VolumeVersion,Is.EqualTo(1));
                Assert.That(p.BaseNoise.width,Is.EqualTo(128));Assert.That(p.DetailNoise.width,Is.EqualTo(64));Assert.That(p.CurlNoise.width,Is.EqualTo(64));
                Assert.That(p.BaseNoise.wrapMode,Is.EqualTo(TextureWrapMode.Repeat));Assert.That(p.BaseNoise.mipmapCount,Is.GreaterThan(1));
                Assert.That(p.BaseNoise.graphicsFormat,Is.EqualTo(UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm));
                Assert.That(p.StormAxis.magnitude,Is.EqualTo(1).Within(.001));Assert.That(p.NoiseBytes,Is.LessThan(16L*1024*1024));
                var data=p.BaseNoise.GetPixels32();int low=255,high=0;
                for(int i=0;i<data.Length;i+=67){low=Math.Min(low,data[i].r);high=Math.Max(high,data[i].r);}
                Assert.That(high-low,Is.GreaterThan(40),body+" density noise variation");
            }
        }
        [Test]public void GasExposureIsBoundedContinuousAndOutsideUnchanged(){
            Assert.That(SolarSystemExposure.GasInteriorBoost(80000),Is.Zero);Assert.That(SolarSystemExposure.GasInteriorBoost(-50000),Is.EqualTo(6).Within(.001));
            float previous=0;for(int i=0;i<=130;i++){float value=SolarSystemExposure.GasInteriorBoost(80000-i*1000);Assert.That(value,Is.InRange(previous,6));Assert.That(value-previous,Is.LessThan(.12));previous=value;}
        }
        [Test]public void CloudModelFieldHasBillowsInsteadOfASphericalSurface(){
            float minimum=1,maximum=0;
            foreach(var direction in new[]{Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back,new Vector3(1,1,1).normalized}){
                float lo=0,hi=.8f;for(int step=0;step<24;step++){float r=(lo+hi)*.5f;if(Omni.GasGiants.GasGiantCloudField.Sdf(direction*r)<0)lo=r;else hi=r;}
                minimum=Mathf.Min(minimum,hi);maximum=Mathf.Max(maximum,hi);
            }
            Assert.That(maximum-minimum,Is.GreaterThan(.05f));
            foreach(string body in new[]{"Saturn","Jupiter","Uranus","Neptune"})Assert.That(Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/"+body+"GasCloud"),Is.Not.Null,body+" generated cloud profile");
        }
        [Test]public void FreeFlightKeepsPositionRelativeToRotatingRing(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(1e8,24,0),fixture);
            camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);
            var before=fixture.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn));
            fixture.Angle=.01;camera.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},fixture);
            var after=fixture.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn));
            Assert.That((after-before).Length,Is.LessThan(.01));
        }
        [Test]public void FreeFlightDoesNotFollowSaturnRotationAwayFromTheRing(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};camera.PlaceRelative(SolarBody.Earth,new Double3(0,0,-7e6),fixture);
            camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);var before=camera.Position;var rotation=camera.Rotation;
            fixture.Angle=.01;camera.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,before).Length,Is.LessThan(.001));Assert.That(Quaternion.Angle(camera.Rotation,rotation),Is.LessThan(.01));
        }
        [Test]public void RingFrameCarryIncreasesGraduallyDuringApproach(){
            double previous=-1;
            foreach(double height in new[]{60001d,50000d,30000d,10000d,24d}){
                var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};var local=new Double3(1e8,height,0);
                camera.PlaceRelative(SolarBody.Saturn,local,fixture);camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);var before=camera.Position;
                fixture.Angle=.001;var fullyCarried=SolarSystemMath.Add(fixture.Position(SolarBody.Saturn),SolarSystemMath.Vector(fixture.BodyToWorld(SolarBody.Saturn)*local));
                camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/60},fixture);
                double ratio=SolarSystemMath.Difference(camera.Position,before).Length/SolarSystemMath.Difference(fullyCarried,before).Length;
                Assert.That(ratio,Is.GreaterThan(previous));if(previous>=0)Assert.That(ratio-previous,Is.LessThan(.6));previous=ratio;
                if(height==24)Assert.That(ratio,Is.EqualTo(1).Within(.0001));
            }
        }
        [TestCase(30)][TestCase(60)][TestCase(120)]
        public void FreeFlightBrakesBeforeCrossingTheRingInsteadOfSkippingTheNearZone(int fps){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(1e8,50000,0),fixture);
            camera.SetRotation(Quaternion.LookRotation(Vector3.down,Vector3.forward));camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);
            var previous=camera.Position;double previousHeight=50000,previousSpeed=double.NaN;bool crossed=false;
            for(int i=0;i<32*fps;i++){
                camera.Update(new SolarSystemInputSnapshot{Move=Vector3.forward,DeltaTime=1f/fps},fixture);
                var offset=SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Saturn));
                double speed=SolarSystemMath.Difference(camera.Position,previous).Length*fps;
                if(previousHeight>=24&&offset.Y<24){crossed=true;Assert.That(speed,Is.LessThan(12),"The near-zone boundary must be crossed at rock-observation speed");}
                if(double.IsFinite(previousSpeed))Assert.That(Math.Abs(Math.Log(speed/previousSpeed)),Is.LessThan(.08),"Sudden free-flight velocity change");
                previous=camera.Position;previousHeight=offset.Y;previousSpeed=speed;
            }
            Assert.That(crossed,Is.True,"The test must actually cross the ring boundary");
        }
        [Test]public void ExplicitFreeCameraPoseReplacesRingRelativePose(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(1e8,24,0),fixture);
            camera.Update(new SolarSystemInputSnapshot{Release=true},fixture);
            var desired=SolarSystemMath.Add(fixture.Position(SolarBody.Saturn),SolarSystemMath.Vector(1e8,24,150));
            camera.Place(desired,Quaternion.identity);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},fixture);
            Assert.That(SolarSystemMath.Difference(camera.Position,desired).Length,Is.LessThan(.01));
            camera.SetRotation(Quaternion.Euler(0,70,0));camera.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},fixture);
            Assert.That(Quaternion.Angle(camera.Rotation,Quaternion.Euler(0,70,0)),Is.LessThan(.01));
        }
        [Test]public void RetargetAndReleaseDoNotResumeRing(){
            var fixture=new Fixture();var camera=new SolarSystemCameraController{Frames=fixture};
            camera.PlaceRelative(SolarBody.Saturn,new Double3(0,0,-7e6),fixture);camera.TravelViaSaturnRing(1.8e6,fixture);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=4},fixture);
            camera.Update(new SolarSystemInputSnapshot{Release=true,DeltaTime=0},fixture);
            var stopped=camera.Position;camera.Update(new SolarSystemInputSnapshot{DeltaTime=1},fixture);Assert.That(camera.Position,Is.EqualTo(stopped));
            camera.TravelTo(SolarBody.Earth,new Double3(0,0,-4e6),fixture);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=3},fixture);Assert.That(camera.Target,Is.EqualTo(SolarBody.Earth));
            Assert.That(SolarSystemMath.Difference(camera.Position,fixture.Position(SolarBody.Earth)).Length,Is.EqualTo(4e6).Within(.01));
        }
    }
}
