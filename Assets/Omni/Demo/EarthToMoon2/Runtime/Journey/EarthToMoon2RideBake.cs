using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>Omniのraw Logicalチャンネルで乗り物(地上キャビン・月側キャビン・輸送船)の姿勢を保存します。Timeline/JourneyRides.assetとして生成されます。</summary>
    public sealed class EarthToMoon2RideBake:ScriptableObject{
        public const int SamplesPerSecond=120;
        [SerializeField]private L.PoseBakeChannel[] m_Channels=Array.Empty<L.PoseBakeChannel>();
        [SerializeField]private double m_Duration;
        [SerializeField]private double m_SampleIntervalSeconds=1d/SamplesPerSecond;
        public void Configure(L.PoseBakeChannel[] channels,double duration,double sampleIntervalSeconds){this.m_Channels=channels;this.m_Duration=duration;this.m_SampleIntervalSeconds=sampleIntervalSeconds;}
        /// <summary>チャンネル番号(0=地上キャビン,1=月側キャビン,2=輸送船)の姿勢を秒で補間取得します。</summary>
        public EarthToMoon2RideModel.Pose Sample(int channel,double time){
            L.PoseBakeChannel c=this.m_Channels[channel];
            double interval=1d/30;if(this.m_SampleIntervalSeconds>0){interval=this.m_SampleIntervalSeconds;}
            double sample=Math.Clamp(time,0,this.m_Duration)/interval;
            int a=Math.Min((int)sample,c.SampleCount-1),b=Math.Min(a+1,c.SampleCount-1);double fraction=sample-a;
            if(!c.TryReadPosition(a,out L.Position3 p0)||!c.TryReadPosition(b,out L.Position3 p1)||!c.TryReadRotation(a,out L.Quaternion q0)||!c.TryReadRotation(b,out L.Quaternion q1)){throw new InvalidOperationException("乗り物Bakeが不正です。");}
            return new EarthToMoon2RideModel.Pose(EarthToMoon2Math.Lerp(p0.Value,p1.Value,EarthToMoon2Math.Number(fraction)),Quaternion.Slerp(EarthToMoon2Math.UnityRotation(q0),EarthToMoon2Math.UnityRotation(q1),(float)fraction));
        }
    }
}
