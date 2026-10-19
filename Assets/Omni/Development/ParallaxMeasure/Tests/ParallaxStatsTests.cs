using NUnit.Framework;
using UnityEngine;

namespace ParallaxMeasure.Tests{
    /// <summary>集計(距離の帯、縁の除外、視点移動のずれ)を、GPU を使わず合成データで確かめる。</summary>
    public sealed class ParallaxStatsTests{
        const int W=64,H=36;

        static float[] Geometry(ViewPose pose,System.Func<int,int,Vector2> shift){
            var data=new float[pose.width*pose.height*4];
            for(int y=0;y<pose.height;y++){
                for(int x=0;x<pose.width;x++){
                    int i=(y*pose.width+x)*4;
                    if(!pose.GroundHit(x,y,0f,out _,out float distance)){continue;}
                    Vector2 s=shift(x,y);
                    data[i]=s.x;data[i+1]=s.y;data[i+2]=distance;data[i+3]=1f;
                }
            }
            return data;
        }

        [Test]
        public void BandOfUsesHalfOpenIntervals(){
            float[] e={1f,2f,4f};
            Assert.That(ParallaxStats.BandOf(0.99f,e),Is.EqualTo(-1));
            Assert.That(ParallaxStats.BandOf(1f,e),Is.EqualTo(0));
            Assert.That(ParallaxStats.BandOf(1.99f,e),Is.EqualTo(0));
            Assert.That(ParallaxStats.BandOf(2f,e),Is.EqualTo(1));
            Assert.That(ParallaxStats.BandOf(4f,e),Is.EqualTo(-1));
        }

        [Test]
        public void ConstantShiftIsReportedInCentimetresPerBand(){
            ViewPose pose=ViewPose.Looking(1f,0f,4f,60f,W,H);
            float[] geom=Geometry(pose,(x,y)=>new Vector2(0.03f,0.04f));
            BandStats[] bands=ParallaxStats.Summarize(geom,pose,null,null,ParallaxStats.DefaultEdges);
            int populated=0;
            foreach(BandStats b in bands){
                if(b.count==0){continue;}
                populated++;
                Assert.That(b.shiftMeanCm,Is.EqualTo(5f).Within(1e-3f));
                Assert.That(b.shiftMaxCm,Is.EqualTo(5f).Within(1e-3f));
                Assert.That(b.footprintCm,Is.GreaterThan(0f));
            }
            Assert.That(populated,Is.GreaterThanOrEqualTo(3),"目の高さ 1 m の視点では、複数の距離の帯に地面が写る");
        }

        [Test]
        public void IdenticalImagesHaveNoDifferenceAndShiftedOnesDo(){
            ViewPose pose=ViewPose.Looking(1f,0f,4f,60f,W,H);
            float[] geom=Geometry(pose,(x,y)=>Vector2.zero);
            var a=new Color32[W*H];var b=new Color32[W*H];
            for(int i=0;i<a.Length;i++){a[i]=new Color32(100,100,100,255);b[i]=new Color32(100,100,100,255);}
            foreach(BandStats s in ParallaxStats.Summarize(geom,pose,a,b,ParallaxStats.DefaultEdges)){
                Assert.That(s.diffMean,Is.EqualTo(0f));
            }
            for(int i=0;i<b.Length;i++){b[i]=new Color32(120,100,80,255);}
            bool any=false;
            foreach(BandStats s in ParallaxStats.Summarize(geom,pose,a,b,ParallaxStats.DefaultEdges)){
                if(s.diffCount==0){continue;}
                any=true;
                Assert.That(s.diffMean,Is.EqualTo(40f/3f).Within(1e-3f));
                Assert.That(s.diffOver8,Is.EqualTo(1f));
            }
            Assert.That(any);
        }

        [Test]
        public void InteriorExcludesTheEdgeOfTheGround(){
            ViewPose pose=ViewPose.Looking(1f,0f,4f,60f,W,H);
            float[] geom=Geometry(pose,(x,y)=>Vector2.zero);
            // 地面の最上段(地平線の直下)は上の画素が地面でないので縁。
            int top=-1;
            for(int y=H-1;y>=0&&top<0;y--){if(geom[(y*W+W/2)*4+3]>0.5f){top=y;}}
            Assert.That(top,Is.GreaterThan(0));
            Assert.That(ParallaxStats.Interior(geom,W,H,W/2,top),Is.False);
            Assert.That(ParallaxStats.Interior(geom,W,H,W/2,top-3),Is.True);
            Assert.That(ParallaxStats.Interior(geom,W,H,0,top-3),Is.False,"画面の端");
        }

        [Test]
        public void ViewpointMotionIsZeroWhenTheShiftDoesNotDependOnTheEye(){
            ViewPose a=ViewPose.Looking(1f,0f,4f,60f,W,H);
            ViewPose b=a.WithLateral(0.2f);
            float[] ga=Geometry(a,(x,y)=>new Vector2(0.02f,-0.01f));
            float[] gb=Geometry(b,(x,y)=>new Vector2(0.02f,-0.01f));
            int populated=0;
            foreach(BandStats s in ParallaxStats.ViewpointMotion(ga,a,gb,b,0f,ParallaxStats.DefaultEdges)){
                if(s.count==0){continue;}
                populated++;
                Assert.That(s.shiftMaxCm,Is.LessThan(1e-3f));
            }
            Assert.That(populated,Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void ViewpointMotionReportsTheChangeInTheShift(){
            ViewPose a=ViewPose.Looking(1f,0f,4f,60f,W,H);
            ViewPose b=a.WithLateral(0.2f);
            float[] ga=Geometry(a,(x,y)=>new Vector2(0.05f,0f));
            float[] gb=Geometry(b,(x,y)=>new Vector2(0.02f,0f));
            int populated=0;
            foreach(BandStats s in ParallaxStats.ViewpointMotion(ga,a,gb,b,0f,ParallaxStats.DefaultEdges)){
                if(s.count==0){continue;}
                populated++;
                Assert.That(s.shiftMeanCm,Is.EqualTo(3f).Within(1e-3f));
            }
            Assert.That(populated,Is.GreaterThanOrEqualTo(2));
        }
    }
}
