using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 開発リポジトリで対数切替が追跡中の元データを書き換えることの確認の契約。
    /// 保存を止める方式は、コンパイルのたびに対数が解けるので採らない（理由は <see cref="OmniDevelopmentSwitchNotice"/>）。
    /// </summary>
    public sealed class OmniDevelopmentSwitchNoticeTests
    {
        [TearDown]
        public void TearDown()
        {
            OmniDevelopmentSwitchNotice.ConfirmationForTests = null;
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
