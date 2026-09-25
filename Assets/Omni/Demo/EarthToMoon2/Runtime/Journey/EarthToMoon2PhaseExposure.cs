using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2のMain Camera用の露出(P10)。Volume(Builderが作るPostProcess.asset)のColorAdjustments.postExposureを毎フレーム設定します。
    /// 目標EVは、カメラがどちらの天体の地表に近いか(地表からの距離の対数比)で、地球の値と月の値を滑らかにつなぎます。
    /// 章や時刻ではなく位置で決めるので、自由カメラや歩行でも同じ規則になります。
    /// 変化は1フレームあたりMaxStepEv以下にし、シークなどで時刻が1秒を超えて飛んだときと最初のフレームだけ目標へ合わせます。
    /// 月面は反射率が低い(約0.12)ので、地球(雲と海を含む平均約0.3)より明るく露出します。
    /// 値はポストエフェクトなしの固定ショットと中間調を合わせて決めました(2026-09-25、ACES):
    /// S1の島の中央値はEV 0.2で137(基準136)、S8の月面の中央値はEV 0.5で96(基準95)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2PhaseExposure:MonoBehaviour{
        /// <summary>地球の近く・月の近くでの露出補正(EV)と、1フレームあたりの変化の上限(EV)です。</summary>
        public const float EarthEv=0.2f,MoonEv=0.5f,MaxStepEv=0.1f;
        [SerializeField]private EarthToMoon2Director m_Director;
        [SerializeField]private Volume m_Volume;
        private ColorAdjustments adjustments;
        private bool settled;
        private double lastTime;
        /// <summary>現在の露出補正(EV)。診断用です。</summary>
        public float CurrentEv{get;private set;}
        public float TargetEvValue{get;private set;}

        /// <summary>Builderから参照を設定します。</summary>
        public void Configure(EarthToMoon2Director director,Volume volume){this.m_Director=director;this.m_Volume=volume;}

        /// <summary>地球の地表・月の地表からの距離(メートル)から、目標EVを返します。近い方の天体の値へ、距離の比が10倍の範囲で移ります。</summary>
        public static float TargetEv(double earthDistance,double moonDistance){
            double ratio=Math.Log10(Math.Max(earthDistance,1)/Math.Max(moonDistance,1));
            float u=Mathf.Clamp01((float)(ratio*0.5+0.5));
            u=u*u*(3-2*u);
            return Mathf.Lerp(EarthEv,MoonEv,u);
        }

        /// <summary>currentからtargetへ、1回あたりmaxStep以下で近づけます。</summary>
        public static float Step(float current,float target,float maxStep){
            float delta=target-current;
            if(Mathf.Abs(delta)<=maxStep){return target;}
            if(delta>0){return current+maxStep;}
            return current-maxStep;
        }

        private void OnEnable(){this.settled=false;}

        private void LateUpdate(){
            if(this.m_Director==null||this.m_Volume==null||this.m_Director.CameraPose==null){return;}
            if(this.adjustments==null){
                // profileは実行時の複製を返すので、資産の値を書き換えません。
                if(!this.m_Volume.profile.TryGet(out this.adjustments)){return;}
                this.adjustments.postExposure.overrideState=true;
            }
            var position=this.m_Director.CameraPose.LocalPosition;
            double earth=EarthToMoon2Math.Length(position)-EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
            double moon=EarthToMoon2Math.Length(EarthToMoon2Math.Subtract(position,EarthToMoon2Math.MoonCenter))-EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius);
            this.TargetEvValue=TargetEv(earth,moon);
            double time=this.m_Director.TimeSeconds;
            if(!this.settled||Math.Abs(time-this.lastTime)>1){
                this.CurrentEv=this.TargetEvValue;this.settled=true;
            }else{
                this.CurrentEv=Step(this.CurrentEv,this.TargetEvValue,MaxStepEv);
            }
            this.lastTime=time;
            this.adjustments.postExposure.value=this.CurrentEv;
        }
    }
}
