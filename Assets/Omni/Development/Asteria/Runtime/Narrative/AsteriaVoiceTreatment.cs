using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>声の加工の設定 1 組（AudioSource に付けるフィルタの値）。</summary>
    public readonly struct AsteriaVoiceTreatmentSettings{
        /// <summary>帯域の下限（Hz）と上限（Hz）。加工しない声は 10 と 22,000。</summary>
        public readonly float HighPassHz,LowPassHz;
        /// <summary>残響のプリセットと、残響の量（mB。−10000 で無し）。</summary>
        public readonly AudioReverbPreset Reverb;
        public readonly float ReverbLevel;
        /// <summary>ひずみ（0 で無し。無線の荒れた音）と、声の大きさの倍率。</summary>
        public readonly float Distortion,Gain;
        public AsteriaVoiceTreatmentSettings(float highPassHz,float lowPassHz,AudioReverbPreset reverb,float reverbLevel,float distortion,float gain){
            this.HighPassHz=highPassHz;this.LowPassHz=lowPassHz;this.Reverb=reverb;this.ReverbLevel=reverbLevel;this.Distortion=distortion;this.Gain=gain;
        }
    }

    /// <summary>
    /// 声の「音」の印（台詞台本の「音の扱い」。manifest の sound）から、声の加工を決める。
    /// 記録 = 加工しない近い声、船内 = 小さな部屋の響き、艇内 = 狭い響き（エンジンの低音の重ねは未）、
    /// 無線 = 300〜3,400 Hz の狭い帯域、ヘルメット = 軽い圧縮（帯域を少し絞って、狭い響き）。呼吸音は素材が無いので未。
    /// 未知の印は加工しない（黙って別の加工にしない。IsKnown で検査できる）。
    /// </summary>
    public static class AsteriaVoiceTreatment{
        public const string Record="記録",Ship="船内",Lander="艇内",Radio="無線",Helmet="ヘルメット";

        public static readonly string[] KnownSounds={Record,Ship,Lander,Radio,Helmet};

        public static bool IsKnown(string sound)=>Array.IndexOf(KnownSounds,sound)>=0;

        /// <summary>印に対する加工。未知なら加工なし。</summary>
        public static AsteriaVoiceTreatmentSettings For(string sound){
            switch(sound){
                case Ship:return new AsteriaVoiceTreatmentSettings(80,16000,AudioReverbPreset.Room,-1800,0,1f);
                case Lander:return new AsteriaVoiceTreatmentSettings(60,9000,AudioReverbPreset.PaddedCell,-1200,0,1f);
                case Radio:return new AsteriaVoiceTreatmentSettings(300,3400,AudioReverbPreset.Off,-10000,0.25f,0.9f);
                case Helmet:return new AsteriaVoiceTreatmentSettings(120,7500,AudioReverbPreset.PaddedCell,-1500,0,1.05f);
                default:return new AsteriaVoiceTreatmentSettings(10,22000,AudioReverbPreset.Off,-10000,0,1f);
            }
        }
    }
}
