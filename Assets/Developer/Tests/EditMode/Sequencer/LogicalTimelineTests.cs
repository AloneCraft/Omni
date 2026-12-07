using System;
using NUnit.Framework;
using Omni.Sequencer.Path;
using UnityEngine;
using UnityEngine.Playables;

namespace Omni.Sequencer.Tests{
    /// <summary>再生位置の時計: 実時間×速さで進む、止める、終わりで止まる・戻る、ゲートの許可と失敗、Seek。</summary>
    public sealed class LogicalTimelineClockTests{
        private sealed class Gate:ILogicalPathGate{
            public double Fraction=1;public string Failure;public double LastPathSeconds=double.NaN;
            public LogicalPathPermit Request(ILogicalPath path,double pathSeconds,double requestedSeconds){
                this.LastPathSeconds=pathSeconds;
                return this.Failure!=null?LogicalPathPermit.Fail(this.Failure):LogicalPathPermit.Allow(requestedSeconds*this.Fraction);
            }
        }

        [Test]public void TheClockAdvancesByRealTimeTimesSpeed(){
            var clock=new LogicalTimelineClock(10){Speed=2};
            Assert.That(clock.Advance(.25),Is.EqualTo(.5));
            Assert.That(clock.Seconds,Is.EqualTo(.5));
        }
        [Test]public void APausedClockDoesNotMove(){
            var clock=new LogicalTimelineClock(10){Playing=false};
            Assert.That(clock.Advance(1),Is.Zero);Assert.That(clock.Seconds,Is.Zero);
        }
        [Test]public void AHoldingClockStopsExactlyAtTheEnd(){
            var clock=new LogicalTimelineClock(1);
            Assert.That(clock.Advance(.7),Is.EqualTo(.7).Within(1e-15));
            Assert.That(clock.Advance(.7),Is.EqualTo(.3).Within(1e-15));
            Assert.That(clock.Seconds,Is.EqualTo(1));Assert.That(clock.Finished,Is.True);
            Assert.That(clock.Advance(1),Is.Zero);
        }
        [Test]public void ALoopingClockWrapsAndCountsLoops(){
            var clock=new LogicalTimelineClock(1,LogicalTimelineWrap.Loop);
            clock.Advance(2.25);
            Assert.That(clock.Seconds,Is.EqualTo(.25).Within(1e-12));Assert.That(clock.Loops,Is.EqualTo(2));Assert.That(clock.Finished,Is.False);
        }
        [Test]public void TheGateLimitsTheStepAndSeesTheCurrentPosition(){
            var gate=new Gate{Fraction=.5};var clock=new LogicalTimelineClock(10);
            clock.Seek(3);
            Assert.That(clock.Advance(1,gate),Is.EqualTo(.5));
            Assert.That(gate.LastPathSeconds,Is.EqualTo(3));Assert.That(clock.Seconds,Is.EqualTo(3.5));
            gate.Fraction=0;
            Assert.That(clock.Advance(1,gate),Is.Zero);Assert.That(clock.Seconds,Is.EqualTo(3.5));
        }
        [Test]public void AGateFailureStopsTheClockFinitely(){
            var clock=new LogicalTimelineClock(10);
            Assert.That(clock.Advance(1,new Gate{Failure="no surface"}),Is.Zero);
            Assert.That(clock.Failure,Is.EqualTo("no surface"));
            Assert.That(clock.Advance(1),Is.Zero,"a failed clock does not resume without a new clock");
            clock.Abort("later");Assert.That(clock.Failure,Is.EqualTo("no surface"),"the first reason is kept");
        }
        [Test]public void SeekClampsOrWrapsByTheWrapMode(){
            var hold=new LogicalTimelineClock(4);
            hold.Seek(9);Assert.That(hold.Seconds,Is.EqualTo(4));hold.Seek(-1);Assert.That(hold.Seconds,Is.Zero);
            var loop=new LogicalTimelineClock(4,LogicalTimelineWrap.Loop);
            loop.Seek(9);Assert.That(loop.Seconds,Is.EqualTo(1));loop.Seek(-1);Assert.That(loop.Seconds,Is.EqualTo(3));
        }
        [Test]public void InvalidInputsFailClosed(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LogicalTimelineClock(0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LogicalTimelineClock(double.PositiveInfinity));
            var clock=new LogicalTimelineClock(1);
            Assert.Throws<ArgumentOutOfRangeException>(()=>clock.Advance(-1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>clock.Advance(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(()=>clock.Speed=-1);
            Assert.Throws<ArgumentOutOfRangeException>(()=>clock.Seek(double.NaN));
        }
    }

    /// <summary>
    /// Timeline の殻: 実行時に組んだ Timeline を手動更新で評価すると、有効なクリップの識別子と時刻が受け手へ届く。
    /// 書き込み先を直接書かず、評価は前の時刻に依存しない(通しで着いても Seek で飛んでも同じ)。
    /// </summary>
    public sealed class LogicalTimelineTrackTests{
        /// <summary>ミキサーから受け取った時刻を記録するだけの受け手。MonoBehaviour ではないので中継で結ばれる。</summary>
        private sealed class Sink:ILogicalTimelineSink{
            public readonly System.Collections.Generic.List<LogicalTimelineSample> Samples=new System.Collections.Generic.List<LogicalTimelineSample>();
            public readonly System.Collections.Generic.List<double> None=new System.Collections.Generic.List<double>();
            public void Present(in LogicalTimelineSample sample){this.Samples.Add(sample);}
            public void PresentNone(double sequenceSeconds){this.None.Add(sequenceSeconds);}
            public void Clear(){this.Samples.Clear();this.None.Clear();}
        }
        private GameObject m_Owner;private Sink m_Sink;private PlayableDirector m_Director;

        [SetUp]public void SetUp(){
            this.m_Owner=new GameObject("LogicalTimelineTrackTests"){hideFlags=HideFlags.HideAndDontSave};
            this.m_Director=this.m_Owner.AddComponent<PlayableDirector>();
            this.m_Sink=new Sink();
        }
        [TearDown]public void TearDown(){
            var asset=this.m_Director!=null?this.m_Director.playableAsset:null;
            if(this.m_Owner!=null)UnityEngine.Object.DestroyImmediate(this.m_Owner);
            if(asset is UnityEngine.Timeline.TimelineAsset timeline){
                foreach(var track in timeline.GetOutputTracks())foreach(var clip in track.GetClips())if(clip.asset!=null)UnityEngine.Object.DestroyImmediate(clip.asset);
                foreach(var track in timeline.GetOutputTracks())UnityEngine.Object.DestroyImmediate(track);
                UnityEngine.Object.DestroyImmediate(timeline);
            }
        }
        private LogicalTimelineDriver Build(params LogicalTimelineClipSpec[] clips)=>LogicalTimelineDriver.Create(this.m_Director,this.m_Sink,clips);
        private LogicalTimelineSample At(LogicalTimelineDriver driver,double seconds){
            this.m_Sink.Clear();driver.Evaluate(seconds);
            Assert.That(this.m_Sink.Samples.Count,Is.EqualTo(1),"one active clip per evaluation at "+seconds);
            return this.m_Sink.Samples[0];
        }

        [Test]public void TheActiveClipAndItsLocalTimeReachTheSink(){
            var driver=this.Build(new LogicalTimelineClipSpec("a",0,2),new LogicalTimelineClipSpec("b",2,3));
            Assert.That(driver.Duration,Is.EqualTo(5).Within(1e-9));
            Assert.That(this.m_Director.timeUpdateMode,Is.EqualTo(DirectorUpdateMode.Manual),"the clock, not Timeline, advances time");
            var a=this.At(driver,1);
            Assert.That(a.ClipId,Is.EqualTo("a"));Assert.That(a.ClipSeconds,Is.EqualTo(1).Within(1e-9));Assert.That(a.SequenceSeconds,Is.EqualTo(1).Within(1e-9));Assert.That(a.ClipDuration,Is.EqualTo(2).Within(1e-9));
            var b=this.At(driver,3.5);
            Assert.That(b.ClipId,Is.EqualTo("b"));Assert.That(b.ClipSeconds,Is.EqualTo(1.5).Within(1e-9));Assert.That(b.SequenceSeconds,Is.EqualTo(3.5).Within(1e-9));
        }
        [Test]public void TheEndAndOutOfRangeTimesEvaluateTheBoundaryClips(){
            var driver=this.Build(new LogicalTimelineClipSpec("a",0,2),new LogicalTimelineClipSpec("b",2,3));
            var end=this.At(driver,5);
            Assert.That(end.ClipId,Is.EqualTo("b"),"the end of a holding clock shows the last clip");Assert.That(end.ClipSeconds,Is.EqualTo(3).Within(1e-6));
            Assert.That(this.At(driver,99).ClipId,Is.EqualTo("b"));
            var start=this.At(driver,-1);Assert.That(start.ClipId,Is.EqualTo("a"));Assert.That(start.ClipSeconds,Is.Zero);
        }
        [Test]public void AGapBetweenClipsPresentsNone(){
            var driver=this.Build(new LogicalTimelineClipSpec("a",0,1),new LogicalTimelineClipSpec("b",2,1));
            this.m_Sink.Clear();driver.Evaluate(1.5);
            Assert.That(this.m_Sink.Samples,Is.Empty);Assert.That(this.m_Sink.None.Count,Is.EqualTo(1));
        }
        [Test]public void EvaluationDoesNotDependOnThePreviousTime(){
            var driver=this.Build(new LogicalTimelineClipSpec("a",0,2),new LogicalTimelineClipSpec("b",2,3));
            var direct=this.At(driver,4);
            // 通しで進めて着いた場合と、逆向き・飛び飛びに評価した後で同じ時刻へ戻った場合を比べる。
            var clock=new LogicalTimelineClock(driver.Duration);
            foreach(double dt in new[]{.016,.5,.033,1.2,.9,.1,.4,.8})clock.Advance(dt);
            clock.Seek(4);
            this.At(driver,4.9);this.At(driver,.2);
            var replayed=this.At(driver,clock.Seconds);
            Assert.That(replayed.ClipId,Is.EqualTo(direct.ClipId));
            Assert.That(replayed.ClipSeconds,Is.EqualTo(direct.ClipSeconds));Assert.That(replayed.SequenceSeconds,Is.EqualTo(direct.SequenceSeconds));
        }
        [Test]public void TheTrackDoesNotMoveTheBoundObject(){
            var driver=this.Build(new LogicalTimelineClipSpec("a",0,2));
            this.m_Owner.transform.position=new Vector3(1,2,3);
            driver.Evaluate(1);
            Assert.That(this.m_Owner.transform.position,Is.EqualTo(new Vector3(1,2,3)),"writers stay with each demo");
        }
        [Test]public void InvalidSetupsFailClosed(){
            Assert.Throws<ArgumentException>(()=>this.Build());
            Assert.Throws<ArgumentException>(()=>new LogicalTimelineClipSpec("",0,1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LogicalTimelineClipSpec("a",-1,1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LogicalTimelineClipSpec("a",0,0));
            Assert.Throws<ArgumentNullException>(()=>LogicalTimelineDriver.Create(this.m_Director,(ILogicalTimelineSink)null,new[]{new LogicalTimelineClipSpec("a",0,1)}));
            Assert.Throws<ArgumentNullException>(()=>LogicalTimelineDriver.Create(this.m_Director,(MonoBehaviour)null,new[]{new LogicalTimelineClipSpec("a",0,1)}));
            Assert.Throws<ArgumentNullException>(()=>new LogicalTimelineDriver(null));
        }
    }
}
