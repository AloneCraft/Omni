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

        private void Awake(){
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
            if(this.synth==null){return;}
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
            lock(this.gate){this.targetGain=this.currentGain;this.targetRootForAudio=(float)AsteriaAmbientSynth.RootForChapter(chapter);}
            if(this.currentGain>0.001f&&!this.source.isPlaying){this.source.Play();}
            else if(this.currentGain<=0.001f&&want<=0.001f&&this.source.isPlaying){this.source.Stop();}
        }
    }
}
