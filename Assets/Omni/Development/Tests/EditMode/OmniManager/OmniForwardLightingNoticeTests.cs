using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// URP Forward で Scene BRG を止めている理由の説明（デモ HUD と Manager が共有する文言）の契約。
    /// 画面に出す英語は ASCII だけ（デモの文言表と同じ規則。WebGPU は英語のみ）で、両言語とも原因と対処を含む。
    /// </summary>
    public sealed class OmniForwardLightingNoticeTests
    {
        [Test]
        public void English_IsAscii_AndNamesTheCauseAndTheRemedy()
        {
            Assert.That(OmniForwardLightingNotice.English.All(c => c < 128), Is.True);
            Assert.That(OmniForwardLightingNotice.English, Does.Contain("Forward"));
            Assert.That(OmniForwardLightingNotice.English, Does.Contain("Forward+"));
            Assert.That(OmniForwardLightingNotice.English, Does.Contain("shadows"));
        }

        [Test]
        public void Japanese_NamesTheCauseAndTheRemedy()
        {
            Assert.That(OmniForwardLightingNotice.Japanese, Does.Contain("Forward+"));
            Assert.That(OmniForwardLightingNotice.Japanese, Does.Contain("影"));
            Assert.That(OmniForwardLightingNotice.Japanese, Does.Contain("BRG"));
        }

        [Test]
        public void Text_FollowsTheRequestedLanguage()
        {
            Assert.That(OmniForwardLightingNotice.Text(false), Is.SameAs(OmniForwardLightingNotice.English));
            Assert.That(OmniForwardLightingNotice.Text(true), Is.SameAs(OmniForwardLightingNotice.Japanese));
        }

        [Test]
        public void IsActive_MirrorsTheServiceState()
        {
            Assert.That(OmniForwardLightingNotice.IsActive,
                Is.EqualTo(RadialSceneBatchRendererService.IsForwardRenderingBlocked));
        }
    }
}
