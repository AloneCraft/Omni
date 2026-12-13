using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEngine;
using L=Omni.Logical;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 地表（軌道から地上数 m まで）の純粋な部分の検査: メッシュ球と地形の切替の状態機械、地面までのズーム・最低高度・速さ・周回、
    /// 天体と一緒に回る追従（天体固定座標でのカメラの保持）、地表の定義。画面は SolarSystemSurfacePlayCheck（batch の Play 確認）で確かめる。
    /// </summary>
    public sealed class SolarSurfaceTests{
        private const double Radius=1737400,Hmax=11000,Ground=Radius+500,Eye=2;

        [TestCase(0)]
        [TestCase(4)]
        [TestCase(1024)]
        public void VisibleCutCompletenessIsIndependentOfFutureRefinement(int pending){
            var readiness=new SolarSurfaceReadiness(true,true,200,0,pending);
            Assert.That(readiness.NavigationReady,Is.True,"現在の描画完全性と経路の移動許可は別の契約");
            Assert.That(readiness.Settled,Is.EqualTo(pending==0),"観察の完了は生成仕事が終わってから");
        }

        [TestCase(false,true,200,0,0,0)]
        [TestCase(true,false,200,0,0,0)]
        [TestCase(true,true,0,0,0,0)]
        [TestCase(true,true,200,1,0,0)]
        [TestCase(true,true,200,0,1,0)]
        [TestCase(true,true,200,0,0,1)]
        public void AnUnavailableOrIncompleteCutCannotAuthorizeDescent(bool validated,bool roots,int drawn,int unavailable,int dropped,int describeFailed){
            var readiness=new SolarSurfaceReadiness(validated,roots,drawn,unavailable,0,dropped,describeFailed);
            Assert.That(readiness.NavigationReady,Is.False);
            Assert.That(readiness.Settled,Is.False);
        }

        [Test]
        public void VisibleReadinessAloneDoesNotMeasureTheRequiredFutureRegion(){
            var clock=new SolarLandingProgress();
            for(int frame=0;frame<120;frame++){
                var readiness=new SolarSurfaceReadiness(true,true,200,0,frame%2==0?4:0);
                clock.Advance(1.0/30,readiness.NavigationReady);
            }
            Assert.That(clock.Elapsed,Is.EqualTo(4).Within(1e-12));
            Assert.That(clock.Rate,Is.EqualTo(1));
        }

        // ---- 切替の状態機械 ----

        private static SolarSurfaceSwitch.Input Near(SolarBody? candidate,double altitudeRadii,bool ready=true,bool shading=true,bool blocked=false)
            =>new SolarSurfaceSwitch.Input(candidate,altitudeRadii,10,14,ready,shading,blocked);

        private static void Step(SolarSurfaceSwitch machine,in SolarSurfaceSwitch.Input input,int frames){for(int i=0;i<frames;i++){machine.Step(in input);}}

        [Test]
        public void TheTerrainStartsWithinTheWarmAltitudeAndOnlyThenReplacesTheMesh(){
            var machine=new SolarSurfaceSwitch();
            Step(machine,Near(SolarBody.Moon,11),5);
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Far));
            Assert.That(machine.TerrainActive,Is.False);Assert.That(machine.MeshVisible,Is.True);Assert.That(machine.MeshShrunk,Is.False);
            machine.Step(Near(SolarBody.Moon,9));
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Warm));
            Assert.That(machine.TerrainActive,Is.True);Assert.That(machine.MeshShrunk,Is.False);
            Assert.That(machine.MeshVisible,Is.True,"地形の描画を確認するまで元の大きさのメッシュ球を表示する");
            Step(machine,Near(SolarBody.Moon,9),SolarSurfaceSwitch.ReadyFramesForNear-1);
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Warm));
            Assert.That(machine.MeshShrunk,Is.True,"描画できる地形は奥へ縮めた球より手前に出る");
            machine.Step(Near(SolarBody.Moon,9));
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Near));
            Assert.That(machine.MeshVisible,Is.False);Assert.That(machine.Body,Is.EqualTo(SolarBody.Moon));
        }

        [Test]
        public void TheMeshIsNeverHiddenWhileTheTerrainOrTheLightingIsNotReady(){
            var notReady=new SolarSurfaceSwitch();
            Step(notReady,Near(SolarBody.Moon,1,ready:false),100);
            Assert.That(notReady.State,Is.EqualTo(SolarSurfaceState.Warm));Assert.That(notReady.MeshVisible,Is.True);
            Assert.That(notReady.MeshShrunk,Is.False);
            var noLighting=new SolarSurfaceSwitch();
            Step(noLighting,Near(SolarBody.Moon,1,shading:false),100);
            Assert.That(noLighting.State,Is.EqualTo(SolarSurfaceState.Warm));Assert.That(noLighting.MeshVisible,Is.True,"照明の入力が無い間は、地形だけにしない（Fail Closed）");
            Assert.That(noLighting.MeshShrunk,Is.False);
        }

        [Test]
        public void ALostLightingInputBringsTheMeshBack(){
            var machine=new SolarSurfaceSwitch();
            Step(machine,Near(SolarBody.Moon,1),SolarSurfaceSwitch.ReadyFramesForNear+1);
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Near));
            machine.Step(Near(SolarBody.Moon,1,shading:false));
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Warm));Assert.That(machine.MeshVisible,Is.True);
            Assert.That(machine.MeshShrunk,Is.False);
        }

        [Test]
        public void TheTerrainIsReleasedBeyondTheCoolAltitudeWithHysteresisAndTheMeshReturnsFirst(){
            var machine=new SolarSurfaceSwitch();
            Step(machine,Near(SolarBody.Moon,1),SolarSurfaceSwitch.ReadyFramesForNear+1);
            machine.Step(Near(SolarBody.Moon,12));
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Near),"10R と 14R の間は、地形を持っていれば続ける（ヒステリシス）");
            machine.Step(Near(SolarBody.Moon,15));
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Cooling));
            Assert.That(machine.MeshVisible,Is.True,"メッシュ球を先に出してから地形を外す");
            Assert.That(machine.TerrainActive,Is.True);
            Assert.That(machine.MeshShrunk,Is.True);
            machine.Step(Near(SolarBody.Moon,15));
            Assert.That(machine.State,Is.EqualTo(SolarSurfaceState.Far));Assert.That(machine.Body,Is.Null);Assert.That(machine.TerrainActive,Is.False);
            Assert.That(machine.MeshShrunk,Is.False);
        }

        [Test]
        public void ABlockedOrChangedCandidateReleasesTheTerrainAndOnlyOneBodyHasItAtATime(){
            var blocked=new SolarSurfaceSwitch();
            Step(blocked,Near(SolarBody.Moon,1),3);
            blocked.Step(Near(SolarBody.Moon,1,blocked:true));
            Assert.That(blocked.State,Is.EqualTo(SolarSurfaceState.Cooling));
            var other=new SolarSurfaceSwitch();
            Step(other,Near(SolarBody.Moon,1),SolarSurfaceSwitch.ReadyFramesForNear+1);
            other.Step(Near(SolarBody.Mars,1));
            Assert.That(other.State,Is.EqualTo(SolarSurfaceState.Cooling),"別の天体の地形へは、いったん外してから");
            other.Step(Near(SolarBody.Mars,1));
            Assert.That(other.State,Is.EqualTo(SolarSurfaceState.Far));
            other.Step(Near(SolarBody.Mars,1));
            Assert.That(other.Body,Is.EqualTo(SolarBody.Mars));
        }

        // ---- カメラ ----

        private sealed class FixedBodies:SolarSystemCameraController.IBodyState{
            public L.Vector3 Moon=SolarSystemMath.Vector(0,0,0);
            public L.Vector3 Position(SolarBody body)=>body==SolarBody.Moon?this.Moon:SolarSystemMath.Vector(0,-1e13,0);
            public double Radius(SolarBody body)=>body==SolarBody.Moon?SolarSurfaceTests.Radius:1;
        }

        private sealed class FlatGround:ISolarSurfaceProbe,ISolarBodyFrames{
            public bool Active=true;
            public double GroundRadius=SolarSurfaceTests.Ground;
            public double AngleRadians;
            public bool CanLand(SolarBody body)=>body==SolarBody.Moon;
            public bool IsSurfaceBody(SolarBody body)=>this.Active&&body==SolarBody.Moon;
            public bool TryGroundRadius(SolarBody body,Double3 direction,out double radius){radius=this.GroundRadius;return !double.IsNaN(this.GroundRadius);}
            public double EyeHeightMeters=>Eye;
            public bool IsSettled=true;
            public bool NavigationReady=>this.Active;
            public bool Settled=>this.IsSettled;
            public double MeanAlbedo(SolarBody body)=>0.5;
            public System.Collections.Generic.IReadOnlyList<Double3> LandingSites(SolarBody body)=>null;
            // 天体固定座標の Y 軸まわりの回転。
            public Matrix3 BodyToWorld(SolarBody body){
                double c=Math.Cos(this.AngleRadians),s=Math.Sin(this.AngleRadians);
                return new Matrix3(c,0,s,0,1,0,-s,0,c);
            }
        }

        private static (SolarSystemCameraController camera,FixedBodies bodies,FlatGround ground) Camera(double altitude=double.NaN){
            var bodies=new FixedBodies();
            var ground=new FlatGround();
            var camera=new SolarSystemCameraController{Surface=ground,Frames=ground};
            Double3 offset=new Double3(0,0,-(double.IsNaN(altitude)?4*Radius:ground.GroundRadius+altitude));
            camera.PlaceRelative(SolarBody.Moon,offset,bodies);
            return (camera,bodies,ground);
        }

        private static double Distance(SolarSystemCameraController camera,FixedBodies bodies)=>SolarSystemMath.Difference(camera.Position,bodies.Moon).Length;

        [Test]
        public void TheWheelZoomsFromOrbitDownToTheEyeHeightAboveTheGroundAndStopsThere(){
            var (camera,bodies,_)=Camera();
            double previous=Distance(camera,bodies);
            for(int step=0;step<200;step++){
                camera.Zoom(1,bodies);
                double now=Distance(camera,bodies);
                Assert.That(now,Is.LessThanOrEqualTo(previous+1e-6),"ズームで遠ざからない");
                Assert.That(now,Is.GreaterThanOrEqualTo(Ground+Eye-1e-6),"地面より下へは入らない");
                previous=now;
            }
            Assert.That(Distance(camera,bodies),Is.EqualTo(Ground+Eye).Within(1e-6),"最後は目の高さ");
        }

        [Test]
        public void TheZoomStepScalesTheAltitudeAboveTheGroundNotTheDistanceFromTheCentre(){
            var (camera,bodies,_)=Camera(altitude:1000);
            camera.Zoom(1,bodies);
            Assert.That(Distance(camera,bodies)-Ground,Is.EqualTo(1000/SolarSystemCameraController.ZoomStep).Within(1e-6));
        }

        [Test]
        public void WithoutATerrainTheOldFloorOfRadiusTimesOnePointZeroTwoStillApplies(){
            var (camera,bodies,ground)=Camera();
            ground.Active=false;
            for(int step=0;step<200;step++){camera.Zoom(1,bodies);}
            Assert.That(Distance(camera,bodies),Is.EqualTo(Radius*(1+camera.MinimumAltitudeFraction)).Within(1e-3));
        }

        [Test]
        public void AnUnknownGroundHeightStopsAtTheHighestPossibleGroundNotBelowIt(){
            var (camera,bodies,ground)=Camera();
            ground.GroundRadius=Radius+Hmax;   // 届いていない所は、地面が取りうる最大の半径が返る
            for(int step=0;step<200;step++){camera.Zoom(1,bodies);}
            Assert.That(Distance(camera,bodies),Is.EqualTo(Radius+Hmax+Eye).Within(1e-6));
        }

        [Test]
        public void TheSpeedOnTheGroundFollowsTheAltitudeDownToHalfAMetre(){
            var (nearGround,bodiesNear,_)=Camera(altitude:2);
            var input=new SolarSystemInputSnapshot{Move=new V(0,0,1),DeltaTime=0.1f};
            nearGround.Update(input,bodiesNear);
            double nearSpeed=nearGround.LastSpeed;
            var (high,bodiesHigh,_)=Camera(altitude:2000);
            high.Update(input,bodiesHigh);
            Assert.That(high.LastSpeed/nearSpeed,Is.EqualTo(1000).Within(1),"高度 2 m と 2 km の速さの比");
            Assert.That(nearSpeed,Is.LessThan(5),"地上の目の高さでは歩ける速さ");
        }

        [Test]
        public void AnOrbitDragMovesLessNearTheGroundThanHighAbove(){
            var (high,bodiesHigh,_)=Camera(altitude:Radius);
            var (low,bodiesLow,_)=Camera(altitude:10);
            Double3 highBefore=SolarSystemMath.Difference(high.Position,bodiesHigh.Moon),lowBefore=SolarSystemMath.Difference(low.Position,bodiesLow.Moon);
            high.Orbit(new Vector2(40,0),bodiesHigh);low.Orbit(new Vector2(40,0),bodiesLow);
            double highTurn=Math.Acos(Math.Min(1,Double3.Dot(highBefore.Normalized,SolarSystemMath.Difference(high.Position,bodiesHigh.Moon).Normalized)));
            double lowTurn=Math.Acos(Math.Min(1,Double3.Dot(lowBefore.Normalized,SolarSystemMath.Difference(low.Position,bodiesLow.Moon).Normalized)));
            Assert.That(lowTurn,Is.LessThan(highTurn*1e-3));
        }

        [Test]
        public void ACameraNearTheGroundTurnsWithTheBodyAndKeepsItsBodyFixedPositionExactly(){
            var (camera,bodies,ground)=Camera(altitude:100);
            // 天体固定座標の点の真上、地平線を見る。
            var up=new Double3(0.6,0.0,-0.8);
            camera.PlaceOnSurface(SolarBody.Moon,up,100,new Double3(0,1,0),up,bodies);
            Assert.That(camera.BodyLocked,Is.True);
            Double3 before=ground.BodyToWorld(SolarBody.Moon).Transposed*SolarSystemMath.Difference(camera.Position,bodies.Moon);
            Assert.That(before.Length,Is.EqualTo(Ground+100).Within(1e-6));
            for(int frame=0;frame<1000;frame++){
                ground.AngleRadians+=10*Math.PI/180;   // 1 フレームに 10°（時間倍率が高い自転）
                camera.Update(new SolarSystemInputSnapshot{DeltaTime=0.016f},bodies);
            }
            Double3 after=ground.BodyToWorld(SolarBody.Moon).Transposed*SolarSystemMath.Difference(camera.Position,bodies.Moon);
            Assert.That((after-before).Length,Is.LessThan(1e-6),"1000 フレーム回しても天体固定座標の位置が 1 µm 以内で変わらない");
        }

        [Test]
        public void TheCameraStopsTurningWithTheBodyBeyondOneAndAHalfRadii(){
            var (camera,bodies,_)=Camera(altitude:100);
            Assert.That(camera.BodyLocked,Is.True,"地面の近くでは天体と一緒に回る");
            for(int i=0;i<40;i++){camera.Zoom(-3,bodies);}
            // 解除の判定は Update の中（毎フレーム）で行う。
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=0.016f},bodies);
            Assert.That(camera.BodyLocked,Is.False,"遠ざかると慣性系の表現に戻る");
        }

        // ---- 露出と着陸 ----

        [Test]
        public void TheExposureUsesTheSurfaceColoursAlbedoOnlyNearAWorkingTerrain(){
            var ground=new FlatGround();
            Assert.That(SolarSystemExposure.AlbedoFor(SolarBody.Moon,0.5,ground),Is.EqualTo(0.5f),"地表の近くでは、描いている色の反射率");
            Assert.That(SolarSystemExposure.AlbedoFor(SolarBody.Moon,3,ground),Is.EqualTo(SolarSystemExposure.MeanAlbedo(SolarBody.Moon)),"遠くは球の表の値のまま");
            ground.Active=false;
            Assert.That(SolarSystemExposure.AlbedoFor(SolarBody.Moon,0.5,ground),Is.EqualTo(SolarSystemExposure.MeanAlbedo(SolarBody.Moon)),"地形が無ければ表の値");
            Assert.That(SolarSystemExposure.AlbedoFor(SolarBody.Moon,0.5,null),Is.EqualTo(SolarSystemExposure.MeanAlbedo(SolarBody.Moon)));
            // 反射率が高いほど露出は下がり、月の地面が白く飛ばない。
            Assert.That(SolarSystemExposure.EvFor(2,0.5f,1),Is.LessThan(SolarSystemExposure.EvFor(2,0.12f,1)));
        }

        // ---- 色 pack の焼成(ミップによる平均化) ----

        /// <summary>1 画素ごとに白黒が入れ替わる元画像(最も荒い模様)。階層が浅い(粗い)Cell の画素は面積で平均されて灰色に近づき、元と同じ細かさでは白黒のままであること。</summary>
        [Test]
        public void CoarseLevelsAverageTheSourceInsteadOfSamplingOnePoint(){
            const int width=256,height=128;
            var pixels=new byte[width*height];
            for(int y=0;y<height;y++){for(int x=0;x<width;x++){pixels[y*width+x]=(byte)(((x+y)&1)==0?255:0);}}
            var pyramid=new Omni.SolarSystem.Editor.SolarSurfacePackBuilder.ColorPyramid(pixels,width,height,1);
            var white=new float[]{1,1,1};
            VirtualGeometry.Streaming.DirectionColorSampler fine=pyramid.CreateSampler(0,white),coarse=pyramid.CreateSampler(4,white);
            var random=new System.Random(7);
            double fineDeviation=0,coarseDeviation=0;
            const int count=400;
            for(int i=0;i<count;i++){
                double longitude=(random.NextDouble()*2-1)*Math.PI,latitude=Math.Asin(random.NextDouble()*1.6-0.8);
                double x=Math.Cos(latitude)*Math.Cos(longitude),y=Math.Sin(latitude),z=Math.Cos(latitude)*Math.Sin(longitude);
                fine(x,y,z,out byte fr,out _,out _);coarse(x,y,z,out byte cr,out _,out _);
                fineDeviation+=Math.Abs(fr-127.5);coarseDeviation+=Math.Abs(cr-127.5);
            }
            // 元と同じ細かさの双一次補間は、ランダムな位置で白黒の間の値になるが、灰色(127.5)からは平均 30 ほど離れる(実測 31.6)。
            Assert.That(fineDeviation/count,Is.GreaterThan(20),"元と同じ細かさでは白黒の起伏が残る(1 点の補間)");
            Assert.That(fineDeviation,Is.GreaterThan(4*coarseDeviation),"粗い階層は元の細かさより起伏が 1/4 未満");
            Assert.That(coarseDeviation/count,Is.LessThan(8),"粗い階層(lod 4)は面積で平均されて灰色になる");
        }

        [Test]
        public void ASingleColourImageStaysTheSameAtEveryLevelAndTheTintIsApplied(){
            const int width=64,height=32;
            var pixels=new byte[width*height];
            for(int i=0;i<pixels.Length;i++){pixels[i]=200;}
            var pyramid=new Omni.SolarSystem.Editor.SolarSurfacePackBuilder.ColorPyramid(pixels,width,height,1);
            foreach(double lod in new[]{0.0,0.5,2.0,3.7,50.0}){
                pyramid.CreateSampler(lod,new float[]{1f,0.5f,0.25f})(0.3,0.5,Math.Sqrt(1-0.34),out byte r,out byte g,out byte b);
                Assert.That(r,Is.EqualTo(200).Within(1),"lod "+lod);
                Assert.That(g,Is.EqualTo(100).Within(1));
                Assert.That(b,Is.EqualTo(50).Within(1));
            }
        }

        // ---- 着陸地点の選び方 ----

        // 太陽が +X の天体で、赤道上の経度 lon(度)の地点。太陽高度 = 90° − lon(赤道上)。
        private static Double3 Equator(double longitudeDegrees,double latitudeDegrees=0){
            double lat=latitudeDegrees*Math.PI/180,lon=longitudeDegrees*Math.PI/180;
            return new Double3(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon));
        }

        [Test]
        public void TheChooserTakesTheSiteNearestTheIdealOneInsideTheSunElevationWindow(){
            Double3 sun=new Double3(1,0,0);
            Double3 ideal=Equator(65);                                    // 太陽高度 25°
            var sites=new List<Double3>{
                Equator(85),                                              // 太陽高度 5°(窓の外。理想に近くても選ばない)
                Equator(10),Equator(40),                                  // 80°・50°(窓の外)
                Equator(72),                                              // 18°(窓の中、理想から 7°)
                Equator(66,3),                                            // 24° 付近(窓の中、理想から約 3.2°)
            };
            Double3 chosen=SolarLandingSiteChooser.Choose(sites,sun,ideal,SolarSystemDirector.LandingSunElevationDegrees);
            Assert.That(Double3.Dot(chosen,sites[4]),Is.EqualTo(1).Within(1e-9),"窓の中で理想に最も近い候補");
            Assert.That(chosen.Length,Is.EqualTo(1).Within(1e-9),"単位方向");
        }

        [Test]
        public void TheChooserPrefersTheSmallerSunElevationErrorAtTheSameDistance(){
            Double3 sun=new Double3(1,0,0);
            Double3 ideal=Equator(63);                                     // 太陽高度 27°
            // 理想から同じ角距離(5°)で、一方は太陽高度 22°(目標の 25° から 3°)、一方は 32°(7°)。
            Double3 near=Equator(68),far=Equator(58);
            double nearElevation=Math.Asin(Double3.Dot(near,sun))*180/Math.PI,farElevation=Math.Asin(Double3.Dot(far,sun))*180/Math.PI;
            Assert.That(Math.Abs(nearElevation-25),Is.LessThan(Math.Abs(farElevation-25)));
            Double3 chosen=SolarLandingSiteChooser.Choose(new List<Double3>{far,near},sun,ideal,25);
            Assert.That(Double3.Dot(chosen,near),Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void TheChooserFallsBackToTheIdealSiteWhenThereIsNoUsableCandidate(){
            Double3 sun=new Double3(1,0,0),ideal=Equator(65);
            Assert.That(SolarLandingSiteChooser.Choose(null,sun,ideal,25),Is.EqualTo(ideal));
            Assert.That(SolarLandingSiteChooser.Choose(new List<Double3>(),sun,ideal,25),Is.EqualTo(ideal));
            Assert.That(SolarLandingSiteChooser.Choose(new List<Double3>{Equator(88),Equator(5)},sun,ideal,25),Is.EqualTo(ideal),"全て太陽高度の窓の外");
            Assert.That(SolarLandingSiteChooser.Choose(new List<Double3>{Equator(70)},new Double3(0,0,0),ideal,25),Is.EqualTo(ideal),"太陽の向きが無い");
        }

        [TestCase(SolarBody.Moon)]
        [TestCase(SolarBody.Mercury)]
        [TestCase(SolarBody.Mars)]
        public void TheLandingSiteTablesAreWellFormedAndSpreadOverTheBody(SolarBody body){
            Assert.That(SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition),Is.True);
            double[] table=definition.LandingSites;
            Assert.That(table,Is.Not.Null);
            Assert.That(table.Length%2,Is.EqualTo(0));
            int count=table.Length/2;
            Assert.That(count,Is.GreaterThanOrEqualTo(400),"候補の数");
            var quadrants=new int[8];
            var seen=new HashSet<(int,int)>();
            for(int i=0;i<count;i++){
                double latitude=table[2*i],longitude=table[2*i+1];
                Assert.That(Math.Abs(latitude),Is.LessThanOrEqualTo(72.01),"緯度");
                Assert.That(longitude,Is.InRange(-180.0,180.0),"経度");
                Assert.That(seen.Add(((int)Math.Round(latitude*1000),(int)Math.Round(longitude*1000))),Is.True,"重複した候補");
                quadrants[(latitude>=0?0:4)+(int)Math.Min(3,Math.Floor((longitude+180)/90))]++;
            }
            foreach(int n in quadrants){Assert.That(n,Is.GreaterThan(count/40),"南北・経度 90° ごとの 8 つの区画のどれにも候補がある");}
        }

        /// <summary>
        /// 候補の足元の画素が、色の元画像でも全球平均の 0.55〜1.8 倍(火星は 0.45〜2.1 倍)に入ること(生成の条件の、±1〜2 画素ずらした点の範囲と同じ。平均も生成と同じ cos 緯度の重みの値)。全候補を見る。
        /// 元画像(Build/SolarSurfaces/_prepared、Git 管理外)が無い環境、または表を作った元画像と違う(sha256 が違う)ときは判定できない。
        /// </summary>
        [TestCase(SolarBody.Moon)]
        [TestCase(SolarBody.Mercury)]
        [TestCase(SolarBody.Mars)]
        public void EveryLandingSiteSitsOnAPixelNearTheBodyAverage(SolarBody body){
            SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition);
            (double meanLuminance,string sha)=body switch{
                SolarBody.Moon=>(SolarSurfaceLandingSites.MoonMeanLuminance,SolarSurfaceLandingSites.MoonSourceSha256),
                SolarBody.Mercury=>(SolarSurfaceLandingSites.MercuryMeanLuminance,SolarSurfaceLandingSites.MercurySourceSha256),
                _=>(SolarSurfaceLandingSites.MarsMeanLuminance,SolarSurfaceLandingSites.MarsSourceSha256),
            };
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Build/SolarSurfaces/_prepared"));
            string name=body.ToString().ToLowerInvariant()+"-albedo";
            if(!File.Exists(Path.Combine(folder,name+".json"))){Assert.Inconclusive("焼く前の色の画像がありません(Tools/PrepareSolarSurfaces.py --albedo): "+folder);}
            string json=File.ReadAllText(Path.Combine(folder,name+".json"));
            if(!json.Contains(sha)){Assert.Inconclusive("色の元画像が表を作ったときと違います(Tools/GenerateSolarSurfaceLandingSites.py で作り直す)。");}
            int Int(string key){var m=System.Text.RegularExpressions.Regex.Match(json,@""""+key+@""":\s*(\d+)");return m.Success?int.Parse(m.Groups[1].Value):0;}
            int width=Int("width"),height=Int("height"),channels=Int("channels");if(channels==0){channels=3;}
            var binary=System.Text.RegularExpressions.Regex.Match(json,@"""binary"":\s*""([^""]+)""");
            string path=Path.Combine(folder,binary.Success?binary.Groups[1].Value:name+".rgb8");
            if(width<2||height<2||!File.Exists(path)){Assert.Inconclusive("色の元画像が読めません: "+path);}
            int count=definition.LandingSites.Length/2;
            var pixel=new byte[3];
            double Linear(byte value)=>Math.Pow(value/255.0,2.2);
            using(var stream=File.OpenRead(path)){
                for(int i=0;i<count;i++){
                    double latitude=definition.LandingSites[2*i],longitude=definition.LandingSites[2*i+1];
                    int column=(((int)Math.Floor((longitude+180)/360*width))%width+width)%width,row=Math.Min(height-1,Math.Max(0,(int)Math.Floor((90-latitude)/180*height)));
                    stream.Seek(((long)row*width+column)*channels,SeekOrigin.Begin);
                    Assert.That(stream.Read(pixel,0,channels),Is.EqualTo(channels));
                    double luminance=channels==1?Linear(pixel[0]):0.2126*Linear(pixel[0])+0.7152*Linear(pixel[1])+0.0722*Linear(pixel[2]);
                    // 火星は帯が広い(生成の LIMITS: 1.5 km の陰影の無い反射率で、本物の暗い地域を全部は外さない)。
                    (double low,double high)=body==SolarBody.Mars?(0.45,2.1):(0.55,1.8);
                    Assert.That(luminance/meanLuminance,Is.InRange(low,high),body+" の候補 "+i+" ("+latitude+","+longitude+")");
                }
            }
        }

        // ---- 地表の定義 ----

        [Test]
        public void EveryDefinitionIsConsistentWithTheBodyAndItsPackNames(){
            int count=0;
            foreach(SolarBody body in new[]{SolarBody.Moon,SolarBody.Mercury,SolarBody.Mars}){
                Assert.That(SolarSurfaceCatalog.TryGetForBake(body,out SolarSurfaceDefinition definition),Is.True,body+" の定義");
                count++;
                Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
                Assert.That(definition.ReferenceRadiusMeters,Is.EqualTo(radii.X).Within(radii.X*0.001),body+" の基準半径は IAU の値から 0.1% 以内");
                Assert.That(definition.HeightPackName(0),Does.StartWith(body.ToString().ToLowerInvariant()+"-height-f"));
                Assert.That(definition.AlbedoPackName(5),Does.StartWith(body.ToString().ToLowerInvariant()+"-albedo-f"));
                Assert.That(32767.0*definition.HeightStepMeters,Is.GreaterThanOrEqualTo(definition.HeightMaximumMeters));
                Assert.That(definition.EditorLocation,Is.EqualTo("Build/SolarSurfaces/"+body));
                Assert.That(definition.WebLocation,Is.EqualTo("../SolarSurfaces/"+body));
            }
            Assert.That(count,Is.EqualTo(3));
        }

        [Test]
        public void OnlyBodiesWithAFinishedDefinitionCanBeLandedOn(){
            Assert.That(SolarSurfaceCatalog.TryGet(SolarBody.Moon,out _),Is.True);
            Assert.That(SolarSurfaceCatalog.TryGet(SolarBody.Mercury,out _),Is.True,"水星は高さと色の pack を焼き、Play 確認を通した");
            Assert.That(SolarSurfaceCatalog.TryGet(SolarBody.Mars,out _),Is.True,"火星も高さと色の pack を焼き、Play 確認を通した");
            Assert.That(SolarSurfaceCatalog.TryGet(SolarBody.Venus,out var venus),Is.True);Assert.That(venus.LocalTerrain,Is.True,"Venusの近景は説明付き手続き地形");
            int count=0;
            foreach(SolarSurfaceDefinition definition in SolarSurfaceCatalog.All){Assert.That(definition.Ready,Is.True);count++;}
            Assert.That(count,Is.EqualTo(24),"既存5体と受入後の推定19体");
            var pending=new System.Collections.Generic.List<SolarSurfaceDefinition>(SolarSurfaceCatalog.Pending);
            Assert.That(pending.Count,Is.EqualTo(0));
            var promoted=new System.Collections.Generic.List<SolarSurfaceDefinition>();
            foreach(var definition in SolarSurfaceCatalog.All)if(definition.Body!=SolarBody.Earth&&definition.Body!=SolarBody.Venus&&definition.Body!=SolarBody.Moon&&definition.Body!=SolarBody.Mercury&&definition.Body!=SolarBody.Mars)promoted.Add(definition);
            var seen=new System.Collections.Generic.HashSet<SolarBody>();
            foreach(var definition in promoted){
                Assert.That(seen.Add(definition.Body),Is.True);
                Assert.That(definition.Ready,Is.True);
                Assert.That(SolarSurfaceCatalog.TryGet(definition.Body,out _),Is.True);
                Assert.That(SolarSurfaceCatalog.TryGetForBake(definition.Body,out var candidate),Is.True);
                Assert.That(candidate,Is.SameAs(definition));
                Assert.That(definition.ReferenceRadiusMeters,Is.GreaterThan(0));
                Assert.That(definition.HeightMaximumMeters,Is.LessThanOrEqualTo(32767.0*definition.HeightStepMeters));
                if(definition.Body==SolarBody.Io||definition.Body==SolarBody.Titan||definition.Body==SolarBody.Miranda||definition.Body==SolarBody.Umbriel||definition.Body==SolarBody.Oberon){
                    Assert.That(definition.LocalTerrain,Is.True);
                    Assert.That(definition.Credits,Does.Contain("ProceduralEstimated").And.Contain("not measured topography"));
                    Assert.That(definition.HeightMaximumMeters,Is.GreaterThan(0));
                    Assert.That(definition.AlbedoSourceId,Is.Null,"既存全球Materialの_BaseMapを使い、pack source IDは作らない");
                    Assert.That(definition.DetailSeed,Is.EqualTo(unchecked((uint)(int)definition.Body)));
                    Assert.That(definition.MaximumLevel,Is.EqualTo(26));Assert.That(definition.TargetPixels,Is.EqualTo(4f));Assert.That(definition.TileCacheSlices,Is.EqualTo(768));
                }else{
                    Assert.That(definition.LocalTerrain,Is.False);
                    Assert.That(definition.Credits,Does.Contain("ImageEstimated").And.Contain("coverage Unknown"));
                }
            }
            Assert.That(promoted.FindAll(d=>d.LocalTerrain).Count,Is.EqualTo(5));
            Assert.That(promoted.FindAll(d=>!d.LocalTerrain).Count,Is.EqualTo(14));
            // Ready は公開可否であり、procedural local が焼成入力を持つという意味ではない。
            // 存在しない準備先を渡し、入出力や bake より先に拒否されることを確かめる。
            string missing=Path.Combine(Path.GetTempPath(),"solar-missing-"+Guid.NewGuid().ToString("N"));
            foreach(SolarBody body in new[]{SolarBody.Io,SolarBody.Titan,SolarBody.Miranda,SolarBody.Umbriel,SolarBody.Oberon}){
                Assert.That(SolarSurfaceCatalog.TryGet(body,out var definition),Is.True);
                Assert.Throws<InvalidOperationException>(()=>Omni.SolarSystem.Editor.SolarSurfacePackBuilder.BuildHeights(definition,0,missing,missing),body.ToString());
                Assert.Throws<InvalidOperationException>(()=>Omni.SolarSystem.Editor.SolarSurfacePackBuilder.BuildAlbedo(definition,0,missing,missing),body.ToString());
            }
            foreach(SolarBody body in new[]{SolarBody.Earth,SolarBody.Venus}){
                Assert.That(SolarSurfaceCatalog.TryGet(body,out var definition),Is.True);
                Assert.Throws<FileNotFoundException>(()=>Omni.SolarSystem.Editor.SolarSurfacePackBuilder.BuildHeights(definition,0,missing,missing),body.ToString());
                Assert.Throws<FileNotFoundException>(()=>Omni.SolarSystem.Editor.SolarSurfacePackBuilder.BuildAlbedo(definition,0,missing,missing),body.ToString());
            }

        }

        [Test]
        public void TheMoonDefinitionNamesTheSixFacesOfItsPacksAndIsSelfConsistent(){
            Assert.That(SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition moon),Is.True);
            Assert.That(moon.HeightPackName(3),Is.EqualTo("moon-height-f3.otp"));
            Assert.That(moon.AlbedoPackName(5),Is.EqualTo("moon-albedo-f5.otp"));
            Assert.Throws<ArgumentOutOfRangeException>(()=>moon.HeightPackName(6));
            Assert.That(moon.QuadArcMeters(4),Is.EqualTo(2700).Within(100),"階層 4 の 1 quad は約 2.7 km");
            Assert.That(moon.WarmAltitudeRadii,Is.LessThan(moon.CoolAltitudeRadii));
            Assert.That(moon.ReferenceRadiusMeters,Is.EqualTo(SolarSystemEphemeris.RadiiMeters(SolarBody.Moon).X).Within(SolarSystemEphemeris.RadiiMeters(SolarBody.Moon).X*0.001),"半径は IAU の値から 0.1% 以内");
            Assert.That(moon.AlbedoTileSize,Is.EqualTo(moon.AlbedoSize+2*moon.AlbedoBorder));
            Assert.That(moon.MeanAlbedo,Is.InRange(0.3,0.7),"月の地表の色（LROC の画像）の線形の平均は約 0.51");
        }

        [Test]
        public void TheMoonHeightPacksAreBakedDeepEnoughForTheirSourceAndFitTheQuantisation(){
            SolarSurfaceCatalog.TryGet(SolarBody.Moon,out SolarSurfaceDefinition moon);
            Assert.That(moon.PackMaximumLevel,Is.EqualTo(6));
            // 元データ(LOLA LDEM_64、473.8 m/px)より細かく焼いても情報は増えない: 階層 6 の 1 quad(約 0.67 km)より元の画素が細かい。
            Assert.That(moon.QuadArcMeters(moon.PackMaximumLevel),Is.EqualTo(666).Within(5));
            Assert.That(moon.QuadArcMeters(moon.PackMaximumLevel),Is.GreaterThan(473.8));
            Assert.That(32767.0*moon.HeightStepMeters,Is.GreaterThanOrEqualTo(moon.HeightMaximumMeters),"標高の上界が int16 の量子化に収まる");
            Assert.That(moon.AlbedoMaximumLevel,Is.LessThanOrEqualTo(moon.PackMaximumLevel));
            // 色の元画像(SVS 4720 16k、赤道で 16384 画素)の 1 画素 = 667 m。階層 5 の Cell 画素(128 画素/Cell)は約 666 m で等倍なので、それより深く焼かない。
            double cellPixelMeters=moon.QuadArcMeters(moon.AlbedoMaximumLevel)*64.0/moon.AlbedoSize;
            Assert.That(cellPixelMeters,Is.GreaterThanOrEqualTo(2*Math.PI*moon.ReferenceRadiusMeters/16384.0*0.99),"色は元の画像より細かく焼かない");
            Assert.That(moon.EditorLocation,Does.StartWith("Build/SolarSurfaces/"));
        }

        // manifest の source を別オブジェクトとして読む。ファイル全体の Contains では、説明文の旧 ID を誤って一致と扱ってしまう。
        [Serializable]
        private sealed class PackSource{public string id,sha256;}
        [Serializable]
        private sealed class PackManifest{public PackSource source;}
        [Serializable]
        private sealed class PreparedSource{public string sourceId,sourceSha256;}

        /// <summary>焼いた pack(Build/SolarSurfaces/&lt;天体&gt;、Git 管理外)が manifest と定義に合うこと。pack が無い環境(焼いていない)では判定できない。</summary>
        [TestCase(SolarBody.Moon)]
        [TestCase(SolarBody.Mercury)]
        [TestCase(SolarBody.Mars)]
        public void TheBakedPacksMatchTheirManifestAndTheDefinition(SolarBody body){
            Assert.That(SolarSurfaceCatalog.TryGetForBake(body,out SolarSurfaceDefinition moon),Is.True);
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"..",moon.EditorLocation));
            string manifestPath=Path.Combine(folder,"manifest-height.json");
            if(!File.Exists(manifestPath)){Assert.Inconclusive("焼いた pack がありません(Tools/PrepareSolarSurfaces.py と SolarSurfacePackBuilder): "+manifestPath);}
            string manifest=File.ReadAllText(manifestPath);
            StringAssert.Contains("\"maximumLevel\": "+moon.PackMaximumLevel,manifest,"pack の階層が定義と違う");
            StringAssert.Contains("\"radiusMeters\": "+moon.ReferenceRadiusMeters.ToString("R",System.Globalization.CultureInfo.InvariantCulture),manifest);
            for(int face=0;face<moon.FaceCount;face++){
                string path=Path.Combine(folder,moon.HeightPackName(face));
                Assert.That(File.Exists(path),Is.True,path);
                Assert.That(new FileInfo(path).Length,Is.LessThan(100L*1024*1024),"1 ファイルは 100 MB 未満(Pages の上限)");
                string name=moon.HeightPackName(face);
                int at=manifest.IndexOf("\""+name+"\"",StringComparison.Ordinal);
                Assert.That(at,Is.GreaterThanOrEqualTo(0),name+" が manifest に無い");
                string hash;
                using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();}
                StringAssert.Contains(hash,manifest.Substring(at,Math.Min(300,manifest.Length-at)),name+" の sha256 が manifest と違う");
            }
            // 色(焼いてあれば)。元の画像が 1 画素 = 1 Cell 画素になる階層までで、1 ファイルは 100 MB 未満。
            string albedoPath=Path.Combine(folder,"manifest-albedo.json");
            if(!File.Exists(albedoPath)){return;}
            string albedo=File.ReadAllText(albedoPath);
            PackManifest colourManifest=JsonUtility.FromJson<PackManifest>(albedo);
            Assert.That(colourManifest.source,Is.Not.Null,"色の元データの記録がありません");
            Assert.That(colourManifest.source.id,Is.EqualTo(moon.AlbedoSourceId),"古い元画像で焼いた色の pack です");
            string preparedPath=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Build/SolarSurfaces/_prepared",body.ToString().ToLowerInvariant()+"-albedo.json"));
            if(!File.Exists(preparedPath)){Assert.Inconclusive("色の元データの照合に必要な prepared JSON がありません: "+preparedPath);}
            PreparedSource prepared=JsonUtility.FromJson<PreparedSource>(File.ReadAllText(preparedPath));
            Assert.That(prepared.sourceId,Is.EqualTo(moon.AlbedoSourceId));
            Assert.That(colourManifest.source.sha256,Is.EqualTo(prepared.sourceSha256),"色の元データの SHA-256 が焼成時と違います");
            StringAssert.Contains("\"maximumLevel\": "+moon.AlbedoMaximumLevel,albedo,"色の pack の階層が定義と違う");
            StringAssert.Contains("\"tileSize\": "+moon.AlbedoTileSize,albedo);
            for(int face=0;face<moon.FaceCount;face++){
                string path=Path.Combine(folder,moon.AlbedoPackName(face));
                Assert.That(File.Exists(path),Is.True,path);
                Assert.That(new FileInfo(path).Length,Is.LessThan(100L*1024*1024));
                string name=moon.AlbedoPackName(face);
                int at=albedo.IndexOf("\""+name+"\"",StringComparison.Ordinal);
                Assert.That(at,Is.GreaterThanOrEqualTo(0),name+" が manifest-albedo.json に無い");
                string hash;
                using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();}
                StringAssert.Contains(hash,albedo.Substring(at,Math.Min(300,albedo.Length-at)),name+" の sha256 が manifest-albedo.json と違う");
            }
        }
    }
}
