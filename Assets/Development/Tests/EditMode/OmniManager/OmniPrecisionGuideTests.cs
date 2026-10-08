using NUnit.Framework;
using Omni.Editor.Overlay;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>高精度ビューポート警告からOmni Managerの「対数レンダリング」へ導く経路を固定します。</summary>
    public sealed class OmniPrecisionGuideTests
    {
        [Test]
        public void OpenGuide_PassesLogarithmicRenderingTargetToRegisteredHandler()
        {
            string received = null;
            System.Action<string> previous =
                OmniManagerOverlayBridge.SetGuideHandlerForTests(target => received = target);
            try
            {
                OmniManagerOverlayBridge.OpenGuide(OmniManagerOverlayBridge.GuideLogarithmicRendering);
                Assert.That(received, Is.EqualTo("logarithmic-rendering"));
            }
            finally
            {
                OmniManagerOverlayBridge.SetGuideHandlerForTests(previous);
            }
        }

        [Test]
        public void ManagerRegistersGuideHandlerThatMatchesItsHighlightTarget()
        {
            // Managerの静的コンストラクタが登録するため、型を触って初期化を確定させます。
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
                typeof(OmniManagerWindow).TypeHandle);
            Assert.That(
                OmniManagerWindow.GuideLogarithmicRendering,
                Is.EqualTo(OmniManagerOverlayBridge.GuideLogarithmicRendering));
            System.Action<string> registered = OmniManagerOverlayBridge.SetGuideHandlerForTests(null);
            OmniManagerOverlayBridge.SetGuideHandlerForTests(registered);
            Assert.That(registered, Is.Not.Null, "Omni Managerが案内処理を登録していません。");
        }
    }
}
