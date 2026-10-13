using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 開発リポジトリで対数切替が追跡中の元データを書き換えることの通知と確認の契約。
    /// 保存を止める方式は台帳との食い違いを生むので採らない（理由は <see cref="OmniDevelopmentSwitchNotice"/>）。
    /// </summary>
    public sealed class OmniDevelopmentSwitchNoticeTests
    {
        [TearDown]
        public void TearDown()
        {
            OmniDevelopmentSwitchNotice.ConfirmationForTests = null;
        }

        [Test]
        public void Collect_AddsNothing_WhenNoSwitchIsApplied()
        {
            var notices = new List<OmniManagerNotice>();

            OmniDevelopmentSwitchNotice.Collect(notices, 0);

            Assert.That(notices, Is.Empty);
        }

        [Test]
        public void Collect_AddsOneWarningWithTheCount_WhenSwitchIsApplied()
        {
            var notices = new List<OmniManagerNotice>();

            OmniDevelopmentSwitchNotice.Collect(notices, 80);

            Assert.That(notices, Has.Count.EqualTo(1));
            Assert.That(notices[0].Severity, Is.EqualTo(OmniNoticeSeverity.Warning));
            Assert.That(notices[0].Text, Does.Contain("80"));
        }

        [Test]
        public void Count_SumsEveryKindOfLedgerEntryAndIgnoresNegatives()
        {
            Assert.That(OmniDevelopmentSwitchNotice.Count(3, 2, 1), Is.EqualTo(6));
            Assert.That(OmniDevelopmentSwitchNotice.Count(-1, 0, 0), Is.EqualTo(0));
        }

        [Test]
        public void ConfirmSwitchToRadial_ReturnsTheUsersChoice()
        {
            OmniDevelopmentSwitchNotice.ConfirmationForTests = () => false;
            Assert.That(OmniDevelopmentSwitchNotice.ConfirmSwitchToRadial(), Is.False);

            OmniDevelopmentSwitchNotice.ConfirmationForTests = () => true;
            Assert.That(OmniDevelopmentSwitchNotice.ConfirmSwitchToRadial(), Is.True);
        }
    }
}
