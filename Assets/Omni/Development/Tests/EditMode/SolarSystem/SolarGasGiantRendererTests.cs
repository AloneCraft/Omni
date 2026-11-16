using System;
using NUnit.Framework;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;
namespace Omni.SolarSystem.Tests{
    /// <summary>ガス惑星の体積雲がShaderへ渡す時刻と、描く解像度の段を、描画なしで確かめる。</summary>
    public sealed class SolarGasGiantRendererTests{
        private const double Frame=1.0/60,VortexRadiansPerSecond=.03;
        private static readonly DateTime AcceptanceStart=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
        private static double SecondsFromBase(DateTime utc)=>SolarTime.UtcToTtSeconds(utc)-SolarTime.UtcToTtSeconds(new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc));
        /// <summary>雲を見ている人。SolarGasGiantRenderer.Submit と同じ順に、1フレームぶんの時刻の判断を進める。</summary>
        private sealed class Viewer{
            private double previous;private bool drawn;
            internal double Epoch{get;private set;}
            /// <summary>このフレームで渦と風の基準を付け替えたか。</summary>
            internal bool Rebased{get;private set;}
            /// <summary>このフレームで前のフレームの絵を混ぜてよいか。</summary>
            internal bool HistoryUsable{get;private set;}
            internal SolarGasGiantRenderer.StormClock Draw(double now,double ordinaryStep){
                double step=now-previous;
                double next=SolarGasGiantRenderer.ResolveWeatherEpoch(Epoch,now,SolarGasGiantRenderer.WeatherContinues(drawn,step,VortexRadiansPerSecond));
                Rebased=next!=Epoch;HistoryUsable=drawn&&SolarGasGiantRenderer.WeatherHistoryUsable(step,ordinaryStep,false,Rebased);
                Epoch=next;previous=now;drawn=true;
                return SolarGasGiantRenderer.ResolveStormClock(now,Epoch);
            }
            /// <summary>雲を描かないフレームが続いた（視点が雲の外へ出た）。</summary>
            internal void Leave(){drawn=false;}
        }
        private static void AssertFramesAdvance(Viewer viewer,double start,string label){
            const double lightning=SolarGasGiantRenderer.LightningPeriodSeconds;
            const long span=SolarGasGiantRenderer.LightningCycleSpan;
            // 1秒/秒で10秒ぶん。雷の周期（3.7秒）の境目を2回以上またぐ。
            var a=viewer.Draw(start,Frame);
            for(int frame=1;frame<=600;frame++){
                var b=viewer.Draw(start+frame*Frame,Frame);
                string at=label+" frame "+frame;
                Assert.That(viewer.Rebased,Is.False,at+": 雲を見ている途中で渦と風の基準を付け替えた");
                Assert.That(viewer.HistoryUsable,Is.True,at+": ふつうに進んだのに履歴を捨てた");
                double weather=(double)b.WeatherSeconds-a.WeatherSeconds;
                Assert.That(weather,Is.EqualTo(Frame).Within(5e-4),at+": 渦と風の秒が1/60秒進まない");
                Assert.That(weather*VortexRadiansPerSecond,Is.EqualTo(VortexRadiansPerSecond*Frame).Within(2e-5),at+": 渦の角度が0.03/60 rad進まない");
                double cycles=(double)b.LightningCycle-a.LightningCycle;
                if(cycles<0)cycles+=span; // 周期の番号の折り返し
                Assert.That(cycles,Is.EqualTo(0).Or.EqualTo(1),at+": 雷の周期の番号が飛んだ");
                Assert.That(cycles*lightning+b.LightningPhaseSeconds-a.LightningPhaseSeconds,Is.EqualTo(Frame).Within(1e-5),at+": 雷の位相が1/60秒進まない");
                Assert.That(b.LightningPhaseSeconds,Is.InRange(0f,(float)lightning),at);
                Assert.That(b.LightningCycle,Is.EqualTo(Mathf.Round(b.LightningCycle)),at+": 雷の周期の番号が整数でない");
                Assert.That(Math.Abs(b.LightningCycle),Is.LessThanOrEqualTo(span/2),at+": 雷の周期の番号がfloatで区別できる範囲に無い");
                a=b;
            }
        }
        /// <summary>受入の日付で雲を見ているところから、時刻を飛ばす。飛ばしたフレームは基準を付け替えて履歴を捨て、その後は1/60秒ずつ進む。</summary>
        private static void AssertJumpThenFramesAdvance(DateTime utc,string label){
            var viewer=new Viewer();double before=SecondsFromBase(AcceptanceStart);
            viewer.Draw(before,Frame);viewer.Draw(before+Frame,Frame);
            Assert.That(viewer.HistoryUsable,Is.True,label+": 飛ばす前から履歴を捨てている");
            double start=SecondsFromBase(utc);var jumped=viewer.Draw(start,Frame);
            Assert.That(viewer.Rebased,Is.True,label+": 時刻を飛ばしたのに渦と風の基準が古いまま");
            Assert.That(viewer.HistoryUsable,Is.False,label+": 時刻を飛ばしたフレームで履歴を使った");
            Assert.That(Math.Abs(jumped.WeatherSeconds),Is.LessThanOrEqualTo(SolarGasGiantRenderer.WeatherEpochGridSeconds*.5),label+": 渦と風の秒が小さくなっていない");
            AssertFramesAdvance(viewer,start+Frame,label);
        }
        [Test]public void StormClockAdvancesOneFrameIn2040(){AssertJumpThenFramesAdvance(new DateTime(2040,6,1,12,0,0,DateTimeKind.Utc),"2040");}
        [Test]public void StormClockAdvancesOneFrameIn1900(){AssertJumpThenFramesAdvance(new DateTime(1900,1,1,0,0,0,DateTimeKind.Utc),"1900");}
        [Test]public void StormClockAdvancesOneFrameIn2050(){AssertJumpThenFramesAdvance(new DateTime(2049,12,31,0,0,0,DateTimeKind.Utc),"2050");}
        /// <summary>既定の倍率（24倍）・60fpsで、実時間3時間ぶん（雲の時間で3日ぶん）雲を見続ける。</summary>
        private static void AssertContinuousAtTheDefaultScale(DateTime startUtc,bool keepsOriginalValues){
            var clock=new SolarSystemClock(startUtc);var viewer=new Viewer();
            double origin=SolarTime.UtcToTtSeconds(new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc)),step=clock.Scale*Frame;
            Assert.That(step,Is.EqualTo(.4).Within(1e-9),"既定の倍率が24倍ではない");
            float previous=viewer.Draw(clock.TtSeconds-origin,step).WeatherSeconds;
            double worst=0;int worstFrame=-1,rebased=0,dropped=0,changed=0;
            for(int frame=1;frame<=3*3600*60;frame++){
                clock.Advance(Frame);
                double now=clock.TtSeconds-origin;float weather=viewer.Draw(now,step).WeatherSeconds;
                double error=Math.Abs((double)weather-previous-step);
                if(error>worst){worst=error;worstFrame=frame;}
                if(viewer.Rebased)rebased++;
                if(!viewer.HistoryUsable)dropped++;
                if(weather!=(float)now)changed++;
                previous=weather;
            }
            string at=startUtc.ToString("yyyy-MM-dd");
            Assert.That(worst,Is.LessThanOrEqualTo(.26),at+" frame "+worstFrame+": 渦と風の秒が隣のフレームから飛んだ");
            Assert.That(rebased,Is.EqualTo(0),at+": 雲を見ている途中で渦と風の基準を付け替えた");
            Assert.That(dropped,Is.EqualTo(0),at+": ふつうに進んだのに履歴を捨てた");
            if(keepsOriginalValues)Assert.That(changed,Is.EqualTo(0),at+": 固定の基準時刻の近くなのに、基準時刻からの秒と違う値を渡した");
        }
        [Test]public void StormClockStaysContinuousAtTheDefaultScale(){
            AssertContinuousAtTheDefaultScale(AcceptanceStart,true); // 受入の撮影で使う日付
            AssertContinuousAtTheDefaultScale(new DateTime(2026,11,15,12,0,0,DateTimeKind.Utc),true); // ふつうの起動（今のUTC）の例
        }
        [Test]public void StormClockStaysContinuousAtTheDefaultScaleFarFromTheBaseDate(){
            AssertContinuousAtTheDefaultScale(new DateTime(2027,6,1,0,0,0,DateTimeKind.Utc),false);
            AssertContinuousAtTheDefaultScale(new DateTime(2040,6,1,12,0,0,DateTimeKind.Utc),false);
        }
        [Test]public void StormClockNearTheBaseDateKeepsTheOriginalValues(){
            // 固定の基準時刻の近くでは、時刻を飛ばしても雲の外へ出ても、基準時刻からの秒をそのまま渡す。
            var viewer=new Viewer();
            foreach(double now in new[]{0,1.0/60,1,20.5,29.99,1000.25,4000,-30.5,-4000,SecondsFromBase(AcceptanceStart),SecondsFromBase(new DateTime(2026,11,15,12,0,0,DateTimeKind.Utc)),SolarGasGiantRenderer.FixedWeatherEpochRangeSeconds,-SolarGasGiantRenderer.FixedWeatherEpochRangeSeconds}){
                viewer.Leave();var clock=viewer.Draw(now,Frame);
                double cycle=Math.Floor(now/SolarGasGiantRenderer.LightningPeriodSeconds);
                Assert.That(viewer.Epoch,Is.EqualTo(0),"now="+now);Assert.That(clock.WeatherSeconds,Is.EqualTo((float)now),"now="+now);
                Assert.That(clock.LightningPhaseSeconds,Is.EqualTo(now-cycle*SolarGasGiantRenderer.LightningPeriodSeconds).Within(1e-3),"now="+now);
            }
            // 固定の幅の中で時刻を飛ばしたフレームは、基準はそのままでも履歴を捨てる。
            var jumper=new Viewer();jumper.Draw(SecondsFromBase(AcceptanceStart),Frame);jumper.Draw(SecondsFromBase(AcceptanceStart)+Frame,Frame);
            Assert.That(jumper.HistoryUsable,Is.True);
            jumper.Draw(SecondsFromBase(new DateTime(2026,11,15,12,0,0,DateTimeKind.Utc)),Frame);
            Assert.That(jumper.Rebased,Is.False);Assert.That(jumper.HistoryUsable,Is.False,"時刻を飛ばしたフレームで履歴を使った");
        }
        [Test]public void StormClockRebasesOnlyWhileTheCloudsAreNotDrawn(){
            // 2040年で、既定の倍率のまま30分見続ける。基準の格子（8192秒）を何度も越えるが、見ている間は付け替えない。
            var viewer=new Viewer();double now=SecondsFromBase(new DateTime(2040,6,1,12,0,0,DateTimeKind.Utc));const double step=24*Frame;
            viewer.Draw(now,step);double epoch=viewer.Epoch;
            Assert.That(epoch,Is.Not.EqualTo(0));Assert.That(epoch/SolarGasGiantRenderer.WeatherEpochGridSeconds,Is.EqualTo(Math.Round(epoch/SolarGasGiantRenderer.WeatherEpochGridSeconds)),"基準が格子の点ではない");
            for(int frame=0;frame<30*60*60;frame++){now+=step;viewer.Draw(now,step);Assert.That(viewer.Epoch,Is.EqualTo(epoch),"frame "+frame);}
            Assert.That(now-epoch,Is.GreaterThan(SolarGasGiantRenderer.WeatherEpochGridSeconds*4));
            // 雲の外へ出て戻ると、今に近い基準へ付け替え、そのフレームは履歴を使わない。
            viewer.Leave();now+=step;var back=viewer.Draw(now,step);
            Assert.That(viewer.Rebased,Is.True);Assert.That(viewer.HistoryUsable,Is.False);
            Assert.That(Math.Abs(back.WeatherSeconds),Is.LessThanOrEqualTo(SolarGasGiantRenderer.WeatherEpochGridSeconds*.5));
            // 続けて見れば、次のフレームからは履歴を使う。
            viewer.Draw(now+step,step);Assert.That(viewer.Rebased,Is.False);Assert.That(viewer.HistoryUsable,Is.True);
        }
        [Test]public void StormClockKeepsFrameStepsAfterFastForward(){
            // 雲の中で1年/秒を5秒ぶん速送りしてから、1秒/秒へ戻す。速送りの間は絵が続かないので基準を追わせ、戻した後は1/60秒ずつ進む。
            var viewer=new Viewer();double now=SecondsFromBase(new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc));const double fast=31557600*Frame;
            viewer.Draw(now,fast);
            for(int frame=0;frame<300;frame++){
                now+=fast;var clock=viewer.Draw(now,fast);
                Assert.That(Math.Abs(clock.WeatherSeconds),Is.LessThanOrEqualTo(SolarGasGiantRenderer.WeatherEpochGridSeconds*.5),"frame "+frame+": 速送りの間に渦と風の秒が大きくなった");
                if(viewer.Rebased)Assert.That(viewer.HistoryUsable,Is.False,"frame "+frame+": 基準を付け替えたフレームで履歴を使った");
            }
            AssertFramesAdvance(viewer,now+Frame,"after 1 year/s");
            // 1時間/秒（60fpsで1フレーム60秒）は渦が1周しないので、絵が続いているとみなして付け替えない。
            var slow=new Viewer();now=SecondsFromBase(new DateTime(2040,6,1,12,0,0,DateTimeKind.Utc));slow.Draw(now,60);
            for(int frame=0;frame<600;frame++){now+=60;slow.Draw(now,60);Assert.That(slow.Rebased,Is.False,"frame "+frame);Assert.That(slow.HistoryUsable,Is.True,"frame "+frame);}
        }
        private static void AssertDrawsWithinBudget(int width,int height,int expectedDivisor){
            // ノイズは生成資産の上限（16MiB未満。SaturnRingCandidateTests が確かめている）で見積もる。
            const long noise=16L*1024*1024;
            var plan=SolarGasGiantRenderer.PlanVolume(width,height,noise);
            string at=width+"x"+height;
            Assert.That(plan.Fits,Is.True,at+": 体積雲を描かない");
            Assert.That(noise+plan.Bytes,Is.LessThanOrEqualTo(SolarGasGiantRenderer.GpuBudgetBytes),at+": 上限を超える");
            Assert.That(plan.Divisor,Is.EqualTo(expectedDivisor),at+": 上限に収まる最も細かい段ではない");
            Assert.That(plan.Width,Is.EqualTo((width+plan.Divisor-1)/plan.Divisor),at);Assert.That(plan.Height,Is.EqualTo((height+plan.Divisor-1)/plan.Divisor),at);
            Assert.That(plan.Bytes,Is.EqualTo((long)plan.Width*plan.Height*8*6),at+": 履歴4枚と今のフレーム2枚の合計と合わない");
        }
        [Test]public void VolumePlanDrawsAt1920x1080(){AssertDrawsWithinBudget(1920,1080,2);}
        [Test]public void VolumePlanDrawsAt2560x1440(){AssertDrawsWithinBudget(2560,1440,2);}
        [Test]public void VolumePlanDrawsAt3840x2160(){AssertDrawsWithinBudget(3840,2160,3);}
        [Test]public void VolumePlanUsesTheBakedNoiseOfEveryGasGiant(){
            foreach(string body in new[]{"Saturn","Jupiter","Uranus","Neptune"}){
                var profile=Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/"+body+"GasCloud");
                Assert.That(profile,Is.Not.Null,body);
                foreach(var size in new[]{(1920,1080),(2560,1440),(3840,2160)}){
                    var plan=SolarGasGiantRenderer.PlanVolume(size.Item1,size.Item2,profile.NoiseBytes);
                    Assert.That(plan.Fits,Is.True,body+" "+size);
                    Assert.That(profile.NoiseBytes+plan.Bytes,Is.LessThanOrEqualTo(SolarGasGiantRenderer.GpuBudgetBytes),body+" "+size);
                }
            }
        }
        [Test]public void GasGiantVolumeShaderCompilesEveryPass(){
            // 積分・合成（ブレンド）・motion・履歴の4つのPassを、描画を待たずにコンパイルして確かめる。
            var shader=Resources.Load<Shader>("SolarSystem/GasGiantVolume");Assert.That(shader,Is.Not.Null);
            var material=new Material(shader);
            try{
                Assert.That(material.passCount,Is.EqualTo(4));
                for(int pass=0;pass<material.passCount;pass++)UnityEditor.ShaderUtil.CompilePass(material,pass,true);
                foreach(var message in UnityEditor.ShaderUtil.GetShaderMessages(shader))
                    Assert.That(message.severity,Is.Not.EqualTo(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),message.message+" "+message.file+":"+message.line);
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader),Is.False);
            }finally{UnityEngine.Object.DestroyImmediate(material);}
        }
        [Test]public void VolumePlanStopsWhenNoStageFits(){
            var plan=SolarGasGiantRenderer.PlanVolume(1920,1080,SolarGasGiantRenderer.GpuBudgetBytes);
            Assert.That(plan.Fits,Is.False);Assert.That(plan.Bytes,Is.EqualTo(0),"描かないのにメモリを数えている");
            // 8Kでも最も粗い段までで収まれば描く。
            var large=SolarGasGiantRenderer.PlanVolume(7680,4320,16L*1024*1024);
            Assert.That(large.Fits,Is.True);Assert.That(large.Divisor,Is.InRange(2,SolarGasGiantRenderer.MaxVolumeDivisor));
        }
    }
}
