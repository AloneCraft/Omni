using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale のナレーション（VOICEVOX:青山龍星、日本語）。台詞は段（<see cref="CosmicCatalog"/> の Id）と段の中の位置 p で決め、
    /// 再生位置 u がその位置を越えたら鳴らす。一時停止で止め、シークや巻き戻しでは、その位置の台詞を途中から鳴らす。M キーのミュートに従い、
    /// 鳴っている間は BGM を下げる（<see cref="IsSpeaking"/>）。生成は Tools/Generate-CosmicScaleVoice.py、台本は Audio/Voice/CosmicScaleVoiceScript.json。
    /// Web は字幕が英語のままでも日本語の音声を鳴らす（2026-10-18 のユーザーの指示）。ブラウザの自動再生制限のため、最初の入力のあとに鳴らす。
    /// 起動引数・URL クエリ cosmic-voice=0 で無効にします。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class CosmicScaleNarration:MonoBehaviour{
        public const string VoiceArgument="cosmic-voice=";
        /// <summary>声のクレジット（VOICEVOX の規約。画面の技術情報と動画の説明に出す）。</summary>
        public const string Credit="VOICEVOX:青山龍星";

        [Serializable]
        public struct Cue{
            public string id;
            public string stage;
            [Range(0f,1f)]public float p;
            public AudioClip clip;
        }

        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private Cue[] m_Cues=Array.Empty<Cue>();
        [SerializeField,Range(0f,1f)]private float m_Volume=0.95f;

        private AudioSource m_Source;
        private double[] m_StartU;
        private int m_PlayedIndex=-2;
        private bool m_Disabled;

        /// <summary>ナレーションが鳴っている間（ミュートを除く）。BGM を下げる判定に使う。</summary>
        public static bool IsSpeaking{get;private set;}

        public IReadOnlyList<Cue> Cues=>this.m_Cues;

        private static readonly List<string> s_CutShort=new List<string>();
        /// <summary>
        /// 順に進む再生で、鳴っている台詞を終わる前に切って次の台詞へ移った記録（"id→次の id 残り秒数"）。台詞が段の長さに収まっていれば空。受入（<see cref="CosmicScalePlayerAcceptance"/>）が書き出す。
        /// </summary>
        public static IReadOnlyList<string> CutShort=>s_CutShort;


        public void Configure(CosmicScaleDirector director,Cue[] cues){this.m_Director=director;this.m_Cues=cues??Array.Empty<Cue>();}

        /// <summary>起動引数・URL クエリに cosmic-voice=0（off、false）があれば true。</summary>
        public static bool IsDisabledByArguments(string[] arguments,string url){
            string text=CosmicScaleDirector.FindArgument(VoiceArgument,arguments,url);
            return text=="0"||string.Equals(text,"off",StringComparison.OrdinalIgnoreCase)||string.Equals(text,"false",StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>台詞の開始位置 u（段の番号 + p）。段が無い Id は負（鳴らさない）。</summary>
        public static double StartOf(Cue cue){
            int stage=CosmicCatalog.IndexOf(cue.stage);
            return stage<0?-1:stage+cue.p;
        }

        /// <summary>台詞が段の中で進む秒数（その段の長さ）。月の区間だけ長い。</summary>
        public static double SecondsPerU(double startU)=>CosmicMoonApproach.SegmentSecondsAt(startU);

        /// <summary>u の位置で鳴らす台詞（開始位置が u 以下で最も後ろの台詞）の番号。無ければ -1。<paramref name="startU"/> は開始位置の昇順。</summary>
        public static int ActiveIndex(double[] startU,double u){
            int found=-1;
            for(int i=0;i<startU.Length;i++){
                if(startU[i]<0){continue;}
                if(startU[i]<=u+1e-9){found=i;}else{break;}
            }
            return found;
        }

        private void Start(){
            this.m_Source=this.GetComponent<AudioSource>();
            this.m_Source.playOnAwake=false;this.m_Source.loop=false;this.m_Source.spatialBlend=0;this.m_Source.volume=this.m_Volume;
            this.m_Disabled=this.m_Cues.Length==0||IsDisabledByArguments(Environment.GetCommandLineArgs(),Application.absoluteURL);
            var starts=new double[this.m_Cues.Length];
            for(int i=0;i<starts.Length;i++){starts[i]=StartOf(this.m_Cues[i]);}
            // 開始位置の昇順にそろえる（Scene の並びに依存しない）。
            var order=new int[starts.Length];for(int i=0;i<order.Length;i++){order[i]=i;}
            Array.Sort(order,(a,b)=>starts[a].CompareTo(starts[b]));
            var sortedCues=new Cue[order.Length];var sortedStarts=new double[order.Length];
            for(int i=0;i<order.Length;i++){sortedCues[i]=this.m_Cues[order[i]];sortedStarts[i]=starts[order[i]];}
            this.m_Cues=sortedCues;this.m_StartU=sortedStarts;
        }

        private void OnDisable(){IsSpeaking=false;}

        private void Update(){
            if(this.m_Source==null||this.m_Disabled||this.m_Director==null||this.m_StartU==null||!Application.isPlaying){IsSpeaking=false;return;}
            this.m_Source.mute=this.m_Director.MusicMuted;
            bool gestureRequired=Application.platform==RuntimePlatform.WebGLPlayer;
            if(gestureRequired&&!this.m_Director.AnyInputSeen){IsSpeaking=false;return;}
            int index=ActiveIndex(this.m_StartU,this.m_Director.U);
            if(!this.m_Director.Playing||this.m_Director.WaitingForTerrain){
                // 一時停止: 鳴っていれば止める。位置が変わった（シーク）ときは、再生を再開したとき途中から鳴らす。
                if(this.m_Source.isPlaying){this.m_Source.Pause();}
                if(index!=this.m_PlayedIndex){this.m_Source.Stop();this.m_PlayedIndex=-2;}
                IsSpeaking=false;
                return;
            }
            if(index!=this.m_PlayedIndex){this.StartCue(index);}
            else if(!this.m_Source.isPlaying&&this.m_Source.clip!=null&&this.m_Source.time>0f&&this.m_Source.time<this.m_Source.clip.length-0.05f){this.m_Source.UnPause();}
            IsSpeaking=this.m_Source.isPlaying&&!this.m_Source.mute;
        }

        private void StartCue(int index){
            if(this.m_PlayedIndex>=0&&index==this.m_PlayedIndex+1&&this.m_Source.isPlaying&&this.m_Source.clip!=null){
                float left=this.m_Source.clip.length-this.m_Source.time;
                if(left>0.15f){s_CutShort.Add(this.m_Cues[this.m_PlayedIndex].id+"→"+this.m_Cues[index].id+" 残り"+left.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+"秒");}
            }
            this.m_PlayedIndex=index;
            this.m_Source.Stop();
            if(index<0){return;}
            AudioClip clip=this.m_Cues[index].clip;
            if(clip==null){return;}
            // 台詞の頭から何秒進んだ位置か（順再生では 0 に近く、シーク・巻き戻しでは途中）。
            double elapsed=Math.Max(0,(this.m_Director.U-this.m_StartU[index])*SecondsPerU(this.m_StartU[index]));
            if(elapsed>=clip.length-0.05){return;}
            this.m_Source.clip=clip;this.m_Source.time=(float)elapsed;this.m_Source.Play();
        }
    }
}
