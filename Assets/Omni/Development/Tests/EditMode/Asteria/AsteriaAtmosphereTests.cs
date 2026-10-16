using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>大気の値（AsteriaAtmosphereParameters）が寸法表の大気・雲と、地球の値からの換算どおりであることを確かめます。</summary>
    public sealed class AsteriaAtmosphereTests{
        [Test]
        public void ParametersFollowTheWorldTable(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var p=new AsteriaAtmosphereParameters(world);
            Assert.That(p.GroundRadiusKm,Is.EqualTo(6500).Within(1e-9));
            Assert.That(p.TopRadiusKm-p.GroundRadiusKm,Is.EqualTo(100).Within(1e-9));
            Assert.That(p.RayleighScaleHeightKm,Is.EqualTo(9.958).Within(1e-9));
            // Mie は Rayleigh と同じ比で伸ばす（地球 1.2 km × 9.958 / 8）
            Assert.That(p.MieScaleHeightKm,Is.EqualTo(1.2*9.958/8).Within(1e-9));
            // 地表の密度の地球比 = 気圧の比（1.1 bar / 1.01325 bar）
            Assert.That(p.DensityScale,Is.EqualTo(1.1/1.01325).Within(1e-9));
            Assert.That(p.CumulusBaseKm,Is.EqualTo(2.5).Within(1e-9));
            Assert.That(p.CirrusKm,Is.EqualTo(9).Within(1e-9));
            Assert.That(p.CloudCoverage,Is.InRange(0.0,1.0));
        }
    }
}
