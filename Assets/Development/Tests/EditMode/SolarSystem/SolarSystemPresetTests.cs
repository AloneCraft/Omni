using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 名場面（SolarSystemPresets）の検査。定義の整合（文言・時刻の範囲）と、各場面が主張する出来事（食の最大、イオの影、環の面の横切り、会合、火星の最接近、
    /// 金星の太陽面通過）が、その時刻の暦の上で実際に起きていることを確かめます。時刻は Tools/SolarSystemOffline の events が暦から探した値で、
    /// 期待値は公表されている値（NASA / JPL）です。自動ツアーの進行は <see cref="SolarSystemTour"/> の純粋な状態機械で確かめます。
    /// </summary>
    public sealed class SolarSystemPresetTests{
        private static SolarSystemFrame FrameAt(DateTime utc){
            var frame=new SolarSystemFrame();
            SolarSystemEphemeris.Evaluate(SolarTime.UtcToTtSeconds(utc),SolarSystemEphemeris.DefaultMoonMassFraction,frame);
            return frame;
        }

        private static SolarShadingData ShadingAt(DateTime utc){
            var data=new SolarShadingData();
            SolarShadingModel.Compute(FrameAt(utc),SolarSystemLighting.DefaultIntensityAt1Au,SolarSystemLighting.DefaultExposureCompensation,data);
            return data;
        }

        private static double AngleDegrees(Double3 a,Double3 b)=>Math.Acos(Math.Clamp(Double3.Dot(a.Normalized,b.Normalized),-1,1))*180/Math.PI;

        /// <summary>受光天体の太陽に面した側の表面（太陽の真下の点から θ ≦ maxDegrees）を細かく走査し、太陽円板の可視率の最小値を返す。</summary>
        private static double MinimumVisibilityOnSunlitSide(SolarShadingData data,SolarBody body,double maxDegrees,double stepDegrees){
            Vector4Like sun=new Vector4Like(data.Sun[(int)body]);
            Double3 s=new Double3(sun.X,sun.Y,sun.Z);
            Double3 helper=Math.Abs(s.Y)<0.9?new Double3(0,1,0):new Double3(1,0,0);
            Double3 u=Double3.Cross(s,helper).Normalized,v=Double3.Cross(s,u).Normalized;
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            var meshRadii=new Double3(radii.X,radii.Z,radii.Y);
            double best=1;
            for(double theta=0;theta<=maxDegrees;theta+=stepDegrees){
                double t=theta*Math.PI/180;
                int around=theta==0?1:Math.Max(8,(int)(360*Math.Sin(t)/stepDegrees/2));
                for(int k=0;k<around;k++){
                    double phi=2*Math.PI*k/around;
                    Double3 direction=s*Math.Cos(t)+(u*Math.Cos(phi)+v*Math.Sin(phi))*Math.Sin(t);
                    var point=new Double3(direction.X*meshRadii.X,direction.Y*meshRadii.Y,direction.Z*meshRadii.Z);
                    best=Math.Min(best,SolarShadingModel.SunVisibility(data,body,point));
                }
            }
            return best;
        }

        private readonly struct Vector4Like{
            public readonly float X,Y,Z;
            public Vector4Like(UnityEngine.Vector4 v){this.X=v.x;this.Y=v.y;this.Z=v.z;}
        }

        // ---- 定義の整合 ----

        [Test]
        public void PresetDefinitionsAreConsistent(){
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Assert.That(SolarSystemPresets.All.Count,Is.GreaterThanOrEqualTo(10));
            foreach(SolarPreset preset in SolarSystemPresets.All){
                Assert.That(ids.Add(preset.Id),Is.True,"重複した Id: "+preset.Id);
                Assert.That(SolarSystemStrings.Contains(preset.NameId),Is.True,preset.NameId);
                Assert.That(SolarSystemStrings.Contains(preset.TextId),Is.True,preset.TextId);
                Assert.That(SolarTime.IsWithinValidRange(preset.EpochUtc),Is.True,preset.Id+" の時刻が暦の範囲外です。");
                if(preset.Kind!=SolarPresetKind.SystemOverview&&preset.Kind!=SolarPresetKind.Region){Assert.That(preset.Body,Is.Not.EqualTo(SolarBody.Sun),preset.Id);}
                if(preset.Kind==SolarPresetKind.LookFrom){
                    Assert.That(preset.FovDegrees,Is.InRange(0.01,5.0),preset.Id+" の視野角");
                    Assert.That(preset.Target,Is.Not.EqualTo(preset.Body),preset.Id);
                }
                Assert.That(SolarSystemPresets.Find(preset.Id),Is.SameAs(preset));
            }
            Assert.That(SolarSystemPresets.Find("no-such-preset"),Is.Null);
            Assert.That(SolarSystemPresets.Find("eclipse2027"),Is.Not.Null,"Id は大文字小文字を区別しない");
        }

        [Test]
        public void PullBackCirclesEachPlanetMovesSmoothlyAndEndsHighAboveTheSun(){
            var simulation=new SolarSystemSimulation(SolarSystemEphemeris.DefaultMoonMassFraction);
            simulation.Evaluate(SolarTime.UtcToTtSeconds(SolarSystemShots.DefaultEpochUtc));
            Double3 Position(SolarBody b)=>SolarSystemMath.Read(simulation.Position(b));
            double Radius(SolarBody b)=>SolarSystemEphemeris.RadiiMeters(b).X;
            Double3 previous=default;
            double step=1.0/30;
            for(double t=0;t<=SolarSystemPullBack.Duration;t+=step){
                SolarSystemPullBack.Evaluate(t,Position,Radius,out Double3 camera,out Double3 look);
                Assert.That(camera.IsFinite&&look.IsFinite,"t={0}",t);
                // どの天体の中にも入らない（太陽と惑星の半径の 1.5 倍より外）。
                foreach(SolarBody body in SolarBodies.Primary){
                    Assert.That((camera-Position(body)).Length,Is.GreaterThan(Radius(body)*1.5),"t={0:0.00} で {1} に近すぎる",t,body);
                }
                if(t>0){
                    // 1 フレームの移動は、その時の太陽からの距離の 10% 以下（跳ばない）。
                    double move=(camera-previous).Length;
                    Assert.That(move,Is.LessThan(Math.Max(camera.Length,previous.Length)*0.1),"t={0:0.00} で跳んだ: {1:0} m",t,move);
                }
                previous=camera;
            }
            SolarSystemPullBack.Evaluate(SolarSystemPullBack.Duration,Position,Radius,out Double3 end,out Double3 endLook);
            Assert.That(end.Length,Is.EqualTo(SolarSystemPullBack.FinalDistanceMeters).Within(1e-6).Percent);
            Assert.That(endLook.Length,Is.LessThan(1),"最後は太陽を見る");
            // 各惑星の区間の始めは、その惑星のまわり（指定の距離）にいる。
            for(int i=0;i<SolarSystemPullBack.Stops.Length;i++){
                (SolarBody body,double radii)=SolarSystemPullBack.Stops[i];
                SolarSystemPullBack.Evaluate(i*SolarSystemPullBack.StopSeconds+0.5,Position,Radius,out Double3 camera,out Double3 look);
                Assert.That((camera-Position(body)).Length,Is.EqualTo(Radius(body)*radii).Within(1).Percent,body.ToString());
                Assert.That((look-Position(body)).Length,Is.LessThan(1),body+" を見る");
            }
        }

        // ---- 場面が主張する出来事（暦の上で起きていること） ----

        [Test]
        public void Eclipse2027IsTotalSomewhereOnTheSunlitEarth(){
            SolarPreset preset=SolarSystemPresets.Find("Eclipse2027");
            // 場面は最大の約 1 時間前から流れ、最大（10:07 UTC）で本影が地球の昼面にある。
            DateTime greatest=new DateTime(2027,8,2,10,7,0,DateTimeKind.Utc);
            Assert.That((greatest-preset.EpochUtc).TotalMinutes,Is.InRange(30,120));
            double minimum=MinimumVisibilityOnSunlitSide(ShadingAt(greatest),SolarBody.Earth,25,0.1);
            TestContext.WriteLine($"minimum visible fraction on Earth at greatest eclipse: {minimum:0.0000}");
            Assert.That(minimum,Is.LessThan(0.02),"皆既: 太陽円板がほぼ全て隠れる点がある");
            // 最大の 3 時間前には、地球のどこにも影が落ちていない（本影も半影も）。
            Assert.That(MinimumVisibilityOnSunlitSide(ShadingAt(greatest.AddHours(-3)),SolarBody.Earth,60,1.0),Is.GreaterThan(0.999));
        }

        [Test]
        public void LunarEclipse2028PutsTheMoonInTheUmbra(){
            SolarPreset preset=SolarSystemPresets.Find("LunarEclipse2028");
            DateTime greatest=new DateTime(2028,12,31,16,52,0,DateTimeKind.Utc);
            Assert.That((greatest-preset.EpochUtc).TotalMinutes,Is.InRange(30,180));
            SolarShadingData data=ShadingAt(greatest);
            Assert.That(SolarShadingModel.SunVisibility(data,SolarBody.Moon,Double3.Zero),Is.LessThan(0.01));
            // 場面の開始時刻の月は、まだ本影の外（半影の端）にある。
            Assert.That(SolarShadingModel.SunVisibility(ShadingAt(preset.EpochUtc),SolarBody.Moon,Double3.Zero),Is.GreaterThan(0.5));
        }

        [Test]
        public void IoShadow2026FallsOnTheJupiterDisc(){
            SolarPreset preset=SolarSystemPresets.Find("IoShadow2026");
            DateTime centre=new DateTime(2026,10,3,21,22,0,DateTimeKind.Utc);
            Assert.That((centre-preset.EpochUtc).TotalMinutes,Is.InRange(30,180));
            double minimum=MinimumVisibilityOnSunlitSide(ShadingAt(centre),SolarBody.Jupiter,25,0.05);
            TestContext.WriteLine($"minimum visible fraction on Jupiter at the Io shadow transit: {minimum:0.0000}");
            Assert.That(minimum,Is.LessThan(0.1),"イオの影（太陽円板が 9 割以上隠れる）が木星の面にある");
        }

        [Test]
        public void RingCrossing2025HasEarthInTheRingPlane(){
            SolarPreset preset=SolarSystemPresets.Find("RingCrossing2025");
            SolarSystemFrame frame=FrameAt(preset.EpochUtc);
            Double3 saturn=frame.EclipticPositionMeters[(int)SolarBody.Saturn],earth=frame.EclipticPositionMeters[(int)SolarBody.Earth];
            Double3 pole=frame.BodyToEcliptic[(int)SolarBody.Saturn]*new Double3(0,0,1);
            double tilt=Math.Asin(Double3.Dot((earth-saturn).Normalized,pole))*180/Math.PI;
            TestContext.WriteLine($"ring tilt seen from Earth at the preset time: {tilt:0.0000} deg");
            Assert.That(Math.Abs(tilt),Is.LessThan(0.05),"地球は環の面の 0.05° 以内（環が真横）");
            // 半年後は環が開いている。
            SolarSystemFrame later=FrameAt(preset.EpochUtc.AddDays(180));
            Double3 laterPole=later.BodyToEcliptic[(int)SolarBody.Saturn]*new Double3(0,0,1);
            double laterTilt=Math.Asin(Double3.Dot((later.EclipticPositionMeters[(int)SolarBody.Earth]-later.EclipticPositionMeters[(int)SolarBody.Saturn]).Normalized,laterPole))*180/Math.PI;
            Assert.That(Math.Abs(laterTilt),Is.GreaterThan(1.0));
        }

        [Test]
        public void Conjunction2020BringsJupiterAndSaturnWithinATenthOfADegree(){
            SolarPreset preset=SolarSystemPresets.Find("Conjunction2020");
            SolarSystemFrame frame=FrameAt(preset.EpochUtc);
            Double3 earth=frame.EclipticPositionMeters[(int)SolarBody.Earth];
            double separation=AngleDegrees(frame.EclipticPositionMeters[(int)SolarBody.Jupiter]-earth,frame.EclipticPositionMeters[(int)SolarBody.Saturn]-earth);
            TestContext.WriteLine($"Jupiter-Saturn separation: {separation:0.0000} deg");
            Assert.That(separation,Is.InRange(0.09,0.11),"公表値は約 0.1°（0.102°）");
            // 視野に二つとも入る。
            Assert.That(separation,Is.LessThan(preset.FovDegrees*0.5));
        }

        [Test]
        public void MarsApproach2003IsTheClosestInTheDemoRange(){
            SolarPreset preset=SolarSystemPresets.Find("MarsApproach2003");
            SolarSystemFrame frame=FrameAt(preset.EpochUtc);
            double distanceKm=(frame.EclipticPositionMeters[(int)SolarBody.Mars]-frame.EclipticPositionMeters[(int)SolarBody.Earth]).Length/1000;
            TestContext.WriteLine($"Earth-Mars distance: {distanceKm:0.0} km");
            Assert.That(distanceKm,Is.EqualTo(55.758e6).Within(55.758e6*0.002),"JPL の公表値 5575.8 万 km");
            // 1 か月前・後はもっと遠い。
            foreach(int days in new[]{-30,30}){
                SolarSystemFrame other=FrameAt(preset.EpochUtc.AddDays(days));
                double d=(other.EclipticPositionMeters[(int)SolarBody.Mars]-other.EclipticPositionMeters[(int)SolarBody.Earth]).Length/1000;
                Assert.That(d,Is.GreaterThan(distanceKm*1.1));
            }
        }

        [Test]
        public void VenusTransit2012CrossesTheSolarDisc(){
            SolarPreset preset=SolarSystemPresets.Find("VenusTransit2012");
            double sunRadiusDegrees=Math.Asin(SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X/
                (FrameAt(preset.EpochUtc).EclipticPositionMeters[(int)SolarBody.Earth].Length))*180/Math.PI;
            foreach(double minutes in new double[]{0,39,90}){
                SolarSystemFrame frame=FrameAt(preset.EpochUtc.AddMinutes(minutes));
                Double3 earth=frame.EclipticPositionMeters[(int)SolarBody.Earth];
                double separation=AngleDegrees(-earth,frame.EclipticPositionMeters[(int)SolarBody.Venus]-earth);
                Assert.That(separation,Is.LessThan(sunRadiusDegrees),$"金星が太陽の円板の内側（+{minutes} 分）");
            }
            // 通過の前（2012-06-05 12:00 UTC）は円板の外。
            SolarSystemFrame before=FrameAt(new DateTime(2012,6,5,12,0,0,DateTimeKind.Utc));
            Double3 e=before.EclipticPositionMeters[(int)SolarBody.Earth];
            Assert.That(AngleDegrees(-e,before.EclipticPositionMeters[(int)SolarBody.Venus]-e),Is.GreaterThan(sunRadiusDegrees));
        }

        // ---- 自転と公転の速さ ----

        /// <summary>天体固定の X 軸（本初子午線）が、時刻の差で黄道上を回った角度（度、極まわり）。</summary>
        private static double RotationDegrees(SolarBody body,DateTime from,double hours){
            SolarSystemFrame a=FrameAt(from),b=FrameAt(from.AddHours(hours));
            Double3 pole=a.BodyToEcliptic[(int)body]*new Double3(0,0,1);
            Double3 x0=a.BodyToEcliptic[(int)body]*new Double3(1,0,0),x1=b.BodyToEcliptic[(int)body]*new Double3(1,0,0);
            double angle=Math.Atan2(Double3.Dot(pole,Double3.Cross(x0,x1)),Double3.Dot(x0,x1))*180/Math.PI;
            return angle;
        }

        [Test]
        public void RotationAndOrbitSpeedsMatchTheKnownPeriods(){
            DateTime t=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
            // 地球: 恒星日 23h56m4s（360.9856°/日 = 15.0411°/時）。
            Assert.That(RotationDegrees(SolarBody.Earth,t,1),Is.EqualTo(15.0411).Within(0.01));
            // 木星: 自転 9h55m30s（870.536°/日 = 36.272°/時）。
            Assert.That(RotationDegrees(SolarBody.Jupiter,t,1),Is.EqualTo(36.2723).Within(0.01));
            // 月: 公転の恒星月 27.3217 日の間に地心方向が約 360° 回り（摂動で ±6°）、自転も同じ速さ（同期自転）。
            SolarSystemFrame a=FrameAt(t),b=FrameAt(t.AddDays(27.321661));
            double orbit=AngleDegrees(a.MoonGeocentricMeters,b.MoonGeocentricMeters);
            Assert.That(orbit,Is.LessThan(8.0),"1 恒星月でほぼ元の方向へ戻る");
            Assert.That(RotationDegrees(SolarBody.Moon,t,24*27.321661)%360.0,Is.EqualTo(0.0).Within(0.5).Or.EqualTo(360.0).Within(0.5).Or.EqualTo(-360.0).Within(0.5).Or.EqualTo(-0.0).Within(0.5));
            // 1 日あたりの月の公転は平均 13.18°（11.8〜15.4°の範囲）。
            double perDay=AngleDegrees(a.MoonGeocentricMeters,FrameAt(t.AddDays(1)).MoonGeocentricMeters);
            Assert.That(perDay,Is.InRange(11.5,15.6));
            // 地球の自転 : 月の公転 = 約 27.3 : 1（1 恒星月の間に地球は約 27.3 + 1 回転）。
            Assert.That(360.9856/13.1764,Is.EqualTo(27.40).Within(0.1));
        }

        [Test]
        public void SystemScenesUseTimeScalesWhereTheMotionIsVisibleAndNotAliased(){
            // 見える速さ = 実際の角速度 × 倍率。地球の自転は 1 日/秒では画面の更新周期と同期して止まって見える（360.9856°/日 ≒ 1 回転/日）ので使わない。
            SolarPreset moon=SolarSystemPresets.Find("EarthMoonSystem");
            Assert.That(moon.TimeScale,Is.EqualTo(3600).Or.EqualTo(600));
            double earthSecondsPerTurn=86164.1/moon.TimeScale;
            Assert.That(earthSecondsPerTurn,Is.InRange(10,60),"地球が 10〜60 秒で 1 回転");
            double moonMinutesPerOrbit=27.321661*86400/moon.TimeScale/60;
            Assert.That(moonMinutesPerOrbit,Is.InRange(5,30));
            // 木星系: 木星の自転（9.925 時間）が 30 秒〜2 分で 1 回転、イオの公転（1.769 日）が 2〜8 分。
            SolarPreset jupiter=SolarSystemPresets.Find("JupiterSystem");
            Assert.That(9.925*3600/jupiter.TimeScale,Is.InRange(30,120));
            Assert.That(1.769138*86400/jupiter.TimeScale/60,Is.InRange(2,8));
            // 倍率は時計の段にある値（段に無い値は最も近い段へ丸められる）。
            foreach(SolarPreset preset in SolarSystemPresets.All){
                if(preset.TimeScale==0){continue;}
                Assert.That(Array.IndexOf(SolarSystemClock.Steps,preset.TimeScale),Is.GreaterThanOrEqualTo(0),preset.Id+" の倍率が時計の段にありません。");
            }
        }

        // ---- 自動ツアー ----

        [Test]
        public void TourStartsAfterIdleAdvancesAndStopsOnInput(){
            var tour=new SolarSystemTour(3,100);
            Assert.That(tour.Update(130,false),Is.EqualTo(-1),"無入力 30 秒では始まらない");
            Assert.That(tour.Running,Is.False);
            Assert.That(tour.Update(160,false),Is.EqualTo(0),"60 秒の無入力で最初の場面");
            Assert.That(tour.Running,Is.True);
            Assert.That(tour.Update(170,false),Is.EqualTo(-1),"同じ場面を 20 秒見せる");
            Assert.That(tour.Update(180,false),Is.EqualTo(1));
            Assert.That(tour.Update(200,false),Is.EqualTo(2));
            Assert.That(tour.Update(220,false),Is.EqualTo(0),"一巡したら先頭へ");
            Assert.That(tour.Update(225,true),Is.EqualTo(-1));
            Assert.That(tour.Running,Is.False,"入力で止まる");
            Assert.That(tour.Update(260,false),Is.EqualTo(-1),"入力の後は 60 秒待つ");
            Assert.That(tour.Update(285,false),Is.EqualTo(1),"再開は続きから");
        }
    }
}
