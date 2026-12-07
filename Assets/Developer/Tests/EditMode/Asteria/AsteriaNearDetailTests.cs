using System;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>地面の近接の細部（AsteriaNearDetail、Virtual Object の R3）の位置の約束: 周期で繰り返し、カメラの余りの切り替わりで模様が動かないことを確かめます。</summary>
    public sealed class AsteriaNearDetailTests{
        private const uint Seed=0xA57Eu;

        /// <summary>周期は、すべての格子の大きさの整数倍（周期で割り切れないと、境で模様が食い違う）。</summary>
        [Test]
        public void PeriodIsAMultipleOfEveryCell(){
            foreach(double cell in AsteriaNearDetail.Cells){
                double cells=AsteriaNearDetail.Period/cell;
                Assert.That(cells,Is.EqualTo(Math.Round(cells)),"格子 "+cell);
            }
        }

        /// <summary>余りは [0, 周期) に収まり、負の座標でも、周期ちょうどの座標でも同じ。</summary>
        [Test]
        public void OffsetStaysInsideThePeriod(){
            foreach(double c in new[]{0.0,1.0,4095.999999,4096.0,4096.0000001,-0.0000001,-4096.0,-1e7-0.3,6.5e6+0.3,1e12+0.123}){
                double r=AsteriaNearDetail.Offset(c);
                Assert.That(r,Is.GreaterThanOrEqualTo(0).And.LessThan(AsteriaNearDetail.Period),"座標 "+c);
            }
            Assert.That(AsteriaNearDetail.Offset(4096.0),Is.EqualTo(0));
            Assert.That(AsteriaNearDetail.Offset(6.5e6+0.3),Is.EqualTo(6.5e6+0.3-Math.Floor((6.5e6+0.3)/4096)*4096).Within(1e-9));
        }

        /// <summary>値は [0,1)、同じ入力は同じ値、位置を周期だけずらしても同じ値。</summary>
        [Test]
        public void NoiseIsDeterministicAndPeriodic(){
            var random=new Random(99);
            foreach(double cell in AsteriaNearDetail.Cells){
                for(int i=0;i<300;i++){
                    double x=random.NextDouble()*4096,y=random.NextDouble()*4096,z=random.NextDouble()*4096;
                    double v=AsteriaNearDetail.Noise(x,y,z,cell,Seed);
                    Assert.That(v,Is.GreaterThanOrEqualTo(0).And.LessThan(1),"範囲 格子 "+cell);
                    Assert.That(AsteriaNearDetail.Noise(x,y,z,cell,Seed),Is.EqualTo(v),"決定論");
                    Assert.That(AsteriaNearDetail.Noise(x+4096,y,z,cell,Seed),Is.EqualTo(v).Within(1e-9),"x の周期");
                    Assert.That(AsteriaNearDetail.Noise(x,y-8192,z,cell,Seed),Is.EqualTo(v).Within(1e-9),"y の周期");
                    Assert.That(AsteriaNearDetail.Noise(x,y,z+4096,cell,Seed),Is.EqualTo(v).Within(1e-9),"z の周期");
                }
            }
        }

        /// <summary>
        /// カメラの座標が周期の整数倍だけ変わっても（余りが切り替わっても）、カメラとの相対位置が同じ画素の値は変わらない。
        /// カメラが惑星の半径ほど離れた座標にいても、余りを倍精度で求めれば 30 cm 未満の位置が正しく使える。
        /// </summary>
        [Test]
        public void PatternDoesNotMoveWhenTheCameraCrossesAPeriodBoundary(){
            const double cell=0.25;
            double[] relative={0.37,-1.2,0.05};
            double cx=6500000.123,cy=12.456,cz=-3.789;
            double reference=AsteriaNearDetail.Noise(AsteriaNearDetail.Offset(cx)+relative[0],AsteriaNearDetail.Offset(cy)+relative[1],AsteriaNearDetail.Offset(cz)+relative[2],cell,Seed);
            for(int k=-3;k<=3;k++){
                double v=AsteriaNearDetail.Noise(
                    AsteriaNearDetail.Offset(cx+k*AsteriaNearDetail.Period)+relative[0],
                    AsteriaNearDetail.Offset(cy-k*AsteriaNearDetail.Period)+relative[1],
                    AsteriaNearDetail.Offset(cz+2*k*AsteriaNearDetail.Period)+relative[2],cell,Seed);
                Assert.That(v,Is.EqualTo(reference).Within(1e-6),"k "+k);
            }
        }

        /// <summary>数 mm 動くと値は少しだけ変わる（連続。格子の大きさに対して 1 mm 以下の変化は小さい）。</summary>
        [Test]
        public void NoiseIsContinuous(){
            var random=new Random(5);
            foreach(double cell in AsteriaNearDetail.Cells){
                for(int i=0;i<200;i++){
                    double x=random.NextDouble()*4096,y=random.NextDouble()*4096,z=random.NextDouble()*4096;
                    double a=AsteriaNearDetail.Noise(x,y,z,cell,Seed);
                    double b=AsteriaNearDetail.Noise(x+0.001*cell,y,z,cell,Seed);
                    // 勾配の最大は約 1.5/cell なので 0.001*cell 動いても 0.002 を超えない
                    Assert.That(Math.Abs(a-b),Is.LessThan(0.005),"格子 "+cell);
                }
            }
        }

        /// <summary>平均はおよそ 0.5（色むらの倍率が平均 1 になる前提。遠景で平均へ置き換えても色が変わらない）。</summary>
        [Test]
        public void NoiseMeanIsAboutOneHalf(){
            var random=new Random(31);
            foreach(double cell in AsteriaNearDetail.Cells){
                double sum=0;const int n=20000;
                for(int i=0;i<n;i++){
                    sum+=AsteriaNearDetail.Noise(random.NextDouble()*4096,random.NextDouble()*4096,random.NextDouble()*4096,cell,Seed);
                }
                Assert.That(sum/n,Is.EqualTo(0.5).Within(0.02),"格子 "+cell);
            }
        }
    }
}
