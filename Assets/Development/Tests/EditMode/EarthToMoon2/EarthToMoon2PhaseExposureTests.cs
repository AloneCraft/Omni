using NUnit.Framework;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// EarthToMoon2の露出(P10)の計算を検証します。目標EVは近い方の天体の値で、変化は1フレームあたりMaxStepEv以下です。
    /// </summary>
    public sealed class EarthToMoon2PhaseExposureTests{
        [Test]
        public void TargetEv(){
            {
                //地球の地表近く(月は38万km先)では地球の値
                Assert.That(EarthToMoon2PhaseExposure.TargetEv(2300,3.8e8),Is.EqualTo(EarthToMoon2PhaseExposure.EarthEv).Within(1e-6f));
            }
            {
                //月の地表近くでは月の値
                Assert.That(EarthToMoon2PhaseExposure.TargetEv(3.8e8,1.6),Is.EqualTo(EarthToMoon2PhaseExposure.MoonEv).Within(1e-6f));
            }
            {
                //両方の地表から同じ距離では中間の値
                float middle=(EarthToMoon2PhaseExposure.EarthEv+EarthToMoon2PhaseExposure.MoonEv)*0.5f;
                Assert.That(EarthToMoon2PhaseExposure.TargetEv(1.9e8,1.9e8),Is.EqualTo(middle).Within(1e-6f));
            }
            {
                //地表からの距離0でも有限(距離は1m未満を1mとして扱う)
                Assert.That(float.IsFinite(EarthToMoon2PhaseExposure.TargetEv(0,0)),Is.True);
            }
        }

        [Test]
        public void Step(){
            {
                //離れていれば上限だけ近づく
                Assert.That(EarthToMoon2PhaseExposure.Step(0,1,0.1f),Is.EqualTo(0.1f).Within(1e-6f));
                Assert.That(EarthToMoon2PhaseExposure.Step(0,-1,0.1f),Is.EqualTo(-0.1f).Within(1e-6f));
            }
            {
                //上限以内なら目標に一致する
                Assert.That(EarthToMoon2PhaseExposure.Step(0.95f,1,0.1f),Is.EqualTo(1f));
            }
        }
    }
}
