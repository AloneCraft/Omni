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
                // 目の前で見上げる: カメラの高さは規模の 0.1〜0.4 倍、俯角は浅い(爆発の壁が画面に入る)。
                Earth2FlightPath.Pose pose=Earth2FlightPath.Evaluate(Earth2Cinematic.Keys,shots[i][0]);
                Assert.GreaterOrEqual(pose.AltitudeMeters,shots[i][1]*0.1,"カメラが規模より低すぎる: "+i);
                Assert.LessOrEqual(pose.AltitudeMeters,shots[i][1]*0.4,"カメラが規模より高すぎる(遠い): "+i);
                Assert.GreaterOrEqual(pose.Pitch,-15.0,"俯角が深すぎて、立ち上がる雲が画面に入らない: "+i);
            }
            Assert.AreEqual(1.0,Earth2GiantBeam.TimeScale(1000),1e-9,"1 km は 1 秒の単位");
            Assert.AreEqual(System.Math.Pow(1000.0,0.4),Earth2GiantBeam.TimeScale(1.0e6),1e-9,"1,000 km は規模の 0.4 乗");
        }

        [Test]
        public void BeamLinesAreCloseButCameraNeverFliesIntoThem(){
            double[][] shots=Earth2Cinematic.Shots;
            for(int i=0;i<shots.Length;i++){
                double scale=shots[i][1],distance=Earth2Cinematic.ShotDistance(i);
                // 目の前: 道筋までの距離は規模の 1.2 倍以内(画面の幅いっぱいに広がる)。
                Assert.LessOrEqual(distance,scale*1.2,"道筋が遠すぎる: "+i+" distance="+distance);
                // 雲が見えている間、カメラは道筋へ規模の 0.4 倍より近づかない。
                double end=shots[i][0]+Earth2Cinematic.ShotVisibleUnits*Earth2GiantBeam.TimeScale(scale);
                double closest=distance-Earth2Cinematic.TravelAlongHeading(shots[i][0],end);
                Assert.GreaterOrEqual(closest,scale*0.4,"カメラが爆発へ突っ込む: "+i+" closest="+closest);
            }
        }

        [Test]
        public void ResumeBlendKeepsBothEndsAndTakesShortestTurn(){
            double[] manual={46.0,179.0,500.0,170.0,-10.0};
            double[] path={47.0,-179.0,5000.0,-170.0,-20.0};
            double[] start=Earth2Cinematic.BlendPose(manual,path,0.0),end=Earth2Cinematic.BlendPose(manual,path,1.0),mid=Earth2Cinematic.BlendPose(manual,path,0.5);
            for(int k=0;k<5;k++){Assert.AreEqual(manual[k],start[k],1e-9,"始まりは手で動かした姿勢 "+k);}
            Assert.AreEqual(47.0,end[0],1e-9);Assert.AreEqual(5000.0,end[2],1e-6);Assert.AreEqual(-20.0,end[4],1e-9);
            Assert.AreEqual(181.0,end[1],1e-9,"経度は日付変更線をまたいで近い回り");
            Assert.AreEqual(190.0,end[3],1e-9,"向きは近い回り(170 → 190 = -170)");
            Assert.AreEqual(180.0,mid[3],1e-9);
            Assert.AreEqual(System.Math.Sqrt(500.0*5000.0),mid[2],1e-6,"高さは比で移す");
        }

        [Test]
        public void RainOffsetWrapsIntoBox(){
            UnityEngine.Vector3 o=Earth2Precipitation.WrapOffset(new UnityEngine.Vector3(-1.0f,95.0f,125.0f));
            float span=(float)(2.0*Earth2Precipitation.BoxRadiusMeters),height=(float)Earth2Precipitation.BoxHeightMeters;
            Assert.AreEqual(span-1.0f,o.x,1e-4f);Assert.AreEqual(95.0f-3*height,o.y,1e-4f);Assert.AreEqual(125.0f-2*span,o.z,1e-4f);
        }

        [Test]
        public void BeamScaleTimeUnits(){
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
