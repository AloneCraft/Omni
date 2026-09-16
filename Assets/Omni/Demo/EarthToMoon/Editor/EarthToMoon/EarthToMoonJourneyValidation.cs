using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEditor;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Editor{
    /// <summary>経路・Bake同期・概念テザーを検査します。人間の画面確認とは別の判定です。</summary>
    internal static class EarthToMoonJourneyValidation{
        private static void Require(bool valid,string message,StringBuilder report){report.AppendLine((valid?"PASS ":"FAIL ")+message);if(!valid){File.WriteAllText("Logs/EarthToMoon/journey-validation.txt",report.ToString());throw new InvalidOperationException(message);}}
        public static string Run(EarthToMoonDirector d){
            Directory.CreateDirectory("Logs/EarthToMoon");var r=new StringBuilder();
            Require(EarthToMoonMath.Read(EarthToMoonMath.Distance)==384400000&&EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)==6371000&&EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)==1737400,"Shared mean radii and distance",r);
            for(int mode=0;mode<2;mode++){
                bool preview=mode==1;d.SelectSequence(preview);d.Seek(0);
                Require(d.Duration==(preview?85:360),"Sequence duration "+d.Duration,r);
                for(int pass=0;pass<2;pass++){
                    for(int index=0;index<EarthToMoonRideModel.ChapterTimes.Length;index++){
                        int i=index;if(pass==1){i=EarthToMoonRideModel.ChapterTimes.Length-1-index;}
                        double main=EarthToMoonRideModel.ChapterTimes[i];if(preview&&main<265){continue;}
                        double time=main;if(preview){time=(main-265)*85/95;}
                        foreach(double offset in new[]{-0.01,0,0.01}){
                            double t=Math.Clamp(time+offset,0,d.Duration-0.001);d.Seek(t);
                            var bake=d.GetComponent<L.BakePlaybackController>();Require(bake.AllChannelsApplied,"PoseBake applied "+mode+" / "+t+" / "+bake.FirstRejection,r);
                            int rate=EarthToMoonRideBake.SamplesPerSecond;double sample=t*rate;double a=Math.Floor(sample)/rate,b=Math.Min(d.Duration,a+1d/rate);
                            d.Definition.Sample(a,out var p0,out var q0);d.Definition.Sample(b,out var p1,out var q1);
                            var expected=EarthToMoonMath.Lerp(p0.Value,p1.Value,EarthToMoonMath.Number(sample-Math.Floor(sample)));
                            double error=EarthToMoonMath.Length(EarthToMoonMath.Subtract(d.CameraPose.LocalPosition,expected));Require(error<0.01,"Bake interpolation error(m)="+error,r);
                            Require(!d.CameraPose.HasDetectedConflictingWriter,"Single camera writer",r);
                            VerifyRig(d,t,a,b,sample-Math.Floor(sample));
                        }
                    }
                }
                d.EnterFree();var before=d.CameraPose.LocalPosition;d.Timeline.Evaluate();Require(before==d.CameraPose.LocalPosition,"Free camera excludes Timeline writes",r);
            }
            d.SelectSequence(false);d.Seek(0);
            double overviewDistance=EarthToMoonMath.Length(EarthToMoonMath.Subtract(d.CameraPose.LocalPosition,EarthToMoonRideModel.EarthPoint(850,1350,-1600)));
            Require(overviewDistance<0.01,"Main starts above Earth anchor at 1350m",r);
            foreach(double t in new[]{2d,7,13,16,19,22,25}){
                d.Seek(t);var expected=EarthToMoonRideModel.Evaluate(t).Camera;
                Require(d.GetComponent<L.BakePlaybackController>().AllChannelsApplied&&EarthToMoonMath.Length(EarthToMoonMath.Subtract(d.CameraPose.LocalPosition,expected.Position))<0.01,"Aerial arrival Bake at "+t,r);
            }
            var entrance=EarthToMoonRideModel.Evaluate(19).Camera;
            Require(EarthToMoonMath.Length(EarthToMoonMath.Subtract(entrance.Position,EarthToMoonRideModel.EarthPoint(6,2.2,-8)))<0.01,"Aerial arrival joins passenger eye 1.70m above floor",r);
            foreach(double t in new[]{2d,13,19,25,125,155,240,265,343,360}){
                var f=EarthToMoonRideModel.Evaluate(t);Require(double.IsFinite(EarthToMoonMath.Length(f.Camera.Position)),"Finite dock pose "+t,r);
                var left=EarthToMoonRideModel.Evaluate(t-0.0001);var right=EarthToMoonRideModel.Evaluate(t+0.0001);
                Require(EarthToMoonMath.Length(EarthToMoonMath.Subtract(left.Camera.Position,right.Camera.Position))<0.01,"Dock position continuity <=1cm "+t,r);
                Require(Quaternion.Angle(left.Camera.Rotation,right.Camera.Rotation)<0.1,"Dock angle continuity <=0.1deg "+t,r);
            }
            for(int moonIndex=0;moonIndex<2;moonIndex++){
                bool moon=moonIndex==1;double mass=EarthToMoonTetherModel.MaterialMass(moon,20000),coarse=EarthToMoonTetherModel.MaterialMass(moon,10000);
                Require(Math.Abs(mass-coarse)/mass<0.001,"Tether integration convergence "+moon+" mass kg="+mass+" relative difference="+Math.Abs(mass-coarse)/mass,r);
                double length=EarthToMoonTetherModel.EarthLength,stress=EarthToMoonTetherModel.EarthStress,allowed=EarthToMoonTetherModel.EarthAllowable,counter=EarthToMoonTetherModel.EarthCounterMass,payload=40000*(EarthToMoonTetherModel.EarthGravity(0)+1);
                Func<double,double> area=EarthToMoonTetherModel.EarthArea,gravity=EarthToMoonTetherModel.EarthGravity;
                if(moon){length=EarthToMoonTetherModel.MoonLength;stress=EarthToMoonTetherModel.MoonStress;allowed=EarthToMoonTetherModel.MoonAllowable;counter=EarthToMoonTetherModel.MoonCounterMass;payload=10000*(EarthToMoonTetherModel.MoonGravity(0)+0.25);area=EarthToMoonTetherModel.MoonArea;gravity=EarthToMoonTetherModel.MoonGravity;}
                double excess=counter*(-gravity(length))-area(length)*stress,maxStress=0,minTension=double.MaxValue;
                for(int i=0;i<=20000;i++){double h=length*i/20000,section=area(h),tension=section*stress+excess;minTension=Math.Min(minTension,tension);maxStress=Math.Max(maxStress,(tension+payload)/section);}
                Require(minTension>0&&maxStress<=allowed,"Positive tension and payload envelope "+moon+" min N="+minTension+" max Pa="+maxStress+" allowable="+allowed,r);
            }
            VerifyEarthTransferView(d.RenderCamera,r);
            r.AppendLine(EarthToMoonEarthVisibilityValidation.Run(d));
            r.AppendLine(EarthToMoonClearanceValidation.Run(d));
            d.SelectSequence(false);d.Seek(0);
            r.AppendLine("PASS all boundary vehicle Bake positions/rotations, passenger camera interpolation, and time-derived doors.");
            File.WriteAllText("Logs/EarthToMoon/journey-validation.txt",r.ToString());return r.ToString();
        }
        private static void VerifyEarthTransferView(Camera camera,StringBuilder report){
            // 章境界だけでなく、到着・開扉・横移動・出港の全フレームで同じ地球を視野内へ保持します。
            double half=camera.fieldOfView*Math.PI/360,horizontal=Math.Atan(Math.Tan(half)*16/9),worstMargin=double.MaxValue;float maxAngle=0;
            var previous=EarthToMoonRideModel.Evaluate(110).Camera;
            for(int i=0;i<=8400;i++){
                double time=110+i/120d;var pose=EarthToMoonRideModel.Evaluate(time).Camera;
                var delta=EarthToMoonMath.Subtract(L.Vector3.Zero,pose.Position);double distance=EarthToMoonMath.Length(delta);
                var direction=new Vector3((float)(EarthToMoonMath.Read(delta.X)/distance),(float)(EarthToMoonMath.Read(delta.Y)/distance),(float)(EarthToMoonMath.Read(delta.Z)/distance));
                var local=Quaternion.Inverse(pose.Rotation)*direction;double radius=Math.Asin(EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)/distance);
                double margin=Math.Min(half-Math.Abs(Math.Atan2(local.y,local.z))-radius,horizontal-Math.Abs(Math.Atan2(local.x,local.z))-radius);
                if(local.z<=0||margin<=0){throw new InvalidOperationException("Earth leaves transfer window at "+time+"s");}
                Quaternion step=Quaternion.Inverse(previous.Rotation)*pose.Rotation;
                double sine=Math.Sqrt((double)step.x*step.x+(double)step.y*step.y+(double)step.z*step.z);
                float angle=(float)(2*Math.Atan2(sine,Math.Abs(step.w))*180/Math.PI);
                worstMargin=Math.Min(worstMargin,margin);maxAngle=Math.Max(maxAngle,angle);previous=pose;
            }
            Require(maxAngle<0.3f,"Continuous Earth view 110-180s / 8401 samples / sphere margin deg="+worstMargin*180/Math.PI+" / max angle per 1/120s="+maxAngle,report);
        }
        private static void VerifyRig(EarthToMoonDirector d,double time,double a,double b,double fraction){
            var data=new SerializedObject(d.GetComponent<EarthToMoonRideRig>());var vehicles=data.FindProperty("m_Vehicles");var doors=data.FindProperty("m_Doors");
            var first=EarthToMoonRideModel.Evaluate(d.Definition.MainTime(a));var second=EarthToMoonRideModel.Evaluate(d.Definition.MainTime(b));var current=EarthToMoonRideModel.Evaluate(d.Definition.MainTime(time));
            var p0=new[]{first.EarthCabin,first.MoonCabin,first.Ship};var p1=new[]{second.EarthCabin,second.MoonCabin,second.Ship};var open=new[]{current.EarthDoor,current.MoonDoor,current.ShipDoor};
            for(int i=0;i<3;i++){
                var actual=(L.Transform)vehicles.GetArrayElementAtIndex(i).objectReferenceValue;
                var expected=EarthToMoonMath.Lerp(p0[i].Position,p1[i].Position,EarthToMoonMath.Number(fraction));
                double error=EarthToMoonMath.Length(EarthToMoonMath.Subtract(actual.LocalPosition,expected));
                float angle=Quaternion.Angle(EarthToMoonMath.UnityRotation(actual.LocalRotation),Quaternion.Slerp(p0[i].Rotation,p1[i].Rotation,(float)fraction));
                if(error>0.01||angle>0.1){throw new InvalidOperationException("Vehicle Bake mismatch at "+time+" #"+i+" error="+error+" angle="+angle);}
            }
            for(int i=0;i<doors.arraySize;i++){var door=(Transform)doors.GetArrayElementAtIndex(i).objectReferenceValue;if(Math.Abs(door.localPosition.y-(1.15f+open[i%3]*2.5f))>0.0001){throw new InvalidOperationException("Door state mismatch at "+time+" #"+i);}}
        }
    }
}
