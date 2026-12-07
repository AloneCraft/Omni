using System;
using NUnit.Framework;

namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystemの必須区間時計。遠い先読みの不足と今回の移動許可を分離する。</summary>
    public sealed class SolarRequiredMotionTests{
        [Test]public void ATourPreparationFailureHasJapaneseAndEnglishMessages(){
            Assert.That(SolarSystemStrings.English("tour.failed"),Does.Contain("tour stopped"));
            Assert.That(SolarSystemStrings.Japanese("tour.failed"),Does.Contain("ツアーを停止"));
        }
        // 2026-11-12: ツアーを以前の117秒の2倍(234秒)にした。降下は7秒から12秒、土星の区間25秒と最後の演出49秒を足した。
        [Test]public void TheEightPlanetRouteAndFinaleHaveA234SecondNominalDuration(){
            double planets=8*(SolarSystemDirector.ExplorationTransitSeconds+SolarSystemDirector.ExplorationDescentSeconds+SolarSystemDirector.ExplorationObservationSeconds)+7*SolarSystemDirector.ExplorationDepartureSeconds;
            Assert.That(planets,Is.EqualTo(157));
            double tour=planets+SolarSystemDirector.ExplorationDepartureSeconds+SolarSystemDirector.ExplorationSaturnRingSeconds+SolarSystemDirector.ExplorationFinaleSeconds;
            Assert.That(tour,Is.EqualTo(234));
            Assert.That(SolarSystemDirector.ExplorationTourSeconds,Is.EqualTo(234));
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
        [Test]public void ConsecutiveReadyFramesRunAtFullSpeed(){
            // 2026-11-10 の月着陸の計測: 準備済みの区間を進んだ残り(約0.004秒)だけを次のフレームの許可にして、待ちが無いのに速度率が0.66まで落ちた。
            var window=new SolarRequiredWindow();var clock=new SolarMotionProgress();const double dt=.029;double elapsed=0;
            for(int i=0;i<100;i++){
                double required=window.Next(dt,true);
                double advance=clock.AdvanceRequired(dt,required);
                window.Complete(required,advance,ready:true);elapsed+=advance;
            }
            Assert.That(elapsed,Is.EqualTo(100*dt).Within(1e-9));
            Assert.That(clock.Rate,Is.EqualTo(1).Within(1e-12));
        }
        [Test]public void AnUnreadyReservationIsHeldWithTheSameLength(){
            var window=new SolarRequiredWindow();double required=window.Next(.029,true);
            window.Complete(required,0,ready:false);
            Assert.That(window.Holding,Is.True);
            Assert.That(window.Next(.2,true),Is.EqualTo(required));
            window.Complete(required,.02,ready:true);
            Assert.That(window.Holding,Is.False);
            Assert.That(window.Next(.04,true),Is.EqualTo(.04).Within(1e-12));
        }
        [Test]public void ZeroTimeDoesNotChangeProgress(){var c=new SolarMotionProgress();Assert.That(c.AdvanceRequired(0,1),Is.Zero);Assert.That(c.Elapsed,Is.Zero);}
    }
}
