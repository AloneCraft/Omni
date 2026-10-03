using NUnit.Framework;
using Omni.Editor.BatchRendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Play中のmanifest検証の契約です。Editモードの準備（ExitingEditMode）は、Playへ入る前に同じ検証を通して
    /// 結果を確定させるので、この検証が副作用を持たず、失敗理由を返すことが前提になります。
    /// </summary>
    public sealed class RadialSceneBrgPlayManifestTests
    {
        [Test]
        public void ValidateLoadedPlayManifest_MissingManifestFailsWithReason()
        {
            bool valid = RadialSceneBrgEditorIntegration.TryValidateLoadedPlayManifest(null, out string reason);

            Assert.That(valid, Is.False);
            StringAssert.Contains("manifest is missing", reason);
        }
    }
}
