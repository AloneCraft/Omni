using System;
using UnityEngine;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem の BGM（claimed_by_the_void_loop.mp3 をループ再生）。M キーまたは HUD の「音楽」でミュート、起動引数・URL クエリ solar-music=0 で無効にします。
    /// Webではブラウザの自動再生制限のため、最初の入力があるまで鳴らしません。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class SolarSystemMusic:MonoBehaviour{
        [SerializeField]private SolarSystemDirector m_Director;
        [SerializeField]private AudioClip m_Clip;
        [SerializeField,Range(0f,1f)]private float m_Volume=0.35f;
        private AudioSource m_Source;
        private bool m_Disabled;

        public void Configure(SolarSystemDirector director,AudioClip clip){this.m_Director=director;this.m_Clip=clip;}

        /// <summary>起動引数・URL クエリに solar-music=0 があれば true。</summary>
        public static bool IsDisabledByArguments(string[] arguments,string url){
            string text=SolarSystemDirector.FindArgumentValue(SolarSystemDirector.MusicArgument,arguments,url);
            return text=="0"||string.Equals(text,"off",StringComparison.OrdinalIgnoreCase)||string.Equals(text,"false",StringComparison.OrdinalIgnoreCase);
        }

        private void Start(){
            if(!Application.isPlaying){return;}
            this.m_Source=this.GetComponent<AudioSource>();
            this.m_Source.clip=this.m_Clip;this.m_Source.loop=true;this.m_Source.playOnAwake=false;this.m_Source.spatialBlend=0;this.m_Source.volume=this.m_Volume;
            this.m_Disabled=this.m_Clip==null||IsDisabledByArguments(Environment.GetCommandLineArgs(),Application.absoluteURL);
        }

        private void Update(){
            if(!Application.isPlaying||this.m_Source==null||this.m_Disabled||this.m_Director==null){return;}
            this.m_Source.mute=this.m_Director.MusicMuted;
            bool gestureRequired=Application.platform==RuntimePlatform.WebGLPlayer&&!Application.isEditor;
            if(!this.m_Source.isPlaying&&(!gestureRequired||this.m_Director.AnyInputSeen)){this.m_Source.Play();}
        }
    }
}
