using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Sequencer.Path;
using UnityEngine;
using UnityEngine.Playables;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicScale の自動再生の台本(時刻 → u)。クリップが隙間なく並ぶ、u と時刻が往復する、
    /// 以前の毎フレームの積み上げ(Timeline へ移す前の Advance)と同じ時刻でほぼ同じ u になる、Timeline を通しても同じ u になる。
    /// </summary>
    public sealed class CosmicScaleTimelineTests{
        [Test]public void ClipsCoverTheLoopWithoutGaps(){
            var clips=CosmicScaleTimeline.Clips();
            Assert.That(clips[0].ClipId,Is.EqualTo(CosmicScaleTimeline.OpeningId));Assert.That(clips[0].Duration,Is.EqualTo(CosmicScaleDirector.OpeningHoldSeconds));
            Assert.That(clips[^1].ClipId,Is.EqualTo(CosmicScaleTimeline.EndingId));Assert.That(clips[^1].Duration,Is.EqualTo(CosmicScaleDirector.EndingHoldSeconds));
            Assert.That(clips.Count,Is.EqualTo(CosmicScaleTimeline.SegmentCount+2));
            for(int i=1;i<clips.Count;i++)Assert.That(clips[i].Start,Is.EqualTo(clips[i-1].Start+clips[i-1].Duration).Within(1e-9));
            Assert.That(clips[^1].Start+clips[^1].Duration,Is.EqualTo(CosmicScaleTimeline.Duration).Within(1e-9));
            // 月の段だけ長い(着地を落ち着いて見せる)。
            int soccer=CosmicMoonApproach.SoccerIndex;
            Assert.That(CosmicScaleTimeline.SegmentDuration(soccer),Is.EqualTo(CosmicMoonApproach.SegmentSeconds));
        }

        [Test]public void UAndSecondsRoundTrip(){
            for(double u=0;u<=CosmicShot.MaxU;u+=0.037){
                double back=CosmicScaleTimeline.UAtSeconds(CosmicScaleTimeline.SecondsAt(u));
                Assert.That(back,Is.EqualTo(u).Within(1e-9),"u="+u);
            }
            Assert.That(CosmicScaleTimeline.UAtSeconds(0),Is.Zero,"the opening hold shows the first stage");
            Assert.That(CosmicScaleTimeline.SecondsAt(0),Is.EqualTo(CosmicScaleTimeline.PlaybackStart),"a seek to u = 0 plays at once");
            Assert.That(CosmicScaleTimeline.SecondsAt(CosmicShot.MaxU),Is.EqualTo(CosmicScaleTimeline.EndingStart));
            Assert.That(CosmicScaleTimeline.UAtSeconds(CosmicScaleTimeline.Duration-1e-6),Is.EqualTo(CosmicShot.MaxU),"the ending hold shows the last stage");
        }

        /// <summary>Timeline へ移す前の CosmicScaleDirector.Advance の自動再生(地形待ち・入力を除く)。比較の基準として写す。</summary>
        private static List<double> LegacyAutoplay(double dt,double seconds){
            var result=new List<double>();double u=0,hold=CosmicScaleDirector.OpeningHoldSeconds;
            for(double t=0;t<seconds;t+=dt){
                if(hold>0){hold-=dt;if(hold<=0&&u>=CosmicShot.MaxU){u=0;hold=CosmicScaleDirector.OpeningHoldSeconds;}}
                else{u=Math.Min(CosmicShot.MaxU,u+dt/CosmicMoonApproach.SegmentSecondsAt(u));if(u>=CosmicShot.MaxU)hold=CosmicScaleDirector.EndingHoldSeconds;}
                result.Add(u);
            }
            return result;
        }

        [TestCase(1.0/60)]
        [TestCase(1.0/30)]
        public void AutoplayMatchesTheFrameIntegratedPlaybackItReplaces(double dt){
            var legacy=LegacyAutoplay(dt,CosmicScaleTimeline.Duration*.999);
            var clock=new LogicalTimelineClock(CosmicScaleTimeline.Duration,LogicalTimelineWrap.Loop);
            double worst=0;int worstFrame=-1;
            for(int i=0;i<legacy.Count;i++){
                clock.Advance(dt);
                double difference=Math.Abs(CosmicScaleTimeline.UAtSeconds(clock.Seconds)-legacy[i]);
                if(difference>worst){worst=difference;worstFrame=i;}
            }
            // 以前の方式は、始めの静止の終わりで余った dt を捨て(1フレーム)、月の段へ入る・出るフレームで前の段の秒数を使っていた(各1フレーム弱)。
            // そのため以前の再生は新しい台本より約3フレーム遅れる(1/60秒で実測 3.09 フレーム)。差は4フレーム分の u に収まる。
            double tolerance=4*dt/CosmicScaleDirector.SegmentSeconds;
            Assert.That(worst,Is.LessThanOrEqualTo(tolerance),"frame "+worstFrame);
        }

        private sealed class Sink:ILogicalTimelineSink{
            public LogicalTimelineSample Last;public int Count;
            public void Present(in LogicalTimelineSample sample){this.Last=sample;this.Count++;}
            public void PresentNone(double sequenceSeconds){}
        }

        [Test]public void TheTimelineGivesTheSameUAsTheScript(){
            var owner=new GameObject("CosmicScaleTimelineTests"){hideFlags=HideFlags.HideAndDontSave};
            UnityEngine.Timeline.TimelineAsset asset=null;
            try{
                var director=owner.AddComponent<PlayableDirector>();var sink=new Sink();
                var driver=LogicalTimelineDriver.Create(director,sink,CosmicScaleTimeline.Clips(),"CosmicScale test");
                asset=director.playableAsset as UnityEngine.Timeline.TimelineAsset;
                Assert.That(driver.Duration,Is.EqualTo(CosmicScaleTimeline.Duration).Within(1e-6));
                var rng=new System.Random(7);
                for(int i=0;i<200;i++){
                    double t=rng.NextDouble()*CosmicScaleTimeline.Duration;
                    sink.Count=0;driver.Evaluate(t);
                    Assert.That(sink.Count,Is.EqualTo(1),"t="+t);
                    Assert.That(CosmicScaleTimeline.TryU(in sink.Last,out double u),Is.True,sink.Last.ClipId);
                    Assert.That(u,Is.EqualTo(CosmicScaleTimeline.UAtSeconds(t)).Within(1e-9),"t="+t);
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(owner);
                if(asset!=null){foreach(var track in asset.GetOutputTracks()){foreach(var clip in track.GetClips())UnityEngine.Object.DestroyImmediate(clip.asset);UnityEngine.Object.DestroyImmediate(track);}UnityEngine.Object.DestroyImmediate(asset);}
            }
        }

        [Test]public void UnknownClipsAreRejected(){
            Assert.That(CosmicScaleTimeline.TryU(new LogicalTimelineSample("other",0,0,1,1),out _),Is.False);
            Assert.That(CosmicScaleTimeline.TryU(new LogicalTimelineSample(null,0,0,1,1),out _),Is.False);
        }
    }
}
