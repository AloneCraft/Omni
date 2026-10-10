using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    public sealed class SurfaceMemoryBudgetTests{
        [TestCase(false,5760,2880,4096,2048,473344)]
        [TestCase(true,2880,1440,2048,1024,473344)]
        public void StandardProfiles_ReserveTheWholeSurfaceBelowBothBudgets(
            bool webGpu,int heightWidth,int heightRows,int albedoWidth,int albedoHeight,long regionalBytes){
            SurfaceQualityProfile profile=webGpu?SurfaceQualityProfile.WebGpu():SurfaceQualityProfile.Windows();
            SurfaceMemoryBudgetEstimate estimate=SurfaceMemoryBudget.EstimateWorstCase(
                profile,6,heightWidth,heightRows,albedoWidth,albedoHeight,regionalBytes,6,true);

            Assert.That(estimate.CpuBytes,Is.GreaterThan((long)heightWidth*heightRows*4),
                "基礎標高だけでなくLOD・法線・岩・補正cacheも合算すること。");
            Assert.That(estimate.GpuBytes,Is.GreaterThan((long)albedoWidth*albedoHeight*4),
                "基礎カラーだけでなくLOD・法線・岩も合算すること。");
            Assert.That(estimate.FitsCpu,Is.True,$"CPU {estimate.CpuBytes}/{estimate.CpuBudgetBytes}");
            Assert.That(estimate.FitsGpu,Is.True,$"GPU {estimate.GpuBytes}/{estimate.GpuBudgetBytes}");
            Assert.That(estimate.Fits,Is.True);
        }

        [Test]
        public void EstimateWorstCase_RejectsAProfileThatOnlyFitsIndividualCaches(){
            SurfaceQualityProfile profile=SurfaceQualityProfile.WebGpu();
            profile.CpuBudgetBytes=24L*1024*1024;
            profile.GpuBudgetBytes=24L*1024*1024;

            SurfaceMemoryBudgetEstimate estimate=SurfaceMemoryBudget.EstimateWorstCase(
                profile,6,2880,1440,2048,1024,473344,6,true);

            Assert.That(estimate.Fits,Is.False);
            Assert.That(estimate.FitsCpu&&estimate.FitsGpu,Is.False);
            Assert.Throws<System.InvalidOperationException>(()=>estimate.ThrowIfExceeded("Moon"));
        }

        [Test]
        public void PatchReservation_IncludesCpuGeometryAndMaximumGpuVertexAttributes(){
            SurfaceMemoryBudget.GetPatchReservation(6,out long cpuBytes,out long gpuBytes);

            int vertices=(6+1)*(6+1)+4*(6+1);
            int indices=6*6*6+6*48;
            Assert.That(cpuBytes,Is.GreaterThan((long)vertices*60+indices*4));
            Assert.That(gpuBytes,Is.GreaterThanOrEqualTo((long)vertices*108+indices*4));
        }
    }
}
