using System;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>巨大な絶対座標をfloat化せず、正本の補正と帯域分離を保つGPU入力の検証です。</summary>
    public sealed class SurfaceDetailPatchRequestTests{
        [Test]
        public void Frame_AllCubeFacesRetainSubMillimetrePositionsAcrossHalo(){
            const double radius=1737400;
            for(int face=0;face<6;face++){
                foreach(int level in new[]{16,20}){
                    int center=1<<(level-1);
                    var frame=new SurfaceDetailPatchFrame(new SurfaceTileKey(face,level,center,center),radius);
                    foreach(float u in new[]{-0.02f,0,0.3f,0.5f,1,1.02f}){
                        foreach(float v in new[]{-0.02f,0,0.4f,1,1.02f}){
                            var delta=frame.RelativePosition(u,v);
                            SurfaceVector actual=frame.Origin+new SurfaceVector(delta.x,delta.y,delta.z);
                            Assert.That((actual-frame.Direction(u,v)*radius).Length,Is.LessThan(0.001),
                                $"face={face}, level={level}, uv=({u},{v})");
                        }
                    }
                }
            }
        }

        [Test]
        public void Request_AdvancesOnePixelAndUsesBoundedCompactInput(){
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,new SurfaceGenerationSettings());
            var request=new SurfaceDetailPatchRequest(source,new SurfaceTileKey(0,20,500000,500000),1737400,256,0.25);
            Assert.That(request.IsComplete,Is.False);
            Assert.That(Marshal.SizeOf<SurfaceDetailBand>(),Is.EqualTo(48));
            int steps=0;
            while(request.Step()){
                steps++;Assert.That(request.CompletedPixels,Is.EqualTo(steps));
            }
            Assert.That(steps,Is.EqualTo(68*68),
                "256²の描画タイルでも滑らかな低周波補正を全67,600点でCPU評価しません。");
            Assert.That(request.InputBytes,Is.LessThan(20000));
            Assert.That(request.InputBytes,Is.EqualTo(68*68*4L+source.BandCount*48L));
            double energy=0;
            foreach(var band in request.Bands){
                Assert.That(band.Parameters.y,Is.InRange(0,1));energy+=band.Parameters.y;
            }
            Assert.That(energy,Is.GreaterThan(0),"残差帯域を全て消して容量だけを減らしてはいけません。");
        }

        [TestCase(256,20,0.25),TestCase(128,19,0.5)]
        public void ProfileInput_RecordsPreparationCostWithoutHidingTotalWork(int resolution,int level,double spacing){
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,new SurfaceGenerationSettings());
            int coordinate=1<<(level-1);
            var request=new SurfaceDetailPatchRequest(source,new SurfaceTileKey(0,level,coordinate,coordinate),
                1737400,resolution,spacing);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(request.Step()){}
            timer.Stop();
            TestContext.WriteLine($"Compact preparation: resolution={resolution}, pixels={request.CompletedPixels}, "+
                $"inputBytes={request.InputBytes}, CPU total ms={timer.Elapsed.TotalMilliseconds:F3}; "+
                "実行時はStepをフレーム予算内で分割する。これはFPSの合格判定ではない。");
            Assert.That(request.InputBytes,Is.LessThan(300000));
        }

        [Test]
        public void Frame_CubeCornersAndWideHaloRetainPositionPrecision(){
            const double radius=1737400;
            for(int face=0;face<6;face++){
                var frame=new SurfaceDetailPatchFrame(new SurfaceTileKey(face,16,65535,65535),radius);
                foreach(float u in new[]{-0.125f,0.25f,0.75f,1.125f}){
                    foreach(float v in new[]{-0.125f,0.25f,0.75f,1.125f}){
                        var delta=frame.RelativePosition(u,v);
                        var actual=frame.Origin+new SurfaceVector(delta.x,delta.y,delta.z);
                        Assert.That((actual-frame.Direction(u,v)*radius).Length,Is.LessThan(0.001));
                    }
                }
            }
        }

        [Test]
        public void Frame_RejectsLargeOrInvalidPatches(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceDetailPatchFrame(new SurfaceTileKey(0,0,0,0),1737400));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceDetailPatchFrame(new SurfaceTileKey(6,20,0,0),1737400));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceDetailPatchFrame(new SurfaceTileKey(0,20,-1,0),1737400));
        }
    }
}
