using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 物語の BGM（Asteria.unity の Music）。外部の曲を使わず、AsteriaAmbientSynth で合成した和音のパッドを流す。章（ショットの名前の頭文字）で根音を替え、
    /// 台詞が流れている間は音量を下げ、物語の終わりの 6 秒でゆっくり消える。語り（AsteriaNarration）が流れている間だけ鳴る（止まると 2 秒で消える）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AsteriaAmbientMusic:MonoBehaviour{
        [SerializeField]private AsteriaNarration m_Narration;
        [SerializeField]private AsteriaStoryDirector m_Story;
        [SerializeField][Range(0f,1f)]private float m_Volume=0.55f;

        /// <summary>声が流れている間の音量の比。</summary>
        public const float DuckedRatio=0.35f;
        /// <summary>物語の終わりに向けて消え始める秒数と、止まったときに消える秒数。</summary>
        public const double EndFadeSeconds=6,StopFadeSeconds=2;

        private AsteriaAmbientSynth synth;
        private AudioSource source;
        private float targetGain;
        private float currentGain;
        private readonly object gate=new();
        private float targetRootForAudio=55f;

        /// <summary>いまの BGM の音量（0..1。声の有無・フェードを掛けた後）。</summary>
        public float CurrentGain=>this.currentGain;

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaNarration narration,AsteriaStoryDirector story,float volume){
            this.m_Narration=narration;this.m_Story=story;this.m_Volume=Mathf.Clamp01(volume);
        }

        // ---- Web（WebGL）: 音声は PCM のストリーム（コールバック）を鳴らさないので、章ごとのループの PCM を先に作って流す ----
        /// <summary>Web のループの長さ（秒）・継ぎ目の重ね（秒）・サンプリング周波数。パッドは低い音なので 24 kHz で足りる。</summary>
        public const double WebLoopSeconds=16,WebCrossfadeSeconds=3;
        public const int WebSampleRate=24000;
        private readonly Dictionary<char,AudioClip> webClips=new();
        private AudioSource webCurrent,webPrevious;
        private char webChapter='\0';
        private float webMix=1f;
        private bool web;

        /// <summary>Web で、章のループの PCM が出来ているか（A〜D の 4 つ）。</summary>
        public int WebClipCount=>this.webClips.Count;

        private IEnumerator BuildWebClips(){
            foreach(char chapter in "ABCD"){
                var renderer=new AsteriaAmbientSynth.LoopRenderer(WebSampleRate,AsteriaAmbientSynth.RootForChapter(chapter),WebLoopSeconds,WebCrossfadeSeconds);
                // 1 フレームに 0.25 秒ぶん（主スレッドを止めない）
                while(!renderer.Done){renderer.Step(WebSampleRate/4);yield return null;}
                var clip=AudioClip.Create("AsteriaAmbient"+chapter,renderer.Result.Length/2,2,WebSampleRate,false);
                clip.SetData(renderer.Result,0);
                this.webClips[chapter]=clip;
            }
        }

        private AudioSource NewWebSource(){
            AudioSource created=this.gameObject.AddComponent<AudioSource>();
            created.loop=true;created.playOnAwake=false;created.spatialBlend=0f;created.volume=0f;
            return created;
        }

        private void UpdateWeb(char chapter,float want){
            // 進行中のクロスフェードが終わるまで、次の切替は待つ（途中で替えると、音量が跳ぶ）
            if(this.webClips.TryGetValue(chapter,out AudioClip clip)&&this.webChapter!=chapter&&want>0.001f&&this.webMix>=1f){
                // 章が替わった: 流していた方を前の音にして、新しい章の音をもう一方で立ち上げる（3 秒のクロスフェード）
                (this.webCurrent,this.webPrevious)=(this.webPrevious,this.webCurrent);
                this.webCurrent.clip=clip;this.webCurrent.volume=0f;this.webCurrent.Play();
                this.webChapter=chapter;
                // 流していた音があればクロスフェード、無音からの開始は（音量が既に高いなら）フェードイン
                this.webMix=this.webPrevious.isPlaying||this.currentGain>0.05f?0f:1f;
            }
            this.webMix=Mathf.MoveTowards(this.webMix,1f,Time.unscaledDeltaTime/(float)WebCrossfadeSeconds);
            // 別の根音の無相関な 2 本なので、等パワーで切り替える（線形だと中間で約 −3 dB へ凹む）
            float angle=this.webMix*Mathf.PI*0.5f;
            this.webCurrent.volume=this.currentGain*Mathf.Sin(angle);
            this.webPrevious.volume=this.currentGain*Mathf.Cos(angle);
            if(this.webMix>=1f&&this.webPrevious.isPlaying){this.webPrevious.Stop();}
            if(this.currentGain<=0.001f&&want<=0.001f){
                if(this.webCurrent.isPlaying){this.webCurrent.Stop();}
                if(this.webPrevious.isPlaying){this.webPrevious.Stop();}
                this.webChapter='\0';
                this.webMix=1f;
            }
        }

        private void Awake(){
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                this.web=true;
                this.webCurrent=this.NewWebSource();this.webPrevious=this.NewWebSource();
                this.StartCoroutine(this.BuildWebClips());
                return;
            }
            int rate=AudioSettings.outputSampleRate;
            this.synth=new AsteriaAmbientSynth(rate,55);
            var clip=AudioClip.Create("AsteriaAmbient",rate*10,2,rate,true,this.OnRead);
            this.source=this.gameObject.AddComponent<AudioSource>();
            this.source.clip=clip;
            this.source.loop=true;
            this.source.playOnAwake=false;
            this.source.spatialBlend=0f;
            this.source.volume=1f;
        }

        private void OnRead(float[] data){
            // 音声スレッド。目標は volatile / lock 越しに読む（主スレッドが Update で書く）。
            float gain;double root;
            lock(this.gate){gain=this.targetGain;root=this.targetRootForAudio;}
            this.synth.Fill(data,2,root,gain);
        }

        private void Update(){
            if(this.synth==null&&!this.web){return;}
            bool playing=this.m_Narration!=null&&this.m_Narration.Playing;
            double clock=this.m_Narration!=null?this.m_Narration.ClockSeconds:0;
            float want=0;
            if(playing){
                want=this.m_Volume;
                if(this.m_Narration.CurrentId.Length>0){want*=DuckedRatio;}
                double remaining=AsteriaStoryTimeline.Duration-clock;
                if(remaining<EndFadeSeconds){want*=(float)Mathf.Clamp01((float)(remaining/EndFadeSeconds));}
            }
            // 音量はなめらかに（止まったときは StopFadeSeconds、始まるときと声の出入りは 0.6 秒）
            float seconds=playing?0.6f:(float)StopFadeSeconds;
            this.currentGain=Mathf.MoveTowards(this.currentGain,want,Time.unscaledDeltaTime/seconds*Mathf.Max(this.m_Volume,0.01f));
            char chapter='A';
            if(this.m_Story!=null&&this.m_Story.CurrentShotName.Length>0){chapter=this.m_Story.CurrentShotName[0];}
            else if(playing){chapter=AsteriaStoryTimeline.ShotAt(clock,out _).Name[0];}
            if(this.web){this.UpdateWeb(chapter,want);return;}
            lock(this.gate){this.targetGain=this.currentGain;this.targetRootForAudio=(float)AsteriaAmbientSynth.RootForChapter(chapter);}
            if(this.currentGain>0.001f&&!this.source.isPlaying){this.source.Play();}
            else if(this.currentGain<=0.001f&&want<=0.001f&&this.source.isPlaying){this.source.Stop();}
        }
    }
}
