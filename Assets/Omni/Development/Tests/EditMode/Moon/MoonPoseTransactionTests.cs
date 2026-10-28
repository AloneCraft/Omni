using NUnit.Framework;

namespace Omni.Moon.Tests{
    /// <summary>取得待ち・pause・loopで、公開される姿勢と高さが同じ要求に対応することを外部から検査する。</summary>
    public sealed class MoonPoseTransactionTests{
        private static readonly MoonWaypoint[] Route={new MoonWaypoint("a",0,0,0,10,0,0),new MoonWaypoint("b",10,10,0,1,0,0)};
        [Test]
        public void TheDestinationAndItsHeightCommitTogether(){
            var gate=new MoonPoseTransaction();MoonWaypoint requested=default;
            bool Query(MoonWaypoint p,out double h){requested=p;h=p.LatitudeDegrees*17;return true;}
            Assert.That(gate.TryAdvance(Route,2,1,false,null,Query,out MoonWaypoint pose,out double seconds,out double height),Is.True);
            Assert.That(seconds,Is.EqualTo(3));Assert.That(pose.LatitudeDegrees,Is.EqualTo(requested.LatitudeDegrees));
            Assert.That(height,Is.EqualTo(pose.LatitudeDegrees*17));
        }
        [Test]
        public void WaitingRetriesTheSameDestinationWithoutAccumulatingWallTime(){
            var gate=new MoonPoseTransaction();bool ready=false;double first=-1;
            bool Query(MoonWaypoint p,out double h){if(first<0){first=p.Seconds;}Assert.That(p.Seconds,Is.EqualTo(first));h=31;return ready;}
            Assert.That(gate.TryAdvance(Route,2,0.1,false,null,Query,out _,out double held,out _),Is.False);Assert.That(held,Is.EqualTo(2));
            ready=true;
            Assert.That(gate.TryAdvance(Route,2,8,false,null,Query,out MoonWaypoint pose,out double committed,out _),Is.True);
            Assert.That(committed,Is.EqualTo(2.1));Assert.That(pose.Seconds,Is.EqualTo(2.1));
        }
        [Test]
        public void NonFiniteHeightNeverCommits(){
            var gate=new MoonPoseTransaction();
            bool Query(MoonWaypoint p,out double h){h=double.NaN;return true;}
            Assert.That(gate.TryAdvance(Route,3,1,false,null,Query,out _,out double held,out _),Is.False);Assert.That(held,Is.EqualTo(3));
        }
        [Test]
        public void ResetDiscardsAWaitingPoseAndHonorsSeek(){
            var gate=new MoonPoseTransaction();bool Query(MoonWaypoint p,out double h){h=0;return false;}
            gate.TryAdvance(Route,2,1,false,null,Query,out _,out _,out _);gate.Reset();
            bool Ready(MoonWaypoint p,out double h){h=0;return true;}
            Assert.That(gate.TryAdvance(Route,7,0,false,null,Ready,out _,out double seconds,out _),Is.True);Assert.That(seconds,Is.EqualTo(7));
        }
        [Test]
        public void LoopAndManualPoseUseThePreparedDestination(){
            var gate=new MoonPoseTransaction();bool Query(MoonWaypoint p,out double h){h=p.AltitudeMeters;return true;}
            Assert.That(gate.TryAdvance(Route,9.9,0.2,true,null,Query,out _,out double seconds,out _),Is.True);Assert.That(seconds,Is.EqualTo(0.1).Within(1e-12));
            var manual=new MoonWaypoint("manual",0,80,90,0.01,20,30);
            Assert.That(gate.TryAdvance(Route,3,0,false,manual,Query,out MoonWaypoint result,out seconds,out double height),Is.True);
            Assert.That(result.LatitudeDegrees,Is.EqualTo(80));Assert.That(seconds,Is.EqualTo(3));Assert.That(height,Is.EqualTo(0.01));
        }
    }
}
