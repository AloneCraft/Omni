using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>標高 0 の正本（ZeroSurfaceHeightSource）はどの方向でも高さ 0 です。</summary>
    public sealed class ZeroSurfaceHeightSourceTests{
        [Test]
        public void SampleHeight_全ての方向で0(){
            var source=ZeroSurfaceHeightSource.Instance;
            Assert.That(source.MaximumAbsoluteHeightMeters,Is.EqualTo(0.0));
            Assert.That(source.SampleHeightMeters(1,0,0),Is.EqualTo(0.0));
            Assert.That(source.SampleHeightMeters(0,-1,0),Is.EqualTo(0.0));
            Assert.That(source.SampleHeightMeters(0.6,0.0,0.8),Is.EqualTo(0.0));
        }
    }
}
