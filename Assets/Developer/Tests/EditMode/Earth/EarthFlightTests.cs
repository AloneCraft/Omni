using System;
using NUnit.Framework;
using Omni.Earth.Demo;

namespace Omni.Earth.Tests{
    /// <summary>決まった飛行の道筋(EarthFlightPath)。</summary>
    public sealed class EarthFlightTests{
        [Test]
        public void PathPassesThroughEveryKey(){
            foreach(double[] key in EarthFlightPath.Keys){
                EarthFlightPath.Pose p=EarthFlightPath.Evaluate(key[0]);
                Assert.That(p.Latitude,Is.EqualTo(key[1]).Within(1e-9),"t="+key[0]);
                Assert.That(p.Longitude,Is.EqualTo(key[2]).Within(1e-9),"t="+key[0]);
                Assert.That(p.AltitudeMeters,Is.EqualTo(key[3]).Within(key[3]*1e-9),"t="+key[0]);
                Assert.That(p.Heading,Is.EqualTo(key[4]).Within(1e-9),"t="+key[0]);
                Assert.That(p.Pitch,Is.EqualTo(key[5]).Within(1e-9),"t="+key[0]);
            }
        }

        [Test]
        public void PathStartsInSpaceAndEndsAtEyeHeight(){
            Assert.That(EarthFlightPath.Evaluate(-5).AltitudeMeters,Is.GreaterThan(1e7));
            Assert.That(EarthFlightPath.Evaluate(EarthFlightPath.Duration+5).AltitudeMeters,Is.EqualTo(1.7).Within(1e-9));
        }

        [Test]
        public void PathIsContinuousAndNeverClimbs(){
            // 0.05 秒ごとに、姿勢が跳ばないこと(緯度経度 0.05 度、向きと俯角 3 度まで)と、高さが上がらないこと(降りるだけの道筋)
            EarthFlightPath.Pose previous=EarthFlightPath.Evaluate(0);
            for(double t=0.05;t<=EarthFlightPath.Duration;t+=0.05){
                EarthFlightPath.Pose p=EarthFlightPath.Evaluate(t);
                Assert.That(Math.Abs(p.Latitude-previous.Latitude),Is.LessThan(0.05),"t="+t);
                Assert.That(Math.Abs(p.Longitude-previous.Longitude),Is.LessThan(0.05),"t="+t);
                Assert.That(Math.Abs(p.Heading-previous.Heading),Is.LessThan(3),"t="+t);
                Assert.That(Math.Abs(p.Pitch-previous.Pitch),Is.LessThan(3),"t="+t);
                Assert.That(p.AltitudeMeters,Is.LessThanOrEqualTo(previous.AltitudeMeters*(1+1e-9)),"t="+t);
                Assert.That(p.AltitudeMeters,Is.GreaterThanOrEqualTo(EarthOrbitCamera.MinimumAltitudeMeters),"t="+t);
                previous=p;
            }
        }
    }
}
