using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Sequencer.Path;
using UnityEngine;
using UnityEngine.Playables;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicHierarchy の自動再生の台本(時刻 → u・突入の τ)。クリップが隙間なく並ぶ、表と逆引きが往復する、
    /// 以前の毎フレームの積み上げ(Timeline へ移す前の Advance・AdvancePlunge)と同じ時刻でほぼ同じ値になる、Timeline を通しても同じになる。
    /// </summary>
    public sealed class CosmicHierarchyTimelineTests{
        [Test]public void ClipsCoverTheLapWithoutGaps(){
            var clips=CosmicHierarchyTimeline.Clips();
            Assert.That(clips.Count,Is.EqualTo(5));
            Assert.That(clips[0].Duration,Is.EqualTo(CosmicHierarchyDirector.OpeningHoldSeconds));
            Assert.That(clips[2].Duration,Is.EqualTo(CosmicHierarchyDirector.EndingHoldSeconds));
            Assert.That(clips[4].Duration,Is.EqualTo(CosmicHierarchyDirector.PlungeBlackSeconds));
            for(int i=1;i<clips.Count;i++)Assert.That(clips[i].Start,Is.EqualTo(clips[i-1].Start+clips[i-1].Duration).Within(1e-9));
            Assert.That(clips[^1].Start+clips[^1].Duration,Is.EqualTo(CosmicHierarchyTimeline.Duration).Within(1e-9));
            Assert.That(CosmicHierarchyTimeline.TravelSeconds,Is.GreaterThan(CosmicHierarchyShot.MaxU*10),"about 14 s per scene");
        }

        [Test]public void UAndTauRoundTrip(){
            for(double u=0.01;u<CosmicHierarchyShot.MaxU;u+=0.173){
                double t=CosmicHierarchyTimeline.SecondsAtU(u);
                Assert.That(CosmicHierarchyTimeline.TravelU(t-CosmicHierarchyTimeline.TravelStart),Is.EqualTo(u).Within(1e-9),"u="+u);
            }
            double duration=CosmicPlungeTrajectory.Default.Duration;
            for(double tau=duration*0.01;tau<duration;tau+=duration*0.047){
                double t=CosmicHierarchyTimeline.SecondsAtTau(tau);
                Assert.That(CosmicHierarchyTimeline.PlungeTau(t-CosmicHierarchyTimeline.PlungeStart),Is.EqualTo(tau).Within(duration*1e-9),"tau="+tau);
            }
            Assert.That(CosmicHierarchyTimeline.SecondsAtU(0),Is.EqualTo(CosmicHierarchyTimeline.TravelStart),"a seek to u = 0 plays at once");
            Assert.That(CosmicHierarchyTimeline.SecondsAtU(CosmicHierarchyShot.MaxU),Is.EqualTo(CosmicHierarchyTimeline.HoldStart),"the last scene waits before the plunge");
        }

        /// <summary>Timeline へ移す前の Advance(自動再生)と AdvancePlunge。比較の基準として写す。</summary>
        private static void Legacy(double dt,List<double> times,List<double> us,List<double> taus){
            double u=0,hold=CosmicHierarchyDirector.OpeningHoldSeconds,pace=0,tau=0,black=0,t=0;bool plunging=false;
            var trajectory=CosmicPlungeTrajectory.Default;
            while(true){
                t+=dt;
                if(!plunging){
                    double blend=1-Math.Exp(-dt/CosmicHierarchyDirector.PaceSmoothingSeconds);
                    if(hold>0){hold-=dt;pace=0;if(hold<=0&&u>=CosmicHierarchyShot.MaxU){plunging=true;tau=0;}}
                    else{
                        double target=1/CosmicHierarchyShot.SegmentSeconds((int)Math.Floor(u),CosmicHierarchyDirector.SegmentSeconds);
                        pace+=(target-pace)*blend;u=Math.Min(CosmicHierarchyShot.MaxU,u+pace*dt);
                        if(u>=CosmicHierarchyShot.MaxU)hold=4;
                    }
                }else{
                    if(tau>=trajectory.Duration){black+=dt;if(black>=CosmicHierarchyDirector.PlungeBlackSeconds)return;}
                    else tau=Math.Min(trajectory.Duration,tau+dt/CosmicHierarchyDirector.RsOverC*CosmicPlungeTrajectory.PlaybackRate(trajectory.At(tau).Radius));
                }
                times.Add(t);us.Add(u);taus.Add(plunging?tau:0);
            }
        }

        [TestCase(1.0/60)]
        [TestCase(1.0/30)]
        public void AutoplayMatchesTheFrameIntegratedPlaybackItReplaces(double dt){
            var times=new List<double>();var us=new List<double>();var taus=new List<double>();
            Legacy(dt,times,us,taus);
            // 1周の長さ: 以前は静止の終わりと暗転の終わりで余った dt を捨てていたので、数フレーム長い。
            Assert.That(times[^1],Is.EqualTo(CosmicHierarchyTimeline.Duration).Within(6*dt));
            // 以前の方式は静止の終わりで余った dt を捨て(1フレーム遅れ)、速さを1フレームごとに更新していた。
            // 時刻を数フレームずらせば一致する程度の差であることを、u の差を「そのときの速さ×数フレーム」で抑えて確かめる。
            double worst=0;int worstFrame=-1;
            for(int i=0;i<times.Count;i++){
                CosmicHierarchyTimeline.Evaluate(times[i],out double u,out double tau,out _);
                if(taus[i]>0)continue;
                double rate=1/CosmicHierarchyDirector.SegmentSeconds*1.4;
                double difference=Math.Abs(u-us[i])/(rate*dt);
                if(difference>worst){worst=difference;worstFrame=i;}
            }
            Assert.That(worst,Is.LessThanOrEqualTo(4),"frames of travel at frame "+worstFrame);
            // 突入の τ は、突入の始まりからの経過時間で比べる(始まりの時刻の差を除く)。
            int start=taus.FindIndex(x=>x>0);
            double legacyStart=times[start]-dt;double worstTau=0;
            for(int i=start;i<times.Count;i++){
                if(taus[i]>=CosmicPlungeTrajectory.Default.Duration)break;
                double tau=CosmicHierarchyTimeline.PlungeTau(times[i]-legacyStart);
                worstTau=Math.Max(worstTau,Math.Abs(tau-taus[i])/CosmicPlungeTrajectory.Default.Duration);
            }
            Assert.That(worstTau,Is.LessThan(0.02),"relative plunge proper time");
        }

        private sealed class Sink:ILogicalTimelineSink{
            public LogicalTimelineSample Last;public int Count;
            public void Present(in LogicalTimelineSample sample){this.Last=sample;this.Count++;}
            public void PresentNone(double sequenceSeconds){}
        }

        [Test]public void TheTimelineGivesTheSamePhaseUAndTauAsTheScript(){
            var owner=new GameObject("CosmicHierarchyTimelineTests"){hideFlags=HideFlags.HideAndDontSave};
            UnityEngine.Timeline.TimelineAsset asset=null;
            try{
                var director=owner.AddComponent<PlayableDirector>();var sink=new Sink();
                var driver=LogicalTimelineDriver.Create(director,sink,CosmicHierarchyTimeline.Clips(),"CosmicHierarchy test");
                asset=director.playableAsset as UnityEngine.Timeline.TimelineAsset;
                var rng=new System.Random(5);
                for(int i=0;i<300;i++){
                    double t=rng.NextDouble()*CosmicHierarchyTimeline.Duration;
                    sink.Count=0;driver.Evaluate(t);
                    Assert.That(sink.Count,Is.EqualTo(1),"t="+t);
                    Assert.That(CosmicHierarchyTimeline.TryPhase(sink.Last.ClipId,out var phase),Is.True,sink.Last.ClipId);
                    var expected=CosmicHierarchyTimeline.Evaluate(t,out double u,out double tau,out _);
                    Assert.That(phase,Is.EqualTo(expected),"t="+t);
                    if(phase==CosmicHierarchyTimeline.Phase.Travel)Assert.That(CosmicHierarchyTimeline.TravelU(sink.Last.ClipSeconds),Is.EqualTo(u).Within(1e-9));
                    if(phase==CosmicHierarchyTimeline.Phase.Plunge)Assert.That(CosmicHierarchyTimeline.PlungeTau(sink.Last.ClipSeconds),Is.EqualTo(tau).Within(1e-9));
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(owner);
                if(asset!=null){foreach(var track in asset.GetOutputTracks()){foreach(var clip in track.GetClips())UnityEngine.Object.DestroyImmediate(clip.asset);UnityEngine.Object.DestroyImmediate(track);}UnityEngine.Object.DestroyImmediate(asset);}
            }
        }
    }
}
