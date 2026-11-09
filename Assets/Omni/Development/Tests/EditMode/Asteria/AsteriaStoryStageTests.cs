using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 物語の D2 が舞台（夜の通り・昇降台・主星）に残す変更と、その片付け（<see cref="AsteriaStoryStage"/>）の契約。
    /// Player の smoke は D2 の撮影の後に別の場面（13_spire・09_ring_detail・10_city_detail など）を撮る。D2 は通りを置き、台を下ろし、主星を夜にして終わるので、
    /// 戻さないと後続の撮影・計測が、通りを置いたまま・台を下ろしたまま・主星を夜のままで行われる。
    /// </summary>
    public sealed class AsteriaStoryStageTests{
        private sealed class FakeTarget:IAsteriaStoryStageTarget{
            public bool Street,ElevatorOn=true,FailShow;
            public double Top=899.5,Elevator=899.5;
            public Vector2 Sun=new(0.5f,0.7f);
            public int ShowCalls,HideCalls,Warnings;
            public bool StreetShown=>this.Street;
            public void ShowStreet(){
                this.ShowCalls++;
                if(this.FailShow){throw new InvalidOperationException("名所の塔の Site がありません。");}
                this.Street=true;
            }
            public void HideStreet(){this.HideCalls++;this.Street=false;}
            public bool ElevatorAvailable=>this.ElevatorOn;
            public double ElevatorTopHeight=>this.Top;
            public void SetElevatorHeight(double height){this.Elevator=Math.Clamp(height,AsteriaElevatorModel.BottomClearance,this.Top);}
            public Vector2 SubsolarPoint{get=>this.Sun;set=>this.Sun=value;}
            public void Warn(string message){this.Warnings++;}
        }

        private static readonly Vector2 Night=new(-12.5f,3.25f);

        /// <summary>D1（夕）の後に D2 を通った舞台を作る: 主星は D2 の頭で夜へ替わり、通りが置かれ、台は目の高さ 300 m に合わせて下りている。</summary>
        private static AsteriaStoryStage PlayD2(FakeTarget target,Vector2 sunBeforeD2){
            target.Sun=sunBeforeD2;
            var stage=new AsteriaStoryStage(target);
            stage.BeforeSunChange(true);
            target.Sun=Night;
            stage.Update(true,300);
            return stage;
        }

        [Test]
        public void D2LeavesTheStreetTheLoweredPlatformAndTheNightSun(){
            var target=new FakeTarget();
            PlayD2(target,new Vector2(0.25f,0.5f));
            Assert.That(target.Street,Is.True,"D2 は夜の通りを置く");
            Assert.That(target.Elevator,Is.EqualTo(300-AsteriaFreeCameraModel.EyeHeight).Within(1e-9),"台は目の高さ − 1.7 m");
            Assert.That(target.Sun,Is.EqualTo(Night));
            // 物語が止まっても（Player の smoke が story.Stop() する）勝手には戻らない。これが片付けを足す理由
            Assert.That(target.ShowCalls,Is.EqualTo(1));
        }

        [Test]
        public void RestoreReturnsTheStreetThePlatformAndTheSunToBeforeD2(){
            var target=new FakeTarget();
            var dusk=new Vector2(0.25f,0.5f);
            AsteriaStoryStage stage=PlayD2(target,dusk);
            stage.Restore();
            Assert.That(target.Street,Is.False,"物語が置いた通りを片付ける");
            Assert.That(target.Elevator,Is.EqualTo(target.Top),"台を上（発着台の開口を埋める位置）へ戻す");
            Assert.That(target.Sun,Is.EqualTo(dusk),"主星を D2 の前（夕）へ戻す");
            Assert.That(stage.StreetShownByStory,Is.False);
            Assert.That(stage.HasSavedSun,Is.False);
            // 何度呼んでも同じ（片付けた後の再呼び出しは何も変えない）
            stage.Restore();
            Assert.That(target.HideCalls,Is.EqualTo(1));
            Assert.That(target.Sun,Is.EqualTo(dusk));
        }

        /// <summary>
        /// D2 を通っていなければ、主星と通りは変えない（記録が無い）。昇降台だけは記録に依らず、常に上へ戻す
        /// （台の既定の位置は上で、<see cref="AsteriaStoryStage.Update"/> も D2 の外では毎フレーム上へ置く。Editor の street:descent で下ろした台も story:restore で上へ戻る）。
        /// </summary>
        [Test]
        public void RestoreWithoutPassingThroughD2LeavesTheStreetAndTheSunButParksThePlatformAtTheTop(){
            var target=new FakeTarget{Elevator=500,Sun=new Vector2(1,2)};
            var stage=new AsteriaStoryStage(target);
            stage.Restore();
            Assert.That(target.Sun,Is.EqualTo(new Vector2(1,2)),"D2 を通っていなければ主星を替えない");
            Assert.That(target.HideCalls,Is.EqualTo(0),"物語が置いていない通りは片付けない");
            Assert.That(target.ShowCalls,Is.EqualTo(0));
            Assert.That(target.Elevator,Is.EqualTo(target.Top),"台は記録に依らず上（発着台の開口を埋める位置）へ戻す");
        }

        [Test]
        public void RestoreLeavesAStreetThatTheStoryDidNotPlace(){
            var target=new FakeTarget{Street=true};   // street:on で人が置いた通り
            var stage=new AsteriaStoryStage(target);
            stage.BeforeSunChange(true);
            stage.Update(true,300);
            Assert.That(target.ShowCalls,Is.EqualTo(0),"既にある通りは置き直さない");
            stage.Restore();
            Assert.That(target.Street,Is.True,"物語が置いたものだけを片付ける");
            Assert.That(target.Elevator,Is.EqualTo(target.Top),"台は戻す");
        }

        [Test]
        public void ReturningToAnEarlierShotCleansUpTheStreetThatTheStoryPlaced(){
            var target=new FakeTarget();
            AsteriaStoryStage stage=PlayD2(target,new Vector2(0.25f,0.5f));
            stage.BeforeSunChange(false);
            Assert.That(stage.HasSavedSun,Is.False,"D2 の前の場面へ戻るなら覚えを捨てる");
            stage.Update(false,double.NaN);
            Assert.That(target.Street,Is.False);
            Assert.That(target.Elevator,Is.EqualTo(target.Top));
        }

        [Test]
        public void SecondEntryIntoD2KeepsTheFirstSavedSun(){
            var target=new FakeTarget();
            var dusk=new Vector2(0.25f,0.5f);
            AsteriaStoryStage stage=PlayD2(target,dusk);
            stage.BeforeSunChange(true);   // D2 の中でのシークや再入場: 今の主星は夜なので、覚え直すと夜が戻り先になってしまう
            stage.Restore();
            Assert.That(target.Sun,Is.EqualTo(dusk));
        }

        [Test]
        public void FailingToPlaceTheStreetWarnsOnceAndIsNotRecordedAsPlaced(){
            var target=new FakeTarget{FailShow=true};
            var stage=new AsteriaStoryStage(target);
            for(int i=0;i<5;i++){stage.Update(true,300);}
            Assert.That(target.Warnings,Is.EqualTo(1),"警告は 1 回");
            Assert.That(stage.StreetShownByStory,Is.False);
            stage.Restore();
            Assert.That(target.HideCalls,Is.EqualTo(0));
        }

        [Test]
        public void WithoutAnElevatorOnlyTheStreetAndTheSunAreHandled(){
            var target=new FakeTarget{ElevatorOn=false};
            var dusk=new Vector2(0.25f,0.5f);
            AsteriaStoryStage stage=PlayD2(target,dusk);
            Assert.That(target.Elevator,Is.EqualTo(target.Top),"台が無ければ動かさない");
            stage.Restore();
            Assert.That(target.Street,Is.False);
            Assert.That(target.Sun,Is.EqualTo(dusk));
        }
    }
}
