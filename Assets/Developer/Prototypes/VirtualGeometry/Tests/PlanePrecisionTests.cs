using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 平面の精度シーンの幾何と、画像からの測定を確かめる。
    /// 幾何: 2 枚の面が重ならず内側の辺が 1 m あく、ボールの高さと食い込みの関係、三人称の視点がボールを中心に捉える。
    /// 測定: 解析的に描いた画像（ボールの球と、高さを自由に変えた水平な面）から、<see cref="PlanePixelMeter"/> が面の高さを画素の大きさより十分よい精度で取り戻す。
    /// 画像を描く側とメーターは、視線の作り方（右・上・前方）を共有しない独立の実装ではない（同じ規約の確認は、実際の描画で右の VG の面が指示と合う、という実測で行う）。
    /// </summary>
    public sealed class PlanePrecisionTests{
        [Test]
        public void FacesDoNotOverlapAndLeaveTheGap(){
            PlanePrecisionLayout layout=PlanePrecisionLayout.Default;
            double3 left=layout.FaceCenter(PlaneSide.Left),right=layout.FaceCenter(PlaneSide.Right);
            double leftEdge=left.x+layout.FaceSize(PlaneSide.Left)*0.5,rightEdge=right.x-layout.FaceSize(PlaneSide.Right)*0.5;
            Assert.That(leftEdge,Is.EqualTo(-0.5),"左の面の内側の辺は x = −0.5");
            Assert.That(rightEdge,Is.EqualTo(0.5),"右の面の内側の辺は x = +0.5");
            Assert.That(rightEdge-leftEdge,Is.EqualTo(layout.GapMeters));
            Assert.That(layout.FaceSize(PlaneSide.Left),Is.EqualTo(1e6),"一辺 1000 km");
            Assert.That(layout.FaceSize(PlaneSide.Right),Is.EqualTo(1e6));
            Assert.That(left.y,Is.EqualTo(0));Assert.That(right.y,Is.EqualTo(0));
            Assert.That(layout.InnerEdgeMidpoint(PlaneSide.Left).x,Is.EqualTo(-0.5));
            Assert.That(layout.InnerEdgeMidpoint(PlaneSide.Right).x,Is.EqualTo(0.5));
        }

        [Test]
        public void InnerEdgeCoordinatesMatchTheirFrames(){
            PlanePrecisionLayout layout=PlanePrecisionLayout.Default;
            // 左の面（物体座標 ±5 m、倍率 10^5）の内側の辺の中点は、物体座標 (+5, 0, 0) → ワールド x = 中心 + 5 × 10^5。
            double3 inObject=layout.InnerEdgeInObject(PlaneSide.Left);
            Assert.That(inObject.x,Is.EqualTo(5));
            Assert.That(layout.FaceCenter(PlaneSide.Left).x+inObject.x*layout.ScaleLeft,Is.EqualTo(layout.InnerEdgeMidpoint(PlaneSide.Left).x).Within(1e-9));
            // 右の VG の面は、惑星ローカルで (−size/2, 0, 0)。
            double3 local=layout.InnerEdgeLocal(PlaneSide.Right);
            Assert.That(local.x,Is.EqualTo(-5e5));
            Assert.That(layout.FaceCenter(PlaneSide.Right).x+local.x,Is.EqualTo(0.5).Within(1e-9));
        }

        [Test]
        public void SideFollowsTheSignOfX(){
            Assert.That(PlanePrecisionLayout.SideAt(-0.001),Is.EqualTo(PlaneSide.Left));
            Assert.That(PlanePrecisionLayout.SideAt(0.001),Is.EqualTo(PlaneSide.Right));
        }

        [Test]
        public void VgMaximumLevelMakesCellsAtMostTenMeters(){
            PlanePrecisionLayout layout=PlanePrecisionLayout.Default;
            int level=layout.VgMaximumLevel(26);
            Assert.That(level,Is.EqualTo(17));
            Assert.That(layout.FaceSize(PlaneSide.Right)/Math.Pow(2,level),Is.LessThanOrEqualTo(PlanePrecisionLayout.TargetCellMeters));
            Assert.That(layout.FaceSize(PlaneSide.Right)/Math.Pow(2,level-1),Is.GreaterThan(PlanePrecisionLayout.TargetCellMeters));
        }

        [Test]
        public void EmbedUnitsAreTenthsOfAMillimeter(){
            Assert.That(PlanePrecisionLayout.BallCenterHeight(0),Is.EqualTo(PlanePrecisionLayout.BallRadius),"食い込み 0: ボールは面に接する");
            Assert.That(PlanePrecisionLayout.BallBottomHeight(0),Is.EqualTo(0));
            Assert.That(PlanePrecisionLayout.BallBottomHeight(1),Is.EqualTo(-1e-4).Within(1e-15),"1 単位 = 0.1 mm の食い込み");
            Assert.That(PlanePrecisionLayout.BallBottomHeight(10),Is.EqualTo(-1e-3).Within(1e-15));
            Assert.That(PlanePrecisionLayout.BallCenterHeight(1100),Is.EqualTo(0).Within(1e-12),"110 mm 食い込むと中心が面の上");
            Assert.That(PlanePrecisionLayout.BallCenterHeight(-5),Is.EqualTo(PlanePrecisionLayout.BallRadius+5e-4).Within(1e-15),"負は浮く");
        }

        [Test]
        public void ThirdPersonCameraAlwaysLooksAtTheBallCenter(){
            double3 ball=new double3(-1.5,0.1095,0.25);
            foreach(double yaw in new[]{0.0,37.5,-120.0,200.0}){
                foreach(double pitch in new[]{0.0,25.0,60.0}){
                    double3 camera=PlaneThirdPerson.CameraPosition(ball,yaw,pitch,0.6);
                    Assert.That(math.distance(camera,ball),Is.EqualTo(0.6).Within(1e-12));
                    double3 look=ball-camera;
                    Assert.That(math.distance(math.normalize(look),DemoLogical.Forward(yaw,pitch)),Is.LessThan(1e-12),"yaw " + yaw + " pitch " + pitch);
                }
            }
        }

        [Test]
        public void HorizontalMoveFollowsTheCameraYaw(){
            double3 forward=PlaneThirdPerson.HorizontalMove(0,1,0);
            Assert.That(math.distance(forward,new double3(0,0,1)),Is.LessThan(1e-12),"yaw 0 の前は +Z");
            double3 right=PlaneThirdPerson.HorizontalMove(0,0,1);
            Assert.That(math.distance(right,new double3(1,0,0)),Is.LessThan(1e-12),"yaw 0 の右は +X");
            double3 turned=PlaneThirdPerson.HorizontalMove(90,1,0);
            Assert.That(math.distance(turned,new double3(1,0,0)),Is.LessThan(1e-12),"yaw 90 の前は +X");
        }

        // ---- 画像からの測定 ----

        private static readonly Color32 BallWhite=new Color32(235,235,235,255);
        private static readonly Color32 BallBlack=new Color32(25,25,28,255);
        private static readonly Color32 BallRed=new Color32(220,30,25,255);
        private static readonly Color32 Background=new Color32(2,2,6,255);

        private static Color32 PlaneColor(PlaneSide side)=>side==PlaneSide.Left?new Color32(64,102,191,255):new Color32(77,153,64,255);

        // 解析的に描く: 視線がボールの球に当たり、その点が面より上なら球、下なら面（面が先に当たる）。球に当たらず下向きなら面。
        private static Color32[] Render(int width,int height,double fov,double3 camera,double yaw,double pitch,double3 ballCenter,double radius,double planeHeight,Color32 plane,bool drawBall=true){
            double3 forward=DemoLogical.Forward(yaw,pitch),right=DemoLogical.Right(yaw),up=math.cross(forward,right);
            double tanHalf=math.tan(fov*math.PI_DBL/360.0),aspect=(double)width/height;
            var pixels=new Color32[width*height];
            for(int y=0;y<height;y++){
                double ndcY=((y+0.5)/height)*2-1;
                for(int x=0;x<width;x++){
                    double ndcX=((x+0.5)/width)*2-1;
                    double3 direction=math.normalize(forward+right*(ndcX*tanHalf*aspect)+up*(ndcY*tanHalf));
                    Color32 color=Background;
                    bool sphere=drawBall&&PlanePixelMeter.TryIntersectSphere(camera,direction,ballCenter,radius,out double3 hit);
                    if(sphere){
                        PlanePixelMeter.TryIntersectSphere(camera,direction,ballCenter,radius,out double3 p);
                        if(p.y>=planeHeight){
                            double dy=p.y-ballCenter.y;
                            color=Math.Abs(dy)<0.004?BallRed:((int)Math.Floor((p.x-ballCenter.x)*40)+(int)Math.Floor((p.z-ballCenter.z)*40))%2==0?BallWhite:BallBlack;
                        }else{
                            color=plane;
                        }
                    }else if(direction.y<0&&camera.y>planeHeight){
                        color=plane;
                    }
                    pixels[y*width+x]=color;
                }
            }
            return pixels;
        }

        private static float HueOf(Color32 color){
            Color.RGBToHSV(color,out float hue,out float _,out float _);
            return hue*360f;
        }

        [Test]
        public void PlanenessSeparatesTheBallFromTheFace(){
            float blue=HueOf(PlaneColor(PlaneSide.Left)),green=HueOf(PlaneColor(PlaneSide.Right));
            Assert.That(PlanePixelMeter.Planeness(BallWhite,blue),Is.LessThan(0.1f));
            Assert.That(PlanePixelMeter.Planeness(BallBlack,blue),Is.LessThan(0.2f));
            Assert.That(PlanePixelMeter.Planeness(BallRed,blue),Is.EqualTo(0f).Within(1e-6f));
            Assert.That(PlanePixelMeter.Planeness(BallRed,green),Is.EqualTo(0f).Within(1e-6f));
            Assert.That(PlanePixelMeter.Planeness(Background,blue),Is.EqualTo(0f).Within(1e-6f));
            Assert.That(PlanePixelMeter.Planeness(PlaneColor(PlaneSide.Left),blue),Is.GreaterThan(0.5f));
            Assert.That(PlanePixelMeter.Planeness(PlaneColor(PlaneSide.Right),green),Is.GreaterThan(0.5f));
            Assert.That(PlanePixelMeter.Planeness(PlaneColor(PlaneSide.Left),green),Is.EqualTo(0f).Within(1e-6f),"青い面は緑の基準に合わない");
        }

        // 食い込み embedMillimeters のときの測定の視点（PlaneMeasurementPose）で描いて測る。
        [TestCase(0.0,1.0)]
        [TestCase(0.0123,2.0)]
        [TestCase(-0.003,5.0)]
        [TestCase(0.0,20.0)]
        [TestCase(0.05,60.0)]
        public void MeterRecoversTheRenderedPlaneHeight(double planeHeight,double embedMillimeters){
            const int width=1920,height=1080;
            double radius=PlanePrecisionLayout.BallRadius;
            long units=(long)Math.Round(embedMillimeters*10);
            double pitch=PlaneMeasurementPose.Pitch(units,PlanePrecisionDemo.DefaultPitch);
            // 食い込み embed = 面の高さ − ボール底。
            double3 ball=new double3(-1.5,planeHeight-embedMillimeters*1e-3+radius,0.25);
            double3 camera=PlaneThirdPerson.CameraPosition(ball,30,pitch,PlaneMeasurementPose.Distance);
            Color32 plane=PlaneColor(PlaneSide.Left);
            Color32[] image=Render(width,height,PlaneMeasurementPose.Fov,camera,30,pitch,ball,radius,planeHeight,plane);
            PlanePixelMeter.Result result=PlanePixelMeter.Measure(image,width,height,PlaneMeasurementPose.Fov,camera,30,pitch,ball,radius,HueOf(plane));
            Assert.That(result.Valid,Is.True,result.Reason);
            Assert.That(result.BoundaryHeightMeters,Is.EqualTo(planeHeight).Within(Math.Max(result.MetersPerPixel*0.5,2e-4)),"画素の半分以内で面の高さを取り戻す（1 画素 = "+result.MetersPerPixel*1000+" mm、見下ろし "+pitch+"°）");
            Assert.That(result.Columns,Is.GreaterThanOrEqualTo(5));
            Assert.That(result.BoundaryColumns,Is.GreaterThanOrEqualTo(result.Columns),"境目を見つけた列は、揃った列以上");
            Assert.That(result.ScatterMeters,Is.LessThan(5e-4),"きれいな画像では列間ばらつきが小さい（σ < 0.5 mm）");
            Assert.That(result.MetersPerPixel*1000,Is.LessThan(0.3),"測定の視点では 1 画素が 0.3 mm 未満（1080p）");
        }

        // 描かれるメッシュは球の内側に入る（弦）。メッシュの三角形で測れば、その分を取り込める。粗すぎるメッシュ(24×12 の極の円錐)では 1.7 画素ずれる(診断で確認)ので、48×24 を使う。
        [Test]
        public void MeterWithTheMeshRecoversThePlaneHeightDespiteChordError(){
            const int width=960,height=540;
            double radius=PlanePrecisionLayout.BallRadius;
            UvSphereMesh(48,24,out Vector3[] vertices,out int[] triangles);
            double planeHeight=0.004;
            long units=30;
            double pitch=PlaneMeasurementPose.Pitch(units,PlanePrecisionDemo.DefaultPitch);
            double3 ball=new double3(-1.5,planeHeight-0.003+radius,0.25);
            double3 camera=PlaneThirdPerson.CameraPosition(ball,-20,pitch,PlaneMeasurementPose.Distance);
            Color32 plane=PlaneColor(PlaneSide.Right);
            Color32[] image=RenderMesh(width,height,PlaneMeasurementPose.Fov,camera,-20,pitch,ball,radius,planeHeight,plane,vertices,triangles);
            PlanePixelMeter.Result viaMesh=PlanePixelMeter.Measure(image,width,height,PlaneMeasurementPose.Fov,camera,-20,pitch,ball,radius,HueOf(plane),PlanePixelMeter.MeshHit(vertices,triangles,ball,2*radius));
            Assert.That(viaMesh.Valid,Is.True,viaMesh.Reason);
            Assert.That(viaMesh.BoundaryHeightMeters,Is.EqualTo(planeHeight).Within(Math.Max(viaMesh.MetersPerPixel,3e-4)),"メッシュの三角形で測ると面の高さに合う");
        }

        [Test]
        public void MeterRefusesWhenTheIntersectionIsHiddenBehindTheBall(){
            const int width=1920,height=1080;
            double radius=PlanePrecisionLayout.BallRadius;
            // 見下ろし 25° では、食い込み 2 mm の交線（ボールの下の 2 mm）は裏側。
            double3 ball=new double3(-1.5,radius-0.002,0.25);
            double3 camera=PlaneThirdPerson.CameraPosition(ball,30,25,PlaneMeasurementPose.Distance);
            Color32 plane=PlaneColor(PlaneSide.Left);
            Color32[] image=Render(width,height,PlaneMeasurementPose.Fov,camera,30,25,ball,radius,0,plane);
            PlanePixelMeter.Result result=PlanePixelMeter.Measure(image,width,height,PlaneMeasurementPose.Fov,camera,30,25,ball,radius,HueOf(plane));
            Assert.That(result.Valid,Is.False,"輪郭の高さを、面の高さとして返してはいけない");
            Assert.That(result.Reason,Does.Contain("裏側"));
        }

        [Test]
        public void MeasurementPitchKeepsTheIntersectionVisible(){
            foreach(long units in new long[]{10,20,50,100,300,1000}){
                double pitch=PlaneMeasurementPose.Pitch(units,PlanePrecisionDemo.DefaultPitch);
                double e=units*PlanePrecisionLayout.UnitMeters;
                Assert.That(pitch,Is.InRange(PlaneMeasurementPose.MinimumPitch,PlanePrecisionDemo.DefaultPitch));
                Assert.That(PlaneMeasurementPose.VisibilityThreshold(pitch),Is.LessThan(e*0.75),"見える下限は食い込みより十分小さい: "+units);
            }
            Assert.That(PlaneMeasurementPose.Pitch(10,25),Is.LessThan(PlaneMeasurementPose.Pitch(300,25)),"食い込みが小さいほど低く見る");
        }

        private static void UvSphereMesh(int longitude,int latitude,out Vector3[] vertices,out int[] triangles){
            int columns=longitude+1,rows=latitude+1;
            vertices=new Vector3[columns*rows];
            for(int y=0;y<rows;y++){
                double lat=((double)y/latitude-0.5)*Math.PI;
                for(int x=0;x<columns;x++){
                    double lon=(double)x/longitude*2*Math.PI-Math.PI;
                    vertices[y*columns+x]=new Vector3((float)(Math.Cos(lat)*Math.Cos(lon)),(float)Math.Sin(lat),(float)(Math.Cos(lat)*Math.Sin(lon)))*0.5f;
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

        // メッシュの三角形で描く（球の外接球に当たる視線だけを三角形で調べる）。
        private static Color32[] RenderMesh(int width,int height,double fov,double3 camera,double yaw,double pitch,double3 ballCenter,double radius,double planeHeight,Color32 plane,Vector3[] vertices,int[] triangles){
            double3 forward=DemoLogical.Forward(yaw,pitch),right=DemoLogical.Right(yaw),up=math.cross(forward,right);
            double tanHalf=math.tan(fov*math.PI_DBL/360.0),aspect=(double)width/height;
            var pixels=new Color32[width*height];
            for(int y=0;y<height;y++){
                double ndcY=((y+0.5)/height)*2-1;
                for(int x=0;x<width;x++){
                    double ndcX=((x+0.5)/width)*2-1;
                    double3 direction=math.normalize(forward+right*(ndcX*tanHalf*aspect)+up*(ndcY*tanHalf));
                    Color32 color=Background;
                    bool hitMesh=false;double3 p=default;
                    if(PlanePixelMeter.TryIntersectSphere(camera,direction,ballCenter,radius*1.01,out double3 _)){
                        hitMesh=PlanePixelMeter.TryIntersectMesh(vertices,triangles,ballCenter,2*radius,camera,direction,out p);
                    }
                    if(hitMesh){
                        if(p.y>=planeHeight){
                            double dy=p.y-ballCenter.y;
                            color=Math.Abs(dy)<0.004?BallRed:((int)Math.Floor((p.x-ballCenter.x)*40)+(int)Math.Floor((p.z-ballCenter.z)*40))%2==0?BallWhite:BallBlack;
                        }else{
                            color=plane;
                        }
                    }else if(direction.y<0&&camera.y>planeHeight){
                        color=plane;
                    }
                    pixels[y*width+x]=color;
                }
            }
            return pixels;
        }

        [Test]
        public void MeterRefusesWhenTheBallIsNotDrawn(){
            const int width=1920,height=1080;
            double radius=PlanePrecisionLayout.BallRadius;
            double3 ball=new double3(-1.5,radius-0.002,0.25);
            double3 camera=PlaneThirdPerson.CameraPosition(ball,0,25,PlaneMeasurementPose.Distance);
            Color32 plane=PlaneColor(PlaneSide.Left);
            Color32[] image=Render(width,height,PlaneMeasurementPose.Fov,camera,0,25,ball,radius,0,plane,drawBall:false);
            PlanePixelMeter.Result result=PlanePixelMeter.Measure(image,width,height,PlaneMeasurementPose.Fov,camera,0,25,ball,radius,HueOf(plane));
            Assert.That(result.Valid,Is.False,"ボールが描かれていない画像は合格にしない");
            Assert.That(result.Reason,Is.Not.Empty);
        }

        [Test]
        public void MeterRefusesWhenTheFaceColorIsIndistinguishable(){
            const int width=960,height=540;
            double radius=PlanePrecisionLayout.BallRadius;
            double3 ball=new double3(-1.5,radius-0.002,0.25);
            double3 camera=PlaneThirdPerson.CameraPosition(ball,0,25,PlaneMeasurementPose.Distance);
            var gray=new Color32(140,140,140,255);
            Color32[] image=Render(width,height,PlaneMeasurementPose.Fov,camera,0,25,ball,radius,0,gray);
            PlanePixelMeter.Result result=PlanePixelMeter.Measure(image,width,height,PlaneMeasurementPose.Fov,camera,0,25,ball,radius,HueOf(PlaneColor(PlaneSide.Left)));
            Assert.That(result.Valid,Is.False);
            Assert.That(result.Reason,Does.Contain("面の色"));
        }

        [Test]
        public void MeterRejectsBadImages(){
            Assert.That(PlanePixelMeter.Measure(null,10,10,50,double3.zero,0,0,new double3(0,0,1),0.11,200f).Valid,Is.False);
            Assert.That(PlanePixelMeter.Measure(new Color32[100*100],100,100,50,double3.zero,0,0,new double3(0,0,-1),0.11,200f).Valid,Is.False,"ボールが視点の後ろ");
        }
    }
}
