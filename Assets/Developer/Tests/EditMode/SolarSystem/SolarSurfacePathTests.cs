using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 着陸の経路(意図)と、それを再生する SolarSurfacePathPlayback。予測と配置が同じ意図・同じ解決から出ること、
    /// 以前の SampleLanding と同じ姿勢になること、地表の失敗で有限に終わること、先読みの要点が到着地点から順に1つずつ渡ること。
    /// </summary>
    public sealed class SolarSurfacePathTests{
        private sealed class Probe:ISolarSurfaceProbe,ISolarBodyFrames,ISolarSurfaceMotion,ISolarSurfaceMotionFailure,ISolarSurfaceLookahead,SolarSystemCameraController.IBodyState{
            public double Allowed=double.PositiveInfinity;public string Failure;public bool AcceptPrefetch=true;public Matrix3 Frame=new Matrix3(1,0,0,0,1,0,0,0,1);
            public readonly List<(SolarMotionPose pose,double slack)> Prefetches=new List<(SolarMotionPose,double)>();
            public double GroundOffset;
            public L.Vector3 Position(SolarBody body)=>body==SolarBody.Moon?SolarSystemMath.Vector(3.8e8,1e7,-2e8):SolarSystemMath.Vector(0,-1e13,0);
            public double Radius(SolarBody body)=>body==SolarBody.Moon?1737400:1;
            public Matrix3 BodyToWorld(SolarBody body)=>this.Frame;
            public bool CanLand(SolarBody body)=>body==SolarBody.Moon;
            public bool IsSurfaceBody(SolarBody body)=>body==SolarBody.Moon;
            public bool TryGroundRadius(SolarBody body,Double3 direction,out double radius){radius=this.Radius(body)+this.GroundOffset+100*direction.X;return true;}
            public double EyeHeightMeters=>2;
            public bool NavigationReady=>true;
            public bool Settled=>true;
            public double MeanAlbedo(SolarBody body)=>.5;
            public IReadOnlyList<Double3> LandingSites(SolarBody body)=>null;
            public double HorizonSeconds=>2;
            public double Rate=>1;
            public string MotionStatus=>null;
            public string MotionFailure=>this.Failure;
            public double AdvanceMotion(SolarBody body,double dt,Func<double,SolarMotionPose> sample,SolarMotionKind kind=SolarMotionKind.Manual){sample(dt);return Math.Min(dt,this.Allowed);}
            public void CancelMotion(){}
            public bool Prefetch(SolarBody body,in SolarMotionPose pose,double slackSeconds){if(!this.AcceptPrefetch)return false;this.Prefetches.Add((pose,slackSeconds));return true;}
        }
        /// <summary>天体固定の同じ点の 1000 m 上に留まる経路(地面の追従だけを見る)。</summary>
        private sealed class Hover:Omni.Sequencer.Path.ILogicalPath{
            public double Duration=>60;
            public bool TryEvaluate(double seconds,out Omni.Sequencer.Path.LogicalPathIntent intent){
                intent=Omni.Sequencer.Path.LogicalPathIntent.AtSurface(Omni.Sequencer.Path.LogicalPathAnchorKind.AnchorFixed,(int)SolarBody.Moon,SolarSystemMath.Vector(0,1,0),SolarSystemMath.Number(1000),SolarSystemMath.Rotation(Q.identity));
                return true;
            }
        }
        private static Matrix3 Tilted(){
            // 天体固定座標が世界と一致しない場合も確かめる(Y 軸まわり 30°、X 軸まわり 10°)。
            double a=30*Math.PI/180,b=10*Math.PI/180;
            var y=new Matrix3(Math.Cos(a),0,Math.Sin(a),0,1,0,-Math.Sin(a),0,Math.Cos(a));
            var x=new Matrix3(1,0,0,0,Math.Cos(b),-Math.Sin(b),0,Math.Sin(b),Math.Cos(b));
            return y*x;
        }
        private static SolarSystemCameraController Camera(Probe probe){var c=new SolarSystemCameraController{Surface=probe,Frames=probe};c.PlaceRelative(SolarBody.Moon,new Double3(0,3e6,-4e6),probe);return c;}
        private static SolarLandingPath Path(Probe probe,SolarSystemCameraController camera){
            Matrix3 frame=probe.BodyToWorld(SolarBody.Moon);
            Double3 offset=SolarSystemMath.Difference(camera.Position,probe.Position(SolarBody.Moon));
            Double3 start=(frame.Transposed*offset).Normalized;
            Q rotation=camera.Rotation;
            Q local=SolarSystemCameraController.LocalRotation(frame.Transposed*SolarSystemMath.ToDouble3(rotation*Vector3.forward),frame.Transposed*SolarSystemMath.ToDouble3(rotation*Vector3.up));
            probe.TryGroundRadius(SolarBody.Moon,start,out double ground);
            return new SolarLandingPath(SolarBody.Moon,start,new Double3(.3,.5,-.8).Normalized,offset.Length-ground,2,local,SolarSystemDirector.LandingSeconds);
        }

        [Test]public void SampleAndPlaceComeFromTheSameIntentAndResolution(){
            var probe=new Probe{Frame=Tilted()};var camera=Camera(probe);
            var playback=new SolarSurfacePathPlayback(Path(probe,camera),SolarBody.Moon,"landing",camera,probe,null,null,null);
            // 時計を進めてその時刻に置いた直後、同じ時刻の予測は置いた姿勢と Logical の raw まで一致する(地面の追従も同じ状態を使う)。
            foreach(double t in new[]{0,1.3,4.2,5.6,8.4,9.9,12.5,14}){
                playback.Advance(t-playback.Elapsed);
                playback.Place(playback.Elapsed);
                var predicted=playback.Sample(playback.Elapsed);
                Assert.That(camera.Position,Is.EqualTo(predicted.Position),"Logical raw position at "+t);
                Assert.That(camera.Rotation,Is.EqualTo(predicted.Rotation),"rotation at "+t);
            }
        }

        [Test]public void ThePathMatchesTheLandingFormulaItReplaces(){
            // 以前の SampleLanding: 高度は対数、地点へは始めの 40% で回り込み、終わりの 40% で視線を上げ、向きは世界座標で始めの 20% に寄せる。
            var probe=new Probe();var camera=Camera(probe);
            Q startRotation=camera.Rotation;
            Double3 offset=SolarSystemMath.Difference(camera.Position,probe.Position(SolarBody.Moon));
            Double3 startDirection=offset.Normalized,landing=new Double3(.3,.5,-.8).Normalized;
            probe.TryGroundRadius(SolarBody.Moon,startDirection,out double ground);double startAltitude=offset.Length-ground;
            var playback=new SolarSurfacePathPlayback(Path(probe,camera),SolarBody.Moon,"landing",camera,probe,null,null,null);
            foreach(double seconds in new[]{0,0.7,2.1,3.9,6,8.8,11.2,14}){
                double t=Math.Clamp(seconds/SolarSystemDirector.LandingSeconds,0,1),s=SolarSystemMath.SmoothStep(t);
                double altitude=Math.Exp(Math.Log(startAltitude)*(1-s)+Math.Log(2)*s);
                Double3 direction=SolarSystemMath.Slerp(startDirection,landing,SolarSystemMath.SmoothStep(Math.Min(1,t/.4)));
                Double3 up=direction.Normalized,east=Double3.Cross(new Double3(0,1,0),up).Normalized;
                double pitch=(90-82*SolarSystemMath.SmoothStep(Math.Clamp((t-.6)/.4,0,1)))*Math.PI/180;
                var pose=camera.PreviewOnSurface(SolarBody.Moon,direction,altitude,(east*Math.Cos(pitch)-up*Math.Sin(pitch)).Normalized,(up*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized,probe);
                Q legacy=Q.Slerp(startRotation,pose.Rotation,(float)SolarSystemDirector.ExplorationEase(Math.Min(1,t/.2)));
                var sampled=playback.Sample(seconds);
                double distance=SolarSystemMath.Difference(sampled.Position,pose.Position).Length;
                Assert.That(distance,Is.LessThan(1e-6*Math.Max(1,altitude)),"position at "+seconds);
                Assert.That(Q.Angle(sampled.Rotation,legacy),Is.LessThan(.01f),"rotation at "+seconds);
            }
        }

        [Test]public void ThePlaybackAdvancesByThePermittedSecondsAndEndsOnASurfaceFailure(){
            var probe=new Probe{Allowed=0.25};var camera=Camera(probe);
            var playback=new SolarSurfacePathPlayback(Path(probe,camera),SolarBody.Moon,"landing",camera,probe,null,null,null);
            Assert.That(playback.Advance(1),Is.EqualTo(.25).Within(1e-12));
            Assert.That(playback.Elapsed,Is.EqualTo(.25).Within(1e-12));
            probe.Failure="Required surface path data is unavailable.";
            Assert.That(playback.Advance(1),Is.Zero);
            Assert.That(playback.Finished,Is.True);Assert.That(playback.Failure,Is.EqualTo(probe.Failure),"the landing ends finitely with the surface reason");
        }

        [Test]public void TheLookaheadPrefetchesTheArrivalFirstAndRetriesWhileTheSurfaceDeclines(){
            var probe=new Probe{Allowed=0,AcceptPrefetch=false};var camera=Camera(probe);
            var path=Path(probe,camera);
            var playback=new SolarSurfacePathPlayback(path,SolarBody.Moon,"landing",camera,probe,null,null,null);
            playback.Advance(.1);
            Assert.That(probe.Prefetches,Is.Empty);Assert.That(playback.PendingKeypoints,Is.GreaterThan(0),"declined keypoints stay pending (the pause rule)");
            probe.AcceptPrefetch=true;
            playback.Advance(.1);
            Assert.That(probe.Prefetches.Count,Is.GreaterThanOrEqualTo(1));
            var arrival=new SolarSurfacePathPlayback(path,SolarBody.Moon,"x",camera,probe,null,null,null).Sample(path.Duration);
            Assert.That(probe.Prefetches[0].pose.Position,Is.EqualTo(arrival.Position),"the arrival is read first");
            Assert.That(probe.Prefetches[0].slack,Is.EqualTo(path.Duration).Within(1e-9));
            int before=probe.Prefetches.Count;playback.Advance(.1);
            Assert.That(probe.Prefetches.Count-before,Is.LessThanOrEqualTo(2),"at most one keypoint per offer (before and after the clock step)");
        }

        [Test]public void ThePathIsAPureFunctionOfTimeAndIgnoresGroundChanges(){
            var probe=new Probe();var camera=Camera(probe);var path=Path(probe,camera);
            Assert.That(path.TryEvaluate(6.5,out var a),Is.True);
            probe.GroundOffset=500;
            Assert.That(path.TryEvaluate(6.5,out var b),Is.True);
            Assert.That(a,Is.EqualTo(b),"the intent excludes the ground height (resolved later)");
            var playback=new SolarSurfacePathPlayback(path,SolarBody.Moon,"landing",camera,probe,null,null,null);
            var moved=playback.Sample(6.5);probe.GroundOffset=0;var original=playback.Sample(6.5);
            Assert.That(SolarSystemMath.Difference(moved.Position,original.Position).Length,Is.EqualTo(500).Within(1e-3),"the resolution applies the current ground");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheExplorationRadialPathMatchesTheFormulaItReplaces(bool departing){
            // 以前の SampleExplorationRadial: 天体固定の方向は一定、高度は滑らかに対数、向きは世界座標で寄せる(降下は始めの20%、離脱は全体)。
            var probe=new Probe{Frame=Tilted()};var camera=Camera(probe);
            Matrix3 frame=probe.BodyToWorld(SolarBody.Moon);
            Double3 offset=SolarSystemMath.Difference(camera.Position,probe.Position(SolarBody.Moon));
            Double3 up=(frame.Transposed*offset).Normalized,east=Double3.Cross(new Double3(0,1,0),up).Normalized;
            probe.TryGroundRadius(SolarBody.Moon,up,out double ground);
            double start=offset.Length-ground,end=departing?18*probe.Radius(SolarBody.Moon):2,duration=departing?SolarSystemDirector.ExplorationDepartureSeconds:SolarSystemDirector.ExplorationDescentSeconds;
            Q startRotation=camera.Rotation;
            Q startLocal=SolarSystemCameraController.LocalRotation(frame.Transposed*SolarSystemMath.ToDouble3(startRotation*Vector3.forward),frame.Transposed*SolarSystemMath.ToDouble3(startRotation*Vector3.up));
            var path=new SolarExplorationRadialPath(SolarBody.Moon,up,start,end,startLocal,departing,duration);
            var playback=new SolarSurfacePathPlayback(path,SolarBody.Moon,"explore",camera,probe,null,null,null,SolarPathPlacement.Relative);
            foreach(double seconds in new[]{0,.3,1.1,2.4,3,5.5,7}){
                double progress=Math.Clamp(seconds/duration,0,1),ease=SolarSystemDirector.ExplorationEase(progress);
                double altitude=Math.Exp(Math.Log(start)*(1-ease)+Math.Log(end)*ease);
                Double3 expected=SolarSystemMath.Read(probe.Position(SolarBody.Moon))+frame*(up*(ground+altitude));
                double pitch=(departing?8+82*ease:90-82*SolarSystemDirector.ExplorationEase(Math.Clamp((progress-.55)/.45,0,1)))*Math.PI/180;
                Q legacy=departing
                    ?Q.Slerp(startRotation,Q.LookRotation(SolarSystemMath.ToVector3(-(frame*up)),SolarSystemMath.ToVector3(frame*east)),(float)ease)
                    :Q.Slerp(startRotation,Q.LookRotation(SolarSystemMath.ToVector3(frame*(east*Math.Cos(pitch)-up*Math.Sin(pitch))),SolarSystemMath.ToVector3(frame*(up*Math.Cos(pitch)+east*Math.Sin(pitch)))),(float)SolarSystemDirector.ExplorationEase(Math.Min(1,progress/.2)));
                var sampled=playback.Sample(seconds);
                Assert.That((SolarSystemMath.Read(sampled.Position)-expected).Length,Is.LessThan(1e-6*Math.Max(1,altitude)+1e-3),"position at "+seconds);
                Assert.That(Q.Angle(sampled.Rotation,legacy),Is.LessThan(.01f),"rotation at "+seconds);
            }
        }

        [Test]public void AGroundThatDropsLaterIsFollowedWithoutPassingThroughIt(){
            // 地面の高さが未着の上界から実測へ下がっても、置く高さは段差を作らず時定数で寄る(以前の探索の降下と同じ)。上がったときはすぐ従う。
            var probe=new Probe{GroundOffset=300};var camera=Camera(probe);
            var playback=new SolarSurfacePathPlayback(new Hover(),SolarBody.Moon,"hover",camera,probe,null,null,null);
            playback.Advance(.1);playback.Place(playback.Elapsed);
            double Height()=>SolarSystemMath.Difference(camera.Position,probe.Position(SolarBody.Moon)).Length;
            double before=Height();
            probe.GroundOffset=0;
            playback.Advance(.1);playback.Place(playback.Elapsed);
            double after=Height();
            Assert.That(after,Is.EqualTo(before-300+300*Math.Exp(-.1/SolarSurfacePathPlayback.GroundFollowSeconds)).Within(1e-3),"the drop is held back and decays with the follow time constant");
            for(int i=0;i<40;i++){playback.Advance(.1);playback.Place(playback.Elapsed);}
            var settled=playback.Sample(playback.Elapsed);
            probe.GroundOffset=0;
            Assert.That(SolarSystemMath.Difference(settled.Position,camera.Position).Length,Is.LessThan(1e-6),"the lag decays to the measured ground");
            probe.GroundOffset=500;playback.Advance(.1);playback.Place(playback.Elapsed);
            Assert.That(playback.Sample(playback.Elapsed).Position,Is.EqualTo(camera.Position));
        }
    }
    /// <summary>待ちの間に視線を少し上げる演出: 待つ間は上げ、待ちが解けたら戻し、覆えない向きへは動かず、利用者の操作でやめる。</summary>
    public sealed class SolarWaitTiltTests{
        [Test]public void ItRisesWhileWaitingAndReturnsAfterwardsWithinTheLimit(){
            var tilt=new SolarWaitTilt();
            Assert.That(tilt.Step(true,1,null),Is.EqualTo(SolarWaitTilt.DegreesPerSecond).Within(1e-12));
            for(int i=0;i<10;i++)tilt.Step(true,1,null);
            Assert.That(tilt.Degrees,Is.EqualTo(SolarWaitTilt.MaximumDegrees),"never beyond the limit");
            Assert.That(tilt.Step(false,1,null),Is.EqualTo(-SolarWaitTilt.DegreesPerSecond).Within(1e-12));
            for(int i=0;i<10;i++)tilt.Step(false,1,null);
            Assert.That(tilt.Degrees,Is.Zero,"returns to the user's direction");
            Assert.That(tilt.Step(false,1,null),Is.Zero,"nothing to do when not waiting");
        }
        [Test]public void ItNeverMovesToAnUncoveredDirection(){
            var tilt=new SolarWaitTilt();
            Assert.That(tilt.Step(true,1,_=>false),Is.Zero);Assert.That(tilt.Degrees,Is.Zero);
            tilt.Step(true,1,_=>true);
            double held=tilt.Degrees;
            Assert.That(tilt.Step(false,1,next=>next>=held),Is.Zero,"the lower direction is not covered yet, so the view stays up (no hole)");
            Assert.That(tilt.Degrees,Is.EqualTo(held));
        }
        [Test]public void TheUserTakesOverImmediately(){
            var tilt=new SolarWaitTilt();tilt.Step(true,1,null);
            tilt.Cancel();
            Assert.That(tilt.Degrees,Is.Zero,"the current view becomes the user's own; no automatic return");
            Assert.Throws<ArgumentOutOfRangeException>(()=>tilt.Step(true,-1,null));
        }
        [Test]public void PitchRaisesTheViewAboutTheCameraRightAxis(){
            var up=SolarWaitTilt.Pitch(Q.identity,10)*Vector3.forward;
            Assert.That(up.y,Is.GreaterThan(0),"a positive tilt looks up");
            Assert.That(Vector3.Angle(Vector3.forward,up),Is.EqualTo(10).Within(1e-3));
        }
    }
}
