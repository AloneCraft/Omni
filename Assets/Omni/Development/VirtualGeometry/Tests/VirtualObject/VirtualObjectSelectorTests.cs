using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.VirtualObject.Tests{
    /// <summary>Virtual Object の表現の選択（VirtualObjectSelector）が、画素基準・ヒステリシス・準備待ちの約束どおりであることを確かめます。</summary>
    public sealed class VirtualObjectSelectorTests{
        private static VirtualObjectSelector Make()=>new(new[]{4.0,40.0,400.0},1.25);

        [Test]
        public void IdealLevelFollowsThePixelSize(){
            VirtualObjectSelector s=Make();
            Assert.That(s.LevelCount,Is.EqualTo(4));
            Assert.That(s.Ideal(0),Is.EqualTo(0));
            Assert.That(s.Ideal(3.99),Is.EqualTo(0));
            Assert.That(s.Ideal(4),Is.EqualTo(1));
            Assert.That(s.Ideal(399),Is.EqualTo(2));
            Assert.That(s.Ideal(400),Is.EqualTo(3));
            Assert.That(s.Ideal(1e9),Is.EqualTo(3));
            Assert.That(s.Ideal(double.NaN),Is.EqualTo(0));
            Assert.That(s.Ideal(-5),Is.EqualTo(0));
        }

        /// <summary>上がるには enter × hysteresis 以上、下がるには enter ÷ hysteresis 未満が要る。間の大きさでは今の段のまま。</summary>
        [Test]
        public void HysteresisKeepsTheCurrentLevelInsideTheBand(){
            VirtualObjectSelector s=Make();
            Assert.That(s.Select(4.5,0),Is.EqualTo(0),"理想は 1 だが、上がるには 5 以上");
            Assert.That(s.Select(5.0,0),Is.EqualTo(1));
            Assert.That(s.Select(4.5,1),Is.EqualTo(1),"1 にいれば 4.5 でも 1");
            Assert.That(s.Select(3.3,1),Is.EqualTo(1),"下がるには 3.2 未満");
            Assert.That(s.Select(3.19,1),Is.EqualTo(0));
        }

        /// <summary>境の近くで大きさが揺れても、段は 1 回しか変わらない（行き来しない）。</summary>
        [Test]
        public void OscillationAroundABoundaryDoesNotChatter(){
            VirtualObjectSelector s=Make();
            int level=0,changes=0;
            for(int i=0;i<1000;i++){
                double pixels=40*(1+0.1*Math.Sin(i*0.7));
                int next=s.Select(pixels,level);
                if(next!=level){changes++;level=next;}
            }
            Assert.That(changes,Is.LessThanOrEqualTo(1));
        }

        /// <summary>急に近づいたときは複数の段を一度に上がる。準備のできていない段では止まる（その下の段のまま）。</summary>
        [Test]
        public void ClimbsSeveralLevelsButStopsAtAnUnreadyOne(){
            VirtualObjectSelector s=Make();
            Assert.That(s.Select(1000,0),Is.EqualTo(3));
            var asked=new List<int>();
            Assert.That(s.Select(1000,0,l=>{asked.Add(l);return l<=1;}),Is.EqualTo(1),"2 の準備ができていないので 1 で止まる");
            Assert.That(asked,Is.EqualTo(new[]{1,2}),"上の段へ上がる前に、その段の準備だけを問う");
            Assert.That(s.Select(1000,0,_=>false),Is.EqualTo(0),"どの上の段も準備できていない");
        }

        /// <summary>準備待ちは上がるときだけ。下がるときは準備を問わない（遠くなった表現はすぐ捨てられる）。</summary>
        [Test]
        public void DescendingDoesNotWaitForReadiness(){
            VirtualObjectSelector s=Make();
            Assert.That(s.Select(0.1,3,_=>false),Is.EqualTo(0));
        }

        /// <summary>同じ入力は同じ段（状態を持たない）。</summary>
        [Test]
        public void SelectionIsStateless(){
            VirtualObjectSelector s=Make();
            for(int i=0;i<4;i++){Assert.That(s.Select(50,i),Is.EqualTo(s.Select(50,i)));}
        }

        [Test]
        public void ConstructorRejectsBadThresholds(){
            Assert.Throws<ArgumentException>(()=>new VirtualObjectSelector(new[]{4.0,4.0}));
            Assert.Throws<ArgumentException>(()=>new VirtualObjectSelector(new[]{10.0,4.0}));
            Assert.Throws<ArgumentException>(()=>new VirtualObjectSelector(new[]{0.0}));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new VirtualObjectSelector(new[]{4.0},0.9));
            Assert.Throws<ArgumentOutOfRangeException>(()=>Make().Select(1,4));
        }

        /// <summary>
        /// VG の ScreenError と同じ式（長さ × 射影の倍率 ÷ 距離）は tan で画面に写し、ProjectedPixels は角度を視野角で割る（角度に比例）。
        /// 小さい角では前者 = 後者 × (fov/2)/tan(fov/2)。視野角 70° では約 0.87 倍で、この差は仕様（選択の閾値はヒステリシスの幅より小さい）。
        /// </summary>
        [Test]
        public void LinearScreenSizeDiffersFromProjectedPixelsByTheTangentRatio(){
            float fov=70*(float)Math.PI/180;
            float scale=VirtualObjectSelector.ProjectionScale(fov,1080);
            Assert.That(scale,Is.EqualTo(0.5f*1080/(float)Math.Tan(fov*0.5)).Within(1e-3f));
            double ratio=(fov*0.5)/Math.Tan(fov*0.5);
            foreach(double distance in new[]{1000.0,1e5,1e8}){
                double projected=VirtualObjectSelector.ProjectedPixels(2.0,distance,fov,1080);
                float linear=VirtualObjectSelector.LinearScreenSize(4f,(float)distance,scale);
                Assert.That(linear,Is.EqualTo(projected*ratio).Within(projected*0.01),"距離 "+distance);
            }
            Assert.That(VirtualObjectSelector.LinearScreenSize(10f,5f,100f),Is.EqualTo(200f));
        }

        /// <summary>画素の大きさ: 遠いと小さく、近づくと大きくなり、球の中では画面全体（視野角の 180°）。DistanceForPixels は ProjectedPixels の逆。</summary>
        [Test]
        public void ProjectedPixelsAndDistanceAreInverse(){
            double fov=70*Math.PI/180;
            double near=VirtualObjectSelector.ProjectedPixels(2,10,fov,1080);
            double far=VirtualObjectSelector.ProjectedPixels(2,1000,fov,1080);
            Assert.That(near,Is.GreaterThan(far));
            Assert.That(VirtualObjectSelector.ProjectedPixels(2,1,fov,1080),Is.GreaterThan(near),"球の中は最大");
            foreach(double pixels in new[]{1.0,6.0,50.0,500.0}){
                double d=VirtualObjectSelector.DistanceForPixels(4,pixels,fov,1080);
                Assert.That(VirtualObjectSelector.ProjectedPixels(2,d,fov,1080),Is.EqualTo(pixels).Within(1e-9),"画素 "+pixels);
            }
            // 解像度が 2 倍なら同じ画素の大きさになる距離は 2 倍（小さい角で）
            double a=VirtualObjectSelector.DistanceForPixels(0.8,6,fov,1080),b=VirtualObjectSelector.DistanceForPixels(0.8,6,fov,2160);
            Assert.That(b/a,Is.EqualTo(2).Within(0.01));
            Assert.That(VirtualObjectSelector.ProjectedPixels(0,10,fov,1080),Is.EqualTo(0));
            Assert.That(double.IsPositiveInfinity(VirtualObjectSelector.DistanceForPixels(0.8,0,fov,1080)),Is.True);
        }
    }
}
