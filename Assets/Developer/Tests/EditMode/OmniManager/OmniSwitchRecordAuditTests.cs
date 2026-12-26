using NUnit.Framework;
using AuditState = Omni.Editor.Manager.OmniSwitchRecordAudit.RecordState;
using AuditGit = Omni.Editor.Manager.OmniSwitchRecordAudit.GitState;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni が変えている資産の一覧の、数え方と Git の状態の読み方を固定します。
    /// </summary>
    public sealed class OmniSwitchRecordAuditTests
    {
        [Test]
        public void ClassifyCopy_UsesCopyOnlyWhileTheOriginalExists()
        {
            Assert.That(OmniSwitchRecordAudit.ClassifyCopy(new object()), Is.EqualTo(AuditState.UsesCopy));
            Assert.That(OmniSwitchRecordAudit.ClassifyCopy(null), Is.EqualTo(AuditState.Missing));
        }

        [Test]
        public void Summarize_CountsEachKind()
        {
            OmniSwitchRecordAudit.Summary summary = OmniSwitchRecordAudit.Summarize(new[]
            {
                AuditState.StillLogarithmic, AuditState.UsesCopy, AuditState.UsesCopy, AuditState.UsesCopy, AuditState.Missing, AuditState.Missing,
            });

            Assert.That(summary.Total, Is.EqualTo(6));
            Assert.That(summary.StillLogarithmic, Is.EqualTo(1));
            Assert.That(summary.UsesCopy, Is.EqualTo(3));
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
