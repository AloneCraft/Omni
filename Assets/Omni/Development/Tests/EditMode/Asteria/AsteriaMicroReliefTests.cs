using System;
using System.IO;
using NUnit.Framework;
using Omni.PlanetSurface;

namespace Omni.Asteria.Tests{
    /// <summary>地面の微起伏（AsteriaMicroRelief、Virtual Object の R3）が、帯域制限・決定論・範囲・適用区域の約束どおりであることを確かめます。</summary>
    public sealed class AsteriaMicroReliefTests{
        private const double Radius=6500000;
        private const uint Seed=0x3A1Du;

        private AsteriaWorld world;
        private AsteriaLayout layout;
        private AsteriaHeightSource height;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.layout=new AsteriaLayout(this.world);
            this.height=new AsteriaHeightSource(this.world,this.layout);
        }

        /// <summary>頂点間隔が最も長い波長の半分以上なら、どのオクターブも入らず 0（遠景の費用はゼロ）。</summary>
        [Test]
        public void ReturnsZeroWhenTheSpacingIsCoarse(){
            foreach(double spacing in new[]{AsteriaMicroRelief.CoarsestSpacing,10,100,5000,1e6}){
                Assert.That(AsteriaMicroRelief.Sample(0.3,0.5,Math.Sqrt(1-0.34),Radius,spacing,Seed),Is.EqualTo(0),"間隔 "+spacing);
            }
        }

        /// <summary>オクターブの重みは、波長が間隔の 4 倍以上で 1、2 倍以下で 0、その間は単調に減る。</summary>
        [Test]
        public void OctaveWeightFadesBetweenTwoAndFourSpacings(){
            Assert.That(AsteriaMicroRelief.Weight(16,0),Is.EqualTo(1),"間隔 0 は帯域制限なし");
            Assert.That(AsteriaMicroRelief.Weight(16,4),Is.EqualTo(1).Within(1e-12));
            Assert.That(AsteriaMicroRelief.Weight(16,8),Is.EqualTo(0).Within(1e-12));
            Assert.That(AsteriaMicroRelief.Weight(16,32),Is.EqualTo(0));
            double previous=1;
            for(double spacing=4;spacing<=8;spacing+=0.25){
                double w=AsteriaMicroRelief.Weight(16,spacing);
                Assert.That(w,Is.LessThanOrEqualTo(previous+1e-12),"間隔 "+spacing);
                previous=w;
            }
        }

        /// <summary>同じ入力は同じ値（状態を持たない）。値は有限で、全オクターブの振幅の和に収まり、全部が 0 ではない。</summary>
        [Test]
        public void IsDeterministicFiniteAndBounded(){
            double bound=0,amplitude=AsteriaMicroRelief.TopAmplitude;
            for(double w=AsteriaMicroRelief.LongestWavelength;w>=AsteriaMicroRelief.ShortestWavelength;w*=0.5){bound+=amplitude;amplitude*=AsteriaMicroRelief.Persistence;}
            double largest=0;
            var random=new Random(12345);
            for(int i=0;i<2000;i++){
                Direction(random,out double x,out double y,out double z);
                double a=AsteriaMicroRelief.Sample(x,y,z,Radius,0,Seed);
                double b=AsteriaMicroRelief.Sample(x,y,z,Radius,0,Seed);
                Assert.That(a,Is.EqualTo(b),"決定論");
                Assert.That(double.IsFinite(a),Is.True);
                Assert.That(Math.Abs(a),Is.LessThanOrEqualTo(bound+1e-9),"振幅の和");
                largest=Math.Max(largest,Math.Abs(a));
            }
            Assert.That(largest,Is.GreaterThan(0.1),"起伏がある");
        }

        /// <summary>
        /// 間隔 0 は細かいオクターブまで入るので、間隔 4 m（16 m の波長だけ）より、0.1 m 離れた 2 点の差が平均で大きい。
        /// 細かい起伏が間隔で切れていること（帯域制限）と、30 cm 級の細部が入っていることを同時に確かめる。
        /// </summary>
        [Test]
        public void FineOctavesAppearOnlyWhenTheSpacingIsFine(){
            var random=new Random(777);
            double coarse=0,fine=0;
            int n=2000;
            for(int i=0;i<n;i++){
                Direction(random,out double x,out double y,out double z);
                // 地表で 0.1 m 離れた点（接線方向。単位方向を 0.1/半径 だけ動かす）
                double tx=-y,ty=x,tz=0;
                double tl=Math.Sqrt(tx*tx+ty*ty);
                if(tl<1e-6){continue;}
                double step=0.1/Radius;
                double x2=x+tx/tl*step,y2=y+ty/tl*step,z2=z;
                double l2=Math.Sqrt(x2*x2+y2*y2+z2*z2);
                x2/=l2;y2/=l2;z2/=l2;
                coarse+=Math.Abs(AsteriaMicroRelief.Sample(x,y,z,Radius,4,Seed)-AsteriaMicroRelief.Sample(x2,y2,z2,Radius,4,Seed));
                fine+=Math.Abs(AsteriaMicroRelief.Sample(x,y,z,Radius,0,Seed)-AsteriaMicroRelief.Sample(x2,y2,z2,Radius,0,Seed));
            }
            Assert.That(fine,Is.GreaterThan(2*coarse),"間隔 0 の方が 0.1 m の差が大きい");
        }

        /// <summary>均した区域（極の中枢、赤道の環状都市帯）には入らない: 高さが峡谷を掘る前の高さと一致する。</summary>
        [Test]
        public void DoesNotRoughenTheEngineeredAreas(){
            AsteriaFrames.BodyFromLatLon(90,0,out double px,out double py,out double pz);
            AsteriaFrames.BodyFromLatLon(0,0,out double ex,out double ey,out double ez);
            foreach((double x,double y,double z,string name) in new[]{(px,py,pz,"極の中枢"),(ex,ey,ez,"赤道の環状都市帯")}){
                Assert.That(this.InCanyonSlope(x,y,z),Is.False,name+"は峡谷の斜面の外（峡谷を掘る規則は別に働くので比べられない）");
                double carved=this.height.SampleHeightMeters(new SurfaceVector(x,y,z),0);
                double uncarved=this.height.SampleUncarvedHeightMeters(x,y,z);
                Assert.That(carved,Is.EqualTo(uncarved).Within(1e-9),name);
            }
        }

        /// <summary>自然の陸には入る（差が出る点がある）。差は振幅の和に収まり、海と均した区域では出ない（峡谷の斜面は別の規則なので除く）。</summary>
        [Test]
        public void RoughensNaturalLandWithinTheAmplitudeBound(){
            var random=new Random(4242);
            int roughened=0,flat=0;
            const double bound=1.3;
            for(int i=0;i<4000;i++){
                Direction(random,out double x,out double y,out double z);
                if(this.InCanyonSlope(x,y,z)){continue;}
                double difference=this.height.SampleHeightMeters(new SurfaceVector(x,y,z),0)-this.height.SampleUncarvedHeightMeters(x,y,z);
                if(Math.Abs(difference)>1e-9){
                    roughened++;
                    Assert.That(Math.Abs(difference),Is.LessThanOrEqualTo(bound),"微起伏の大きさ");
                }else{
                    flat++;
                }
            }
            Assert.That(roughened,Is.GreaterThan(0),"自然の陸のどこにも微起伏が入っていない");
            Assert.That(flat,Is.GreaterThan(0),"海や均した区域に微起伏が入らない点が無い");
        }

        private bool InCanyonSlope(double bodyX,double bodyY,double bodyZ){
            AsteriaFrames.BodyToLayout(bodyX,bodyY,bodyZ,out double x,out double y,out double z);
            return this.layout.CanyonDistance(x,y,z)<this.layout.CanyonTerrainHalfWidth;
        }

        private static void Direction(Random random,out double x,out double y,out double z){
            double u=random.NextDouble()*2-1,t=random.NextDouble()*2*Math.PI,r=Math.Sqrt(1-u*u);
            x=r*Math.Cos(t);y=r*Math.Sin(t);z=u;
        }
    }
}
