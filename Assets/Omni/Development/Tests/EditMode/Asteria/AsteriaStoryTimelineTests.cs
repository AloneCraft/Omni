using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>物語のショットの並び（AsteriaStoryTimeline）が、時刻の穴・重なりなく物語の全体を覆い、声の章と合っていることを確かめます。</summary>
    public sealed class AsteriaStoryTimelineTests{
        private AsteriaVoiceManifest manifest;

        [SetUp]
        public void Load(){
            this.manifest=AsteriaVoiceManifest.Parse(File.ReadAllText("Assets/Omni/Development/Asteria/Audio/Voice/AsteriaVoiceManifest.json"));
        }

        /// <summary>ショットは 0 秒から始まり、隙間も重なりもなく続き、物語の長さ（594 秒）で終わる。どれも長さが正。</summary>
        [Test]
        public void ShotsCoverTheWholeStoryWithoutGaps(){
            var shots=AsteriaStoryTimeline.All;
            Assert.That(shots[0].Start,Is.EqualTo(0));
            Assert.That(shots[shots.Count-1].End,Is.EqualTo(AsteriaStoryTimeline.Duration));
            for(int i=0;i<shots.Count;i++){
                Assert.That(shots[i].Length,Is.GreaterThan(0),shots[i].Name);
                if(i>0){Assert.That(shots[i].Start,Is.EqualTo(shots[i-1].End),"隙間か重なり "+shots[i].Name);}
            }
        }

        /// <summary>時刻の検索: ショットの開始ちょうどは次のショット、終了の直前は前のショット。範囲外は両端のショット。進み具合は 0..1。</summary>
        [Test]
        public void ShotAtIsHalfOpenAndClamped(){
            var shots=AsteriaStoryTimeline.All;
            for(int i=0;i<shots.Count;i++){
                Assert.That(AsteriaStoryTimeline.ShotAt(shots[i].Start,out double f0),Is.SameAs(shots[i]));
                Assert.That(f0,Is.EqualTo(0).Within(1e-12));
                Assert.That(AsteriaStoryTimeline.ShotAt(shots[i].End-1e-6,out double f1),Is.SameAs(shots[i]));
                Assert.That(f1,Is.InRange(0.99,1));
            }
            Assert.That(AsteriaStoryTimeline.ShotAt(-10,out double fa),Is.SameAs(shots[0]));
            Assert.That(fa,Is.EqualTo(0));
            Assert.That(AsteriaStoryTimeline.ShotAt(1e6,out double fb),Is.SameAs(shots[shots.Count-1]));
            Assert.That(fb,Is.EqualTo(1));
        }

        /// <summary>声の章と合っている: すべての台詞の開始時刻のショットの名前が、その台詞の章（A1、C3 など）で始まる。</summary>
        [Test]
        public void EveryLineStartsInItsOwnChapterShot(){
            foreach(AsteriaVoiceLine line in this.manifest.Lines){
                string chapter=line.Id.Split('-')[0];
                AsteriaStoryShot shot=AsteriaStoryTimeline.ShotAt(line.Start,out _);
                Assert.That(shot.Name.StartsWith(chapter+" ",StringComparison.Ordinal),Is.True,$"{line.Id}（{line.Start}s）のショットは {shot.Name}");
            }
            Assert.That(AsteriaStoryTimeline.Duration,Is.GreaterThanOrEqualTo(this.manifest.Duration));
        }

        /// <summary>始点と終点: 移民船・衛星の指定は、始点と終点で同じ種類（同じ局所座標の中を動く）。視野角は有限で 20〜120°。値は有限。</summary>
        [Test]
        public void PointsAreFiniteAndFramesAreConsistent(){
            foreach(AsteriaStoryShot shot in AsteriaStoryTimeline.All){
                bool[] isCamera={true,true,false,false};
                int index=-1;
                foreach(AsteriaStoryPoint p in new[]{shot.CameraFrom,shot.CameraTo,shot.TargetFrom,shot.TargetTo}){
                    index++;
                    Assert.That(double.IsFinite(p.A)&&double.IsFinite(p.B)&&double.IsFinite(p.C),Is.True,shot.Name);
                    if(p.Kind==AsteriaStoryPointKind.PlanetPolar){
                        // カメラは惑星の外（半径より大きい）、注視点は表面（半径）より内側でなければよい
                        if(isCamera[index]){Assert.That(p.C,Is.GreaterThan(6.5e6),shot.Name+": 惑星の中にカメラがある");}
                        // 注視点は表面より内側でなければよい（半径 0 は惑星の中心の向きへ向く指定。AngularPan と組む）
                        else if(p.C!=0){Assert.That(p.C,Is.GreaterThanOrEqualTo(6.5e6),shot.Name+": 惑星の中に注視点がある");}
                    }
                    if(p.Kind!=AsteriaStoryPointKind.ShipLocal&&p.Kind!=AsteriaStoryPointKind.MoonOffset&&p.Kind!=AsteriaStoryPointKind.SwarmLocal&&p.Kind!=AsteriaStoryPointKind.RelayLocal){Assert.That(Math.Abs(p.A),Is.LessThanOrEqualTo(90),shot.Name+": 緯度");}
                }
                Assert.That(shot.Fov,Is.InRange(20,120),shot.Name);
                if(shot.CameraFrom.Kind==AsteriaStoryPointKind.ShipLocal){Assert.That(shot.CameraTo.Kind,Is.EqualTo(AsteriaStoryPointKind.ShipLocal),shot.Name);}
                if(shot.CameraFrom.Kind==AsteriaStoryPointKind.SwarmLocal){Assert.That(shot.CameraTo.Kind,Is.EqualTo(AsteriaStoryPointKind.SwarmLocal),shot.Name);}
                if(shot.CameraFrom.Kind==AsteriaStoryPointKind.RelayLocal){Assert.That(shot.CameraTo.Kind,Is.EqualTo(AsteriaStoryPointKind.RelayLocal),shot.Name);}
                if(shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonSurface||shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonSunSurface){Assert.That((shot.CameraTo.Kind,shot.CameraTo.Index),Is.EqualTo((shot.CameraFrom.Kind,shot.CameraFrom.Index)),shot.Name);}
                if(shot.FovTo>0){Assert.That(shot.FovTo,Is.InRange(0.5,shot.Fov),shot.Name+": 視野角を絞る");Assert.That(shot.FovStart,Is.InRange(0,0.95),shot.Name);}
                if(shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonOffset){Assert.That((shot.CameraTo.Kind,shot.CameraTo.Index),Is.EqualTo((shot.CameraFrom.Kind,shot.CameraFrom.Index)),shot.Name);}
            }
        }

        /// <summary>衛星の低空通過（A5・A6）: 経路は衛星の表面の上 20〜30 km の一定の高さで、地表を速度 約 2 km/s で進む。主星が横から低く当たる座標（主星の真下からの経度 60〜85° ＝ 高度 5〜30°）にする。</summary>
        [Test]
        public void MoonPassesAreLowAndSlow(){
            foreach(string chapter in new[]{"A5 ","A6 "}){
                AsteriaStoryShot shot=AsteriaStoryTimeline.All.First(x=>x.Name.StartsWith(chapter,StringComparison.Ordinal));
                Assert.That(shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonSurface||shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonSunSurface,Is.True,shot.Name);
                Assert.That(shot.CameraFrom.C,Is.InRange(15000,40000),shot.Name+": 高さ");
                Assert.That(shot.CameraTo.C,Is.EqualTo(shot.CameraFrom.C),shot.Name+": 高さ一定");
                // 経路の長さ（緯度・経度の差を半径の弧にする。半径は寸法表の衛星の半径）
                double radius=shot.CameraFrom.Index==1?320000:520000;
                double dLat=(shot.CameraTo.A-shot.CameraFrom.A)*Math.PI/180,dLon=(shot.CameraTo.B-shot.CameraFrom.B)*Math.PI/180*Math.Cos(shot.CameraFrom.A*Math.PI/180);
                double speed=radius*Math.Sqrt(dLat*dLat+dLon*dLon)/shot.Length;
                Assert.That(speed,Is.InRange(1500,2500),shot.Name+": 地表の速度");
                Assert.That(shot.CameraFrom.Kind,Is.EqualTo(AsteriaStoryPointKind.MoonSunSurface),shot.Name+": 主星の当たり方を決める座標");
                Assert.That(shot.CameraFrom.B,Is.InRange(60,85),shot.Name+": 主星の高度は 90° − 経度");
            }
        }

        /// <summary>A4: 送電中継の局所座標のカメラ。最初の 8 秒は視野角 60° のまま、続く 16 秒で 1.6° まで絞る。</summary>
        [Test]
        public void RelayShotZoomsAfterEightSeconds(){
            AsteriaStoryShot a4=AsteriaStoryTimeline.All.First(x=>x.Name.StartsWith("A4 ",StringComparison.Ordinal));
            Assert.That(a4.CameraFrom.Kind,Is.EqualTo(AsteriaStoryPointKind.RelayLocal));
            Assert.That(a4.Fov,Is.EqualTo(60));
            Assert.That(a4.FovTo,Is.EqualTo(1.6).Within(1e-9));
            Assert.That(a4.FovStart*a4.Length,Is.EqualTo(8).Within(1e-9));
            // 向き直りはズームの終わりより前に終わる（視野が狭まる前に惑星を中央へ）
            Assert.That(a4.AngularPan,Is.True);
            Assert.That(a4.PanEnd,Is.LessThan(1));
            Assert.That(a4.PanEnd,Is.GreaterThan(a4.PanStart));
            // 中継から 30 km
            double distance=Math.Sqrt(a4.CameraFrom.A*a4.CameraFrom.A+a4.CameraFrom.B*a4.CameraFrom.B+a4.CameraFrom.C*a4.CameraFrom.C);
            Assert.That(distance,Is.EqualTo(30000).Within(500));
        }

        /// <summary>着陸艇の扱い: 最初は係留（A1・A2）、B2 で離れ、降下の間はカメラに付き（B3〜C3）、着陸（C3 の後半）と C4・D1 は発着台。ほかは描かない。着陸の時刻は台詞の着陸の確認（C3-5）より前に接地する。</summary>
        [Test]
        public void LanderFollowsTheStoryBeats(){
            AsteriaLanderMode Mode(string prefix)=>AsteriaStoryTimeline.All.First(x=>x.Name.StartsWith(prefix,StringComparison.Ordinal)).Lander;
            Assert.That(Mode("A1 "),Is.EqualTo(AsteriaLanderMode.Docked));
            Assert.That(Mode("A2 "),Is.EqualTo(AsteriaLanderMode.Docked));
            Assert.That(Mode("A3 "),Is.EqualTo(AsteriaLanderMode.None));
            Assert.That(Mode("B2 "),Is.EqualTo(AsteriaLanderMode.Separating));
            foreach(string chapter in new[]{"B3 ","B4 ","B5 ","C1 ","C2 ","C3 スパイアへ"}){Assert.That(Mode(chapter),Is.EqualTo(AsteriaLanderMode.Chase),chapter);}
            Assert.That(Mode("C3 着陸"),Is.EqualTo(AsteriaLanderMode.Pad));
            Assert.That(Mode("C4 "),Is.EqualTo(AsteriaLanderMode.Pad));
            Assert.That(Mode("D1 "),Is.EqualTo(AsteriaLanderMode.Pad));
            AsteriaVoiceLine separation=this.manifest.Lines.First(l=>l.Id=="B2-1"),landing=this.manifest.Lines.First(l=>l.Id=="C3-5");
            Assert.That(AsteriaStoryTimeline.SeparationStart,Is.EqualTo(separation.Start).Within(1.0),"係留解除は B2-1 の頃");
            Assert.That(AsteriaStoryTimeline.TouchdownTime,Is.LessThan(landing.Start),"着陸の確認の前に接地する");
            Assert.That(AsteriaStoryTimeline.LandingStart,Is.EqualTo(AsteriaStoryTimeline.ShotAt(AsteriaStoryTimeline.LandingStart,out _).Start).Within(1e-9),"降下の開始はショットの頭");
        }

        /// <summary>主星の時刻は、着陸（C4）で昼、日没（D1）で夕暮れ。最初は昼。</summary>
        [Test]
        public void SunFollowsTheStory(){
            Assert.That(AsteriaStoryTimeline.ShotAt(0,out _).Sun,Is.EqualTo(AsteriaStorySun.Day));
            Assert.That(AsteriaStoryTimeline.ShotAt(560,out _).Sun,Is.EqualTo(AsteriaStorySun.Dusk));
            Assert.That(AsteriaStoryTimeline.All.Count(s=>s.Sun!=AsteriaStorySun.Keep),Is.GreaterThanOrEqualTo(3));
        }
    }
}
