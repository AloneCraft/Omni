using NUnit.Framework;

namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystemの明示8惑星探索を、無入力の名場面ツアーが中断しないことを検証する。</summary>
    public sealed class SolarTourPriorityTests{
        [Test] public void ExplicitExplorationDelaysIdleTourUntilOneMinuteAfterItEnds(){
            var idle=new SolarSystemTour(3,0);
            Assert.That(idle.Update(61,false,true),Is.EqualTo(-1));
            Assert.That(idle.Update(120,false,true),Is.EqualTo(-1));
            Assert.That(idle.Running,Is.False);
            Assert.That(idle.Update(179.99,false),Is.EqualTo(-1));
            Assert.That(idle.Update(180,false),Is.EqualTo(0));
            Assert.That(idle.Running,Is.True);
            Assert.That(idle.Update(181,false,true),Is.EqualTo(-1));
            Assert.That(idle.Running,Is.False);
            Assert.That(idle.Update(240.99,false),Is.EqualTo(-1));
            Assert.That(idle.Update(241,false),Is.EqualTo(1));
        }
    }
}
