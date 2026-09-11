using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>Omniのraw Logicalチャンネルで乗り物の姿勢を保存します。Coreのカメラ専用再生器には登録しません。</summary>
    public sealed class EarthToMoonRideBake:ScriptableObject{
        public const int SamplesPerSecond=120;
        [SerializeField]private L.PoseBakeChannel[] m_Channels=Array.Empty<L.PoseBakeChannel>();
        [SerializeField]private double m_Duration;
        [SerializeField]private double m_SampleIntervalSeconds=1d/SamplesPerSecond;
        public void Configure(L.PoseBakeChannel[] channels,double duration,double sampleIntervalSeconds){this.m_Channels=channels;this.m_Duration=duration;this.m_SampleIntervalSeconds=sampleIntervalSeconds;}
        public EarthToMoonRideModel.Pose Sample(int channel,double time){
            L.PoseBakeChannel c=this.m_Channels[channel];double interval=this.m_SampleIntervalSeconds>0?this.m_SampleIntervalSeconds:1d/30;double sample=Math.Clamp(time,0,this.m_Duration)/interval;
            int a=Math.Min((int)sample,c.SampleCount-1),b=Math.Min(a+1,c.SampleCount-1);double fraction=sample-a;
            if(!c.TryReadPosition(a,out L.Position3 p0)||!c.TryReadPosition(b,out L.Position3 p1)||!c.TryReadRotation(a,out L.Quaternion q0)||!c.TryReadRotation(b,out L.Quaternion q1)){throw new InvalidOperationException("乗り物Bakeが不正です。");}
            return new EarthToMoonRideModel.Pose(EarthToMoonMath.Lerp(p0.Value,p1.Value,EarthToMoonMath.Number(fraction)),Quaternion.Slerp(EarthToMoonMath.UnityRotation(q0),EarthToMoonMath.UnityRotation(q1),(float)fraction));
        }
    }
}
