using NUnit.Framework;

namespace Omni.Earth.Tests{
    /// <summary>カメラの高度の露出: 宇宙(100 km 以上)は 1 で絵を変えず、地表の近く(2 km 以下)は 2、間は高度とともに減るだけ。</summary>
    public sealed class EarthExposureTests{
        [Test]
        public void Exposure_IsOneInSpace_TwoNearTheGround_AndDecreasesWithAltitude(){
            Assert.That(EarthSkyRenderer.ExposureFor(400),Is.EqualTo(1).Within(1e-12));
            Assert.That(EarthSkyRenderer.ExposureFor(100),Is.EqualTo(1).Within(1e-12));
            Assert.That(EarthSkyRenderer.ExposureFor(2),Is.EqualTo(2).Within(1e-12));
            Assert.That(EarthSkyRenderer.ExposureFor(0.0017),Is.EqualTo(2).Within(1e-12));
            double previous=EarthSkyRenderer.ExposureFor(1);
            for(double altitude=1.5;altitude<200;altitude*=1.3){
                double exposure=EarthSkyRenderer.ExposureFor(altitude);
                Assert.That(exposure,Is.LessThanOrEqualTo(previous+1e-12));
                previous=exposure;
            }
        }
    }
}
