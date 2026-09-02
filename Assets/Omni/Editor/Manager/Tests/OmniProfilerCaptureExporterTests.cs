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

        /// <summary>
        /// depth-firstで並ぶProfilerサンプルから、対象サンプルの親経路を正しく復元します。
        /// </summary>
        [Test]
        public void ProfilerSamplePathTracker_TracksNestedAndSiblingPaths(){
            var tracker=new ProfilerSamplePathTracker();

            Assert.That(tracker.Visit(0,"PlayerLoop",5,false),Is.Null);
            Assert.That(tracker.Visit(1,"Update",2,false),Is.Null);
            Assert.That(
                tracker.Visit(2,"GC.Alloc",0,true),
                Is.EqualTo("PlayerLoop > Update > GC.Alloc"));
            Assert.That(tracker.Visit(3,"Nested",0,false),Is.Null);
            Assert.That(tracker.Visit(4,"LateUpdate",1,false),Is.Null);
            Assert.That(
                tracker.Visit(5,"GC.Alloc",0,true),
                Is.EqualTo("PlayerLoop > LateUpdate > GC.Alloc"));
            Assert.That(
                tracker.Visit(6,"Outside",0,true),
                Is.EqualTo("Outside"));
        }

        /// <summary>
        /// allocation path集計は件数とbyte数を同時に保持し、総byte数順で返します。
        /// </summary>
        [Test]
        public void ProfilerAllocationPathAggregator_SortsByTotalBytes(){
            var aggregator=new ProfilerAllocationPathAggregator();
            aggregator.Add("PlayerLoop > A > GC.Alloc",16,true);
            aggregator.Add("PlayerLoop > A > GC.Alloc",32,true);
            aggregator.Add("PlayerLoop > B > GC.Alloc",64,true);

            var result=aggregator.Build(ProfilerCaptureDataScope.RuntimeOnly);

            Assert.That(result.Count,Is.EqualTo(2));
            Assert.That(result[0].Path,Does.Contain("B"));
            Assert.That(result[0].SampleCount,Is.EqualTo(1));
            Assert.That(result[0].TotalBytes,Is.EqualTo(64));
            Assert.That(result[1].SampleCount,Is.EqualTo(2));
            Assert.That(result[1].TotalBytes,Is.EqualTo(48));
        }
    }
}
