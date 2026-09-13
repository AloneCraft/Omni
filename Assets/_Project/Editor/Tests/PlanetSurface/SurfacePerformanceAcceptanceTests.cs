using System.Reflection;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    public sealed class SurfacePerformanceAcceptanceTests{
        [Test]
        public void Acceptance_CompletesAtExactlyOneThousandPassingFrames(){
            var profile=SurfaceQualityProfile.Windows();
            var acceptance=new SurfacePerformanceAcceptance(profile,1920,1080,true);
            for(int i=0;i<SurfacePerformanceAcceptance.RequiredFrameCount-1;i++){
                Assert.That(acceptance.AddFrame(1.0/60,1.5,120_000_000,160_000_000,true),Is.False);
            }
            Assert.That(acceptance.TryGetResult(out _),Is.False);
            Assert.That(acceptance.AddFrame(1.0/60,2.0,121_000_000,161_000_000,true),Is.True);
            Assert.That(acceptance.TryGetResult(out var result),Is.True);
            Assert.That(result.FrameCount,Is.EqualTo(1000));
            Assert.That(result.AverageFramesPerSecond,Is.EqualTo(60).Within(0.001));
            Assert.That(result.MaximumUpdateMilliseconds,Is.EqualTo(2));
            Assert.That(result.PeakCpuBytes,Is.EqualTo(121_000_000));
            Assert.That(result.PeakGpuBytes,Is.EqualTo(161_000_000));
            Assert.That(result.Passed,Is.True);
            Assert.That(acceptance.AddFrame(1.0/10,100,1,1,false),Is.False,"完成結果を後続frameで変更しないこと。");
        }

        [Test]
        public void Acceptance_FailsAnyUpdateBudgetMemoryResolutionOrFrameRateViolation(){
            var profile=SurfaceQualityProfile.WebGpu();
            var acceptance=new SurfacePerformanceAcceptance(profile,1280,720,false);
            for(int i=0;i<SurfacePerformanceAcceptance.RequiredFrameCount;i++){
                double update=i==500?2.001:1;
                acceptance.AddFrame(1.0/20,update,profile.CpuBudgetBytes+1,profile.GpuBudgetBytes+1,false);
            }
            Assert.That(acceptance.TryGetResult(out var result),Is.True);
            Assert.That(result.OverBudgetFrameCount,Is.EqualTo(1));
            Assert.That(result.ResolutionPassed,Is.False);
            Assert.That(result.FrameRatePassed,Is.False);
            Assert.That(result.UpdateBudgetPassed,Is.False);
            Assert.That(result.MemoryPassed,Is.False);
            Assert.That(result.StaticBudgetPassed,Is.False);
            Assert.That(result.Passed,Is.False);
        }

        [Test]
        public void WebQuery_EnablesAcceptanceOnlyForExplicitTrueFlag(){
            MethodInfo method=typeof(MoonSurfaceVerification).GetMethod("HasQueryFlag",
                BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(method,Is.Not.Null);
            Assert.That((bool)method.Invoke(null,new object[]{"http://127.0.0.1/?surface-acceptance=1","surface-acceptance"}),Is.True);
            Assert.That((bool)method.Invoke(null,new object[]{"http://127.0.0.1/?x=1&surface-acceptance=true","surface-acceptance"}),Is.True);
            Assert.That((bool)method.Invoke(null,new object[]{"http://127.0.0.1/?surface-acceptance=0","surface-acceptance"}),Is.False);
            Assert.That((bool)method.Invoke(null,new object[]{"http://127.0.0.1/","surface-acceptance"}),Is.False);
        }
    }
}
