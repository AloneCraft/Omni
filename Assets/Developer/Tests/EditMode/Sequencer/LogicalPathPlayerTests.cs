using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Sequencer.Path;
using L=Omni.Logical;

namespace Omni.Sequencer.Tests{
    /// <summary>経路の再生器: 許可秒数だけ進む、止まっていても先読みを差し出す、失敗で有限に終わる、要点の区切りと順序。</summary>
    public sealed class LogicalPathPlayerTests{
        /// <summary>高度 start から end まで対数で降りる、10秒の経路(錨は3番、向きは固定)。</summary>
        private sealed class Descent:ILogicalPath{
            private readonly double m_Start,m_End;
            public int Evaluations;
            public Descent(double start=1e6,double end=2,double duration=10){this.m_Start=start;this.m_End=end;this.Duration=duration;}
            public double Duration{get;}
            public bool TryEvaluate(double seconds,out LogicalPathIntent intent){
                this.Evaluations++;
                double t=Math.Clamp(seconds/this.Duration,0,1),altitude=Math.Exp(Math.Log(this.m_Start)*(1-t)+Math.Log(this.m_End)*t);
                intent=default;
                if(!L.Scalar.TryFromDouble(altitude,out var scalar))return false;
                intent=LogicalPathIntent.AtSurface(LogicalPathAnchorKind.AnchorFixed,3,new L.Vector3(L.Scalar.Zero,L.Scalar.One,L.Scalar.Zero),scalar,L.Quaternion.Identity,50);
                return true;
            }
        }
        private sealed class Gate:ILogicalPathGate{
            public double Fraction=1;public string Failure;public int Requests;
            public LogicalPathPermit Request(ILogicalPath path,double pathSeconds,double requestedSeconds){this.Requests++;return this.Failure!=null?LogicalPathPermit.Fail(this.Failure):LogicalPathPermit.Allow(requestedSeconds*this.Fraction);}
        }
        private sealed class Lookahead:ILogicalPathLookahead{
            public int Budget=int.MaxValue;
            public readonly List<List<LogicalPathKeypoint>> Offers=new List<List<LogicalPathKeypoint>>();
            public int Offer(IReadOnlyList<LogicalPathKeypoint> keypoints){this.Offers.Add(keypoints.ToList());return Math.Max(0,keypoints.Count-this.Budget);}
        }

        [Test]public void TheClockAdvancesOnlyByThePermittedSeconds(){
            var gate=new Gate{Fraction=.25};var player=new LogicalPathPlayer(new Descent(),gate);
            Assert.That(player.Advance(.4),Is.EqualTo(.1).Within(1e-12));
            Assert.That(player.Elapsed,Is.EqualTo(.1).Within(1e-12));
            gate.Fraction=0;
            Assert.That(player.Advance(.4),Is.Zero);
            Assert.That(player.Elapsed,Is.EqualTo(.1).Within(1e-12));
        }
        [Test]public void ThePathEndsExactlyAtItsDurationAndStopsRequesting(){
            var gate=new Gate();var player=new LogicalPathPlayer(new Descent(duration:1),gate);
            player.Advance(.7);player.Advance(.7);
            Assert.That(player.Elapsed,Is.EqualTo(1));Assert.That(player.Finished,Is.True);
            int requests=gate.Requests;Assert.That(player.Advance(1),Is.Zero);Assert.That(gate.Requests,Is.EqualTo(requests));
        }
        [Test]public void AGateFailureEndsThePathFinitely(){
            var gate=new Gate{Failure="surface data unavailable"};var player=new LogicalPathPlayer(new Descent(),gate);
            Assert.That(player.Advance(.1),Is.Zero);
            Assert.That(player.Finished,Is.True);Assert.That(player.Failure,Is.EqualTo("surface data unavailable"));
            Assert.That(player.Advance(.1),Is.Zero);
        }
        [Test]public void KeypointsSplitWhereTheAltitudeHalvesAndMarkTheArrival(){
            var points=LogicalPathKeypointPlanner.Plan(new Descent(1024,1));
            // 1024m→1m は10回半分になる。始点と到着を足して、区切りは十数点(時間の等分の512点ではない)。
            Assert.That(points.Count,Is.InRange(11,13));
            Assert.That(points[0].Seconds,Is.Zero);Assert.That(points[^1].Arrival,Is.True);Assert.That(points[^1].Seconds,Is.EqualTo(10));
            Assert.That(points.Count(p=>p.Arrival),Is.EqualTo(1));
            for(int i=1;i<points.Count;i++)Assert.That(points[i].Seconds,Is.GreaterThan(points[i-1].Seconds));
        }
        [Test]public void TheCursorOffersTheArrivalFirstThenTheNearestDeadlinesWithinTheHorizon(){
            var lookahead=new Lookahead();var player=new LogicalPathPlayer(new Descent(),new Gate{Fraction=0},lookahead){HorizonSeconds=2};
            player.Advance(.1);
            var offer=lookahead.Offers[0];
            Assert.That(offer[0].Arrival,Is.True);
            var rest=offer.Skip(1).ToList();
            Assert.That(rest.All(p=>p.Seconds<=2),Is.True);
            for(int i=1;i<rest.Count;i++)Assert.That(rest[i].Seconds,Is.GreaterThanOrEqualTo(rest[i-1].Seconds));
            Assert.That(offer.All(p=>Math.Abs(p.Slack-p.Seconds)<1e-12),Is.True);
        }
        [Test]public void UnprocessedKeypointsAreOfferedAgainWhileTheClockIsStopped(){
            var lookahead=new Lookahead{Budget=1};var player=new LogicalPathPlayer(new Descent(),new Gate{Fraction=0},lookahead){HorizonSeconds=10};
            player.Advance(.1);
            int first=lookahead.Offers[^1].Count;
            Assert.That(player.PendingKeypoints,Is.EqualTo(first-1));
            player.Advance(.1);
            // 時計は止まったままでも、残りを順に差し出し続ける。
            Assert.That(player.Elapsed,Is.Zero);
            Assert.That(lookahead.Offers[^1].Count,Is.LessThan(first));
            Assert.That(player.IsKeypointDone(player.Keypoints.Count-1),Is.True,"arrival is processed first");
        }
        [Test]public void PassedKeypointsAreNotOfferedAgain(){
            var lookahead=new Lookahead{Budget=0};var player=new LogicalPathPlayer(new Descent(),new Gate(),lookahead){HorizonSeconds=10};
            player.Advance(5);
            Assert.That(lookahead.Offers[^1].All(p=>p.Seconds>=5||p.Arrival),Is.True);
        }
        [Test]public void ThePathIsAPureFunctionOfTime(){
            var path=new Descent();
            Assert.That(path.TryEvaluate(3.25,out var a),Is.True);Assert.That(path.TryEvaluate(3.25,out var b),Is.True);
            Assert.That(a,Is.EqualTo(b));
        }
        [Test]public void InvalidInputsFailClosed(){
            Assert.Throws<ArgumentNullException>(()=>new LogicalPathPlayer(null,new Gate()));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LogicalPathPlayer(new Descent(),new Gate()).Advance(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(()=>LogicalPathPermit.Allow(-1));
            Assert.Throws<ArgumentException>(()=>LogicalPathIntent.AtSurface(LogicalPathAnchorKind.Absolute,0,L.Vector3.Zero,L.Scalar.Zero,L.Quaternion.Identity));
        }
    }
}
