using NUnit.Framework;
using Omni.Editor.Performance;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// Profilerキャプチャ書き出しのフレーム上限境界を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniProfilerCaptureExporterTests{
        /// <summary>
        /// 最終フレームが安全上限と同じ場合は正常完走として扱います。
        /// </summary>
        [Test]
        public void IsFrameCollectionIncomplete_AllowsMaximumFrameCountWhenLastFrameReached(){
            Assert.That(OmniProfilerCaptureExporter.IsFrameCollectionIncomplete(
                1_000_000,1_000_000,true),Is.False);
            Assert.That(OmniProfilerCaptureExporter.IsFrameCollectionIncomplete(
                1_000_000,1_000_000,false),Is.True);
            Assert.That(OmniProfilerCaptureExporter.IsFrameCollectionIncomplete(
                999_999,1_000_000,false),Is.False);
        }
    }
}
