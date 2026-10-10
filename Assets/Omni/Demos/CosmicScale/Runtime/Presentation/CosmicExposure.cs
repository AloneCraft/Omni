using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.CosmicScale{
    /// <summary>
    /// Main Camera の露出（"Post Process" の Volume）。明るさは物理量ではなく、シェーダーが種類ごとに正規化した値を出し、
    /// ここでは段ごとの目安（<see cref="CosmicShot.ExposureAt"/>、再生位置 u の決定論的な関数）を postExposure へ書くだけです。
    /// 同じ u は常に同じ露出になるので、受入の撮影が再現します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CosmicExposure:MonoBehaviour{
        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private Volume m_Volume;
        private ColorAdjustments m_Adjustments;

        public void Configure(CosmicScaleDirector director,Volume volume){this.m_Director=director;this.m_Volume=volume;}

        private void LateUpdate(){
            if(!Application.isPlaying||this.m_Director==null||!this.m_Director.Started||this.m_Volume==null){return;}
            if(this.m_Adjustments==null){
                // profile は実行時の複製を返すので、資産の値を書き換えません。
                if(!this.m_Volume.profile.TryGet(out this.m_Adjustments)){return;}
                this.m_Adjustments.postExposure.overrideState=true;
            }
            this.m_Adjustments.postExposure.value=this.m_Director.State.ExposureEv;
        }
    }
}
