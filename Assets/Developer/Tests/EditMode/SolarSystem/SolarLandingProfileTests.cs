using System.Collections.Generic;
using NUnit.Framework;
using Omni.SolarSystem.Editor;

namespace Omni.SolarSystem.Tests{
    /// <summary>着陸計測の集計が、遅れを「待ち」「速度率で遅い」「停止」に分けて数えることを検査する。</summary>
    public sealed class SolarLandingProfileTests{
        [Test]
        public void DelaysAreSplitIntoWaitingRateLimitedAndStalls(){
            var frames=new List<SolarLandingFrame>{
                new SolarLandingFrame(.1,.1,false),   // 予定どおり
                new SolarLandingFrame(.1,0,true),     // 生成待ちで停止
                new SolarLandingFrame(.1,0,true),
                new SolarLandingFrame(.1,.04,false),  // 待っていないのに遅い
                new SolarLandingFrame(.1,.1,false),
            };
            var summary=SolarLandingSummary.From(frames,cellsBuilt:10,workerSeconds:2,workerCount:4);
            Assert.AreEqual(.5,summary.wallSeconds,1e-12);
            Assert.AreEqual(.24,summary.pathSeconds,1e-12);
            Assert.AreEqual(2,summary.waitFrames);
            Assert.AreEqual(1,summary.rateLimitedFrames);
            Assert.AreEqual(.06,summary.rateLostSeconds,1e-12);
            Assert.AreEqual(.2,summary.maxStallSeconds,1e-12);
            Assert.AreEqual(200,summary.workerMsPerCell,1e-9);
            Assert.AreEqual(.5,summary.generationLowerBoundSeconds,1e-12);
        }
        [Test]
        public void FramePercentilesInterpolateBetweenSortedFrames(){
            var frames=new List<SolarLandingFrame>();
            for(int i=1;i<=5;i++)frames.Add(new SolarLandingFrame(i*.01,i*.01,false));
            var summary=SolarLandingSummary.From(frames,0,0,1);
            Assert.AreEqual(30,summary.frameMedianMs,1e-9);
            Assert.AreEqual(48,summary.frameP95Ms,1e-9);
            Assert.AreEqual(0,summary.rateLimitedFrames);
        }
    }
}
