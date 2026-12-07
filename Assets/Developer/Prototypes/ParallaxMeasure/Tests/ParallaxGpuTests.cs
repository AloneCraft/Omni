using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace ParallaxMeasure.Tests{
    /// <summary>
    /// 視差のシェーダーを GPU で実際に描き、CPU の基準(<see cref="ParallaxMath"/>)・解析パスと URP の camera の絵の一致・方式による絵の差を確かめる。
    /// 描かれていること(地面の画素数)を確かめてから比較する。グラフィックスデバイスが無い環境(Null)では Ignore。
    /// </summary>
    public sealed class ParallaxGpuTests{
        const int Layer=31;
        const int W=320,H=180;
        ParallaxBench bench;

        [SetUp]
        public void SetUp(){
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null){Assert.Ignore("No graphics device.");}
            bench=ParallaxBench.CreateTemporary(Layer);
        }

        [TearDown]
        public void TearDown(){bench?.Dispose();bench=null;}

        static int GroundPixels(float[] geom){
            int n=0;
            for(int i=3;i<geom.Length;i+=4){if(geom[i]>0.5f){n++;}}
            return n;
        }

        [Test]
        public void ShaderCompilesAndHasBothPasses(){
            Shader shader=Shader.Find(ParallaxBench.ShaderName);
            Assert.That(shader,Is.Not.Null);
            Assert.That(shader.isSupported,Is.True);
            Assert.That(bench.Material.passCount,Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void OffGeometryHasGroundAndZeroShift(){
            ViewPose pose=ViewPose.Looking(1f,0f,4f,60f,W,H);
            bench.Apply(ParallaxSettings.Default);
            float[] geom=bench.RenderGeometry(pose);
            Assert.That(GroundPixels(geom),Is.GreaterThan(W*H*0.2f),"地面が描かれている");
            for(int i=0;i<geom.Length;i+=4){
                if(geom[i+3]<0.5f){continue;}
                Assert.That(geom[i],Is.EqualTo(0f));
                Assert.That(geom[i+1],Is.EqualTo(0f));
            }
        }

        [Test]
        public void GroundPixelsMatchTheCpuRaycast(){
            // GPU の解析パスが地面と判定した画素と、CPU の光線と面の交点が同じ(向き・画素の中心の規約の一致)。
            foreach(float eye in new[]{0.1f,0.5f,2f}){
                ViewPose pose=ViewPose.Looking(eye,0f,4f,60f,W,H);
                bench.Apply(ParallaxSettings.Default);
                float[] geom=bench.RenderGeometry(pose);
                int mismatches=0;
                for(int y=0;y<H;y++){
                    for(int x=0;x<W;x++){
                        bool gpu=geom[(y*W+x)*4+3]>0.5f;
                        bool cpu=pose.GroundHit(x,y,0f,out _,out float d);
                        if(gpu!=cpu){mismatches++;}
                        else if(gpu&&Mathf.Abs(geom[(y*W+x)*4+2]-d)>1e-3f*Mathf.Max(1f,d)){mismatches++;}
                    }
                }
                Assert.That(mismatches,Is.LessThanOrEqualTo(W),"eye="+eye+": 画素の向きの規約が CPU と GPU で一致する");
            }
        }

        [Test]
        public void GpuShiftMatchesTheCpuReference(){
            foreach(float eye in new[]{0.1f,1f}){
                foreach(ParallaxSettings settings in new[]{
                    ParallaxSettings.Default.With(ParallaxMode.Single,0.1f),
                    ParallaxSettings.Default.With(ParallaxMode.Pom,0.02f)}){
                    ViewPose pose=ViewPose.Looking(eye,0f,4f,60f,W,H);
                    bench.Apply(settings);
                    float[] geom=bench.RenderGeometry(pose);
                    var error=ParallaxStats.OracleError(geom,pose,0f,settings,3);
                    Assert.That(error.count,Is.GreaterThan(500),"eye="+eye+" "+settings.mode+": 比べた画素数");
                    Assert.That(error.p99Mm,Is.LessThan(0.5f),"eye="+eye+" "+settings.mode+": 99% が 0.5 mm 以内");
                }
            }
        }

        [Test]
        public void CameraAndAnalyticPassesDrawTheSamePicture(){
            ViewPose pose=ViewPose.Looking(1f,0f,4f,60f,W,H);
            bench.Apply(ParallaxSettings.Default);
            Color32[] camera=bench.CaptureCamera(pose);
            float[] analytic=bench.RenderAnalytic(pose);
            float[] geom=bench.RenderGeometry(pose);
            Assert.That(GroundPixels(geom),Is.GreaterThan(W*H*0.2f));
            Assert.That(ParallaxSweep.CountDrawn(camera,geom),Is.GreaterThanOrEqualTo(ParallaxSweep.MinDrawnFraction*GroundPixels(geom)),"URP の camera が地面の色を描いている(真っ黒・背景色ではない)");
            double sum=0;int n=0;
            for(int y=1;y<H-1;y++){
                for(int x=1;x<W-1;x++){
                    if(!ParallaxStats.Interior(geom,W,H,x,y)){continue;}
                    int i=(y*W+x)*4;
                    Color32 c=camera[y*W+x];
                    sum+=(Mathf.Abs(Mathf.Clamp01(analytic[i])*255f-c.r)+Mathf.Abs(Mathf.Clamp01(analytic[i+1])*255f-c.g)+Mathf.Abs(Mathf.Clamp01(analytic[i+2])*255f-c.b))/3f;
                    n++;
                }
            }
            Assert.That(n,Is.GreaterThan(1000));
            Assert.That(sum/n,Is.LessThan(6.0),"URP の camera の絵と解析パスの絵の平均差(0〜255)");
        }

        [Test]
        public void PomChangesThePictureOverOffNearTheEyeAtLowHeight(){
            ViewPose pose=ViewPose.Looking(0.1f,0f,4f,60f,W,H);
            bench.Apply(ParallaxSettings.Default);
            Color32[] off=bench.CaptureCamera(pose);
            float[] geomOff=bench.RenderGeometry(pose);
            Assert.That(GroundPixels(geomOff),Is.GreaterThan(W*H*ParallaxSweep.MinGroundFraction),"地面が画面に写る");
            Assert.That(ParallaxSweep.CountDrawn(off,geomOff),Is.GreaterThanOrEqualTo(ParallaxSweep.MinDrawnFraction*GroundPixels(geomOff)),"Off の地面が描かれている");
            bench.Apply(ParallaxSettings.Default.With(ParallaxMode.Pom,0.02f));
            Color32[] on=bench.CaptureCamera(pose);
            float[] geomOn=bench.RenderGeometry(pose);
            BandStats[] bands=ParallaxStats.Summarize(geomOn,pose,off,on,ParallaxStats.DefaultEdges);
            float shiftMax=0f;
            foreach(BandStats b in bands){shiftMax=Mathf.Max(shiftMax,b.shiftMaxCm);}
            Assert.That(shiftMax,Is.GreaterThan(0.5f),"目の高さ 0.1 m では視差のずれが 5 mm を超える所がある");
            bool anyDiff=false;
            foreach(BandStats b in bands){if(b.diffCount>0&&b.diffMean>0.5f){anyDiff=true;}}
            Assert.That(anyDiff,Is.True,"絵にも差が出る");
        }
    }
}
