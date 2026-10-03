using System;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>メガキャニオンの段丘（AsteriaLayout.CanyonDepthBelowRim）と経路（CanyonPoint）が、寸法表と設計図 S07 の約束どおりであることを確かめます。</summary>
    public sealed class AsteriaCanyonTests{
        private AsteriaLayout layout;

        [SetUp]
        public void Load(){
            this.layout=new AsteriaLayout(AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath)));
        }

        /// <summary>段の数・高さ・奥行きは寸法表から: 深さ 5,000 m ÷ 250 m = 20 段、(10,000 − 2,000) ÷ 20 = 400 m。</summary>
        [Test]
        public void TerraceDimensionsFollowTheTable(){
            Assert.That(this.layout.CanyonSteps,Is.EqualTo(20));
            Assert.That(this.layout.CanyonStep,Is.EqualTo(250));
            Assert.That(this.layout.CanyonRun,Is.EqualTo(400).Within(1e-9));
        }

        /// <summary>最も細かいメッシュでは、縁で最初の段が下がり、段の上は一定、谷底は 5,000 m。</summary>
        [Test]
        public void FineMeshHasFlatTreadsAndSteepRisers(){
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun;
            Assert.That(this.layout.CanyonDepthBelowRim(half+1,0),Is.EqualTo(0),"縁の外");
            for(int k=0;k<this.layout.CanyonSteps;k++){
                // 段の壁（水平の幅 8 m）を越えた踏み面の中ほどと奥
                Assert.That(this.layout.CanyonDepthBelowRim(half-k*run-AsteriaLayout.CanyonRiserWidth-1,0),Is.EqualTo(250*(k+1)).Within(1e-9),"段 "+k+" の手前");
                Assert.That(this.layout.CanyonDepthBelowRim(half-(k+1)*run+1,0),Is.EqualTo(250*(k+1)).Within(1e-9),"段 "+k+" の奥");
            }
            Assert.That(this.layout.CanyonDepthBelowRim(0,0),Is.EqualTo(5000),"谷底の中心");
            Assert.That(this.layout.CanyonDepthBelowRim(this.layout.CanyonFloorHalfWidth-1,0),Is.EqualTo(5000),"谷底の縁");
        }

        /// <summary>段の深さは中心へ向かって減らず、細かいメッシュでも 1 m あたりの変化は段の壁の傾き（約 1.5 × 250 / 8）を超えない（段の壁も連続）。</summary>
        /// <remarks>間隔 20 m なら段の壁の幅は 160 m（間隔の 8 倍）で、1 m あたりの変化は 1.5 × 250 / 160 以下。</remarks>
        [Test]
        public void DepthIsContinuousAndMonotonic([Values(0.0,2.0,20.0,90.0)]double spacing){
            double previous=0;
            for(double d=this.layout.CanyonHalfWidth+10;d>=0;d-=1){
                double depth=this.layout.CanyonDepthBelowRim(d,spacing);
                Assert.That(depth,Is.GreaterThanOrEqualTo(previous-1e-9),"d = "+d);
                Assert.That(depth-previous,Is.LessThan(1.5*250/AsteriaLayout.CanyonRiserWidth+1e-6),"d = "+d);
                previous=depth;
            }
        }

        /// <summary>メッシュの間隔が段の奥行きの 1/8（50 m）より粗いと、段の縁を結ぶ一様な斜面（設計の平均の断面）になる。</summary>
        [Test]
        public void CoarseMeshIsTheUniformSlope([Values(50.0,1000.0)]double spacing){
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun;
            foreach(double fromRim in new[]{1.0,150.0,1000.0,4321.0,7999.0}){
                Assert.That(this.layout.CanyonDepthBelowRim(half-fromRim,spacing),Is.EqualTo(250*fromRim/run).Within(1e-9),"縁から "+fromRim+" m");
            }
            Assert.That(this.layout.CanyonDepthBelowRim(100,spacing),Is.EqualTo(5000));
        }

        /// <summary>経路の点は、始点・終点が寸法表の緯度・経度で、途中の点も中心線の上（距離 0）にあり、接線は経路に沿う。</summary>
        [Test]
        public void PathPointsLieOnTheCenterLine(){
            AsteriaLayout.ArcEnds[] arcs=this.layout.CanyonArcs;
            this.layout.CanyonPoint(0,out double x0,out double y0,out double z0,out _,out _,out _);
            Assert.That(Distance(x0,y0,z0,arcs[0].Ax,arcs[0].Ay,arcs[0].Az),Is.LessThan(0.01));
            double length=this.layout.CanyonLength;
            this.layout.CanyonPoint(length,out double x1,out double y1,out double z1,out _,out _,out _);
            AsteriaLayout.ArcEnds last=arcs[arcs.Length-1];
            Assert.That(Distance(x1,y1,z1,last.Bx,last.By,last.Bz),Is.LessThan(0.01));
            for(double along=0;along<=length;along+=length/37){
                this.layout.CanyonPoint(along,out double x,out double y,out double z,out double tx,out double ty,out double tz);
                // 弧の端では端点までの角を acos で測るので、許容は 0.5 m
                Assert.That(this.layout.CanyonDistance(x,y,z),Is.LessThan(0.5),"along = "+along);
                // 接線に沿って 100 m 進んだ点も中心線から離れない（接線の向きが違えば数十 m 以上離れる）
                double h=100/this.layout.Radius;
                Assert.That(this.layout.CanyonDistance(x+tx*h,y+ty*h,z+tz*h),Is.LessThan(0.5),"along = "+along);
            }
            // 経路の長さは数百 km（設計の目安 約 600 km）
            Assert.That(length,Is.InRange(400000,800000));
        }

        /// <summary>2 つの単位方向の間の弦の長さ（m）。acos は近い点で精度が落ちる（1 − 1e-16 で約 0.1 m）ので弦で測ります。</summary>
        private double Distance(double ax,double ay,double az,double bx,double by,double bz){
            double dx=ax-bx,dy=ay-by,dz=az-bz;
            return Math.Sqrt(dx*dx+dy*dy+dz*dz)*this.layout.Radius;
        }
    }
}
