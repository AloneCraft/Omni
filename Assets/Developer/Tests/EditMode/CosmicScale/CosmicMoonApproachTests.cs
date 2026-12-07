using System;
using NUnit.Framework;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 月へ着地したあとに引く動き（<see cref="CosmicMoonApproach"/> の D）が、桁ごとに一定の速さで続き、途中で桁が飛ばないこと。
    /// SmoothStep の対数補間は中盤が平均の 1.5 倍の速さになり、ボールの足元から月の標準の距離まで（6.7×10⁶ 倍）が一瞬のワープに見えた
    /// （2026-10-18 のユーザーの指摘）。
    /// </summary>
    public sealed class CosmicMoonApproachTests{
        private static double HeightAt(double p){
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.SoccerIndex+p,state);
            return state.MoonHeight;
        }

        [Test]
        public void SegmentIsBuiltFromTheStageSeconds(){
            Assert.That(CosmicMoonApproach.SegmentSeconds,Is.EqualTo(
                CosmicMoonApproach.SecondsA+CosmicMoonApproach.SecondsB+CosmicMoonApproach.SecondsC+CosmicMoonApproach.SecondsD).Within(1e-12));
            Assert.That(CosmicMoonApproach.SecondsD,Is.GreaterThanOrEqualTo(14.0),"引く動きは 14 秒以上（6.7×10⁶ 倍を桁ごとに一定の速さで）");
            Assert.That((1-CosmicMoonApproach.EndC)*CosmicMoonApproach.SegmentSeconds,Is.EqualTo(CosmicMoonApproach.SecondsD).Within(1e-9));
            Assert.That(CosmicMoonApproach.EndA*CosmicMoonApproach.SegmentSeconds,Is.EqualTo(CosmicMoonApproach.SecondsA).Within(1e-9));
        }

        [Test]
        public void PullbackProgressRisesFromZeroToOneWithAShortEaseIn(){
            Assert.That(CosmicMoonApproach.PullbackProgress(0),Is.EqualTo(0).Within(1e-12));
            Assert.That(CosmicMoonApproach.PullbackProgress(1),Is.EqualTo(1).Within(1e-12));
            double previous=0;
            for(int i=1;i<=1000;i++){
                double value=CosmicMoonApproach.PullbackProgress(i/1000.0);
                Assert.That(value,Is.GreaterThanOrEqualTo(previous),"単調に増える（戻らない）");
                previous=value;
            }
            // ease-in: 始めの 1 秒の進みは、一定の速さの 1 秒分（1/D）より小さい。
            double oneSecond=1.0/CosmicMoonApproach.SecondsD;
            Assert.That(CosmicMoonApproach.PullbackProgress(oneSecond),Is.LessThan(oneSecond));
        }

        [Test]
        public void MiddleOfThePullbackHasConstantSpeedInDecadesPerSecond(){
            double a=CosmicMoonApproach.PullbackRampInSeconds/CosmicMoonApproach.SecondsD;
            double b=CosmicMoonApproach.PullbackRampOutSeconds/CosmicMoonApproach.SecondsD;
            double dq=1e-4;
            double reference=(CosmicMoonApproach.PullbackProgress(0.5+dq)-CosmicMoonApproach.PullbackProgress(0.5))/dq;
            for(double q=a+0.01;q<1-b-0.01;q+=0.01){
                double speed=(CosmicMoonApproach.PullbackProgress(q+dq)-CosmicMoonApproach.PullbackProgress(q))/dq;
                Assert.That(speed,Is.EqualTo(reference).Within(1e-6),"一定の速さの区間: q="+q);
            }
            // 平均より大きく速くなる所がない（SmoothStep は最大で 1.5 倍だった）。
            double maximum=0;
            for(double q=0;q<1;q+=0.001){maximum=Math.Max(maximum,(CosmicMoonApproach.PullbackProgress(q+dq)-CosmicMoonApproach.PullbackProgress(q))/dq);}
            Assert.That(maximum,Is.LessThan(1.15),"最大の速さが平均（1）の 1.15 倍を超えない");
        }

        [Test]
        public void CameraHeightGrowsMonotonicallyWithoutDecadeJumps(){
            double start=CosmicMoonApproach.EndC,seconds=CosmicMoonApproach.SecondsD;
            double previous=HeightAt(start+1e-6),first=previous;
            double maximumDecadesPerSecond=0;
            int steps=600;
            double last=previous;
            for(int i=1;i<=steps;i++){
                double p=start+(1-start)*i/steps;
                double height=HeightAt(Math.Min(p,1-1e-9));
                Assert.That(height,Is.GreaterThanOrEqualTo(previous*(1-1e-9)),"高さは戻らない: p="+p);
                double decades=(Math.Log10(height)-Math.Log10(previous))/(seconds/steps);
                maximumDecadesPerSecond=Math.Max(maximumDecadesPerSecond,decades);
                previous=height;last=height;
            }
            double averageDecadesPerSecond=(Math.Log10(last)-Math.Log10(first))/seconds;
            Assert.That(last/first,Is.GreaterThan(1e6),"着地の寄りから月の標準の距離まで引く");
            // 桁ごとの速さの最大が、平均の 1.25 倍以内（ease-in と ease-out の端を含む）。以前は約 1.5 倍で、中盤に 1 秒で 1 桁以上飛んだ。
            Assert.That(maximumDecadesPerSecond,Is.LessThan(averageDecadesPerSecond*1.25));
        }

        /// <summary>
        /// 接地を地形から解くと、着地点は月の平均半径より高い（LOLA で約 2.7 km）。平均半径から高さを測ると、着地の寄り（0.42 m）の次のコマで
        /// 距離が 2.7 km へ跳んだ（論理 near と露出が一緒に跳ぶ）。標高のある着地でも、距離が連続して増えることを確かめる。
        /// </summary>
        [Test]
        public void DistanceIsContinuousWhenTheLandingSiteIsHigherThanTheMeanRadius(){
            try{
                CosmicBallLanding flat=CosmicMoonApproach.DefaultLanding();
                CosmicVector Lift(CosmicVector c,double meters)=>c+c.Normalized*meters;
                CosmicMoonApproach.Landing=new CosmicBallLanding(Lift(flat.Soccer,2708),Lift(flat.Golf,2708));
                double start=CosmicMoonApproach.EndC;
                var state=new CosmicShotState(CosmicCatalog.Count);
                double previous=0;double worst=1;
                for(int i=-40;i<=4000;i++){
                    double p=Math.Min(start+i*(1-start)/4000.0,1-1e-9);
                    CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.SoccerIndex+p,state);
                    Assert.That(state.Distance,Is.GreaterThanOrEqualTo(previous*(1-1e-9)),"距離は戻らない: p="+p);
                    if(previous>0){worst=Math.Max(worst,state.Distance/previous);}
                    previous=state.Distance;
                }
                Assert.That(worst,Is.LessThan(1.05),"1 コマ（D の 1/4000）で距離が 5% を超えて跳ばない（平均半径から測ると 6,000 倍跳んだ）");
            }finally{CosmicMoonApproach.ClearLanding();}
        }

        [Test]
        public void PullbackNotesFollowTheHeightBandsInBothLanguages(){
            CosmicLanguage previousLanguage=CosmicStrings.Language;
            try{
                string[] expected={"pullback.sand","pullback.craters","pullback.mountains","pullback.horizon","pullback.sphere"};
                double[] samples={0.5,50,3000,100000,2e6};
                for(int i=0;i<samples.Length;i++){
                    Assert.That(CosmicMoonApproach.PullbackNoteKey(samples[i]),Is.EqualTo(expected[i]),"高さ "+samples[i]+" m");
                    foreach(CosmicLanguage language in new[]{CosmicLanguage.English,CosmicLanguage.Japanese}){
                        CosmicStrings.Language=language;
                        string text=CosmicStrings.Format(expected[i],CosmicStrings.Size(samples[i]));
                        Assert.That(text,Does.Not.Contain("{0}"),expected[i]);
                    }
                }
            }finally{CosmicStrings.Language=previousLanguage;}
        }

        /// <summary>
        /// 着地点の太陽高度は低く（砂の凹凸とボールの影を強く見せる）、ほかの段では標準の主光源（ほかの天体の見た目を変えない）。
        /// 切り替えは連続して行う（光の向きが 1 コマで跳ばない）。
        /// </summary>
        [Test]
        public void SunIsNearTheHorizonAtTheLandingSiteAndStandardElsewhere(){
            var state=new CosmicShotState(CosmicCatalog.Count);
            UnityEngine.Vector3 baseLight=CosmicScaleDirector.KeyLightDirection;
            UnityEngine.Vector3 normal=-new UnityEngine.Vector3((float)CosmicMoonApproach.FallDirection.X,(float)CosmicMoonApproach.FallDirection.Y,(float)CosmicMoonApproach.FallDirection.Z);
            double baseElevation=Math.Asin(UnityEngine.Vector3.Dot(baseLight,normal))*180/Math.PI;
            Assert.That(baseElevation,Is.GreaterThan(30),"標準の主光源は着地点の地面に対して高い（これが陰影の弱い原因）");

            CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.SoccerIndex-0.5,state);
            Assert.That(state.KeyLight,Is.EqualTo(baseLight),"区間の前は標準");
            CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.MoonIndex,state);
            Assert.That(state.KeyLight,Is.EqualTo(baseLight),"月の段は標準（ほかの天体と同じ光）");

            double midC=(CosmicMoonApproach.EndB+CosmicMoonApproach.EndC)*0.5;
            CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.SoccerIndex+midC,state);
            double elevation=Math.Asin(UnityEngine.Vector3.Dot(state.KeyLight,normal))*180/Math.PI;
            Assert.That(elevation,Is.EqualTo(CosmicMoonApproach.GrazingSunElevationDegrees).Within(0.05),"着地の間は太陽高度が低い");
            Assert.That(state.KeyLight.magnitude,Is.EqualTo(1f).Within(1e-4f));

            UnityEngine.Vector3 previous=baseLight;double worst=0;
            for(int i=0;i<=8000;i++){
                CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.SoccerIndex+i/8000.0,state);
                worst=Math.Max(worst,UnityEngine.Vector3.Angle(previous,state.KeyLight));
                previous=state.KeyLight;
            }
            Assert.That(worst,Is.LessThan(0.5),"光の向きは 1 コマ（区間の 1/8000）で 0.5° を超えて跳ばない");
        }

        [Test]
        public void OutsideThePullbackTheHeightIsNotSet(){
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(CosmicLayout.Default,0,state);
            Assert.That(state.MoonHeight,Is.LessThan(0));
            CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.SoccerIndex+CosmicMoonApproach.EndB*0.9,state);
            Assert.That(state.MoonHeight,Is.LessThan(0),"近づく間と着地の間は高さの注記を出さない");
            CosmicShot.Evaluate(CosmicLayout.Default,CosmicMoonApproach.MoonIndex,state);
            Assert.That(state.MoonHeight,Is.LessThan(0),"月の段では出さない");
        }

        [Test]
        public void BallsSpinUntilTheyLandAndThenStopByFriction(){
            double speed=1;
            for(int i=0;i<60;i++){speed=CosmicScaleDirector.NextBallSpinSpeed(speed,false,1.0/60);}
            Assert.That(speed,Is.EqualTo(1).Within(1e-12),"着地前は一定の速さで回る");
            double previous=speed;
            for(int i=0;i<120;i++){
                speed=CosmicScaleDirector.NextBallSpinSpeed(speed,true,1.0/60);
                Assert.That(speed,Is.LessThan(previous).And.GreaterThanOrEqualTo(0),"着地後は単調に減る");
                previous=speed;
            }
            Assert.That(speed,Is.LessThan(0.01),"着地の 2 秒後には、ほぼ止まっている（区間 C は 1.68 秒、そのあとも引く間は止まったまま）");
            Assert.That(CosmicScaleDirector.NextBallSpinSpeed(0.001,false,1.0/60),Is.EqualTo(1),"着地の前へ戻る（シーク）と、また回る");
        }

        [Test]
        public void TerrainIsNeededFromTheMiddleOfTheApproachUntilTheMoonStage(){
            int soccer=CosmicMoonApproach.SoccerIndex;
            Assert.That(CosmicMoonApproach.NeedsTerrain(soccer),Is.False,"サッカーボールの段の頭は月が見えない");
            Assert.That(CosmicMoonApproach.NeedsTerrain(soccer+CosmicMoonApproach.EndA*0.4),Is.False);
            Assert.That(CosmicMoonApproach.NeedsTerrain(soccer+CosmicMoonApproach.EndA*0.5),Is.True,"月が近づき始める");
            Assert.That(CosmicMoonApproach.NeedsTerrain(soccer+CosmicMoonApproach.EndC),Is.True,"着地");
            Assert.That(CosmicMoonApproach.NeedsTerrain(soccer+0.999),Is.True,"引く間");
            Assert.That(CosmicMoonApproach.NeedsTerrain(CosmicMoonApproach.MoonIndex),Is.False,"月の段");
        }
    }
}
