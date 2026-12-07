using NUnit.Framework;
using Omni.Demos.Bodies;

namespace Omni.Moon.Tests{
    /// <summary>Moon デモの凸凹の値は、月を描く全てのデモで共通の正本(<see cref="BodySurfaceProfiles.Moon"/>)と同じ。</summary>
    public sealed class MoonProfileTests{
        [Test]
        public void MoonDefinitionUsesTheSharedMoonProfile(){
            BodySurfaceProfile moon=BodySurfaceProfiles.Moon;
            Assert.That(MoonDefinition.DetailAmplitudeMeters,Is.EqualTo(moon.DetailAmplitudeMeters));
            Assert.That(MoonDefinition.DetailHurst,Is.EqualTo(moon.DetailHurst));
            Assert.That(MoonDefinition.DetailSeed,Is.EqualTo(moon.DetailSeed));
            Assert.That(MoonDefinition.RegolithWavelengthMeters,Is.EqualTo(moon.RegolithWavelengthMeters));
            Assert.That(MoonDefinition.RegolithAmplitudeMeters,Is.EqualTo(moon.RegolithAmplitudeMeters));
            Assert.That(MoonDefinition.RegolithHurst,Is.EqualTo(moon.RegolithHurst));
            Assert.That(MoonDefinition.RegolithSeed,Is.EqualTo(moon.RegolithSeed));
            // 2026-11-12 より前の Moon デモの値(移す前と同じ凸凹であること)。
            Assert.That(moon.DetailSeed,Is.EqualTo(20261019u));
            Assert.That(moon.RegolithSeed,Is.EqualTo(71u));
            Assert.That(moon.DetailAmplitudeMeters,Is.EqualTo(30));
            Assert.That(moon.DetailHurst,Is.EqualTo(0.87));
        }
    }
}
