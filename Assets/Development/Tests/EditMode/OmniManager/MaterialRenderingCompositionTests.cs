using System.Collections.Generic;
using NUnit.Framework;
using Omni.Localization;

namespace Omni.Editor.Manager.Tests
{
    public sealed class MaterialRenderingCompositionTests
    {
        [Test]
        public void AllStandardMaterials_SelectOnlyStandard()
        {
            MaterialRenderingComposition state=Compose(
                MaterialShaderUsageKind.UrpStandard,
                MaterialShaderUsageKind.BuiltInStandard,
                MaterialShaderUsageKind.CustomStandard);

            Assert.That(state.IsFullyStandard,Is.True);
            Assert.That(state.IsFullyRadial,Is.False);
            Assert.That(state.StandardMaterials,Is.EqualTo(3));
        }

        [Test]
        public void AllRadialMaterials_SelectOnlyLogarithmic()
        {
            MaterialRenderingComposition state=Compose(
                MaterialShaderUsageKind.UrpRadial,
                MaterialShaderUsageKind.CustomRadial);

            Assert.That(state.IsFullyStandard,Is.False);
            Assert.That(state.IsFullyRadial,Is.True);
        }

        [Test]
        public void MixedStandardAndRadial_SelectNeither()
        {
            MaterialRenderingComposition state=Compose(
                MaterialShaderUsageKind.UrpStandard,
                MaterialShaderUsageKind.UrpRadial);

            Assert.That(state.IsFullyStandard,Is.False);
            Assert.That(state.IsFullyRadial,Is.False);
        }

        [TestCase(MaterialShaderUsageKind.DiagnosticRadial)]
        [TestCase(MaterialShaderUsageKind.Missing)]
        public void DiagnosticOrUnresolved_SelectNeither(MaterialShaderUsageKind kind)
        {
            MaterialRenderingComposition state=Compose(kind);

            Assert.That(state.IsFullyStandard,Is.False);
            Assert.That(state.IsFullyRadial,Is.False);
        }

        [Test]
        public void ManualConflict_IsUnresolvedAndSelectsNeither()
        {
            var entry=new MaterialEntry
            {
                ShaderUsage=MaterialShaderUsageKind.CustomStandard,
                RadialState=RadialVersionState.ManualConflict,
            };

            MaterialRenderingComposition state=
                MaterialRenderingComposition.FromEntries(new[]{entry});

            Assert.That(state.UnresolvedMaterials,Is.EqualTo(1));
            Assert.That(state.IsFullyStandard,Is.False);
            Assert.That(state.IsFullyRadial,Is.False);
        }

        [Test]
        public void EmptyOrUnreliableScan_SelectsNeither()
        {
            MaterialRenderingComposition empty=
                MaterialRenderingComposition.FromEntries(new List<MaterialEntry>());
            MaterialRenderingComposition unreliable=
                MaterialRenderingComposition.FromEntries(
                    new[]{Entry(MaterialShaderUsageKind.UrpStandard)},reliable:false);

            Assert.That(empty.IsFullyStandard,Is.False);
            Assert.That(empty.IsFullyRadial,Is.False);
            Assert.That(unreliable.IsFullyStandard,Is.False);
            Assert.That(unreliable.IsFullyRadial,Is.False);
        }

        [Test]
        public void ExcludedScreenOnlyMaterial_DoesNotChangeWorldMaterialRadioState()
        {
            MaterialRenderingComposition standard=Compose(
                MaterialShaderUsageKind.UrpStandard,
                MaterialShaderUsageKind.Excluded);
            MaterialRenderingComposition radial=Compose(
                MaterialShaderUsageKind.UrpRadial,
                MaterialShaderUsageKind.Excluded);
            MaterialRenderingComposition excludedOnly=Compose(
                MaterialShaderUsageKind.Excluded);

            Assert.That(standard.IsFullyStandard,Is.True);
            Assert.That(radial.IsFullyRadial,Is.True);
            Assert.That(excludedOnly.IsFullyStandard,Is.False);
            Assert.That(excludedOnly.IsFullyRadial,Is.False);
        }

        [TestCase(RadialVersionState.NotGenerated)]
        [TestCase(RadialVersionState.GeneratedUnused)]
        [TestCase(RadialVersionState.BundledUnused)]
        public void SceneMaterialState_ReportsCurrentStandardShaderInsteadOfPreparation(
            RadialVersionState preparation)
        {
            var entry=new MaterialEntry
            {
                ShaderUsage=MaterialShaderUsageKind.CustomStandard,
                RadialState=preparation,
            };

            Assert.That(MaterialsTab.GetCurrentShaderStateLabel(entry),
                Is.EqualTo(OmniL10n.Tr("Standard")));
        }

        [TestCase(MaterialShaderUsageKind.CustomRadial,RadialVersionState.InUse,"Logarithmic")]
        [TestCase(MaterialShaderUsageKind.DiagnosticRadial,RadialVersionState.ConversionError,
            "Conversion error / Diagnostic display")]
        [TestCase(MaterialShaderUsageKind.Missing,RadialVersionState.MissingReference,"Missing reference")]
        public void SceneMaterialState_ReportsAppliedShaderOrProblem(
            MaterialShaderUsageKind usage,RadialVersionState preparation,string expectedKey)
        {
            var entry=new MaterialEntry{ShaderUsage=usage,RadialState=preparation};

            Assert.That(MaterialsTab.GetCurrentShaderStateLabel(entry),
                Is.EqualTo(OmniL10n.Tr(expectedKey)));
        }

        private static MaterialRenderingComposition Compose(
            params MaterialShaderUsageKind[] kinds)
        {
            var entries=new List<MaterialEntry>(kinds.Length);
            for(int index=0;index<kinds.Length;index++)
                entries.Add(Entry(kinds[index]));
            return MaterialRenderingComposition.FromEntries(entries);
        }

        private static MaterialEntry Entry(MaterialShaderUsageKind kind)
        {
            return new MaterialEntry
            {
                ShaderUsage=kind,
                RadialState=RadialVersionState.NotGenerated,
            };
        }
    }
}
