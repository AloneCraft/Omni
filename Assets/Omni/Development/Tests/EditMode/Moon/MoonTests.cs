using System;
using System.IO;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon.Tests{
    public sealed class MoonTourMathTests{
        [Test]
        public void RouteTimesIncreaseAndAltitudesArePositive(){
            for(int i=0;i<MoonOrbitTour.Route.Length;i++){
                Assert.That(MoonOrbitTour.Route[i].AltitudeMeters,Is.GreaterThan(0),MoonOrbitTour.Route[i].Name);
                if(i>0){Assert.That(MoonOrbitTour.Route[i].Seconds,Is.GreaterThan(MoonOrbitTour.Route[i-1].Seconds));}
            }
            Assert.That(MoonOrbitTour.Duration,Is.EqualTo(MoonOrbitTour.Route[MoonOrbitTour.Route.Length-1].Seconds));
        }

        [Test]
        public void RouteVariesDistanceAndAngleWidely(){
            double minimum=double.MaxValue,maximum=0;
            double minPitch=double.MaxValue,maxPitch=double.MinValue;
            foreach(MoonWaypoint point in MoonOrbitTour.Route){
                minimum=Math.Min(minimum,point.AltitudeMeters);maximum=Math.Max(maximum,point.AltitudeMeters);
                minPitch=Math.Min(minPitch,point.PitchDegrees);maxPitch=Math.Max(maxPitch,point.PitchDegrees);
            }
            Assert.That(minimum,Is.LessThanOrEqualTo(5),"reaches the ground");
            Assert.That(maximum,Is.GreaterThanOrEqualTo(3e6),"shows the whole Moon");
            Assert.That(maxPitch-minPitch,Is.GreaterThanOrEqualTo(60),"several viewing angles");
        }

        [Test]
        public void EvaluationHitsTheWaypointsAndStaysInsideOutside(){
            foreach(MoonWaypoint point in MoonOrbitTour.Route){
                MoonWaypoint at=MoonTourMath.Evaluate(MoonOrbitTour.Route,point.Seconds,out _);
                Assert.That(at.LatitudeDegrees,Is.EqualTo(point.LatitudeDegrees).Within(1e-9),point.Name);
                Assert.That(at.AltitudeMeters,Is.EqualTo(point.AltitudeMeters).Within(point.AltitudeMeters*1e-9),point.Name);
            }
            Assert.That(MoonTourMath.Evaluate(MoonOrbitTour.Route,-5,out int before).AltitudeMeters,Is.EqualTo(MoonOrbitTour.Route[0].AltitudeMeters));
            Assert.That(before,Is.EqualTo(0));
            Assert.That(MoonTourMath.Evaluate(MoonOrbitTour.Route,1e9,out int after).AltitudeMeters,Is.EqualTo(MoonOrbitTour.Route[MoonOrbitTour.Route.Length-1].AltitudeMeters));
            Assert.That(after,Is.EqualTo(MoonOrbitTour.Route.Length-1));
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
            foreach(MoonWaypoint point in MoonOrbitTour.Route){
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

        private MoonStreamingSettings Settings(float latency=0f){
            var settings=ScriptableObject.CreateInstance<MoonStreamingSettings>();
            settings.BaseLocation=this.folder;
            var so=new SerializedObject(settings);
            so.FindProperty("useDiskCache").boolValue=false;
            so.ApplyModifiedPropertiesWithoutUndo();
            settings.SimulatedLatencySeconds=latency;
            return settings;
        }

        [Test]
        public void HeightsArriveFromLocalPacksThroughTheRealProfile(){
            MoonStreamingSettings settings=this.Settings();
            using(MoonStreaming streaming=MoonStreaming.Create(settings)){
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
}
