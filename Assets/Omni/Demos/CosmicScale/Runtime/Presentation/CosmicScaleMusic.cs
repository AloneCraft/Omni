using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale の BGM（Audio/cosmic_navigation_loop.ogg をループ再生。Synth-thetic「Cosmic Navigation」、CC0）。
    /// M キーでミュート、起動引数・URL クエリ cosmic-music=0 で無効にします。
    /// Web はブラウザの自動再生制限のため、最初の入力（キー・マウス）があるまで鳴らしません。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class CosmicScaleMusic:MonoBehaviour{
        public const string MusicArgument="cosmic-music=";
        /// <summary>ナレーション中の BGM の音量の割合。</summary>
        public const float DuckedFraction=0.45f;
        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private AudioClip m_Clip;
        [SerializeField,Range(0f,1f)]private float m_Volume=0.4f;
        private AudioSource m_Source;
        private bool m_Disabled;

        public void Configure(CosmicScaleDirector director,AudioClip clip){this.m_Director=director;this.m_Clip=clip;}

        /// <summary>起動引数・URL クエリに cosmic-music=0（off、false）があれば true。</summary>
        public static bool IsDisabledByArguments(string[] arguments,string url){
            string text=CosmicScaleDirector.FindArgument(MusicArgument,arguments,url);
            return text=="0"||string.Equals(text,"off",StringComparison.OrdinalIgnoreCase)||string.Equals(text,"false",StringComparison.OrdinalIgnoreCase);
        }

        private void Start(){
            this.m_Source=this.GetComponent<AudioSource>();
            this.m_Source.clip=this.m_Clip;this.m_Source.loop=true;this.m_Source.playOnAwake=false;this.m_Source.spatialBlend=0;this.m_Source.volume=this.m_Volume;
            this.m_Disabled=this.m_Clip==null||IsDisabledByArguments(Environment.GetCommandLineArgs(),Application.absoluteURL);
        }

        private void Update(){
            if(this.m_Source==null||this.m_Disabled||this.m_Director==null){return;}
            this.m_Source.mute=this.m_Director.MusicMuted;
            // ナレーションが鳴っている間は BGM を下げる（声が聞き取れるように。ゆっくり戻す）。
            float target=this.m_Volume*(CosmicScaleNarration.IsSpeaking?DuckedFraction:1f);
            this.m_Source.volume=Mathf.MoveTowards(this.m_Source.volume,target,Time.unscaledDeltaTime*(target<this.m_Source.volume?1.5f:0.4f));
            bool gestureRequired=Application.platform==RuntimePlatform.WebGLPlayer;
            if(!this.m_Source.isPlaying&&(!gestureRequired||this.m_Director.AnyInputSeen)){this.m_Source.Play();}
        }
    }
}
