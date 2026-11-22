using NUnit.Framework;

namespace Omni.Earth2.Tests{
    /// <summary>脚本つきの飛行(<see cref="Earth2Cinematic"/>)の点が、飛びも急変もせず、天候の強さが範囲に収まることを確かめる。</summary>
    public sealed class Earth2CinematicTests{
        [Test]
        public void KeysAreOrderedAndHeadingsAreContinuous(){
            double[][] keys=Earth2Cinematic.Keys;
            for(int i=1;i<keys.Length;i++){
                Assert.Greater(keys[i][0],keys[i-1][0],"時刻が増えない点: "+i);
                Assert.LessOrEqual(System.Math.Abs(keys[i][4]-keys[i-1][4]),180.0,"向きの差が 180 度を超える点: "+i);
                Assert.GreaterOrEqual(keys[i][6],0.0);Assert.LessOrEqual(keys[i][6],1.0);
            }
            Assert.AreEqual(0.0,keys[0][0]);
            Assert.AreEqual(0.0,keys[0][6],"始まりは晴れ(惑星の全体が見える)");
            // 降りる間(第三幕の終わりまで)は晴れのまま。雲は着陸後の移動中に湧く。
            foreach(double[] key in keys){if(key[0]<=Earth2Cinematic.Acts[3].Start){Assert.AreEqual(0.0,key[6],"降下の間に天候が出ている t="+key[0]);}}
        }

        [Test]
        public void ActsAreInKeyRangeAndOrdered(){
            for(int i=1;i<Earth2Cinematic.Acts.Length;i++){Assert.Greater(Earth2Cinematic.Acts[i].Start,Earth2Cinematic.Acts[i-1].Start);}
            Assert.Less(Earth2Cinematic.Acts[Earth2Cinematic.Acts.Length-1].Start,Earth2Cinematic.Duration);
        }

        [Test]
        public void StrikesAreOrderedAndFallInStormActs(){
            double[][] strikes=Earth2Cinematic.Strikes;
            double stormStart=Earth2Cinematic.Acts[4].Start,stormEnd=Earth2Cinematic.Acts[5].Start;
            int inAct4=0;
            for(int i=0;i<strikes.Length;i++){
                if(i>0){Assert.Greater(strikes[i][0],strikes[i-1][0]);}
                Assert.GreaterOrEqual(strikes[i][1],Earth2Lightning.MinimumDistanceMeters*0.5);
                Assert.LessOrEqual(strikes[i][1],Earth2Lightning.MaximumDistanceMeters);
                Assert.Greater(Earth2Cinematic.IntensityAt(strikes[i][0]),0.8,"嵐が弱い時刻に雷: "+strikes[i][0]);
                if(strikes[i][0]>=stormStart&&strikes[i][0]<stormEnd){inAct4++;}
            }
            Assert.GreaterOrEqual(inAct4,5,"嵐の幕の雷が少ない");
        }

        [Test]
        public void BeamShotsGoFromLargeToSmallAndMatchCameraHeight(){
            double[][] shots=Earth2Cinematic.Shots;
            for(int i=0;i<shots.Length;i++){
                if(i>0){
                    Assert.Greater(shots[i][0],shots[i-1][0],"撃つ時刻が増えない: "+i);
                    Assert.Less(shots[i][1],shots[i-1][1],"規模が小さくならない: "+i);
                    Assert.Greater(Earth2GiantBeam.TimeScale(shots[i-1][1]),Earth2GiantBeam.TimeScale(shots[i][1]),"規模が大きいほどゆっくり");
                }
                double altitude=Earth2FlightPath.Evaluate(Earth2Cinematic.Keys,shots[i][0]).AltitudeMeters;
                Assert.GreaterOrEqual(altitude,shots[i][1]*0.5,"カメラが規模より低すぎる: "+i);
                Assert.LessOrEqual(altitude,shots[i][1]*4.0,"カメラが規模より遠すぎる: "+i);
            }
            Assert.AreEqual(1.0,Earth2GiantBeam.TimeScale(1000),1e-9,"1 km は 1 秒の単位");
            Assert.AreEqual(System.Math.Pow(1000.0,0.4),Earth2GiantBeam.TimeScale(1.0e6),1e-9,"1,000 km は規模の 0.4 乗");
        }

        [Test]
        public void MotionIsSmoothAtTenthOfSecond(){
            double step=0.1;
            Earth2FlightPath.Pose previous=Earth2FlightPath.Evaluate(Earth2Cinematic.Keys,0.0);
            double previousIntensity=Earth2Cinematic.IntensityAt(0.0);
            for(double t=step;t<=Earth2Cinematic.Duration;t+=step){
                Earth2FlightPath.Pose p=Earth2FlightPath.Evaluate(Earth2Cinematic.Keys,t);
                Assert.Less(p.AltitudeMeters/previous.AltitudeMeters,1.4,"高さが急に上がる t="+t);
                Assert.Greater(p.AltitudeMeters/previous.AltitudeMeters,1.0/1.4,"高さが急に下がる t="+t);
                Assert.Less(System.Math.Abs(p.Heading-previous.Heading),5.0,"向きが急に変わる t="+t);
                Assert.Less(System.Math.Abs(p.Pitch-previous.Pitch),5.0,"俯角が急に変わる t="+t);
                double intensity=Earth2Cinematic.IntensityAt(t);
                Assert.Less(System.Math.Abs(intensity-previousIntensity),0.08,"天候が急に変わる t="+t);
                previous=p;previousIntensity=intensity;
            }
        }
    }
}
