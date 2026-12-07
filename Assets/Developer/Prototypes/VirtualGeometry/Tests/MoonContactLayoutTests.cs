using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 月の接触シーンの幾何（倍精度）を確かめる: 3 つの月が 2R で接する配置、接触点、隙間の符号、普通月のメッシュが埋まるときに離す距離、
    /// Logical（固定小数点）への往復で 1 mm より十分小さい誤差に収まること、HUD の数値の書式、テレポートで視点・ボール・接触点が揃うこと。
    /// </summary>
    public sealed class MoonContactLayoutTests{
        private const double R=MoonContactLayout.MoonRadius;

        [Test]
        public void ThreeMoonsTouchAtTwoPoints(){
            double3 ordinary=MoonContactLayout.OrdinaryCenter(0);
            double3 a=MoonContactLayout.VgACenter,b=MoonContactLayout.VgBCenter;
            Assert.That(math.length(ordinary-a),Is.EqualTo(2*R),"普通月と A の中心間は 2R");
            Assert.That(math.length(a-b),Is.EqualTo(2*R),"A と B の中心間は 2R");
            Assert.That(MoonContactLayout.SurfaceGap(ordinary,R,a,R),Is.EqualTo(0).Within(1e-12));
            Assert.That(MoonContactLayout.SurfaceGap(a,R,b,R),Is.EqualTo(0).Within(1e-12));
            Assert.That(MoonContactLayout.ContactPoint(MoonContactPair.OrdinaryAndVgA).y,Is.EqualTo(R));
            Assert.That(MoonContactLayout.ContactPoint(MoonContactPair.VgAAndVgB).y,Is.EqualTo(-R));
            Assert.That(MoonContactLayout.SignedDistanceToSphere(MoonContactLayout.ContactPoint(MoonContactPair.OrdinaryAndVgA),a,R),Is.EqualTo(0).Within(1e-12),"接触点は A の表面");
            Assert.That(MoonContactLayout.SignedDistanceToSphere(MoonContactLayout.ContactPoint(MoonContactPair.OrdinaryAndVgA),ordinary,R),Is.EqualTo(0).Within(1e-12),"接触点は普通月の表面");
        }

        [Test]
        public void SurfaceGapSignsAreGapPositiveAndOverlapNegative(){
            Assert.That(MoonContactLayout.SurfaceGap(new double3(0,2*R+0.001,0),R,double3.zero,R),Is.EqualTo(0.001).Within(1e-9),"1 mm 離れている");
            Assert.That(MoonContactLayout.SurfaceGap(new double3(0,2*R-0.002,0),R,double3.zero,R),Is.EqualTo(-0.002).Within(1e-9),"2 mm 埋まっている");
        }

        // 経度 × 緯度の球（CosmicSphere と同じ作り: 極が ±Y、頂点は半径 0.5）。
        private static void UvSphere(int longitude,int latitude,float radius,out Vector3[] vertices,out int[] triangles){
            int columns=longitude+1,rows=latitude+1;
            vertices=new Vector3[columns*rows];
            for(int y=0;y<rows;y++){
                double lat=((double)y/latitude-0.5)*Math.PI;
                for(int x=0;x<columns;x++){
                    double lon=(double)x/longitude*2*Math.PI-Math.PI;
                    vertices[y*columns+x]=new Vector3((float)(Math.Cos(lat)*Math.Cos(lon)),(float)Math.Sin(lat),(float)(Math.Cos(lat)*Math.Sin(lon)))*radius;
                }
            }
            triangles=new int[longitude*latitude*6];
            int t=0;
            for(int y=0;y<latitude;y++){
                for(int x=0;x<longitude;x++){
                    int current=y*columns+x,next=current+columns;
                    triangles[t++]=current;triangles[t++]=next;triangles[t++]=current+1;
                    triangles[t++]=current+1;triangles[t++]=next;triangles[t++]=next+1;
                }
            }
        }

        [Test]
        public void InscribedUvSphereWithAPoleVertexTouchesWithoutBurying(){
            UvSphere(48,24,0.5f,out Vector3[] vertices,out int[] triangles);
            Assert.That(MoonContactLayout.TrySolveOrdinarySeparation(vertices,triangles,out double extra,out double residual),Is.True);
            Assert.That(extra,Is.EqualTo(0).Within(1e-6),"極の頂点が接していれば、離す必要は無い");
            Assert.That(residual,Is.GreaterThanOrEqualTo(-MoonContactLayout.TouchToleranceMeters));
            Assert.That(residual,Is.LessThan(1e-6),"極で接している（触れている）");
        }

        [Test]
        public void MeshThatBuriesIsSeparatedUntilItTouches(){
            // 頂点を 1% 外へ押し出したメッシュ（半径 0.505）は、極で約 17.4 km 埋まる。
            UvSphere(48,24,0.505f,out Vector3[] vertices,out int[] triangles);
            double3 nominal=MoonContactLayout.OrdinaryCenter(0);
            double burial=-MeshSphereGap.MinimumGap(vertices,triangles,nominal,2*R,MoonContactLayout.VgACenter,R);
            Assert.That(burial,Is.EqualTo(0.005*2*R).Within(1.0),"極は 0.005 × 2R = 17,374 m 埋まる");
            Assert.That(MoonContactLayout.TrySolveOrdinarySeparation(vertices,triangles,out double extra,out double residual),Is.True);
            Assert.That(extra,Is.EqualTo(burial).Within(1e-3),"埋まった分だけ軸に沿って離す");
            Assert.That(residual,Is.GreaterThanOrEqualTo(-MoonContactLayout.TouchToleranceMeters));
            double gapAfter=MeshSphereGap.MinimumGap(vertices,triangles,MoonContactLayout.OrdinaryCenter(extra),2*R,MoonContactLayout.VgACenter,R);
            Assert.That(gapAfter,Is.EqualTo(0).Within(1e-3));
        }

        [Test]
        public void SolveRejectsEmptyInput(){
            Assert.That(MoonContactLayout.TrySolveOrdinarySeparation(null,null,out double _,out double _),Is.False);
            Assert.That(MoonContactLayout.TrySolveOrdinarySeparation(new Vector3[3],new int[0],out double _,out double _),Is.False);
        }

        [Test]
        public void RealCosmicSphereAssetTouchesAtItsPole(){
            Mesh mesh=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Omni/Demos/CosmicScale/Meshes/CosmicSphere.asset");
            Assert.That(mesh,Is.Not.Null,"CosmicSphere の資産");
            bool solved=MoonContactLayout.TrySolveOrdinarySeparation(mesh.vertices,mesh.triangles,out double extra,out double residual);
            Assert.That(solved,Is.True,"実際のメッシュで離す距離が収束する");
            Assert.That(extra,Is.GreaterThanOrEqualTo(0));
            // 実測の記録: 極の頂点が接していれば離す距離は 0。0 でなければ、その分を HUD に出して離す（このテストは上限だけを守る）。
            Assert.That(extra,Is.LessThan(1.0),"埋まっているとしても 1 m 未満（極の頂点の float の誤差の範囲）");
            Assert.That(residual,Is.GreaterThanOrEqualTo(-MoonContactLayout.TouchToleranceMeters));
        }

        [Test]
        public void ClosestPointOnTriangleCoversVertexEdgeAndFace(){
            double3 a=new double3(0,0,0),b=new double3(2,0,0),c=new double3(0,2,0);
            Assert.That(math.distance(MeshSphereGap.ClosestPointOnTriangle(new double3(-1,-1,0),a,b,c),a),Is.LessThan(1e-12),"頂点 a が最近");
            Assert.That(math.distance(MeshSphereGap.ClosestPointOnTriangle(new double3(1,-1,0),a,b,c),new double3(1,0,0)),Is.LessThan(1e-12),"辺 ab 上");
            Assert.That(math.distance(MeshSphereGap.ClosestPointOnTriangle(new double3(1,1,5),a,b,c),new double3(1,1,0)),Is.LessThan(1e-12),"面の内側へ射影");
            Assert.That(math.distance(MeshSphereGap.ClosestPointOnTriangle(new double3(3,3,0),a,b,c),new double3(1,1,0)),Is.LessThan(1e-12),"辺 bc 上");
        }

        [Test]
        public void LogicalRoundTripKeepsMicrometerPrecisionAtTheMoonScale(){
            foreach(double y in new[]{2*R,2*R+0.0001,-2*R-0.0123456,R-0.00001}){
                Assert.That(DemoLogical.TryFromDouble3(new double3(0.25,y,-1.5),out global::Omni.Logical.Vector3 logical),Is.True);
                Assert.That(DemoLogical.TryToDouble3(in logical,out double3 back),Is.True);
                Assert.That(back.y,Is.EqualTo(y).Within(1e-9),"Logical を通しても 1 nm 以内: y = "+y);
                Assert.That(back.x,Is.EqualTo(0.25).Within(1e-12));
            }
        }

        [Test]
        public void TeleportPutsTheBallOnTheContactPoint(){
            foreach(MoonContactPair pair in new[]{MoonContactPair.OrdinaryAndVgA,MoonContactPair.VgAAndVgB}){
                foreach(double distance in new[]{0.5,20.0,300.0}){
                    double3 camera=MoonContactLayout.TeleportCameraPosition(pair,distance);
                    var ball=new ViewpointBall{Distance=distance};
                    double3 center=ball.CenterFor(camera,DemoLogical.Forward(0,0));
                    Assert.That(math.distance(center,MoonContactLayout.ContactPoint(pair)),Is.LessThan(1e-9),pair+" "+distance+" m");
                    Assert.That(math.distance(camera,MoonContactLayout.ContactPoint(pair)),Is.EqualTo(distance).Within(1e-9));
                }
            }
        }

        [Test]
        public void ViewpointBallScaleStaysInRange(){
            var ball=new ViewpointBall{Distance=1};
            ball.Scale(1e-9);
            Assert.That(ball.Distance,Is.EqualTo(1e-3).Within(1e-12));
            ball.Scale(1e30);
            Assert.That(ball.Distance,Is.EqualTo(ViewpointBall.MaximumDistance));
        }

        [Test]
        public void ReportShowsGapAndBurialInMillimetersWithSign(){
            double3 viewpoint=MoonContactLayout.TeleportCameraPosition(MoonContactPair.VgAAndVgB,0.5);
            double3 ballCenter=MoonContactLayout.ContactPoint(MoonContactPair.VgAAndVgB);
            // B を 1 mm 離す: 隙間 +1 mm。
            var apart=new MoonContactReport(MoonContactPair.VgAAndVgB,MoonContactLayout.OrdinaryCenter(0),MoonContactLayout.VgACenter,MoonContactLayout.VgBCenter+new double3(0,-0.001,0),0,double.NaN,viewpoint,ballCenter);
            Assert.That(apart.GapMeters,Is.EqualTo(0.001).Within(1e-9));
            string text=apart.Format();
            Assert.That(text,Does.Contain("+1.000000 mm"));
            Assert.That(text,Does.Contain("VG 月 A ↔ VG 月 B"));
            Assert.That(text,Does.Not.Contain("普通月メッシュ"),"VG どうしの組は、普通月の行を出さない");
            // B を 2.5 mm 埋める。
            var buried=new MoonContactReport(MoonContactPair.VgAAndVgB,MoonContactLayout.OrdinaryCenter(0),MoonContactLayout.VgACenter,MoonContactLayout.VgBCenter+new double3(0,0.0025,0),0,double.NaN,viewpoint,ballCenter);
            Assert.That(buried.GapMeters,Is.EqualTo(-0.0025).Within(1e-9));
            Assert.That(buried.Format(),Does.Contain("-2.500000 mm"));
            Assert.That(buried.ViewpointToContact,Is.EqualTo(0.5).Within(1e-9));
            Assert.That(buried.BallToContact,Is.EqualTo(0).Within(1e-12));
        }

        [Test]
        public void ReportForTheOrdinaryMoonIncludesMeshGapAndSeparation(){
            double3 viewpoint=MoonContactLayout.TeleportCameraPosition(MoonContactPair.OrdinaryAndVgA,0.5);
            double3 ballCenter=MoonContactLayout.ContactPoint(MoonContactPair.OrdinaryAndVgA);
            var report=new MoonContactReport(MoonContactPair.OrdinaryAndVgA,MoonContactLayout.OrdinaryCenter(0.0004),MoonContactLayout.VgACenter,MoonContactLayout.VgBCenter,0.0004,-0.00001,viewpoint,ballCenter);
            string text=report.Format();
            Assert.That(text,Does.Contain("普通月メッシュの最小の隙間"));
            Assert.That(text,Does.Contain("-0.010000 mm"),"メッシュの隙間 −10 µm");
            Assert.That(text,Does.Contain("+0.400000 mm"),"離した距離 0.4 mm（球どうしの隙間も 0.4 mm）");
            Assert.That(report.GapMeters,Is.EqualTo(0.0004).Within(1e-9));
            Assert.That(report.BallToFirstSurface,Is.EqualTo(MoonContactLayout.SignedDistanceToSphere(ballCenter,MoonContactLayout.OrdinaryCenter(0.0004),R)).Within(1e-12));
        }
    }
}
