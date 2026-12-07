using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>近景の範囲の倍率（AsteriaViewScale）が、基準で 1、視野が狭い・画面が高いほど大きく、極端でも 0.5〜1.5 に収まることを確かめます。</summary>
    public sealed class AsteriaViewScaleTests{
        [Test]
        public void ReferenceViewGivesOne(){
            Assert.That(AsteriaViewScale.Factor(70,1080),Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void NarrowerFovAndTallerScreenReachFarther(){
            Assert.That(AsteriaViewScale.Factor(50,1080),Is.GreaterThan(1));
            Assert.That(AsteriaViewScale.Factor(70,1440),Is.GreaterThan(1));
            Assert.That(AsteriaViewScale.Factor(90,1080),Is.LessThan(1));
            Assert.That(AsteriaViewScale.Factor(70,720),Is.LessThan(1));
            // 小さな角では h / fov に比例する（解像度 4/3 倍 → 約 4/3 倍の距離）
            Assert.That(AsteriaViewScale.Factor(70,1440),Is.EqualTo(1440.0/1080).Within(0.01));
        }

        [Test]
        public void FactorIsClampedAndInvalidInputIsNeutral(){
            Assert.That(AsteriaViewScale.Factor(1,4320),Is.EqualTo(AsteriaViewScale.MaximumFactor));
            Assert.That(AsteriaViewScale.Factor(170,100),Is.EqualTo(AsteriaViewScale.MinimumFactor));
            Assert.That(AsteriaViewScale.Factor(0,1080),Is.EqualTo(1));
            Assert.That(AsteriaViewScale.Factor(70,0),Is.EqualTo(1));
            Assert.That(AsteriaViewScale.Factor(double.NaN,1080),Is.EqualTo(1));
            Assert.That(AsteriaViewScale.Factor(null),Is.EqualTo(1));
        }

        [Test]
        public void ScreenHeightOverrideReplacesTheCameraValue(){
            try{
                AsteriaViewScale.ScreenHeightOverride=2160;
                Assert.That(AsteriaViewScale.ScreenHeight(null),Is.EqualTo(2160));
            }finally{
                AsteriaViewScale.ScreenHeightOverride=0;
            }
            Assert.That(AsteriaViewScale.ScreenHeight(null),Is.EqualTo(0));
        }
    }
}
