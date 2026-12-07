using NUnit.Framework;

namespace Omni.HudTooltip.Tests
{
    /// <summary>SolarSystem の HUD のボタンのマウスオーバー説明: 対象のボタンの題すべてに、日英の説明がある。</summary>
    public sealed class SolarSystemTooltipTests
    {
        [Test]
        public void EveryTooltipButtonHasAnExplanationInBothLanguages()
        {
            Assert.That(Omni.SolarSystem.SolarSystemStrings.TooltipIds.Length, Is.GreaterThan(15));
            foreach (string id in Omni.SolarSystem.SolarSystemStrings.TooltipIds)
            {
                Assert.That(Omni.SolarSystem.SolarSystemStrings.Contains(id), Is.True, "ボタンの題: " + id);
                string tip = "tip." + id;
                Assert.That(Omni.SolarSystem.SolarSystemStrings.Contains(tip), Is.True, "説明が無い: " + tip);
                Assert.That(Omni.SolarSystem.SolarSystemStrings.English(tip), Is.Not.Empty, tip);
                Assert.That(Omni.SolarSystem.SolarSystemStrings.Japanese(tip), Is.Not.EqualTo(Omni.SolarSystem.SolarSystemStrings.English(tip)), "日本語が英語と同じ: " + tip);
            }
        }

        [Test]
        public void TooltipForFindsTheExplanationByTheCurrentLanguageTitle()
        {
            Omni.SolarSystem.SolarLanguage previous = Omni.SolarSystem.SolarSystemStrings.Language;
            try
            {
                Omni.SolarSystem.SolarSystemStrings.Language = Omni.SolarSystem.SolarLanguage.Japanese;
                Assert.That(Omni.SolarSystem.SolarSystemStrings.TooltipFor(Omni.SolarSystem.SolarSystemStrings.Get("panel.go")),
                    Is.EqualTo(Omni.SolarSystem.SolarSystemStrings.Japanese("tip.panel.go")));
                Omni.SolarSystem.SolarSystemStrings.Language = Omni.SolarSystem.SolarLanguage.English;
                Assert.That(Omni.SolarSystem.SolarSystemStrings.TooltipFor(Omni.SolarSystem.SolarSystemStrings.Get("panel.go")),
                    Is.EqualTo(Omni.SolarSystem.SolarSystemStrings.English("tip.panel.go")));
                Assert.That(Omni.SolarSystem.SolarSystemStrings.TooltipFor("存在しない題"), Is.Null);
                Assert.That(Omni.SolarSystem.SolarSystemStrings.TooltipFor(null), Is.Null);
            }
            finally
            {
                Omni.SolarSystem.SolarSystemStrings.Language = previous;
            }
        }
    }
}
