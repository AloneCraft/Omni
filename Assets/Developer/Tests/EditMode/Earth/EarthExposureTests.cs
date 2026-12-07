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

        /// <summary>自動露出の範囲: 宇宙では 1 倍の固定(写真との比較を変えない)。地表の近くは高度の露出から上へ 3 段(下げる側は ExposureAdaptDownStops 段)。高度が上がるほど狭まるだけ。</summary>
        [Test]
        public void ExposureRange_IsFixedInSpace_AndWidensTowardTheGround(){
            EarthSkyRenderer.ExposureRangeFor(400,out double spaceMin,out double spaceMax);
            Assert.That(spaceMin,Is.EqualTo(0).Within(1e-12));
            Assert.That(spaceMax,Is.EqualTo(0).Within(1e-12));
            EarthSkyRenderer.ExposureRangeFor(0.0017,out double groundMin,out double groundMax);
            Assert.That(groundMin,Is.EqualTo(1-EarthSkyRenderer.ExposureAdaptDownStops).Within(1e-12));
            Assert.That(groundMax,Is.EqualTo(1+EarthSkyRenderer.ExposureAdaptUpStops).Within(1e-12));
            double previousWidth=groundMax-groundMin;
            for(double altitude=1.5;altitude<200;altitude*=1.3){
                EarthSkyRenderer.ExposureRangeFor(altitude,out double min,out double max);
                double baseLog2=System.Math.Log(EarthSkyRenderer.ExposureFor(altitude),2);
                Assert.That(min,Is.LessThanOrEqualTo(baseLog2+1e-12));
                Assert.That(max,Is.GreaterThanOrEqualTo(baseLog2-1e-12));
                Assert.That(max-min,Is.LessThanOrEqualTo(previousWidth+1e-12));
                previousWidth=max-min;
            }
        }

        /// <summary>慣れる割合: 時間 0 では動かず、慣れる時間で差の 1 − 1/e、長い時間では測った値へ着く。</summary>
        [Test]
        public void ExposureAdaptBlend_FollowsTheTimeConstant(){
            Assert.That(EarthSkyRenderer.ExposureAdaptBlend(0),Is.EqualTo(0).Within(1e-12));
            Assert.That(EarthSkyRenderer.ExposureAdaptBlend(EarthSkyRenderer.ExposureAdaptSeconds),Is.EqualTo(1-System.Math.Exp(-1)).Within(1e-12));
            Assert.That(EarthSkyRenderer.ExposureAdaptBlend(100*EarthSkyRenderer.ExposureAdaptSeconds),Is.EqualTo(1).Within(1e-9));
            Assert.That(EarthSkyRenderer.ExposureAdaptBlend(-1),Is.EqualTo(0).Within(1e-12));
        }
    }
}
