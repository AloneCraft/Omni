using Omni.Moon;
using NUnit.Framework;

namespace Omni.EarthToMoon.Tests{
    /// <summary>低速端末でも歩行で生成が永久に再開始されないことを確認します。</summary>
    public sealed class SurfaceRockUpdatePolicyTests{
        [Test]
        public void Walking_DoesNotStarveWorkButRefreshesAfterCompletion(){
            Assert.That(SurfaceRockUpdatePolicy.ShouldRestart(false,false,0,40),Is.True);
            for(int meters=5;meters<=20;meters++){
                Assert.That(SurfaceRockUpdatePolicy.ShouldRestart(true,true,meters,40),Is.False);
            }
            Assert.That(SurfaceRockUpdatePolicy.ShouldRestart(true,false,5,40),Is.True);
            Assert.That(SurfaceRockUpdatePolicy.ShouldRestart(true,false,3,40),Is.False);
            Assert.That(SurfaceRockUpdatePolicy.ShouldRestart(true,true,21,40),Is.True);
        }
    }
}
