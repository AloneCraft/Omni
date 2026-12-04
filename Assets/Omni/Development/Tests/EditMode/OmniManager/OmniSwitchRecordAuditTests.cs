using NUnit.Framework;
using AuditState = Omni.Editor.Manager.OmniSwitchRecordAudit.RecordState;
using AuditGit = Omni.Editor.Manager.OmniSwitchRecordAudit.GitState;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 切替の記録の行を、今の資産と照合する契約。台帳の行数を「適用済み」とみなさないことを固定します。
    /// </summary>
    public sealed class OmniSwitchRecordAuditTests
    {
        private static readonly object Material = new object();
        private static readonly object Original = new object();
        private static readonly object OmniShader = new object();

        [Test]
        public void ClassifyRewritten_DistinguishesLogarithmicRestoredAndChanged()
        {
            Assert.That(OmniSwitchRecordAudit.ClassifyRewritten(Material, OmniShader, Original, OmniShader), Is.EqualTo(AuditState.StillLogarithmic));
            Assert.That(OmniSwitchRecordAudit.ClassifyRewritten(Material, Original, Original, OmniShader), Is.EqualTo(AuditState.AlreadyRestored));
            Assert.That(OmniSwitchRecordAudit.ClassifyRewritten(Material, new object(), Original, OmniShader), Is.EqualTo(AuditState.Changed));
            Assert.That(OmniSwitchRecordAudit.ClassifyRewritten(Material, null, Original, OmniShader), Is.EqualTo(AuditState.Changed));
        }

        [Test]
        public void ClassifyRewritten_ReportsMissingMaterialBeforeComparingShaders()
        {
            Assert.That(OmniSwitchRecordAudit.ClassifyRewritten(null, OmniShader, Original, OmniShader), Is.EqualTo(AuditState.Missing));
        }

        [Test]
        public void ClassifyCopy_UsesCopyOnlyWhileTheCopyExists()
        {
            Assert.That(OmniSwitchRecordAudit.ClassifyCopy(new object()), Is.EqualTo(AuditState.UsesCopy));
            Assert.That(OmniSwitchRecordAudit.ClassifyCopy(null), Is.EqualTo(AuditState.Missing));
        }

        [Test]
        public void Summarize_SeparatesRecordsThatAreNoLongerApplied()
        {
            OmniSwitchRecordAudit.Summary summary = OmniSwitchRecordAudit.Summarize(new[]
            {
                AuditState.AlreadyRestored, AuditState.AlreadyRestored, AuditState.UsesCopy, AuditState.UsesCopy, AuditState.UsesCopy,
            });

            Assert.That(summary.Total, Is.EqualTo(5));
            Assert.That(summary.StillLogarithmic, Is.EqualTo(0));
            Assert.That(summary.AlreadyRestored, Is.EqualTo(2));
            Assert.That(summary.UsesCopy, Is.EqualTo(3));
            Assert.That(summary.Other, Is.EqualTo(0));
        }

        [Test]
        public void Summarize_CountsChangedAndMissingAsOther()
        {
            OmniSwitchRecordAudit.Summary summary = OmniSwitchRecordAudit.Summarize(new[]
            {
                AuditState.StillLogarithmic, AuditState.Changed, AuditState.Missing,
            });

            Assert.That(summary.StillLogarithmic, Is.EqualTo(1));
            Assert.That(summary.Other, Is.EqualTo(2));
        }

        [Test]
        public void ParsePorcelain_ReadsModifiedUntrackedIgnoredAndRenamedPaths()
        {
            var states = OmniSwitchRecordAudit.ParsePorcelain(
                " M Assets/A.mat\r\n?? Assets/B.mat\n!! Assets/Radial/C.mat\nR  Assets/Old.mat -> Assets/New.mat\n\"\"\n");

            Assert.That(states["Assets/A.mat"], Is.EqualTo(AuditGit.Modified));
            Assert.That(states["Assets/B.mat"], Is.EqualTo(AuditGit.Untracked));
            Assert.That(states["Assets/Radial/C.mat"], Is.EqualTo(AuditGit.Ignored));
            Assert.That(states["Assets/New.mat"], Is.EqualTo(AuditGit.Modified));
            Assert.That(states.ContainsKey("Assets/Old.mat"), Is.False);
        }

        [Test]
        public void ParsePorcelain_ReturnsNothingForEmptyOutput()
        {
            Assert.That(OmniSwitchRecordAudit.ParsePorcelain(string.Empty), Is.Empty);
            Assert.That(OmniSwitchRecordAudit.ParsePorcelain(null), Is.Empty);
        }
    }
}
