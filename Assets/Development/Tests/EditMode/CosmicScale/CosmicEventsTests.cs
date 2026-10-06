using System;
using System.Linq;
using NUnit.Framework;

namespace Omni.CosmicScale.Tests{
    /// <summary>宇宙イベント図鑑の台本（CosmicEventsScript）と文言（CosmicEventsStrings）。</summary>
    public sealed class CosmicEventsTests{
        /// <summary>確定した 15 場面（Docs/Plans/CosmicEventsDesign.md）が、約 8.5 分に収まり、日英の見出し・説明・注記を持つ。</summary>
        [Test]
        public void ScriptHasTheConfirmedScenesWithBilingualCaptions(){
            string[] expected={"pulsar","bbh","bns","nsbh","magnetar","proxima","sun","nova","tde","supernova","m87","oj287","remnant","lifecycle","starburst","collision"};
            Assert.That(CosmicEventsScript.Scenes.Select(s=>s.Id),Is.EqualTo(expected));
            Assert.That(CosmicEventsScript.TotalSeconds,Is.InRange(540,620));
            foreach(CosmicEventScene scene in CosmicEventsScript.Scenes){
                Assert.That(scene.Seconds,Is.InRange(10,70),scene.Id);
                foreach(string id in new[]{scene.TitleId,scene.BodyId,scene.NoteId}.Concat(scene.Major?new[]{scene.SeekId}:Array.Empty<string>())){
                    Assert.That(CosmicEventsStrings.Has(id),Is.True,id);
                }
            }
            foreach(string id in CosmicEventsStrings.Ids){
                Assert.That(CosmicEventsStrings.English(id).Length,Is.GreaterThan(0),id);
                Assert.That(CosmicEventsStrings.Japanese(id).Length,Is.GreaterThan(0),id);
                Assert.That(CosmicEventsStrings.English(id).All(c=>c>=32&&c<127),Is.True,"英語は ASCII だけ: "+id);
            }
        }

        /// <summary>時計の倍率は正で、イベントの時刻はその積分（数値微分が倍率 × 場面の秒数に一致）。時間スケールは最初の場面から最後へ大きく伸びる。</summary>
        [Test]
        public void EventTimeIsTheIntegralOfTheClock(){
            for(int i=0;i<CosmicEventsScript.Count;i++){
                CosmicEventScene scene=CosmicEventsScript.Scenes[i];
                Assert.That(CosmicEventsScript.EventTime(i,0),Is.EqualTo(0),scene.Id);
                double previous=0;
                for(double f=0.01;f<0.995;f+=0.01){
                    double rate=CosmicEventsScript.Rate(i,f);
                    Assert.That(rate,Is.GreaterThan(0),scene.Id);
                    double time=CosmicEventsScript.EventTime(i,f);
                    // 前の区間で積もった時刻が大きいと、0.01 進む間の増分が double の丸めより小さくなり得ます（星の一生: 数百万年の後のミリ秒）。そのときだけ等しいことを許します。
                    Assert.That(time>previous||rate*scene.Seconds*0.01<4*1.2e-16*Math.Abs(time),Is.True,scene.Id+" f="+f);
                    previous=time;
                    const double h=1e-5;
                    // 時計の節（倍率の折れ目）の上では、中心差分が左右の倍率の平均になるので比べません。
                    if(scene.Clock.Any(k=>Math.Abs(k.At-f)<1e-3)){continue;}
                    double derivative=(CosmicEventsScript.EventTime(i,f+h)-CosmicEventsScript.EventTime(i,f-h))/(2*h);
                    // 前の区間で積もった時刻が大きいと、差分の桁落ち（double の丸め × 時刻 ÷ 2h）が倍率より大きくなるので、その分を許します（星の一生の場面: 数百万年の後の 1 日/秒）。
                    double expected=rate*scene.Seconds;
                    double roundoff=4*1.2e-16*Math.Abs(time)/(2*h);
                    Assert.That(derivative,Is.EqualTo(expected).Within(Math.Max(1e-5*expected,roundoff)),scene.Id+" f="+f);
                }
            }
            Assert.That(CosmicEventsScript.Rate(CosmicEventsScript.Count-1,0.5)/CosmicEventsScript.Rate(0,0.5),Is.GreaterThan(1e15));
        }

        /// <summary>再生位置と場面の往復、カメラは正の距離で跳ばない（距離の比が 0.1% の進みで 1.2 倍以内）。</summary>
        [Test]
        public void PositionMapsToScenesAndTheCameraMovesSmoothly(){
            for(int i=0;i<CosmicEventsScript.Count;i++){
                double middle=CosmicEventsScript.SceneStart(i)+0.5*CosmicEventsScript.Scenes[i].Seconds;
                Assert.That(CosmicEventsScript.SceneAt(middle,out double progress),Is.EqualTo(i));
                Assert.That(progress,Is.EqualTo(0.5).Within(1e-9));
                (double last,_,_)=CosmicEventsScript.CameraAt(i,0);
                for(double f=0.001;f<=1;f+=0.001){
                    (double distance,double yaw,double pitch)=CosmicEventsScript.CameraAt(i,f);
                    Assert.That(distance,Is.GreaterThan(0));
                    Assert.That(Math.Max(distance/last,last/distance),Is.LessThan(1.2),CosmicEventsScript.Scenes[i].Id+" f="+f);
                    Assert.That(pitch,Is.InRange(-89,89));
                    last=distance;
                }
            }
            Assert.That(CosmicEventsScript.SceneAt(-5,out double start),Is.EqualTo(0));
            Assert.That(start,Is.EqualTo(0));
            Assert.That(CosmicEventsScript.SceneAt(1e9,out double end),Is.EqualTo(CosmicEventsScript.Count-1));
            Assert.That(end,Is.EqualTo(1));
        }

        /// <summary>時計の表示（ミリ秒から億年まで、日英）。</summary>
        [Test]
        public void ClockTextUsesReadableUnits(){
            CosmicLanguage previous=CosmicStrings.Language;
            try{
                CosmicStrings.Language=CosmicLanguage.Japanese;
                Assert.That(CosmicEventsStrings.Clock(0.02),Is.EqualTo("時間: 1秒 = 20ミリ秒"));
                Assert.That(CosmicEventsStrings.Clock(1),Is.EqualTo("時間: 実時間"));
                Assert.That(CosmicEventsStrings.Clock(CosmicEventsScript.Day),Is.EqualTo("時間: 1秒 = 1日"));
                Assert.That(CosmicEventsStrings.Clock(CosmicEventsScript.Month),Is.EqualTo("時間: 1秒 = 1か月"));
                Assert.That(CosmicEventsStrings.Clock(1e5*CosmicEventsScript.Year),Is.EqualTo("時間: 1秒 = 10万年"));
                CosmicStrings.Language=CosmicLanguage.English;
                Assert.That(CosmicEventsStrings.Clock(10*CosmicEventsScript.Minute),Is.EqualTo("Time: 1 s = 10 min"));
                Assert.That(CosmicEventsStrings.Clock(CosmicEventsScript.Week),Is.EqualTo("Time: 1 s = 1 week"));
                Assert.That(CosmicEventsStrings.Clock(1e7*CosmicEventsScript.Year),Is.EqualTo("Time: 1 s = 10 million years"));
            }finally{CosmicStrings.Language=previous;}
        }
    }
}
