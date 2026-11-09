using System;
using NUnit.Framework;
using Omni.SolarSystem.Candidate;

namespace Omni.SolarSystem.Tests{
    /// <summary>焼成用の未受入定義の、誤った入力による降下解禁を防ぐ境界テスト候補。</summary>
    public sealed class SolarEuropaPendingDefinitionTests{
        [Test]
        public void CreatingBakeDefinitionDoesNotEnableLanding(){
            var d=SolarEuropaPendingDefinition.Create(2000,.5f,.4);
            Assert.That(d.Ready,Is.False);
            Assert.That(d.LocalTerrain,Is.False);
            Assert.That(d.ReferenceRadiusMeters,Is.EqualTo(1560800));
            Assert.That(SolarEuropaPendingDefinition.Evidence,Is.EqualTo("ImageEstimated"));
            Assert.That(d.HeightPackName(5),Is.EqualTo("europa-height-f5.otp"));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(-1)]
        [TestCase(0)]
        public void NonFiniteOrNonPositiveHeightBoundIsRejected(double h){
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarEuropaPendingDefinition.Create(h,.5f,.4));
        }

        [Test]
        public void QuantizationOverflowIsRejectedBeforeBake(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarEuropaPendingDefinition.Create(20000,.5f,.4));
            Assert.That(SolarEuropaPendingDefinition.Create(20000,1f,.4).HeightStepMeters,Is.EqualTo(1));
        }

        [Test]
        public void InvalidMeanOrUnsupportedDetailLevelCannotCreateDefinition(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarEuropaPendingDefinition.Create(2000,.5f,double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarEuropaPendingDefinition.Create(2000,.5f,.4,6));
            Assert.Throws<ArgumentOutOfRangeException>(()=>SolarEuropaPendingDefinition.Create(2000,.5f,.4,5,5));
        }
    }
}
