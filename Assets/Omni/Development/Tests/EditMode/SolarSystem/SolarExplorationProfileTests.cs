using NUnit.Framework;
using Omni.SolarSystem.Editor;

namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystemの数値計測で、資源の入替振動を進展と誤認しない有限停止時計を検査する。</summary>
    public sealed class SolarExplorationProfileTests{
        [Test]
        public void MissingCountOscillationDoesNotExtendAStoppedPath(){
            var clock=new SolarProfileStallClock();
            Assert.That(clock.Observe(0,"Mercury","Descend",4.8,12,0),Is.False);
            Assert.That(clock.Observe(10,"Mercury","Descend",4.8,20,0),Is.False);
            Assert.That(clock.Observe(20,"Mercury","Descend",4.8,12,0),Is.False);
            Assert.That(clock.Observe(30,"Mercury","Descend",4.8,20,0),Is.True);
        }
        [Test]
        public void OnlyANewBestRequiredMissingCountRestartsTheDeadline(){
            var clock=new SolarProfileStallClock();
            clock.Observe(0,"Mercury","Descend",4.8,12,0);
            Assert.That(clock.Observe(20,"Mercury","Descend",4.8,8,0),Is.False);
            Assert.That(clock.Observe(40,"Mercury","Descend",4.8,12,0),Is.False);
            Assert.That(clock.Observe(50,"Mercury","Descend",4.8,8,0),Is.True);
        }
        [Test]
        public void CompletedIntervalMissingZeroDoesNotHideTheNextIntervalsImprovement(){
            var clock=new SolarProfileStallClock();
            clock.Observe(0,"Mercury","Descend",1.2,0,0);
            Assert.That(clock.Observe(10,"Mercury","Descend",1.3,0,0),Is.False);
            Assert.That(clock.Observe(11,"Mercury","Descend",1.3,40,0),Is.False);
            Assert.That(clock.Observe(30,"Mercury","Descend",1.3,16,0),Is.False);
            Assert.That(clock.Observe(50,"Mercury","Descend",1.3,8,0),Is.False);
            Assert.That(clock.Observe(79.9,"Mercury","Descend",1.3,8,0),Is.False);
            Assert.That(clock.Observe(80,"Mercury","Descend",1.3,8,0),Is.True);
        }
        [Test]
        public void LegacyReadyPrefixOscillationDoesNotExtendTheDeadline(){
            var clock=new SolarProfileStallClock();
            clock.Observe(0,"Mercury","Descend",4.8,-1,.1);
            clock.Observe(10,"Mercury","Descend",4.8,-1,0);
            Assert.That(clock.Observe(30,"Mercury","Descend",4.8,-1,.1),Is.True);
        }
        [Test]
        public void LegacyReadyPrefixImprovementRestartsTheDeadline(){
            var clock=new SolarProfileStallClock();
            clock.Observe(0,"Mercury","Descend",4.8,-1,.1);
            clock.Observe(20,"Mercury","Descend",4.8,-1,.2);
            Assert.That(clock.Observe(40,"Mercury","Descend",4.8,-1,.1),Is.False);
            Assert.That(clock.Observe(50,"Mercury","Descend",4.8,-1,.2),Is.True);
        }
        [Test]
        public void PathProgressAndPhaseChangeEachStartANewDeadline(){
            var clock=new SolarProfileStallClock();
            clock.Observe(0,"Mercury","Descend",4.8,12,0);
            Assert.That(clock.Observe(29,"Mercury","Descend",4.9,20,0),Is.False);
            Assert.That(clock.Observe(58,"Mercury","Observe",0,0,0),Is.False);
            Assert.That(clock.Observe(87,"Venus","Transfer",0,-1,0),Is.False);
            Assert.That(clock.Observe(117,"Venus","Transfer",0,-1,0),Is.True);
        }
    }
}
