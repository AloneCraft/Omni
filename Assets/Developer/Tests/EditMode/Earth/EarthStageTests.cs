using NUnit.Framework;
using UnityEngine;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地球の大気と雲の VO の段: 画素の大きさだけで選ぶこと、降りるときは上がる一方・昇るときは下がる一方であること、
    /// 段の境で行き来しないこと、重みが決まった速さでしか動かないこと、描けない立体の雲を混ぜないこと、予算に収まる解像度を選ぶこと。
    /// </summary>
    public sealed class EarthStageTests{
        private const double Fov=55*Mathf.Deg2Rad,ScreenHeight=720,AtmosphereKm=100;
        private const double RadiusKm=6371.0;

        private static void Measure(double altitudeKm,out double earthPixels,out double kmPixels){
            EarthSkyRenderer.MeasurePixels(RadiusKm+altitudeKm,Fov,ScreenHeight,AtmosphereKm,out earthPixels,out kmPixels);
        }

        private static double[] Altitudes(){
            var list=new System.Collections.Generic.List<double>();
            for(double a=1.0e7;a>=1.0;a/=1.1){list.Add(a);}
            return list.ToArray();
        }

        [Test]
        public void Descending_OnlyRaisesTheStages_AndAscending_OnlyLowersThem(){
            var stages=new EarthCameraStages();
            int atmosphere=-1,cloud=-1;
            foreach(double altitude in Altitudes()){
                Measure(altitude,out double earthPixels,out double kmPixels);
                stages.Update(earthPixels,kmPixels,true,1f);
                Assert.That(stages.AtmosphereLevel,Is.GreaterThanOrEqualTo(atmosphere),"降りる途中で大気の段が下がった: "+altitude+" km");
                Assert.That(stages.CloudLevel,Is.GreaterThanOrEqualTo(cloud),"降りる途中で雲の段が下がった: "+altitude+" km");
                atmosphere=stages.AtmosphereLevel;cloud=stages.CloudLevel;
            }
            Assert.That(atmosphere,Is.EqualTo(1));
            Assert.That(cloud,Is.EqualTo(1));
            double[] up=Altitudes();
            System.Array.Reverse(up);
            foreach(double altitude in up){
                Measure(altitude,out double earthPixels,out double kmPixels);
                stages.Update(earthPixels,kmPixels,true,1f);
                Assert.That(stages.AtmosphereLevel,Is.LessThanOrEqualTo(atmosphere),"昇る途中で大気の段が上がった: "+altitude+" km");
                Assert.That(stages.CloudLevel,Is.LessThanOrEqualTo(cloud),"昇る途中で雲の段が上がった: "+altitude+" km");
                atmosphere=stages.AtmosphereLevel;cloud=stages.CloudLevel;
            }
            Assert.That(atmosphere,Is.EqualTo(0));
            Assert.That(cloud,Is.EqualTo(0));
        }

        // 軌道(400 km)は立体、全球(20,000 km)は殻、雲の層の中は立体。
        [Test]
        public void Stages_AtTypicalAltitudes(){
            Assert.That(Ideal(400).CloudLevel,Is.EqualTo(1));
            Assert.That(Ideal(5).CloudLevel,Is.EqualTo(1));
            Assert.That(Ideal(20000).CloudLevel,Is.EqualTo(0));
            Assert.That(Ideal(20000).AtmosphereLevel,Is.EqualTo(1));
        }

        private static EarthCameraStages Ideal(double altitudeKm){
            var stages=new EarthCameraStages();
            Measure(altitudeKm,out double earthPixels,out double kmPixels);
            stages.Update(earthPixels,kmPixels,true,0f);
            return stages;
        }

        // 境の前後を ±5% で行き来しても、段は替わらない(ヒステリシス 1.25)。
        [Test]
        public void Boundary_DoesNotFlicker(){
            var stages=new EarthCameraStages();
            stages.Update(1e9,EarthCameraStages.CloudVolumeEnterPixels*1.3,true,0f);
            Assert.That(stages.CloudLevel,Is.EqualTo(1));
            for(int i=0;i<20;i++){
                double kmPixels=EarthCameraStages.CloudVolumeEnterPixels*(i%2==0?0.95:1.05);
                stages.Update(1e9,kmPixels,true,0.1f);
                Assert.That(stages.CloudLevel,Is.EqualTo(1));
            }
            Assert.That(stages.Transitions,Is.EqualTo(0));
        }

        // 重みは 1 フレームに deltaSeconds ÷ FadeSeconds までしか動かない(絵が跳ばない)。
        [Test]
        public void Weights_MoveAtTheFadeRate(){
            var stages=new EarthCameraStages();
            stages.Update(1e9,0.01,true,0f);
            Assert.That(stages.VolumeWeight,Is.EqualTo(0));
            float previous=0;
            int frames=0;
            while(stages.VolumeWeight<1&&frames<100){
                stages.Update(1e9,10,true,0.05f);
                Assert.That(stages.VolumeWeight-previous,Is.LessThanOrEqualTo(0.05f/EarthCameraStages.FadeSeconds+1e-6f));
                previous=stages.VolumeWeight;
                frames++;
            }
            Assert.That(frames,Is.InRange(10,11));
        }

        // 立体の雲を描けなくなったら、すぐ殻へ戻す(描けない絵を混ぜない)。
        [Test]
        public void VolumeNotReady_FallsBackToTheShellAtOnce(){
            var stages=new EarthCameraStages();
            stages.Update(1e9,10,true,0f);
            Assert.That(stages.VolumeWeight,Is.EqualTo(1));
            stages.Update(1e9,10,false,0.01f);
            Assert.That(stages.CloudLevel,Is.EqualTo(0));
            Assert.That(stages.VolumeWeight,Is.EqualTo(0));
        }

        [Test]
        public void CloudPlan_FitsTheBudget(){
            long noise=128L*128*128*4*8/7;
            EarthSkyRenderer.CloudPlan full=EarthSkyRenderer.PlanCloud(1920,1080,noise);
            Assert.That(full.Fits,Is.True);
            Assert.That(full.Divisor,Is.EqualTo(2));
            EarthSkyRenderer.CloudPlan large=EarthSkyRenderer.PlanCloud(7680,4320,noise);
            Assert.That(large.Fits,Is.True);
            Assert.That(large.Divisor,Is.GreaterThan(2));
            Assert.That(large.Bytes+noise,Is.LessThanOrEqualTo(EarthSkyRenderer.CloudBudgetBytes));
            Assert.That(EarthSkyRenderer.PlanCloud(7680,4320,EarthSkyRenderer.CloudBudgetBytes).Fits,Is.False);
        }
    }
}
