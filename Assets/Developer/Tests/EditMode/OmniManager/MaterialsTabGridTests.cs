using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// マテリアル一覧の準備状態と、使用中の Shader のアイコンを検証します。
    /// </summary>
    [TestFixture]
    public sealed class MaterialsTabGridTests
    {
        [Test]
        public void CurrentShaderStateAndPreparationDescribeDifferentThings()
        {
            var entry = new MaterialEntry
            {
                ShaderUsage = MaterialShaderUsageKind.UrpStandard,
                RadialState = RadialVersionState.ConvertedUrpUnused,
            };
            Assert.That(MaterialsTab.GetCurrentShaderStateLabel(entry), Is.EqualTo(Omni.Localization.OmniL10n.Tr("Standard")));
            Assert.That(MaterialsTab.GetPreparationLabel(entry), Is.EqualTo(Omni.Localization.OmniL10n.Tr("URP converted / Not in use")));
        }

        [TestCase(MaterialShaderUsageKind.UrpStandard, "Package Manager")]
        [TestCase(MaterialShaderUsageKind.UrpRadial, "Package Manager")]
        [TestCase(MaterialShaderUsageKind.CustomStandard, "Shader Icon")]
        [TestCase(MaterialShaderUsageKind.CustomRadial, "Shader Icon")]
        [TestCase(MaterialShaderUsageKind.Missing, null)]
        public void ShaderOriginUsesTheAppropriateIcon(MaterialShaderUsageKind kind, string icon)
        {
            Assert.That(MaterialsTab.GetShaderOriginIconName(kind), Is.EqualTo(icon));
            if (icon != null) Assert.That(UnityEditor.EditorGUIUtility.IconContent(icon).image, Is.Not.Null);
        }

        [Test]
        public void ShaderTooltipKeepsTheFullNameAndGenerationSource()
        {
            var entry = new MaterialEntry
            {
                ShaderName = "Shader Graphs/Long Shader Name",
                ShaderUsage = MaterialShaderUsageKind.CustomStandard,
                GenerationOrigin = "original source",
            };
            Assert.That(MaterialsTab.GetShaderUsageLabel(entry), Does.Contain(entry.ShaderName)
                .And.Contain(entry.GenerationOrigin).And.Contain(Omni.Localization.OmniL10n.Tr("User-defined Shader")));
        }
    }
}
