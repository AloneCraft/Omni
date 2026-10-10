using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// Omniのraw Logicalチャンネルで乗り物(地上キャビン・月側キャビン・輸送船)の姿勢を保存します。Timeline/JourneyRides.assetとLunarGateRides.assetとして生成されます。
    /// 2つはgitで管理せず(.metaも)、Editorが無ければSceneが参照する固定GUIDで作り直します(Omni.EarthToMoon.Editor.EarthToMoonRideBakeAssets)。
    /// </summary>
    public sealed class EarthToMoonRideBake:ScriptableObject{
        public const int SamplesPerSecond=120;
        [SerializeField]private L.PoseBakeChannel[] m_Channels=Array.Empty<L.PoseBakeChannel>();
        [SerializeField]private double m_Duration;
        [SerializeField]private double m_SampleIntervalSeconds=1d/SamplesPerSecond;
        public void Configure(L.PoseBakeChannel[] channels,double duration,double sampleIntervalSeconds){this.m_Channels=channels;this.m_Duration=duration;this.m_SampleIntervalSeconds=sampleIntervalSeconds;}
        public double Duration=>this.m_Duration;
        public double SampleIntervalSeconds=>this.m_SampleIntervalSeconds;
        public int ChannelCount=>this.m_Channels.Length;
        /// <summary>チャンネル番号(0=地上キャビン,1=月側キャビン,2=輸送船)の保存値です。</summary>
        public L.PoseBakeChannel GetChannel(int index)=>this.m_Channels[index];
        /// <summary>チャンネル番号(0=地上キャビン,1=月側キャビン,2=輸送船)の姿勢を秒で補間取得します。</summary>
        public EarthToMoonRideModel.Pose Sample(int channel,double time){
            L.PoseBakeChannel c=this.m_Channels[channel];
            double interval=1d/30;if(this.m_SampleIntervalSeconds>0){interval=this.m_SampleIntervalSeconds;}
            double sample=Math.Clamp(time,0,this.m_Duration)/interval;
            int a=Math.Min((int)sample,c.SampleCount-1),b=Math.Min(a+1,c.SampleCount-1);double fraction=sample-a;
            if(!c.TryReadPosition(a,out L.Position3 p0)||!c.TryReadPosition(b,out L.Position3 p1)||!c.TryReadRotation(a,out L.Quaternion q0)||!c.TryReadRotation(b,out L.Quaternion q1)){throw new InvalidOperationException("乗り物Bakeが不正です。");}
            return new EarthToMoonRideModel.Pose(EarthToMoonMath.Lerp(p0.Value,p1.Value,EarthToMoonMath.Number(fraction)),Quaternion.Slerp(EarthToMoonMath.UnityRotation(q0),EarthToMoonMath.UnityRotation(q1),(float)fraction));
        }
    }
}
