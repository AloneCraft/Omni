using System;
using NUnit.Framework;
namespace Omni.SolarSystem.Tests{
    /// <summary>地表の画素境界、先読み時間、停止と再開の外から観測できる契約。</summary>
    public sealed class SolarSurfacePredictionTests{
        [TestCase(.5,0)][TestCase(1,0)][TestCase(1.5,.5)][TestCase(2,1)][TestCase(4,1)]
        public void DetailFadesBetweenOneAndTwoSourcePixels(double pixels,double expected){Assert.That(SolarSurfaceDetail.Blend(pixels),Is.EqualTo(expected).Within(1e-12));}
        [TestCase(1,0)][TestCase(1.01,1)][TestCase(2,1)][TestCase(2.01,2)][TestCase(4,2)]
        public void DetailStagesHalveTheWorldScale(double pixels,int expected){Assert.That(SolarSurfaceDetail.Stage(pixels),Is.EqualTo(expected));}
        [Test]public void LookingAwayCanStillPlanAMotionWithoutClaimingACompleteVisibleCut(){var r=new SolarSurfaceReadiness(true,true,0,0,0);Assert.That(r.NavigationReady,Is.False);Assert.That(r.MotionObservationReady,Is.True);Assert.That(default(SolarSurfaceReadiness).MotionObservationReady,Is.False);}
        [Test]public void UnknownResolutionIsNotTreatedAsAResidentPixel(){Assert.That(double.IsNaN(SolarSurfaceDetail.SourcePixels(0,1)),Is.True);}
        [Test]public void PredictionUsesMeasuredLatencyAndIsBounded(){var h=new SolarPredictionHorizon();Assert.That(h.Seconds,Is.EqualTo(1));h.Observe(9);Assert.That(h.Seconds,Is.EqualTo(4));for(int i=0;i<30;i++)h.Observe(0);Assert.That(h.Seconds,Is.EqualTo(.5));h.Reset();Assert.That(h.Seconds,Is.EqualTo(1));}
        [Test]public void UnreadyMotionStopsImmediatelyDespiteRateInertia(){var c=new SolarMotionProgress();Assert.That(c.Advance(.1,0,1),Is.Zero);Assert.That(c.Elapsed,Is.Zero);}
        [Test]public void AReadyPrefixCannotBeOverrun(){var c=new SolarMotionProgress();Assert.That(c.Advance(.5,.02,1),Is.LessThanOrEqualTo(.02));}
        [Test]public void ReadyMotionRunsAtRequestedSpeed(){var c=new SolarMotionProgress();Assert.That(c.Advance(.1,1,1),Is.EqualTo(.1).Within(1e-12));}
        [Test]public void CompletingTheRequiredRegionRestartsMotion(){var c=new SolarMotionProgress();for(int i=0;i<60;i++)Assert.That(c.Advance(1.0/60,0,1),Is.Zero);Assert.That(c.Advance(.1,1,1),Is.GreaterThan(0));}
        [Test]public void RecoveryIntegralDoesNotDependOnFrameRate(){double Run(int fps){var c=new SolarMotionProgress();for(int i=0;i<fps;i++)c.Advance(1.0/fps,0,1);for(int i=0;i<fps*3;i++)c.Advance(1.0/fps,1,1);return c.Elapsed;}Assert.That(Run(30),Is.EqualTo(Run(120)).Within(1e-11));Assert.That(Run(60),Is.EqualTo(Run(120)).Within(1e-11));}
        [Test]public void LegacyFallbackAlsoStopsAtAnUnpreparedPath(){Assert.That(new SolarLandingProgress().Advance(.1,false),Is.Zero);}
        [Test]public void InvalidObservationsCannotAuthorizeMovement(){Assert.Throws<ArgumentOutOfRangeException>(()=>new SolarMotionProgress().Advance(.1,double.NaN,1));}
    }
}
