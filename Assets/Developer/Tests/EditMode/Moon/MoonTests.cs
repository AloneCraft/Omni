using System;
using System.IO;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Sequencer.Path;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Timeline;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon.Tests{
    public sealed class MoonTourMathTests{
        [Test]
        public void RouteTimesIncreaseAndAltitudesArePositive(){
            for(int i=0;i<MoonTourAssetRoute.Route.Length;i++){
                Assert.That(MoonTourAssetRoute.Route[i].AltitudeMeters,Is.GreaterThan(0),MoonTourAssetRoute.Route[i].Name);
                if(i>0){Assert.That(MoonTourAssetRoute.Route[i].Seconds,Is.GreaterThan(MoonTourAssetRoute.Route[i-1].Seconds));}
            }
            Assert.That(MoonTourAssetRoute.Duration,Is.EqualTo(MoonTourAssetRoute.Route[MoonTourAssetRoute.Route.Length-1].Seconds));
        }

        [Test]
        public void RouteVariesDistanceAndAngleWidely(){
            double minimum=double.MaxValue,maximum=0;
            double minPitch=double.MaxValue,maxPitch=double.MinValue;
            foreach(MoonWaypoint point in MoonTourAssetRoute.Route){
                minimum=Math.Min(minimum,point.AltitudeMeters);maximum=Math.Max(maximum,point.AltitudeMeters);
                minPitch=Math.Min(minPitch,point.PitchDegrees);maxPitch=Math.Max(maxPitch,point.PitchDegrees);
            }
            Assert.That(minimum,Is.LessThanOrEqualTo(5),"reaches the ground");
            Assert.That(maximum,Is.GreaterThanOrEqualTo(3e6),"shows the whole Moon");
            Assert.That(maxPitch-minPitch,Is.GreaterThanOrEqualTo(60),"several viewing angles");
        }

        // 目の高さ 1 cm まで近づき、そこから 20 m まで上がるまで、水平にほとんど動かない(経路の速さは高度と連動しないので、水平に動くと 1 cm では地面が流れ去る)。
        [Test]
        public void TheRouteCrawlsToOneCentimeterWithoutMovingAcrossTheGround(){
            double minimum=double.MaxValue;
            foreach(MoonWaypoint point in MoonTourAssetRoute.Route){minimum=Math.Min(minimum,point.AltitudeMeters);}
            Assert.That(minimum,Is.LessThanOrEqualTo(0.011),"the lowest eye height");
            int ground=Array.FindIndex(MoonTourAssetRoute.Route,p=>p.Name=="Ground"),rise=Array.FindIndex(MoonTourAssetRoute.Route,p=>p.Name=="Rise");
            Assert.That(ground,Is.GreaterThan(0));Assert.That(rise,Is.GreaterThan(ground));
            MoonWaypoint start=MoonTourAssetRoute.Route[ground];
            // 1 度 ≈ 30 km。1e-5 度 ≈ 0.3 m。接地(2 m)から上昇の 20 m まで、水平の差は 1e-5 度未満(約 30 cm)。
            for(double seconds=start.Seconds;seconds<=MoonTourAssetRoute.Route[rise].Seconds;seconds+=0.5){
                MoonWaypoint at=MoonTourMath.Evaluate(MoonTourAssetRoute.Route,seconds,out _);
                Assert.That(Math.Abs(at.LatitudeDegrees-start.LatitudeDegrees),Is.LessThan(1e-5),"latitude at "+seconds);
                Assert.That(Math.Abs(at.LongitudeDegrees-start.LongitudeDegrees),Is.LessThan(1e-5),"longitude at "+seconds);
            }
        }

        // 抑え方: 上限から離れたピッチは変えない。上限を越えない。台本のピッチが増えれば、抑えた後も減らない(動きが逆戻りしない)。
        [Test]
        public void KeepingTheHorizonInViewOnlyBendsPitchesNearTheLimit(){
            const double limit=30;
            Assert.That(MoonTourMath.KeepHorizonInView(27.9,limit),Is.EqualTo(27.9));
            Assert.That(MoonTourMath.KeepHorizonInView(60,limit),Is.EqualTo(limit));
            double previous=double.NegativeInfinity;
            for(double pitch=20;pitch<=40;pitch+=0.01){
                double kept=MoonTourMath.KeepHorizonInView(pitch,limit);
                Assert.That(kept,Is.LessThanOrEqualTo(limit),pitch.ToString());
                Assert.That(kept,Is.GreaterThanOrEqualTo(previous-1e-12),pitch.ToString());
                Assert.That(kept,Is.LessThanOrEqualTo(pitch+1e-12),pitch.ToString());
                previous=kept;
            }
        }

        // 台本の経路では、画面の上端から SkyBandDegrees 内側の視線も月に当たらない(地平線と空が画面の上に残り、地面だけで埋まらない)。
        // 月の全体を見る高い所は、台本のピッチのまま。
        [Test]
        public void TheTourKeepsTheHorizonAndSomeSkyInView(){
            const double fov=55;
            double radius=MoonDefinition.RadiusMeters;
            for(double seconds=0;seconds<=MoonTourAssetRoute.Duration;seconds+=0.25){
                MoonWaypoint at=MoonTourMath.Evaluate(MoonTourAssetRoute.Route,seconds,out _);
                double distance=radius+at.AltitudeMeters;
                double pitch=MoonTourMath.KeepHorizonInView(at.PitchDegrees,MoonTourMath.HorizonPitchLimitDegrees(distance,radius,fov,MoonTourMath.SkyBandDegrees));
                double3 n=MoonTourMath.Direction(at.LatitudeDegrees,at.LongitudeDegrees);
                MoonTourMath.ViewVectors(n,at.HeadingDegrees,pitch-fov*0.5+MoonTourMath.SkyBandDegrees-0.01,out double3 belowTop,out _);
                Assert.That(MoonTourMath.RaySphere(n*distance,belowTop,radius,out _),Is.False,at.Name+" at "+seconds+" s: the sky band is covered by the ground");
            }
            foreach(string name in new[]{"Global view","High orbit","Far orbit"}){
                MoonWaypoint point=Array.Find(MoonTourAssetRoute.Route,p=>p.Name==name);
                double limit=MoonTourMath.HorizonPitchLimitDegrees(radius+point.AltitudeMeters,radius,fov,MoonTourMath.SkyBandDegrees);
                Assert.That(MoonTourMath.KeepHorizonInView(point.PitchDegrees,limit),Is.EqualTo(point.PitchDegrees).Within(0.1),name);
            }
        }

        [Test]
        public void TheNearPlaneFollowsTheAltitudeDownToATenthOfAMillimeter(){
            Assert.That(MoonOrbitTour.NearMeters(0.01),Is.EqualTo(1e-4).Within(1e-12),"1 cm: the floor");
            Assert.That(MoonOrbitTour.NearMeters(0.0),Is.EqualTo(1e-4).Within(1e-12));
            Assert.That(MoonOrbitTour.NearMeters(2.0),Is.EqualTo(0.02).Within(1e-12));
            Assert.That(MoonOrbitTour.NearMeters(1000.0),Is.EqualTo(10.0).Within(1e-9));
            // 足元(目の下 1 cm の地面)が near より手前にならない: near は目の高さより十分小さい。
            Assert.That(MoonOrbitTour.NearMeters(0.01),Is.LessThan(0.01*0.05));
        }

        [Test]
        public void TheTargetLevelMakesAQuadFourPixelsAtTheEyeHeight(){
            const double projection=691.6;
            int onTheGround=MoonTourMath.TargetLevel(0.01,4,projection,MoonDefinition.MaximumLevel);
            Assert.That(onTheGround,Is.EqualTo(MoonDefinition.MaximumLevel),"1 cm needs the finest level the demo allows (L29-L30)");
            Assert.That(MoonDefinition.QuadArcMeters(onTheGround)*projection/0.01,Is.LessThanOrEqualTo(4.0),"at L30 a quad is about 2.7 px at 1 cm (L26 was 44 px)");
            int two=MoonTourMath.TargetLevel(2.0,4,projection,MoonDefinition.MaximumLevel);
            Assert.That(MoonDefinition.QuadArcMeters(two)*projection/2.0,Is.LessThanOrEqualTo(4.0));
            Assert.That(MoonDefinition.QuadArcMeters(two-1)*projection/2.0,Is.GreaterThan(4.0),"the shallowest level that reaches the target");
            Assert.That(MoonTourMath.TargetLevel(1e5,4,projection,MoonDefinition.MaximumLevel),Is.LessThan(8));
            Assert.That(MoonTourMath.TargetLevel(1.0e-12,4,projection,MoonDefinition.MaximumLevel),Is.EqualTo(MoonDefinition.MaximumLevel),"clamped");
            Assert.That(MoonTourMath.TargetLevel(0,4,projection,MoonDefinition.MaximumLevel),Is.EqualTo(MoonDefinition.MaximumLevel));
        }

        [Test]
        public void TheTourSlowsDownTheMoreTheFineCellsLagButNeverStops(){
            Assert.That(MoonTourMath.PaceRate(-3),Is.EqualTo(1.0));
            Assert.That(MoonTourMath.PaceRate(0),Is.EqualTo(1.0));
            Assert.That(MoonTourMath.PaceRate(1),Is.EqualTo(1.0));
            Assert.That(MoonTourMath.PaceRate(2),Is.LessThan(1.0));
            Assert.That(MoonTourMath.PaceRate(3),Is.EqualTo(MoonTourMath.PaceRate(2)));
            Assert.That(MoonTourMath.PaceRate(6),Is.LessThan(MoonTourMath.PaceRate(3)));
            for(int lag=-5;lag<=40;lag++){Assert.That(MoonTourMath.PaceRate(lag),Is.GreaterThan(0.1),"never stops: lag "+lag);}
        }

        [Test]
        public void EvaluationHitsTheWaypointsAndStaysInsideOutside(){
            foreach(MoonWaypoint point in MoonTourAssetRoute.Route){
                MoonWaypoint at=MoonTourMath.Evaluate(MoonTourAssetRoute.Route,point.Seconds,out _);
                Assert.That(at.LatitudeDegrees,Is.EqualTo(point.LatitudeDegrees).Within(1e-9),point.Name);
                Assert.That(at.AltitudeMeters,Is.EqualTo(point.AltitudeMeters).Within(point.AltitudeMeters*1e-9),point.Name);
            }
            Assert.That(MoonTourMath.Evaluate(MoonTourAssetRoute.Route,-5,out int before).AltitudeMeters,Is.EqualTo(MoonTourAssetRoute.Route[0].AltitudeMeters));
            Assert.That(before,Is.EqualTo(0));
            Assert.That(MoonTourMath.Evaluate(MoonTourAssetRoute.Route,1e9,out int after).AltitudeMeters,Is.EqualTo(MoonTourAssetRoute.Route[MoonTourAssetRoute.Route.Length-1].AltitudeMeters));
            Assert.That(after,Is.EqualTo(MoonTourAssetRoute.Route.Length-1));
        }

        [Test]
        public void AltitudeIsInterpolatedGeometrically(){
            var route=new[]{new MoonWaypoint("a",0,0,0,10,0,0),new MoonWaypoint("b",10,0,0,1000,0,0)};
            MoonWaypoint middle=MoonTourMath.Evaluate(route,5,out _);
            Assert.That(middle.AltitudeMeters,Is.EqualTo(100).Within(1e-9),"geometric mean at half time");
        }

        [Test]
        public void LongitudeAndHeadingTakeTheShortWayRound(){
            Assert.That(MoonTourMath.ShortestDelta(350,10),Is.EqualTo(20).Within(1e-12));
            Assert.That(MoonTourMath.ShortestDelta(10,350),Is.EqualTo(-20).Within(1e-12));
            Assert.That(MoonTourMath.ShortestDelta(0,180),Is.EqualTo(180).Within(1e-12).Or.EqualTo(-180).Within(1e-12));
            var route=new[]{new MoonWaypoint("a",0,0,170,100,350,0),new MoonWaypoint("b",10,0,-170,100,10,0)};
            MoonWaypoint middle=MoonTourMath.Evaluate(route,5,out _);
            Assert.That(Math.Abs(MoonTourMath.ShortestDelta(middle.LongitudeDegrees,180)),Is.LessThan(1e-9));
            Assert.That(Math.Abs(MoonTourMath.ShortestDelta(middle.HeadingDegrees,0)),Is.LessThan(1e-9));
        }

        [Test]
        public void DirectionsAreUnitAndFollowTheAxes(){
            Assert.That(math.length(MoonTourMath.Direction(33,-71)),Is.EqualTo(1).Within(1e-12));
            Assert.That(MoonTourMath.Direction(0,0).x,Is.EqualTo(1).Within(1e-12));
            Assert.That(MoonTourMath.Direction(90,0).y,Is.EqualTo(1).Within(1e-12));
            Assert.That(MoonTourMath.Direction(0,90).z,Is.EqualTo(1).Within(1e-12));
        }

        [Test]
        public void ViewVectorsAreConsistentAtEveryWaypoint(){
            foreach(MoonWaypoint point in MoonTourAssetRoute.Route){
                double3 n=MoonTourMath.Direction(point.LatitudeDegrees,point.LongitudeDegrees);
                MoonTourMath.ViewVectors(n,point.HeadingDegrees,point.PitchDegrees,out double3 forward,out double3 up);
                Assert.That(math.length(forward),Is.EqualTo(1).Within(1e-9),point.Name);
                Assert.That(math.length(up),Is.EqualTo(1).Within(1e-9),point.Name);
                // 俯角: 前方と、地面の外向きの内積 = −sin(俯角)。
                Assert.That(math.dot(forward,n),Is.EqualTo(-Math.Sin(point.PitchDegrees*Math.PI/180.0)).Within(1e-9),point.Name);
                Assert.That(Math.Abs(math.dot(forward,up)),Is.LessThan(0.99),"the up vector is not parallel to the view: "+point.Name);
            }
        }

        [Test]
        public void LocalFrameIsOrthonormalEvenAtThePoles(){
            foreach(double lat in new[]{-90.0,-89.9999999,0,45,89.9999999,90}){
                double3 n=MoonTourMath.Direction(lat,33);
                MoonTourMath.LocalFrame(n,out double3 east,out double3 north);
                Assert.That(math.length(east),Is.EqualTo(1).Within(1e-9),"lat "+lat);
                Assert.That(math.length(north),Is.EqualTo(1).Within(1e-9),"lat "+lat);
                Assert.That(math.dot(east,n),Is.EqualTo(0).Within(1e-9),"lat "+lat);
                Assert.That(math.dot(north,n),Is.EqualTo(0).Within(1e-9),"lat "+lat);
                Assert.That(math.dot(east,north),Is.EqualTo(0).Within(1e-9),"lat "+lat);
            }
        }
    }

    public sealed class MoonSettingsTests{
        [Test]
        public void LocationsAreResolvedAndTerminated(){
            var settings=ScriptableObject.CreateInstance<MoonStreamingSettings>();
            try{
                settings.BaseLocation="https://example.invalid/moon";
                Assert.That(settings.ResolveBaseLocation(),Is.EqualTo("https://example.invalid/moon/"));
                Assert.That(MoonStreamingSettings.IsUrl(settings.ResolveBaseLocation()),Is.True);
                settings.BaseLocation="StreamingAssets/MoonPacks";
                string resolved=settings.ResolveBaseLocation();
                StringAssert.StartsWith(Application.streamingAssetsPath.Replace('\\','/').TrimEnd('/'),resolved.Replace('\\','/'));
                StringAssert.EndsWith("MoonPacks/",resolved.Replace('\\','/'));
                settings.BaseLocation=Path.Combine(Path.GetTempPath(),"moon-packs");
                Assert.That(settings.ResolveBaseLocation().EndsWith("/")||settings.ResolveBaseLocation().EndsWith("\\"),Is.True);
                Assert.That(MoonStreamingSettings.IsUrl(settings.ResolveBaseLocation()),Is.False);
            }finally{UnityEngine.Object.DestroyImmediate(settings);}
        }

        [Test]
        public void PackNamesAndQuadArcsFollowTheDefinition(){
            Assert.That(MoonDefinition.HeightPackName(3),Is.EqualTo("moon-height-f3.otp"));
            Assert.Throws<ArgumentOutOfRangeException>(()=>MoonDefinition.HeightPackName(6));
            Assert.That(MoonDefinition.QuadArcMeters(4),Is.EqualTo(Math.PI*0.5*MoonDefinition.RadiusMeters/16/64).Within(1e-9));
            Assert.That(MoonDefinition.QuadArcMeters(26),Is.LessThan(0.01),"millimeter-class quads at the deepest level");
            // 目の高さ 1 cm(1 画素 約 0.0145 mm)で quad が 4 画素以下: 0.058 mm 以下。
            Assert.That(MoonDefinition.QuadArcMeters(MoonDefinition.MaximumLevel),Is.LessThan(5.8e-5),"the level cap reaches the eye height of 1 cm");
        }

        // 離れるとき(上昇)は、細かい Cell を待たない(待つと進みが frame ごとに 1 と 0.4 の間で跳んで、動きがガタついた)。下降のときだけ待つ。
        [Test]
        public void OnlyADescentWaitsForTheCellsToRefine(){
            var route=MoonTourAssetRoute.Route;
            double Second(string name){foreach(var point in route){if(point.Name==name){return point.Seconds;}}throw new InvalidOperationException(name);}
            Assert.That(MoonTourMath.IsDescending(route,Second("Descent")+3,0.25),Is.True,"coming down");
            Assert.That(MoonTourMath.IsDescending(route,Second("Close")+3,0.25),Is.True,"coming down to the feet");
            Assert.That(MoonTourMath.IsDescending(route,Second("Crawl look")+3,0.25),Is.False,"rising at the feet");
            Assert.That(MoonTourMath.IsDescending(route,Second("Crawl")+1,0.25),Is.False,"level at 1 cm");
            Assert.That(MoonTourMath.IsDescending(route,Second("Rise")-4,0.25),Is.False,"rising");
        }

        [Test]
        public void ThePaceIsSmoothedAndNeverOvershoots(){
            double pace=1;
            double previous=pace;
            // 目標が毎 frame 1 と 0.15 を交互に入れ替わっても、1 frame(1/60 秒)の変化は小さく、0.15〜1 の範囲に収まる。
            double worstStep=0;
            for(int frame=0;frame<600;frame++){
                double target=frame%2==0?1.0:0.15;
                pace=MoonTourMath.SmoothPace(pace,target,1.0/60.0,0.3);
                worstStep=Math.Max(worstStep,Math.Abs(pace-previous));previous=pace;
                Assert.That(pace,Is.InRange(0.15,1.0));
            }
            // 平滑なしでは 1 frame に 0.85(1 と 0.15 の差)跳ぶ。時定数 0.3 秒・60 fps では 1 frame に最大 0.85×(1−e^(−1/18)) ≈ 0.046 で、跳びの 6% 以下。
            Assert.That(worstStep,Is.LessThan(0.05),"the speed no longer jumps between the levels from frame to frame");
            Assert.That(MoonTourMath.SmoothPace(0.5,1.0,0.0,0.3),Is.EqualTo(0.5),"no time, no change");
            double settled=0.15;
            for(int frame=0;frame<600;frame++){settled=MoonTourMath.SmoothPace(settled,1.0,1.0/60.0,0.3);}
            Assert.That(settled,Is.EqualTo(1.0).Within(1e-3),"it reaches a steady target");
        }

        // HUD の計測(画面中央の視線が地面に当たるまでの距離)。
        private static double3 Forward(double pitchDegrees){
            // 視点は +X 軸上(上 = +X)。水平は +Y、pitch は下向き。
            double p=pitchDegrees*Math.PI/180.0;
            return new double3(-Math.Sin(p),Math.Cos(p),0);
        }

        [Test]
        public void ViewDistanceToAFlatGroundIsHeightOverSineOfPitch(){
            double radius=MoonDefinition.RadiusMeters;
            double3 eye=new double3(radius+5.0+1.7,0,0);
            bool Ground(double3 direction,out double height){height=5.0;return true;}
            foreach(double pitch in new[]{10.0,30.0,60.0,90.0}){
                Assert.That(MoonTourMath.TraceGround(eye,Forward(pitch),radius,Ground,2.0e5,out double distance),Is.True,"pitch "+pitch);
                Assert.That(distance,Is.EqualTo(1.7/Math.Sin(pitch*Math.PI/180.0)).Within(0.02),"pitch "+pitch);
            }
            // 1 cm の高さでも、1 画素より小さい誤差で当たる。
            double3 low=new double3(radius+5.0+0.01,0,0);
            Assert.That(MoonTourMath.TraceGround(low,Forward(60),radius,Ground,2.0e5,out double lowDistance),Is.True);
            Assert.That(lowDistance,Is.EqualTo(0.01/Math.Sin(60*Math.PI/180.0)).Within(2e-4));
        }

        [Test]
        public void ViewDistanceIsUnavailableForSkyAndMissingTerrain(){
            double radius=MoonDefinition.RadiusMeters;
            double3 eye=new double3(radius+1.7,0,0);
            bool Ground(double3 direction,out double height){height=0;return true;}
            Assert.That(MoonTourMath.TraceGround(eye,Forward(-10),radius,Ground,2.0e5,out _),Is.False,"looking up never hits");
            bool Missing(double3 direction,out double height){height=0;return false;}
            Assert.That(MoonTourMath.TraceGround(eye,Forward(30),radius,Missing,2.0e5,out _),Is.False,"terrain data that has not arrived is unavailable, not zero");
        }

        [Test]
        public void ViewDistanceToTheSphereFromHighAbove(){
            double radius=MoonDefinition.RadiusMeters;
            double3 eye=new double3(radius+5.0e6,0,0);
            Assert.That(MoonTourMath.RaySphere(eye,Forward(90),radius,out double down),Is.True);
            Assert.That(down,Is.EqualTo(5.0e6).Within(1e-3));
            Assert.That(MoonTourMath.RaySphere(eye,Forward(0),radius,out _),Is.False,"a horizontal ray from far above misses the limb");
            Assert.That(MoonTourMath.RaySphere(eye,Forward(-45),radius,out _),Is.False,"looking away");
        }
    }

    /// <summary>
    /// POM の高さテクスチャ(粗層・細層・微層)の資産(<c>MoonPomHeightBuilder</c> が作る生のバイト列)が、決めた形式・範囲で、周期的に継ぎ目なく繋がること
    /// (継ぎ目があると、層の周期ごとに線が見える)。
    /// </summary>
    public sealed class MoonPomHeightResourceTests{
        /// <summary>
        /// POM の高さテクスチャは Resources に置かず、Moon デモの Scene の MoonStreamingSetup から参照する(Resources だと月を使わないデモの Player にも入るため)。
        /// EarthToMoon と共有する MoonStreamingSettings からは参照しない(参照すると EarthToMoon にも入る)。
        /// </summary>
        [Test]
        public void TheHeightDataIsReferencedOnlyFromTheMoonScenes(){
            Assert.That(System.IO.Directory.Exists("Assets/Omni/Demos/Moon/Resources"),Is.False,"Moon デモに Resources フォルダーが戻っている");
            // 頂点の変位に使う粗い層だけ(2026-11-19 から POM を使わないので、細層・微層は参照しない)。
            string[] guids={
                UnityEditor.AssetDatabase.AssetPathToGUID(Omni.Moon.Editor.MoonPomHeightBuilder.BytesPath),
            };
            foreach(string guid in guids){Assert.That(guid,Is.Not.Empty,"高さテクスチャが見つからない");}
            foreach(string scene in new[]{"Assets/Omni/Demos/Moon/Moon.unity"}){
                string text=System.IO.File.ReadAllText(scene);
                foreach(string guid in guids){StringAssert.Contains(guid,text,scene+" の MoonStreamingSetup が高さテクスチャを参照していない");}
            }
            string settings=System.IO.File.ReadAllText("Assets/Omni/Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset");
            foreach(string guid in guids){StringAssert.DoesNotContain(guid,settings,"共有の MoonStreamingSettings が高さテクスチャを参照している(EarthToMoon にも入る)");}
        }

        private static float[] Level0(string resource,int size){
            TextAsset asset=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(resource);
            Assert.That(asset,Is.Not.Null,resource+" is missing (run Window/Omni Development/Moon/Build POM Height (fine layers))");
            byte[] bytes=asset.bytes;
            // RHalf、ミップ全段つき(合計 = size²·2·(4/3) バイト、端数は各ミップの切り上げ)。先頭がミップ 0。
            Assert.That(bytes.Length,Is.GreaterThanOrEqualTo(size*size*2),resource+" holds at least the base level");
            var values=new float[size*size];
            for(int i=0;i<values.Length;i++){values[i]=math.f16tof32((ushort)(bytes[2*i]|(bytes[2*i+1]<<8)));}
            return values;
        }

        [TestCase(Omni.Moon.Editor.MoonPomHeightBuilder.BytesPath,MoonDefinition.PomTextureSize)]
        public void EachLayerIsNormalizedAndTilesWithoutASeam(string resource,int size){
            float[] h=Level0(resource,size);
            double sum=0;float minimum=float.MaxValue,maximum=float.MinValue;
            foreach(float v in h){sum+=v;minimum=Math.Min(minimum,v);maximum=Math.Max(maximum,v);}
            Assert.That(minimum,Is.GreaterThanOrEqualTo(0f));Assert.That(maximum,Is.LessThanOrEqualTo(1f));
            Assert.That(maximum-minimum,Is.GreaterThan(0.9f),"normalized to the full range (0.1% clipped at both ends)");
            double mean=sum/h.Length;
            Assert.That(mean,Is.InRange(0.3,0.9),"most of the surface is near the top and craters dig down (a 'dig only' height field)");
            // 継ぎ目: 端(列 0 と列 size−1、行 0 と行 size−1)の隣り合う画素の差が、内部の隣り合う画素の差と同程度。
            double inside=0,seamX=0,seamY=0;int n=0;
            for(int y=0;y<size;y++){
                for(int x=0;x<size-1;x++){inside+=Math.Abs(h[y*size+x+1]-h[y*size+x]);n++;}
                seamX+=Math.Abs(h[y*size]-h[y*size+size-1]);
            }
            for(int x=0;x<size;x++){seamY+=Math.Abs(h[x]-h[(size-1)*size+x]);}
            inside/=n;seamX/=size;seamY/=size;
            Assert.That(seamX,Is.LessThan(inside*3+1e-3),resource+": left/right edge seam "+seamX+" vs inside "+inside);
            Assert.That(seamY,Is.LessThan(inside*3+1e-3),resource+": top/bottom edge seam "+seamY+" vs inside "+inside);
        }

        // 小石(土から突き出て、頂が面に届く凸)が入っている: 面に届く高さ(0.99 以上)の画素が、クレーターと起伏だけのときの上端の 0.1% より多く(実測 0.55%)、全体の数%以内。
        [Test]
        public void TheCoarseLayerHasPebblesThatReachTheSurface(){
            float[] h=Level0(Omni.Moon.Editor.MoonPomHeightBuilder.BytesPath,MoonDefinition.PomTextureSize);
            int top=0;
            foreach(float value in h){if(value>=0.99f){top++;}}
            double fraction=(double)top/h.Length;
            Assert.That(fraction,Is.InRange(0.003,0.03),"pebble tops reach the surface plane (a layer without pebbles has about 0.1% there)");
        }
    }

    /// <summary>実際の設定から組み立てたストリーミング(ローカルのフォルダ)が、焼いた pack から Cell の高さを届けること。</summary>
    public sealed class MoonStreamingIntegrationTests{
        private string folder;

        private sealed class Smooth:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>3000;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>1500*Math.Sin(4*x+2*y)+800*Math.Cos(3*z);
        }

        [SetUp]
        public void SetUp(){
            this.folder=Path.Combine(Path.GetTempPath(),"omni-moon-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(this.folder);
            for(int face=0;face<MoonDefinition.FaceCount;face++){
                var options=new CellHeightPackBaker.Options{Layer=MoonDefinition.HeightLayer,Face=face,MaximumLevel=1,RadiusMeters=MoonDefinition.RadiusMeters,Heights=new Smooth(),Step=MoonDefinition.HeightStepMeters};
                using(var stream=new FileStream(Path.Combine(this.folder,MoonDefinition.HeightPackName(face)),FileMode.Create)){CellHeightPackBaker.BakeFace(options,stream);}
            }
        }

        [TearDown]
        public void TearDown(){if(Directory.Exists(this.folder)){Directory.Delete(this.folder,true);}}

        private MoonStreamingSettings Settings(float latency=0f,bool useDiskCache=false){
            var settings=ScriptableObject.CreateInstance<MoonStreamingSettings>();
            settings.BaseLocation=this.folder;
            var so=new SerializedObject(settings);
            so.FindProperty("useDiskCache").boolValue=useDiskCache;
            so.ApplyModifiedPropertiesWithoutUndo();
            settings.SimulatedLatencySeconds=latency;
            return settings;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HeightsArriveFromLocalPacksThroughTheRealProfile(bool useDiskCache){
            MoonStreamingSettings settings=this.Settings(useDiskCache:useDiskCache);
            bool diskActive;
            using(MoonStreaming streaming=MoonStreaming.Create(settings)){
                diskActive=streaming.Disk!=null;
                Assert.That(streaming.IsHttp,Is.False);
                Assert.That(streaming.Impaired,Is.Null);
                var source=new StreamedCellHeightSource(streaming.Host,MoonDefinition.HeightLayer,1);
                var key=new PlanetCellKey(2,1,new PlanetCellCoordinate(1,0),new PlanetCellCoordinate(0,0));
                var h=new double[67*67];var s=new double[67*67];
                PlanetCellHeightStatus status=source.TryGetRingHeights(in key,1f,h,s,out _);
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Pending));
                for(int frame=1;frame<300&&status==PlanetCellHeightStatus.Pending;frame++){
                    source.PublishInterest(frame);streaming.Host.Tick(FrameBudget.Unlimited);
                    status=source.TryGetRingHeights(in key,1f,h,s,out _);
                }
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));
                double max=0;foreach(double v in h){max=Math.Max(max,Math.Abs(v));}
                Assert.That(max,Is.InRange(100,3000),"plausible heights");
                source.Dispose();
            }
            UnityEngine.Object.DestroyImmediate(settings);
            Assert.That(diskActive,Is.False,"local packs are already persistent backing; no duplicate file cache");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DiskCacheRemainsAvailableForRemoteOrSimulatedSources(bool http){
            MoonStreamingSettings settings=this.Settings(http?0f:.05f,true);
            if(http){settings.BaseLocation="https://example.invalid/moon";}
            try{
                using(MoonStreaming streaming=MoonStreaming.Create(settings)){
                    Assert.That(streaming.IsHttp,Is.EqualTo(http));
                    Assert.That(streaming.Disk,Is.Not.Null);
                    Assert.That(streaming.Host.Store.RequiresVerification,Is.True);
                }
            }finally{UnityEngine.Object.DestroyImmediate(settings);}
        }

        [Test]
        public void SimulatedNetworkIsBuiltOnlyWhenRequested(){
            MoonStreamingSettings plain=this.Settings();
            MoonStreamingSettings slow=this.Settings(0.05f);
            using(MoonStreaming a=MoonStreaming.Create(plain)){Assert.That(a.Impaired,Is.Null);}
            using(MoonStreaming b=MoonStreaming.Create(slow)){Assert.That(b.Impaired,Is.Not.Null);Assert.That(b.Impaired.LatencySeconds,Is.EqualTo(0.05).Within(1e-9));}
            UnityEngine.Object.DestroyImmediate(plain);UnityEngine.Object.DestroyImmediate(slow);
        }
    }

    public sealed class MoonSkyTests{
        // 背景は星空: SolarSystem と同じ Shader・星の表で、向きは回転なし(月のワールドを黄道座標とみなす)。Moon と Moon(汎用版) の両方の Scene が使う。
        [Test]
        public void TheMoonScenesShowTheSharedStarsBehindTheMoon(){
            var sky=AssetDatabase.LoadAssetAtPath<Material>(Omni.Moon.Editor.MoonSceneBuilder.SkyMaterialPath);
            var solar=AssetDatabase.LoadAssetAtPath<Material>(Omni.Moon.Editor.MoonSceneBuilder.SharedSkyMaterialPath);
            Assert.That(sky,Is.Not.Null);Assert.That(solar,Is.Not.Null);
            Assert.That(sky.shader,Is.SameAs(solar.shader));
            Assert.That(sky.GetTexture("_SolarSkyCells"),Is.Not.Null);
            Assert.That(sky.GetTexture("_SolarSkyCells"),Is.SameAs(solar.GetTexture("_SolarSkyCells")));
            Assert.That(sky.GetTexture("_SolarSkyStars"),Is.SameAs(solar.GetTexture("_SolarSkyStars")));
            Assert.That(sky.GetVector("_SolarSkyGrid"),Is.EqualTo(solar.GetVector("_SolarSkyGrid")));
            Assert.That(sky.GetVector("_SolarSkyRow0"),Is.EqualTo(new Vector4(1,0,0,0)));
            Assert.That(sky.GetVector("_SolarSkyRow1"),Is.EqualTo(new Vector4(0,1,0,0)));
            Assert.That(sky.GetVector("_SolarSkyRow2"),Is.EqualTo(new Vector4(0,0,1,0)));
            string guid=AssetDatabase.AssetPathToGUID(Omni.Moon.Editor.MoonSceneBuilder.SkyMaterialPath);
            foreach(string scene in new[]{Omni.Moon.Editor.MoonSceneBuilder.ScenePath}){
                string text=File.ReadAllText(scene);
                StringAssert.Contains("m_SkyboxMaterial: {fileID: 2100000, guid: "+guid+", type: 2}",text,scene);
                StringAssert.Contains("m_ClearFlags: 1\n",text.Replace("\r\n","\n"),scene+": the camera clears to the skybox");
            }
        }
    }

    /// <summary>テストが使う周回の経路: 保存した Timeline のアセットのキーから作る(再生と同じ正本)。</summary>
    internal static class MoonTourAssetRoute{
        private static MoonWaypoint[] s_Route;
        public static MoonWaypoint[] Route{
            get{
                if(s_Route!=null){return s_Route;}
                var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(Omni.Moon.Editor.MoonSceneBuilder.TimelinePath);
                Assert.That(MoonOrbitTour.TryRouteFromTimeline(asset,out s_Route,out string error),Is.True,error);
                return s_Route;
            }
        }
        public static double Duration=>Route[Route.Length-1].Seconds;
    }

    public sealed class MoonTourTimelineTests{
        // 視点の高さの基準は、真下の地形の起伏ではなく、ならした地形の高さ(高度 5 m より上)。起伏が大きくても、視点の上下は小さい。地形へは高度の半分より近づかない。
        [Test]
        public void TheViewHeightIgnoresTerrainBumpsHighUpButNeverSinksIntoTheTerrain(){
            var smoother=new MoonGroundSmoother();
            const double altitude=1000;
            double minimumUsed=double.MaxValue,maximumUsed=double.MinValue,minimumGround=double.MaxValue,maximumGround=double.MinValue;
            for(int i=0;i<1200;i++){
                double seconds=i*0.05;
                double ground=300*Math.Sin(seconds*2.0)+150*Math.Sin(seconds*5.3);
                double used=smoother.Step(ground,altitude,seconds,MoonOrbitTour.GroundSmoothingSeconds);
                Assert.That(used+altitude-ground,Is.GreaterThanOrEqualTo(altitude*MoonGroundSmoother.MinimumClearanceFraction-1e-9),"never closer to the terrain than half the altitude, at "+seconds+" s");
                if(seconds<10){continue;}
                minimumUsed=Math.Min(minimumUsed,used);maximumUsed=Math.Max(maximumUsed,used);
                minimumGround=Math.Min(minimumGround,ground);maximumGround=Math.Max(maximumGround,ground);
            }
            Assert.That(maximumUsed-minimumUsed,Is.LessThan((maximumGround-minimumGround)*0.25),"the bumps are smoothed away");
        }

        // 地面すれすれ(高度 0.5 m 以下)は、足元の接地のため、今の地形の高さのまま。
        [Test]
        public void TheViewHeightFollowsTheTerrainExactlyAtTheGround(){
            var smoother=new MoonGroundSmoother();
            for(int i=0;i<200;i++){
                double seconds=i*0.05,ground=2.0*Math.Sin(seconds*3.0);
                Assert.That(smoother.Step(ground,0.1,seconds,MoonOrbitTour.GroundSmoothingSeconds),Is.EqualTo(ground).Within(1e-12),seconds+" s");
            }
        }

        // 時刻が戻る・大きく跳ぶ(Seek・周回の折り返し)と、ならした値は今の地形の高さから始め直す(古い高さへ引きずられない)。
        [Test]
        public void TheSmoothedHeightRestartsWhenTheTimeJumps(){
            var smoother=new MoonGroundSmoother();
            smoother.Step(0,1000,0,3);smoother.Step(0,1000,0.05,3);
            Assert.That(smoother.Step(500,1000,100,3),Is.EqualTo(500).Within(1e-9),"a jump forward");
            smoother.Step(500,1000,100.05,3);
            Assert.That(smoother.Step(-200,1000,1,3),Is.EqualTo(-200).Within(1e-9),"time going back");
        }

        // 経路は月の昼側を通る(太陽が地平線の上にある)。夜側を通ると画面が真っ暗になる(太陽の向きは MoonTourDefaults.SunTowardMoon)。
        [Test]
        public void TheRouteStaysOnTheSunlitSide(){
            double lowest=double.MaxValue;string where="";
            for(double seconds=0;seconds<=MoonTourAssetRoute.Duration;seconds+=0.25){
                MoonWaypoint at=MoonTourMath.Evaluate(MoonTourAssetRoute.Route,seconds,out _);
                double sunHeight=math.dot(MoonTourMath.Direction(at.LatitudeDegrees,at.LongitudeDegrees),MoonTourDefaults.SunTowardMoon);
                if(sunHeight<lowest){lowest=sunHeight;where=at.Name+" at "+seconds+" s";}
            }
            Assert.That(lowest,Is.GreaterThan(0.2),"the darkest point of the route: "+where);
        }

        // 保存したアセットのキーは、最初に作ったときの既定の経由点と同じ(移行の正しさ)。
        [Test]
        public void TheSavedKeysMatchTheDefaultWaypoints(){
            var route=MoonTourAssetRoute.Route;var defaults=MoonTourDefaults.Waypoints;
            Assert.That(route.Length,Is.EqualTo(defaults.Length));
            for(int i=0;i<route.Length;i++){
                Assert.That(route[i].Name,Is.EqualTo(defaults[i].Name));
                Assert.That(route[i].Seconds,Is.EqualTo(defaults[i].Seconds).Within(1e-9),defaults[i].Name);
                Assert.That(route[i].LatitudeDegrees,Is.EqualTo(defaults[i].LatitudeDegrees),defaults[i].Name);
                Assert.That(route[i].LongitudeDegrees,Is.EqualTo(defaults[i].LongitudeDegrees),defaults[i].Name);
                Assert.That(route[i].AltitudeMeters,Is.EqualTo(defaults[i].AltitudeMeters),defaults[i].Name);
                Assert.That(route[i].HeadingDegrees,Is.EqualTo(defaults[i].HeadingDegrees),defaults[i].Name);
                Assert.That(route[i].PitchDegrees,Is.EqualTo(defaults[i].PitchDegrees),defaults[i].Name);
            }
        }

        // アセットが正本: クリップを 10 秒後ろへ動かすと、経路の全ての時刻が 10 秒ずれる。チャンネルが足りないキーは経路にならない。
        [Test]
        public void MovingTheClipMovesTheRouteAndMissingChannelsFail(){
            var clip=ScriptableObject.CreateInstance<LogicalKeyframeClip>();
            try{
                var defaults=MoonTourDefaults.Waypoints;
                clip.SetKeys(MoonOrbitTour.Channels,MoonOrbitTour.KeysFrom(defaults));
                double length=defaults[defaults.Length-1].Seconds;
                Assert.That(LogicalKeyframeSequence.TryRead(clip,10,0,1,length,out var sequence,out string error),Is.True,error);
                Assert.That(MoonOrbitTour.TryRouteFromSequence(sequence,out MoonWaypoint[] moved,out error),Is.True,error);
                for(int i=0;i<defaults.Length;i++){Assert.That(moved[i].Seconds,Is.EqualTo(defaults[i].Seconds+10).Within(1e-9));}
                clip.SetKeys(new[]{"latitude","longitude"},new[]{new LogicalKeyframe(0,"a",1,2),new LogicalKeyframe(1,"b",3,4)});
                Assert.That(LogicalKeyframeSequence.TryRead(clip,0,0,1,1,out sequence,out error),Is.True,error);
                Assert.That(MoonOrbitTour.TryRouteFromSequence(sequence,out _,out error),Is.False);StringAssert.Contains("altitude",error);
            }finally{UnityEngine.Object.DestroyImmediate(clip);}
        }

        // Moon が、保存した Timeline を再生し、キーフレームのトラックを周回の部品へ結ぶ。HUD は PanelRenderer。
        [Test]
        public void BothScenesUseTheSavedTimelineAndAPanelRendererHud(){
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(Omni.Moon.Editor.MoonSceneBuilder.TimelinePath);
            Assert.That(asset,Is.Not.Null);
            Assert.That(MoonOrbitTour.TryRouteFromTimeline(asset,out _,out string error),Is.True,error);
            string guid=AssetDatabase.AssetPathToGUID(Omni.Moon.Editor.MoonSceneBuilder.TimelinePath);
            foreach(string scene in new[]{Omni.Moon.Editor.MoonSceneBuilder.ScenePath}){
                string text=File.ReadAllText(scene).Replace("\r\n","\n");
                StringAssert.Contains("m_PlayableAsset: {fileID: 11400000, guid: "+guid+", type: 2}",text,scene+": the PlayableDirector plays the saved timeline");
                StringAssert.Contains("\nPanelRenderer:\n",text,scene);
                StringAssert.DoesNotContain("UnityEngine.UIElements.UIDocument",text,scene);
            }
        }

        // Edit Mode のカメラは、経路の始めの姿勢(月の外)に置く。月の中心(原点)に残ると、月を内側から見て Game View も Scene View も星しか写らない(2026-11-24)。
        [Test]
        public void TheEditModeCameraIsPlacedAtTheRouteStartOutsideTheMoon(){
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(Omni.Moon.Editor.MoonSceneBuilder.TimelinePath);
            Assert.That(MoonOrbitTour.TryRouteFromTimeline(asset,out MoonWaypoint[] route,out string error),Is.True,error);
            var go=new GameObject("Moon edit camera test"){hideFlags=HideFlags.HideAndDontSave};
            try{
                Omni.Logical.Transform logical=Omni.Logical.Transform.AddTo(go);
                var tour=go.AddComponent<MoonOrbitTour>();tour.TourTimeline=asset;
                Assert.That(tour.PlaceAtRouteStartForEditing(),Is.True);
                Omni.Logical.Vector3 p=logical.LocalPosition;
                Assert.That(p.X.TryToDouble(out double x),Is.True);Assert.That(p.Y.TryToDouble(out double y),Is.True);Assert.That(p.Z.TryToDouble(out double z),Is.True);
                double distance=Math.Sqrt(x*x+y*y+z*z);
                Assert.That(distance,Is.GreaterThan(MoonDefinition.RadiusMeters),"the camera is outside the Moon");
                if(route[0].AltitudeMeters>=MoonOrbitTour.GroundSamplingAltitudeMeters){
                    Assert.That(distance,Is.EqualTo(MoonDefinition.RadiusMeters+route[0].AltitudeMeters).Within(1.0),"the first waypoint's altitude above the mean radius");
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
