using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 計測（2 天体の距離・光の到達時間・線分の投影）と大きさ比較（並べ方・カメラの距離・復元）の検査。
    /// 距離は既知の値（月までの平均距離、1 au と光の到達時間 499 秒）で確かめ、並べ方は「隣と重ならない・全体が視野に収まる」という性質で確かめます。
    /// </summary>
    public sealed class SolarSystemCompareMeasureTests{
        private sealed class FixedBodies:SolarSystemCameraController.IBodyState{
            private readonly L.Vector3[] m_Positions=new L.Vector3[SolarBodies.Count];
            public FixedBodies Set(SolarBody body,Double3 position){this.m_Positions[(int)body]=SolarSystemMath.Vector(position);return this;}
            public L.Vector3 Position(SolarBody body)=>this.m_Positions[(int)body];
            public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;
        }

        private static SolarSystemSimulation SimulationAt(DateTime utc){
            var simulation=new SolarSystemSimulation(SolarSystemEphemeris.DefaultMoonMassFraction);
            simulation.Evaluate(SolarTime.UtcToTtSeconds(utc));
            return simulation;
        }

        private sealed class SimulationBodies:SolarSystemCameraController.IBodyState{
            private readonly SolarSystemSimulation m_Simulation;
            public SimulationBodies(SolarSystemSimulation simulation){this.m_Simulation=simulation;}
            public L.Vector3 Position(SolarBody body)=>this.m_Simulation.Position(body);
            public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;
        }

        // ---- 計測 ----

        [Test]
        public void MeasureGivesCentreSurfaceAndLightTime(){
            var bodies=new FixedBodies().Set(SolarBody.Earth,new Double3(1e9,0,0)).Set(SolarBody.Moon,new Double3(1e9+384400e3,0,0));
            SolarMeasurement m=SolarSystemMeasure.Compute(bodies,SolarBody.Earth,SolarBody.Moon);
            Assert.That(m.CenterDistanceMeters,Is.EqualTo(384400e3).Within(1e-3));
            double radii=SolarSystemEphemeris.RadiiMeters(SolarBody.Earth).X+SolarSystemEphemeris.RadiiMeters(SolarBody.Moon).X;
            Assert.That(m.SurfaceDistanceMeters,Is.EqualTo(384400e3-radii).Within(1e-3));
            Assert.That(m.LightSeconds,Is.EqualTo(384400e3/SolarSystemMeasure.SpeedOfLight).Within(1e-9));
            Assert.That(m.LightSeconds,Is.InRange(1.28,1.29),"月までの光の到達時間は約 1.28 秒");
        }

        [Test]
        public void MeasureOfTheSunAndEarthTakesAboutEightMinutes(){
            SolarSystemSimulation simulation=SimulationAt(new DateTime(2026,1,4,0,0,0,DateTimeKind.Utc));
            SolarMeasurement m=SolarSystemMeasure.Compute(new SimulationBodies(simulation),SolarBody.Sun,SolarBody.Earth);
            double au=m.CenterDistanceMeters/PlanetEphemeris.AstronomicalUnitMeters;
            TestContext.WriteLine($"Sun-Earth at perihelion: {au:0.0000} au, light {m.LightSeconds:0.0} s");
            Assert.That(au,Is.InRange(0.982,0.985),"近日点（2026-01-04）は約 0.983 au");
            Assert.That(m.LightSeconds,Is.InRange(489,495));
            // 同じ天体を測れば 0 になる。
            Assert.That(SolarSystemMeasure.Compute(new SimulationBodies(simulation),SolarBody.Earth,SolarBody.Earth).CenterDistanceMeters,Is.EqualTo(0));
        }

        [Test]
        public void LightTimeIsFormattedInTheMatchingUnit(){
            string Unit(string u)=>u;
            Assert.That(SolarSystemMeasure.FormatLightTime(0.5,Unit),Is.EqualTo("500 ms"));
            Assert.That(SolarSystemMeasure.FormatLightTime(1.28,Unit),Is.EqualTo("1.28 s"));
            Assert.That(SolarSystemMeasure.FormatLightTime(499,Unit),Is.EqualTo("8.32 min"));
            Assert.That(SolarSystemMeasure.FormatLightTime(5400,Unit),Is.EqualTo("1.5 h"));
            Assert.That(SolarSystemMeasure.FormatLightTime(172800,Unit),Is.EqualTo("2 d"));
        }

        [Test]
        public void SegmentProjectionClipsAtTheNearPlaneAndScreen(){
            Quaternion identity=Quaternion.identity;
            // 両端がカメラの前: 画面の中心を通る水平線。
            Assert.That(SolarSystemMeasure.ProjectWorldSegment(identity,50f,1920,1080,new Double3(-100,0,1000),new Double3(100,0,1000),out Vector2 a,out Vector2 b),Is.True);
            Assert.That(a.y,Is.EqualTo(540f).Within(0.01f));Assert.That(b.y,Is.EqualTo(540f).Within(0.01f));
            Assert.That(a.x,Is.LessThan(b.x));
            // 片方の端がカメラの後ろ: 近接面で切って、手前の端点から描ける（点が無限遠へ飛ばない）。
            Assert.That(SolarSystemMeasure.ProjectWorldSegment(identity,50f,1920,1080,new Double3(0,0,1000),new Double3(500,0,-1000),out a,out b),Is.True);
            Assert.That(float.IsFinite(a.x)&&float.IsFinite(b.x)&&float.IsFinite(a.y)&&float.IsFinite(b.y),Is.True);
            Assert.That(a.x,Is.EqualTo(960f).Within(0.01f),"手前の端点は画面の中心");
            // 両端がカメラの後ろ: 描かない。
            Assert.That(SolarSystemMeasure.ProjectWorldSegment(identity,50f,1920,1080,new Double3(0,0,-10),new Double3(5,0,-100),out _,out _),Is.False);
            // 画面のはるか外: 描かない。
            Assert.That(SolarSystemMeasure.ProjectWorldSegment(identity,50f,1920,1080,new Double3(1e6,0,1000),new Double3(2e6,0,1000),out _,out _),Is.False);
        }

        [Test]
        public void MeasurePicksNeverChooseTheSameBodyTwiceAndStartOverAfterTwo(){
            var go=new GameObject("director-test");
            try{
                var director=go.AddComponent<SolarSystemDirector>();
                director.BeginMeasure();
                director.MeasurePick(SolarBody.Earth);
                Assert.That(director.MeasureA,Is.EqualTo(SolarBody.Earth));
                director.MeasurePick(SolarBody.Earth);
                Assert.That(director.MeasureB,Is.Null,"同じ天体は 2 つ目に選べない");
                director.MeasurePick(SolarBody.Moon);
                Assert.That(director.MeasureB,Is.EqualTo(SolarBody.Moon));
                director.MeasurePick(SolarBody.Mars);
                Assert.That(director.MeasureA,Is.EqualTo(SolarBody.Mars),"2 つ揃った後のクリックは新しい 1 つ目");
                Assert.That(director.MeasureB,Is.Null);
                director.CancelMeasure();
                Assert.That(director.MeasureActive,Is.False);
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }

        // ---- 大きさ比較 ----

        [Test]
        public void CompareSetsAreDefinedWithStringsAndSizeOrder(){
            Assert.That(SolarSystemCompare.Sets.Count,Is.EqualTo(4));
            foreach(SolarCompareSet set in SolarSystemCompare.Sets){
                Assert.That(SolarSystemStrings.Contains(set.NameId),Is.True,set.NameId);
                Assert.That(SolarSystemStrings.Contains(set.TextId),Is.True,set.TextId);
                Assert.That(set.Bodies.Count,Is.GreaterThanOrEqualTo(8));
            }
            // 惑星と月、衛星の組は、大きさ（赤道半径）の小さい順。
            foreach(string id in new[]{"PlanetsMoon","Moons","Dwarfs"}){
                SolarCompareSet set=SolarSystemCompare.Find(id);
                for(int i=1;i<set.Bodies.Count;i++){
                    Assert.That(SolarSystemEphemeris.RadiiMeters(set.Bodies[i]).X,Is.GreaterThanOrEqualTo(SolarSystemEphemeris.RadiiMeters(set.Bodies[i-1]).X),id);
                }
            }
            Assert.That(SolarSystemCompare.Find("SunPlanets").Bodies[0],Is.EqualTo(SolarBody.Sun));
            Assert.That(SolarSystemCompare.Find("none"),Is.Null);
        }

        [TestCase("SunPlanets",1920.0,1080.0,0.0)]
        [TestCase("PlanetsMoon",1920.0,1080.0,0.2)]
        [TestCase("Moons",1280.0,720.0,0.3)]
        public void CompareLayoutDoesNotOverlapAndFitsTheView(string id,double width,double height,double bottomOccluded){
            SolarCompareSet set=SolarSystemCompare.Find(id);
            double fov=50,aspect=width/height;
            SolarCompareLayout layout=SolarSystemCompare.Layout(set,fov,aspect,bottomOccluded);
            double tanHalf=Math.Tan(fov*Math.PI/360.0);
            double distance=-layout.CameraPosition.Z;
            Assert.That(distance,Is.GreaterThan(0));
            double maxRadius=0;
            for(int i=0;i<layout.Bodies.Count;i++){
                double r=SolarSystemCompare.ExtentRadius(layout.Bodies[i]);
                maxRadius=Math.Max(maxRadius,SolarSystemEphemeris.RadiiMeters(layout.Bodies[i]).X);
                if(i>0){
                    double previous=SolarSystemCompare.ExtentRadius(layout.Bodies[i-1]);
                    Assert.That(layout.Positions[i].X-layout.Positions[i-1].X,Is.GreaterThan(r+previous),$"{layout.Bodies[i-1]} と {layout.Bodies[i]} が重なる");
                }
                // 水平方向: 天体の端（環を含む）が左右の視野の内側。
                double edge=Math.Max(Math.Abs(layout.Positions[i].X-r),Math.Abs(layout.Positions[i].X+r));
                Assert.That(edge,Is.LessThan(distance*tanHalf*aspect),$"{layout.Bodies[i]} が横に収まらない");
            }
            // 垂直方向: 最大の天体が、下の HUD が覆う分を除いた高さに収まる。
            Assert.That(maxRadius,Is.LessThan(distance*tanHalf*(1-2*bottomOccluded)));
            // 実寸: 隣り合う天体の大きさの比がそのまま保たれる（位置が表示用でも半径は暦の値）。
            Assert.That(SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X/SolarSystemEphemeris.RadiiMeters(SolarBody.Earth).X,Is.EqualTo(109.2).Within(0.5));
        }

        [Test]
        public void SimulationDisplayPosesReplaceThePositionsAndRestoreOnClear(){
            SolarSystemSimulation simulation=SimulationAt(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            L.Vector3 real=simulation.Position(SolarBody.Mars);
            var display=new L.Vector3[SolarBodies.Count];
            display[(int)SolarBody.Mars]=SolarSystemMath.Vector(new Double3(1,2,3));
            simulation.SetDisplayPoses(display);
            Assert.That(simulation.HasDisplayPoses,Is.True);
            Assert.That(simulation.Position(SolarBody.Mars),Is.EqualTo(display[(int)SolarBody.Mars]));
            // 暦を再評価しても表示用の位置は変わらない。
            simulation.Evaluate(SolarTime.UtcToTtSeconds(new DateTime(2026,9,27,0,0,0,DateTimeKind.Utc)));
            Assert.That(simulation.Position(SolarBody.Mars),Is.EqualTo(display[(int)SolarBody.Mars]));
            simulation.ClearDisplayPoses();
            Assert.That(simulation.HasDisplayPoses,Is.False);
            Assert.That(SolarSystemMath.Difference(simulation.Position(SolarBody.Mars),real).Length,Is.GreaterThan(1e6),"暦の位置へ戻る（1 日で数百万 m は動く）");
        }

        [Test]
        public void CameraStateSaveAndRestoreRoundTrips(){
            SolarSystemSimulation simulation=SimulationAt(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            var bodies=new SimulationBodies(simulation);
            var camera=new SolarSystemCameraController();
            camera.PlaceRelative(SolarBody.Mars,SolarSystemCameraController.ArrivalOffset(SolarBody.Mars,bodies),bodies);
            L.Vector3 position=camera.Position;Quaternion rotation=camera.Rotation;
            SolarSystemCameraController.State saved=camera.Save();
            camera.Place(SolarSystemMath.Vector(new Double3(0,0,-1e9)),Quaternion.identity);
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Free));
            camera.Restore(saved);
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Follow));
            Assert.That(camera.Target,Is.EqualTo(SolarBody.Mars));
            Assert.That(camera.Position,Is.EqualTo(position));
            Assert.That(Quaternion.Angle(camera.Rotation,rotation),Is.LessThan(1e-4f));
        }

        [Test]
        public void UniformLightingHasNoOccludersAndTheSameDirectionForEveryBody(){
            SolarSystemSimulation simulation=SimulationAt(new DateTime(2027,8,2,10,7,0,DateTimeKind.Utc));
            var data=new SolarShadingData();
            SolarShadingModel.ComputeUniform(simulation.Frame,SolarSystemShading.CompareLightDirection,2.0,data);
            foreach(SolarBody body in SolarBodies.All){
                if(body==SolarBody.Sun){continue;}
                int i=(int)body;
                Assert.That(data.SunWorld[i].x,Is.EqualTo(data.SunWorld[(int)SolarBody.Earth].x).Within(1e-6f));
                Assert.That(data.Sun[i].w,Is.EqualTo(2.0f));
                for(int k=0;k<SolarShadingData.OccludersPerBody;k++){Assert.That(data.Occluders[i*SolarShadingData.OccludersPerBody+k].w,Is.EqualTo(0f));}
                // Mesh ローカルの向きは、世界の向きを天体の姿勢で戻したもの（長さ 1）。
                Assert.That(new Vector3(data.Sun[i].x,data.Sun[i].y,data.Sun[i].z).magnitude,Is.EqualTo(1f).Within(1e-5f));
            }
            // 日食の最中の暦でも、掩蔽体は入らないので皆既日食の影が出ない。
            Assert.That(SolarShadingModel.SunVisibility(data,SolarBody.Earth,Double3.Zero),Is.EqualTo(1.0));
        }
    }
}
