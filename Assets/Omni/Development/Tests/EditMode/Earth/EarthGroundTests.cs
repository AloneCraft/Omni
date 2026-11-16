using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Earth.Editor;
using VirtualGeometry.World;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地球の地表の近景: 地形の細部が海と海岸では 0 で、山地ほど強いこと。同じ引数に同じ値を返すこと。高さの上界を超えないこと。
    /// 地表のシェーダーの細部の周期が、目の位置を丸める格子を割り切ること(割り切らないと、格子をまたぐたびに模様が跳ぶ)。
    /// </summary>
    public sealed class EarthGroundTests{
        private static EarthReliefHeightProvider Relief(float heightMeters){
            const int width=16,rows=8;
            var values=new float[width*rows];
            for(int i=0;i<values.Length;i++){values[i]=heightMeters;}
            return new EarthReliefHeightProvider(new PlanetEquirectangularHeightProvider(values,width,rows,EarthDefinition.RadiusMeters));
        }

        private static void Direction(double latitude,double longitude,out double x,out double y,out double z)=>EarthDefinition.Direction(latitude,longitude,out x,out y,out z);

        [Test]
        public void Ocean_HasNoRelief(){
            var relief=Relief(0);
            for(int i=0;i<50;i++){
                Direction(i*1.7-40,i*7.3-170,out double x,out double y,out double z);
                Assert.That(relief.SampleHeightMeters(x,y,z,0),Is.EqualTo(0));
            }
        }

        [Test]
        public void Mountains_AreRougherThanLowlands(){
            var mountain=Relief(3000);
            var lowland=Relief(150);
            double mountainSpread=0,lowlandSpread=0;
            for(int i=0;i<200;i++){
                Direction(10+i*0.0013,20+i*0.0017,out double x,out double y,out double z);
                mountainSpread+=Math.Abs(mountain.SampleHeightMeters(x,y,z,0)-3000);
                lowlandSpread+=Math.Abs(lowland.SampleHeightMeters(x,y,z,0)-150);
            }
            Assert.That(mountainSpread,Is.GreaterThan(0));
            Assert.That(lowlandSpread,Is.GreaterThan(0));
            Assert.That(mountainSpread/lowlandSpread,Is.GreaterThan(3),"山地の起伏は、低い平地より強い");
        }

        [Test]
        public void Relief_IsDeterministic_AndWithinTheBound(){
            var a=Relief(2800);
            var b=Relief(2800);
            for(int i=0;i<100;i++){
                Direction(-30+i*0.37,100+i*0.51,out double x,out double y,out double z);
                double h=a.SampleHeightMeters(x,y,z,i%3==0?0:2.0);
                Assert.That(b.SampleHeightMeters(x,y,z,i%3==0?0:2.0),Is.EqualTo(h));
                Assert.That(Math.Abs(h),Is.LessThanOrEqualTo(a.MaximumAbsoluteHeightMeters));
            }
        }

        [Test]
        public void ReliefWeight_IsZeroAtTheCoast_AndOneInTheMountains(){
            Assert.That(EarthReliefHeightProvider.Weight(0),Is.EqualTo(0));
            Assert.That(EarthReliefHeightProvider.Weight(-50),Is.EqualTo(0));
            Assert.That(EarthReliefHeightProvider.Weight(EarthDefinition.ReliefCoastMeters),Is.EqualTo(EarthDefinition.ReliefLowlandWeight).Within(1e-9));
            Assert.That(EarthReliefHeightProvider.Weight(EarthDefinition.ReliefMountainMeters),Is.EqualTo(1).Within(1e-9));
        }

        // 目の位置の端数は 0 以上・格子未満で、元の値との差は格子のちょうど整数倍。
        [Test]
        public void EyeFraction_StaysWithinTheGrid(){
            foreach(double value in new[]{0.0,1023.999,1024.0,-0.5,6371000.123,-6371000.987,12345678.9}){
                double fraction=EarthSkyRenderer.GridFraction(value);
                Assert.That(fraction,Is.GreaterThanOrEqualTo(0).And.LessThan(EarthSkyRenderer.DetailGridMeters));
                double cells=(value-fraction)/EarthSkyRenderer.DetailGridMeters;
                Assert.That(cells,Is.EqualTo(Math.Round(cells)).Within(1e-6));
            }
        }

        // シェーダーの細部の周期(1,024 m から 4 分の 1 ずつ)が、全て格子を割り切る。
        [Test]
        public void GroundPeriods_DivideTheGrid(){
            string code=File.ReadAllText(EarthSceneBuilder.Folder+"/Shaders/Common/EarthGround.hlsl");
            Match start=Regex.Match(code,@"float period = ([0-9.]+);");
            Match octaves=Regex.Match(code,@"#define EARTH_GROUND_OCTAVES (\d+)");
            Assert.That(start.Success&&octaves.Success,Is.True);
            StringAssert.Contains("period *= 0.25;",code);
            double period=double.Parse(start.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
            for(int i=0;i<int.Parse(octaves.Groups[1].Value);i++){
                double ratio=EarthSkyRenderer.DetailGridMeters/period;
                Assert.That(ratio,Is.EqualTo(Math.Round(ratio)).Within(1e-9),"周期 "+period+" m は格子を割り切らない");
                period*=0.25;
            }
        }
    }
}
