using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using L=Omni.Logical;
namespace Omni.SolarSystem.Tests{
    /// <summary>実際のCamera controllerへ生成待ちを注入し、入力の保持・視点回転・再開を検査する。</summary>
    public sealed class SolarSurfaceMotionIntegrationTests{
        private sealed class Probe:ISolarSurfaceProbe,ISolarBodyFrames,ISolarSurfaceMotion,SolarSystemCameraController.IBodyState{
            public double Allowed;
            public SolarMotionPose Future;
            public int Cancels;
            public L.Vector3 Position(SolarBody body)=>body==SolarBody.Moon?L.Vector3.Zero:SolarSystemMath.Vector(0,-1e13,0);
            public double Radius(SolarBody body)=>body==SolarBody.Moon?1737400:1;
            public Matrix3 BodyToWorld(SolarBody body)=>new Matrix3(1,0,0,0,1,0,0,0,1);
            public bool CanLand(SolarBody body)=>body==SolarBody.Moon;
            public bool IsSurfaceBody(SolarBody body)=>body==SolarBody.Moon;
            public bool TryGroundRadius(SolarBody body,Double3 direction,out double radius){radius=this.Radius(body);return true;}
            public double EyeHeightMeters=>2;
            public bool NavigationReady=>true;
            public bool Settled=>true;
            public double MeanAlbedo(SolarBody body)=>.5;
            public IReadOnlyList<Double3> LandingSites(SolarBody body)=>null;
            public double HorizonSeconds=>1;
            public double Rate=>this.Allowed;
            public string MotionStatus=>this.Allowed>0?null:"stream.wait";
            public SolarMotionKind LastKind=(SolarMotionKind)(-1);
            public double AdvanceMotion(SolarBody body,double dt,Func<double,SolarMotionPose> sample,SolarMotionKind kind=SolarMotionKind.Manual){this.Future=sample(1);this.LastKind=kind;return Math.Min(dt,this.Allowed);}
            public void CancelMotion(){this.Cancels++;}
        }
        private static SolarSystemCameraController Camera(Probe probe){var c=new SolarSystemCameraController{Surface=probe,Frames=probe};c.PlaceRelative(SolarBody.Moon,new Double3(0,0,-1738400),probe);return c;}
        [Test]public void AStoppedCameraStillRequestsTheSameUnthrottledFuture(){var p=new Probe();var c=Camera(p);var before=c.Position;var input=new SolarSystemInputSnapshot{DeltaTime=.1f,Move=Vector3.forward};c.Update(input,p);var future=p.Future.Position;Assert.That(c.Position,Is.EqualTo(before));Assert.That(future,Is.Not.EqualTo(before));c.Update(input,p);Assert.That(p.Future.Position,Is.EqualTo(future));Assert.That(c.Position,Is.EqualTo(before));Assert.That(c.LastSpeed,Is.Zero);p.Allowed=1;c.Update(input,p);Assert.That(c.Position,Is.Not.EqualTo(before));}
        [Test]public void WheelIntentSurvivesAStreamingStop(){var p=new Probe();var c=Camera(p);var before=c.Position;c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f,Scroll=1},p);Assert.That(c.Position,Is.EqualTo(before));p.Allowed=1;c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},p);Assert.That(c.Position,Is.Not.EqualTo(before));}
        [Test]public void StreamingStopDoesNotBlockLooking(){var p=new Probe();var c=Camera(p);var before=c.Position;var rotation=c.Rotation;c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f,Move=Vector3.forward,LookDelta=new Vector2(30,10)},p);Assert.That(c.Position,Is.EqualTo(before));Assert.That(c.Rotation,Is.Not.EqualTo(rotation));}
        [Test]public void ReversingWheelIntentDoesNotReplayTheBlockedForwardZoom(){var p=new Probe();var c=Camera(p);var before=c.Position;c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f,Scroll=4},p);p.Allowed=1;c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f,Scroll=-1},p);Assert.That(SolarSystemMath.Read(c.Position).Length,Is.GreaterThan(SolarSystemMath.Read(before).Length));}
        [Test]public void AutomaticPathClockStopsAndThenResumes(){var p=new Probe();var c=Camera(p);SolarMotionPose Path(double t)=>new SolarMotionPose(SolarSystemMath.Vector(t,0,-1738400),Quaternion.identity);Assert.That(c.AdvanceSurfacePath(SolarBody.Moon,.1,Path),Is.Zero);Assert.That(p.Future.Position,Is.EqualTo(Path(1).Position));p.Allowed=1;Assert.That(c.AdvanceSurfacePath(SolarBody.Moon,.1,Path),Is.EqualTo(.1));}
        [Test]public void TheWaitTiltRaisesOnlyTheRenderedViewNotTheMoveDirection(){
            // 生成待ちの間の演出は画面に映す向きにだけ重ね、移動の向き・先読み(予測)には入れない。利用者が視線を動かしたら見た目の向きを引き継いでやめる。
            var p=new Probe();var c=Camera(p);var rotation=c.Rotation;var input=new SolarSystemInputSnapshot{DeltaTime=.5f,Move=Vector3.forward};
            c.Update(input,p);var future=p.Future.Position;
            Assert.That(c.WaitTiltDegrees,Is.GreaterThan(0),"the view rises while the surface keeps the camera waiting");
            Assert.That(c.Rotation,Is.EqualTo(rotation),"the controlled rotation (move direction) is unchanged");
            Assert.That(Quaternion.Angle(c.RenderRotation,rotation),Is.EqualTo((float)c.WaitTiltDegrees).Within(1e-3f));
            c.Update(input,p);
            Assert.That(p.Future.Position,Is.EqualTo(future),"the prediction still uses the user's direction");
            var shown=c.RenderRotation;
            c.Update(new SolarSystemInputSnapshot{DeltaTime=.5f,Move=Vector3.forward,LookDelta=new Vector2(0,.001f)},p);
            Assert.That(c.WaitTiltDegrees,Is.Zero);
            Assert.That(Quaternion.Angle(c.RenderRotation,shown),Is.LessThan(.5f),"the view the user saw becomes their own (no snap back)");
        }
        [Test]public void PreviewAndPlacementUseTheSameGroundAndBodyFrame(){var p=new Probe();var c=Camera(p);var direction=new Double3(.2,.4,.8).Normalized;var forward=new Double3(1,0,0);var up=direction;var preview=c.PreviewOnSurface(SolarBody.Moon,direction,200,forward,up,p);c.PlaceOnSurface(SolarBody.Moon,direction,200,forward,up,p);Assert.That(c.Position,Is.EqualTo(preview.Position));Assert.That(Quaternion.Angle(c.Rotation,preview.Rotation),Is.LessThan(.001f));}
        [Test]public void IdleManualUpdateDoesNotResetTheAutomaticPathClock(){var p=new Probe();var c=Camera(p);SolarMotionPose Path(double t)=>new SolarMotionPose(SolarSystemMath.Vector(t,0,-1738400),Quaternion.identity);c.AdvanceSurfacePath(SolarBody.Moon,.1,Path);int before=p.Cancels;c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},p);Assert.That(p.Cancels,Is.EqualTo(before));}
        [Test]public void TravelAndAutomaticPathsAskForPathMotionWhileManualInputDoesNot(){
            var p=new Probe{Allowed=1};var c=Camera(p);
            c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f,Move=Vector3.forward},p);
            Assert.That(p.LastKind,Is.EqualTo(SolarMotionKind.Manual));
            c.TravelTo(SolarBody.Moon,new Double3(0,0,-1737400*1.5),p,1);
            c.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},p);
            Assert.That(p.LastKind,Is.EqualTo(SolarMotionKind.Path));
            SolarMotionPose Path(double t)=>new SolarMotionPose(SolarSystemMath.Vector(t,0,-1738400),Quaternion.identity);
            p.LastKind=SolarMotionKind.Manual;c.AdvanceSurfacePath(SolarBody.Moon,.1,Path);
            Assert.That(p.LastKind,Is.EqualTo(SolarMotionKind.Path));
        }
        [Test]public void MarsUsesTheOriginalSourceResolution(){Assert.That(SolarSurfaceCatalog.TryGet(SolarBody.Mars,out var d),Is.True);Assert.That(d.SourceAlbedoMeters,Is.EqualTo(1480));Assert.That(d.SourceHeightMeters,Is.EqualTo(926));Assert.That(d.TargetPixels,Is.EqualTo(4));}
        [TestCase(0)][TestCase(90)][TestCase(180)]
        public void PredictionFrustumAppliesTheCameraRotationExactlyOnce(float yaw){
            var position=SolarSystemMath.Vector(0,0,-200);L.Scalar.TryFromDouble(128,out var radius);
            var rotation=Quaternion.Euler(0,yaw,0);var projection=Matrix4x4.Perspective(50,2,.1f,10000);
            var view=SolarSurfaceProjection.Create(in position,in radius,rotation,projection,1000,.1f,false,new Plane[6]);
            var selector=new VirtualGeometry.World.PlanetCellSelector(128,0,8,6,2);
            Vector3 forward=rotation*Vector3.forward*72;
            Assert.That(selector.IsCulled(in view,forward,1),Is.False);
            Assert.That(selector.IsCulled(in view,-forward,1),Is.True);
        }
    }
}
