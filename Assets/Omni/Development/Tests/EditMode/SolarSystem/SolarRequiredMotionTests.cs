using System;
using NUnit.Framework;

namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystemの必須区間時計。遠い先読みの不足と今回の移動許可を分離する。</summary>
    public sealed class SolarRequiredMotionTests{
        [Test]public void ATourPreparationFailureHasJapaneseAndEnglishMessages(){
            Assert.That(SolarSystemStrings.English("tour.failed"),Does.Contain("tour stopped"));
            Assert.That(SolarSystemStrings.Japanese("tour.failed"),Does.Contain("ツアーを停止"));
        }
        [Test]public void TheEightPlanetRouteHasA117SecondNominalDuration(){
            double duration=8*(SolarSystemDirector.ExplorationTransitSeconds+SolarSystemDirector.ExplorationDescentSeconds+SolarSystemDirector.ExplorationObservationSeconds)+7*SolarSystemDirector.ExplorationDepartureSeconds;
            Assert.That(duration,Is.EqualTo(117));
        }
        [Test]public void AReadyImmediateIntervalRunsAtFullSpeed(){
            var clock=new SolarMotionProgress();
            Assert.That(clock.AdvanceRequired(.1,.1),Is.EqualTo(.1).Within(1e-12));
            Assert.That(clock.Rate,Is.EqualTo(1));
        }
        [TestCase(0,0)][TestCase(1.0/60,1.0/30)][TestCase(.04,.04)][TestCase(.5,.05)][TestCase(2,.05)]
        public void ASlowFramePreparesOnlyABoundedImmediatePrefix(double frame,double expected){Assert.That(SolarMotionProgress.RequiredWindowSeconds(frame),Is.EqualTo(expected).Within(1e-12));}
        [Test]public void BoundedPrefixStillCannotBeOverrunAfterASlowFrame(){
            var clock=new SolarMotionProgress();double prefix=SolarMotionProgress.RequiredWindowSeconds(2);
            Assert.That(clock.AdvanceRequired(2,prefix),Is.LessThanOrEqualTo(prefix));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarMotionProgress.RequiredWindowSeconds(double.NaN));
        }
        [Test]public void AnUnpreparedIntervalCannotBeCrossed(){
            var clock=new SolarMotionProgress();
            Assert.That(clock.AdvanceRequired(.1,0),Is.Zero);
            Assert.That(clock.Elapsed,Is.Zero);
        }
        [Test]public void AShortRequiredPrefixIsNeverOverrun(){
            var clock=new SolarMotionProgress();
            Assert.That(clock.AdvanceRequired(.5,.02),Is.InRange(0,.02));
        }
        [Test]public void RecoveryIsContinuousAndFrameIndependent(){
            double Run(int fps){var c=new SolarMotionProgress();for(int i=0;i<fps;i++)c.AdvanceRequired(1.0/fps,0);for(int i=0;i<3*fps;i++)c.AdvanceRequired(1.0/fps,1);return c.Elapsed;}
            Assert.That(Run(30),Is.EqualTo(Run(120)).Within(1e-10));
            Assert.That(Run(60),Is.EqualTo(Run(120)).Within(1e-10));
            var clock=new SolarMotionProgress();clock.AdvanceRequired(10,0);double first=clock.AdvanceRequired(.01,.01);
            Assert.That(first,Is.GreaterThan(0).And.LessThan(.001));
        }
        [Test]public void InvalidRequiredIntervalsFailClosed(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SolarMotionProgress().AdvanceRequired(.1,double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SolarMotionProgress().AdvanceRequired(-1,1));
        }
        [Test]public void ZeroTimeDoesNotChangeProgress(){var c=new SolarMotionProgress();Assert.That(c.AdvanceRequired(0,1),Is.Zero);Assert.That(c.Elapsed,Is.Zero);}
    }
}
