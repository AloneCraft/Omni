using System;
using NUnit.Framework;

namespace Omni.Moon.Tests{
    /// <summary>
    /// 周回の経路が経由点で止まらないこと(カメラが滑らかに動く)。経由点ごとに smoothstep をかけると、すべての経由点で速度が 0 になり、
    /// 止まっては動き出していた(経由点での見かけの動きが、前後 2〜5 秒の 2〜10%)。
    /// </summary>
    public sealed class MoonRouteSmoothnessTests{
        // 保存した Timeline のアセットのキーから作る経路(再生と同じ正本)。型の初期化で読まない(読めなかったときに全テストが型の初期化の失敗になる)。
        private static MoonWaypoint[] Route=>MoonTourAssetRoute.Route;

        // チャンネルの値(経度・向きは短い回りで連続させた差を足す)。
        private static double Value(MoonWaypoint point,int channel){
            switch(channel){
                case 0:return point.LatitudeDegrees;
                case 1:return point.LongitudeDegrees;
                case 2:return Math.Log(point.AltitudeMeters);
                case 3:return point.HeadingDegrees;
                default:return point.PitchDegrees;
            }
        }

        private static double Delta(MoonWaypoint a,MoonWaypoint b,int channel){
            if(channel==1){return MoonTourMath.ShortestDelta(a.LongitudeDegrees,b.LongitudeDegrees);}
            if(channel==3){return MoonTourMath.ShortestDelta(a.HeadingDegrees,b.HeadingDegrees);}
            return Value(b,channel)-Value(a,channel);
        }

        private static readonly string[] ChannelNames={"latitude","longitude","log altitude","heading","pitch"};

        [Test]
        public void TheSpeedAtAWaypointIsNotBelowTheSlowerNeighboringSegmentWhenThePathKeepsItsDirection(){
            const double epsilon=1e-3;
            int checkedCount=0;
            for(int k=1;k<Route.Length-1;k++){
                for(int channel=0;channel<5;channel++){
                    double previous=Delta(Route[k-1],Route[k],channel)/(Route[k].Seconds-Route[k-1].Seconds);
                    double next=Delta(Route[k],Route[k+1],channel)/(Route[k+1].Seconds-Route[k].Seconds);
                    if(previous*next<=0){continue;}   // 向きが変わる所(最低点など)は、止まってよい
                    MoonWaypoint before=MoonTourMath.Evaluate(Route,Route[k].Seconds-epsilon,out _),after=MoonTourMath.Evaluate(Route,Route[k].Seconds+epsilon,out _);
                    double speed=Math.Abs(Delta(before,after,channel)/(2*epsilon));
                    double slower=Math.Min(Math.Abs(previous),Math.Abs(next));
                    Assert.That(speed,Is.GreaterThanOrEqualTo(0.8*slower),Route[k].Name+" "+ChannelNames[channel]+": 経由点で止まらない(隣の区間の平均の速さ "+slower.ToString("0.####")+")");
                    checkedCount++;
                }
            }
            Assert.That(checkedCount,Is.GreaterThan(20),"検査した組の数");
        }

        [Test]
        public void TheVelocityIsContinuousAtEveryWaypoint(){
            const double epsilon=1e-3;
            for(int k=1;k<Route.Length-1;k++){
                for(int channel=0;channel<5;channel++){
                    MoonWaypoint a=MoonTourMath.Evaluate(Route,Route[k].Seconds-2*epsilon,out _),b=MoonTourMath.Evaluate(Route,Route[k].Seconds-epsilon,out _);
                    MoonWaypoint c=MoonTourMath.Evaluate(Route,Route[k].Seconds+epsilon,out _),d=MoonTourMath.Evaluate(Route,Route[k].Seconds+2*epsilon,out _);
                    double left=Delta(a,b,channel)/epsilon,right=Delta(c,d,channel)/epsilon;
                    // 速度の跳びは、前後の区間の平均の速さに対する比で見る(向きが変わる所では、速度そのものが 0 に近く、加速度の分だけ左右の差が出る)。
                    double previous=Math.Abs(Delta(Route[k-1],Route[k],channel)/(Route[k].Seconds-Route[k-1].Seconds));
                    double next=Math.Abs(Delta(Route[k],Route[k+1],channel)/(Route[k+1].Seconds-Route[k].Seconds));
                    double scale=Math.Max(1e-6,Math.Max(previous,next));
                    Assert.That(Math.Abs(left-right),Is.LessThanOrEqualTo(0.02*scale+1e-6),Route[k].Name+" "+ChannelNames[channel]+": 経由点の前後で速度が跳ばない");
                }
            }
        }

        [Test]
        public void TheInterpolationNeverOvershootsTheWaypointsOfASegment(){
            for(int k=0;k<Route.Length-1;k++){
                for(int channel=0;channel<5;channel++){
                    double low=Math.Min(0,Delta(Route[k],Route[k+1],channel)),high=Math.Max(0,Delta(Route[k],Route[k+1],channel));
                    for(int step=0;step<=200;step++){
                        double seconds=Route[k].Seconds+(Route[k+1].Seconds-Route[k].Seconds)*step/200.0;
                        MoonWaypoint at=MoonTourMath.Evaluate(Route,seconds,out _);
                        double offset=Delta(Route[k],at,channel);
                        double tolerance=1e-9*Math.Max(1,Math.Abs(high-low));
                        Assert.That(offset,Is.InRange(low-tolerance,high+tolerance),Route[k].Name+" → "+Route[k+1].Name+" "+ChannelNames[channel]+" at "+seconds.ToString("0.00"));
                    }
                }
            }
        }

        [Test]
        public void TheEyeHeightStaysAtOneCentimeterWhileCrawling(){
            int crawl=Array.FindIndex(Route,p=>p.Name=="Crawl"),look=Array.FindIndex(Route,p=>p.Name=="Crawl look");
            Assert.That(crawl,Is.GreaterThan(0));Assert.That(look,Is.EqualTo(crawl+1));
            for(double seconds=Route[crawl].Seconds;seconds<=Route[look].Seconds;seconds+=0.25){
                Assert.That(MoonTourMath.Evaluate(Route,seconds,out _).AltitudeMeters,Is.EqualTo(0.01).Within(1e-9),"at "+seconds);
            }
        }
    }
}
