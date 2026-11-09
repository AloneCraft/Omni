using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 物語が D2 で動かす舞台（夜の通り・昇降台・主星）への口。<see cref="AsteriaStoryStage"/> が使う。実機は AsteriaStoryDirector の内側の実装、試験は偽の実装を渡す。
    /// </summary>
    public interface IAsteriaStoryStageTarget{
        /// <summary>夜の通りが置かれているか（無ければ false）。</summary>
        bool StreetShown{get;}
        /// <summary>夜の通りを置く。置けないときは <see cref="InvalidOperationException"/>。</summary>
        void ShowStreet();
        /// <summary>夜の通りを片付ける。</summary>
        void HideStreet();
        /// <summary>昇降台を動かせるか（台と通りの枠がある）。</summary>
        bool ElevatorAvailable{get;}
        /// <summary>台が上にいるときの上面の、通りの局所の高さ（m）。</summary>
        double ElevatorTopHeight{get;}
        /// <summary>台の上面を通りの局所の高さ（m）へ動かす。</summary>
        void SetElevatorHeight(double height);
        /// <summary>主星が真上にある地点（緯度・経度、度）。</summary>
        Vector2 SubsolarPoint{get;set;}
        /// <summary>警告を出す（置けなかった理由など）。</summary>
        void Warn(string message);
    }

    /// <summary>
    /// 物語の D2（夜の街へ）が舞台に残す変更の記録と片付け。純粋な状態の管理で、Unity の Scene には触れない（<see cref="IAsteriaStoryStageTarget"/> を通す）。
    /// D2 の間は昇降台を目の高さに合わせて動かし、夜の通りを置き（物語が置いたものだけを記録する）、主星を夜へ替える前の位置を覚える。
    /// D2 の後に別の場面（Player の撮影の後続のショットなど）へ移るときは <see cref="Restore"/> で、通り・昇降台・主星を D2 の前へ戻す
    /// （戻さないと、通りを置いたまま・台を下ろしたまま・主星を夜にしたまま、後続のショットが撮影・計測される）。
    /// </summary>
    public sealed class AsteriaStoryStage{
        private readonly IAsteriaStoryStageTarget target;
        private bool streetShownByStory,streetWarned;
        private Vector2? sunBeforeStreet;

        public AsteriaStoryStage(IAsteriaStoryStageTarget target){
            this.target=target??throw new ArgumentNullException(nameof(target));
        }

        /// <summary>物語が夜の通りを置いたまま、片付けていないか。</summary>
        public bool StreetShownByStory=>this.streetShownByStory;
        /// <summary>D2 に入る前の主星の位置を覚えているか（<see cref="Restore"/> で戻す）。</summary>
        public bool HasSavedSun=>this.sunBeforeStreet.HasValue;

        /// <summary>
        /// ショットの切り替えで主星を替える直前に呼ぶ。通りのショット（D2）なら、替える前の主星の位置を（まだ覚えていなければ）覚える。
        /// 通りでないショットが主星を替えるなら、D2 の前へ戻る場面なので覚えを捨てる。
        /// </summary>
        public void BeforeSunChange(bool streetShot){
            if(streetShot){this.sunBeforeStreet??=this.target.SubsolarPoint;}
            else{this.sunBeforeStreet=null;}
        }

        /// <summary>
        /// 毎フレーム: D2（streetShot）の間は、昇降台の上面を目の高さ eye（通りの局所 y。NaN なら動かさない）− 1.7 m に置き、夜の通りを置く。
        /// D2 より前のショットでは、台を上へ戻し、物語が置いた通りだけを片付ける。
        /// </summary>
        public void Update(bool streetShot,double eye){
            if(this.target.ElevatorAvailable){
                if(streetShot){
                    if(double.IsFinite(eye)){this.target.SetElevatorHeight(AsteriaElevatorModel.PlatformHeightForEye(eye,this.target.ElevatorTopHeight));}
                }else{
                    this.target.SetElevatorHeight(this.target.ElevatorTopHeight);
                }
            }
            if(streetShot&&!this.target.StreetShown){
                try{this.target.ShowStreet();this.streetShownByStory=true;}
                catch(InvalidOperationException e){
                    if(!this.streetWarned){this.streetWarned=true;this.target.Warn("[Asteria] D2 で夜の通りを置けません: "+e.Message);}
                }
            }else if(!streetShot&&this.streetShownByStory){
                this.HideOwnStreet();
            }
        }

        /// <summary>
        /// D2 が舞台に残したものを、D2 の前へ戻す: 昇降台を上へ、物語が置いた通りを片付け、主星を D2 の前の位置へ。
        /// 昇降台は記録に依らず常に上へ戻す（台の既定の位置は上で、<see cref="Update"/> も D2 の外では毎フレーム上へ置くので、D2 を通っていなくても、
        /// Editor の street:descent で下ろした台は上へ戻る）。通りと主星は記録（物語が置いた・D2 の前の位置）がある時だけ戻し、D2 を通っていなければ変えない。何度呼んでも同じ。
        /// </summary>
        public void Restore(){
            if(this.target.ElevatorAvailable){this.target.SetElevatorHeight(this.target.ElevatorTopHeight);}
            if(this.streetShownByStory){this.HideOwnStreet();}
            if(this.sunBeforeStreet.HasValue){
                this.target.SubsolarPoint=this.sunBeforeStreet.Value;
                this.sunBeforeStreet=null;
            }
        }

        private void HideOwnStreet(){
            this.streetShownByStory=false;
            if(this.target.StreetShown){this.target.HideStreet();}
        }
    }
}
