using NUnit.Framework;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// EarthToMoonの露出(P10)の計算を検証します。目標EVは近い方の天体の値で、変化は1フレームあたりMaxStepEv以下です。
    /// </summary>
    public sealed class EarthToMoonPhaseExposureTests{
        [Test]
        public void TargetEv(){
            {
                //地球の地表近く(月は38万km先)では地球の値
                Assert.That(EarthToMoonPhaseExposure.TargetEv(2300,3.8e8),Is.EqualTo(EarthToMoonPhaseExposure.EarthEv).Within(1e-6f));
            }
            {
                //月の地表近くでは月の値
                Assert.That(EarthToMoonPhaseExposure.TargetEv(3.8e8,1.6),Is.EqualTo(EarthToMoonPhaseExposure.MoonEv).Within(1e-6f));
            }
            {
                //両方の地表から同じ距離では中間の値
                float middle=(EarthToMoonPhaseExposure.EarthEv+EarthToMoonPhaseExposure.MoonEv)*0.5f;
                Assert.That(EarthToMoonPhaseExposure.TargetEv(1.9e8,1.9e8),Is.EqualTo(middle).Within(1e-6f));
            }
            {
                //地表からの距離0でも有限(距離は1m未満を1mとして扱う)
                Assert.That(float.IsFinite(EarthToMoonPhaseExposure.TargetEv(0,0)),Is.True);
            }
        }

        [Test]
        public void Step(){
            {
                //離れていれば上限だけ近づく
                Assert.That(EarthToMoonPhaseExposure.Step(0,1,0.1f),Is.EqualTo(0.1f).Within(1e-6f));
                Assert.That(EarthToMoonPhaseExposure.Step(0,-1,0.1f),Is.EqualTo(-0.1f).Within(1e-6f));
            }
            {
                //上限以内なら目標に一致する
                Assert.That(EarthToMoonPhaseExposure.Step(0.95f,1,0.1f),Is.EqualTo(1f));
            }
        }
    }
}
