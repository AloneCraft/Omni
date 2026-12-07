using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 語り（M5）。Asteria.unity の Narration に付き、声の一覧（AsteriaVoiceManifest）の台詞を物語の時刻どおりに再生し、字幕とクレジットを画面に出す。
    /// 時計は AsteriaNarrationTimeline（Play で始め、Seek で飛び、Stop で止める）。台詞が変わるとき、台詞の途中へ飛んだときは途中から流す。
    /// 既定では動かない（Play するまで何もしない）。物語の進行（M5 の台本）、撮影の自動化（narration:）、Player の受入が Play・Seek を呼ぶ。
    /// 字幕の言語: Editor は Editor の言語、Player は OS の言語、Web は英語のみ（デモ共通の規則）。起動引数 -asteria-lang ja|en で上書きできる。
    /// 声のクレジット（VOICEVOX:話者名、規約）は、声を流している間、画面の右上に出す。字幕は IMGUI（日本語は OS のフォントを動的に読む）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AsteriaNarration:MonoBehaviour{
        [SerializeField]private TextAsset m_Manifest;
        [SerializeField]private AudioClip[] m_Clips=Array.Empty<AudioClip>();
        [SerializeField][Range(0f,1f)]private float m_Volume=1f;

        private AsteriaVoiceManifest manifest;
        private AsteriaNarrationTimeline timeline;
        private readonly Dictionary<string,AudioClip> clips=new();
        private AudioSource source;
        private AudioLowPassFilter lowPass;
        private AudioHighPassFilter highPass;
        private AudioReverbFilter reverb;
        private AudioDistortionFilter distortion;
        private bool playing;
        private int languageOverride;
        private Font japaneseFont;
        private GUIStyle subtitleStyle,creditStyle;

        /// <summary>語りが進んでいるか。</summary>
        public bool Playing=>this.playing;
        /// <summary>時計（物語の開始からの秒。Play の前は 0）。</summary>
        public double ClockSeconds=>this.timeline?.Time??0;
        /// <summary>いま流している台詞の番号（無ければ空）。</summary>
        public string CurrentId=>this.timeline?.Current?.Id??string.Empty;
        /// <summary>読み込んだ台詞の数。</summary>
        public int LineCount=>this.manifest?.Lines.Count??0;
        /// <summary>声の長さの合計の終わり（秒）。</summary>
        public double Duration=>this.manifest?.Duration??0;
        /// <summary>音声（AudioSource）が鳴っているか。</summary>
        public bool IsAudioPlaying=>this.source!=null&&this.source.isPlaying;
        /// <summary>いまの台詞に掛けている声の加工（音の印から。台詞が無ければ加工なし）。</summary>
        public AsteriaVoiceTreatmentSettings CurrentTreatment{get;private set;}=AsteriaVoiceTreatment.For(null);
        /// <summary>音声の無い台詞（manifest にあって Clip が無い）の数。</summary>
        public int MissingClips{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(TextAsset manifest,AudioClip[] clips,float volume){
            this.m_Manifest=manifest;
            this.m_Clips=clips??Array.Empty<AudioClip>();
            this.m_Volume=Mathf.Clamp01(volume);
        }

        /// <summary>字幕を日本語で出すか（Web は英語のみ。起動引数 -asteria-lang があればそれ）。</summary>
        public bool Japanese{
            get{
                if(Application.platform==RuntimePlatform.WebGLPlayer){return false;}
                if(this.languageOverride==0){
                    string[] args=Environment.GetCommandLineArgs();
                    int at=Array.IndexOf(args,"-asteria-lang");
                    this.languageOverride=at>=0&&at+1<args.Length?(args[at+1]=="ja"?1:2):3;
                }
                if(this.languageOverride==1){return true;}
                if(this.languageOverride==2){return false;}
                return Omni.Localization.OmniL10n.IsJapaneseEnvironment();
            }
        }

        /// <summary>いまの字幕（日本語なら語り以外に【話者】を付ける）。台詞が無ければ空。</summary>
        public string CurrentSubtitle=>Subtitle(this.timeline?.Current,this.Japanese);

        /// <summary>声のクレジット（台詞を流している間だけ。無ければ空）。</summary>
        public string CreditText=>this.timeline?.Current==null||this.manifest==null?string.Empty:string.Join(" / ",this.manifest.Credits);

        public static string Subtitle(AsteriaVoiceLine line,bool japanese){
            if(line==null){return string.Empty;}
            if(!japanese){return line.En;}
            return line.IsNarration?line.Ja:"【"+line.Speaker+"】"+line.Ja;
        }

        private void Awake(){
            if(this.m_Manifest==null){return;}
            try{
                this.manifest=AsteriaVoiceManifest.Parse(this.m_Manifest.text);
            }catch(FormatException e){
                Debug.LogError("[Asteria] 声の manifest を読めません: "+e.Message);
                return;
            }
            this.timeline=new AsteriaNarrationTimeline(this.manifest);
            foreach(AudioClip clip in this.m_Clips){if(clip!=null){this.clips[clip.name]=clip;}}
            foreach(AsteriaVoiceLine line in this.manifest.Lines){
                if(!this.clips.ContainsKey(System.IO.Path.GetFileNameWithoutExtension(line.File))){this.MissingClips++;}
            }
            this.source=this.gameObject.AddComponent<AudioSource>();
            this.source.playOnAwake=false;
            this.source.spatialBlend=0f;
            this.source.volume=this.m_Volume;
            // 声の加工（音の印ごと。台詞が変わるたびに値を替える）。WebGL の音声はフィルタを持たないので、そこでは掛からない
#if !(UNITY_WEBGL&&!UNITY_EDITOR)
            this.highPass=this.gameObject.AddComponent<AudioHighPassFilter>();
            this.lowPass=this.gameObject.AddComponent<AudioLowPassFilter>();
            this.reverb=this.gameObject.AddComponent<AudioReverbFilter>();
            this.distortion=this.gameObject.AddComponent<AudioDistortionFilter>();
#endif
            this.ApplyTreatment(null);
            if(this.MissingClips>0&&!AsteriaContentGate.ExpectsDeliveredClips){Debug.LogWarning($"[Asteria] 音声の無い台詞が {this.MissingClips} 件あります。");}
        }

        /// <summary>配信（Addressables）で届いた声を足す。足したあとの音声の無い台詞の数を数え直す。manifest を読めていなければ（Awake で失敗）足さない。</summary>
        public void AddClips(IEnumerable<AudioClip> added){
            if(added==null){throw new ArgumentNullException(nameof(added));}
            foreach(AudioClip clip in added){if(clip!=null){this.clips[clip.name]=clip;}}
            if(this.manifest==null){return;}
            this.MissingClips=0;
            foreach(AsteriaVoiceLine line in this.manifest.Lines){
                if(!this.clips.ContainsKey(System.IO.Path.GetFileNameWithoutExtension(line.File))){this.MissingClips++;}
            }
        }

        /// <summary>ビルドの間だけ（Editor の Scene 処理から）、Scene に埋めた声を外す。声は配信で届く（AsteriaContentLoader）。</summary>
        public void ClearEmbeddedClips(){this.m_Clips=Array.Empty<AudioClip>();}

        /// <summary>Scene に埋めた声の数（配信に出したビルドで 0 になることの確認用）。</summary>
        public int EmbeddedClipCount=>this.m_Clips.Length;

        /// <summary>物語の時刻 from 秒から語りを始める（流れていれば飛ぶ）。読み込めていなければ false。</summary>
        public bool PlayFrom(double from){
            if(this.timeline==null){return false;}
            this.playing=true;
            this.timeline.Seek(from);
            this.StartCurrent();
            return true;
        }

        /// <summary>語りを止める（時計はそのまま。字幕と声は消える）。</summary>
        public void Stop(){
            this.playing=false;
            this.pendingClip=null;
            if(this.source!=null){this.source.Stop();}
            this.timeline?.Seek(this.timeline.Time);
        }

        private string webCredit="";

        private void Update(){
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                string credit=this.playing?this.CreditText:string.Empty;
                if(credit!=this.webCredit){this.webCredit=credit;AsteriaWebBridge.SetCredit(credit);}
            }
            if(!this.playing||this.timeline==null){return;}
            this.timeline.Advance(UnityEngine.Time.unscaledDeltaTime);
            if(this.timeline.LineChanged){this.StartCurrent();}
            else if(this.pendingClip!=null){
                // 読み込みの完了待ち（Advance の後なので、Offset は今のフレームの時計。台詞が替わったときは StartCurrent が pending を消している）
                if(this.pendingClip.loadState==AudioDataLoadState.Loaded){AudioClip ready=this.pendingClip;this.pendingClip=null;this.PlayLoaded(ready);}
                else if(this.pendingClip.loadState==AudioDataLoadState.Failed){Debug.LogWarning("[Asteria][Web] 声の音声を読み込めません: "+this.pendingClip.name);this.pendingClip=null;}
            }
        }

        /// <summary>Web で、声の音声データを何本先まで読んでおくか。ogg は「Load In Background なし・Preload なし」なので、Web では Play の前に LoadAudioData が要る（読み込み前の Play は鳴らない）。</summary>
        public const int WebPreloadAhead=3;
        private AudioClip pendingClip;

        private void StartCurrent(){
            if(this.source==null){return;}
            this.pendingClip=null;
            AsteriaVoiceLine line=this.timeline.Current;
            // Web: 台詞の無い区間（最初の台詞は 5.43 秒開始）でも、次の台詞を先に読み込んでおく
            if(line==null&&Application.platform==RuntimePlatform.WebGLPlayer){this.PreloadUpcoming(this.timeline.Time);}
            if(line==null){this.source.Stop();return;}
            if(!this.clips.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(line.File),out AudioClip clip)){this.source.Stop();return;}
            this.ApplyTreatment(line);
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                this.ManageWebLoading(line);
                if(clip.loadState!=AudioDataLoadState.Loaded){
                    // 読み込みが終わるまで待ち、終わったら（時計の進んだ分の途中から）流す
                    this.source.Stop();
                    if(clip.loadState==AudioDataLoadState.Failed){Debug.LogWarning("[Asteria][Web] 声の音声を読み込めません: "+clip.name);return;}
                    this.pendingClip=clip;
                    return;
                }
            }
            this.PlayLoaded(clip);
        }

        private void PlayLoaded(AudioClip clip){
            this.source.clip=clip;
            this.source.time=(float)Math.Clamp(this.timeline.Offset,0,Math.Max(0,clip.length-0.05));
            this.source.Play();
        }

        /// <summary>Web: 時刻 time より後に始まる最初の台詞から WebPreloadAhead 本の音声データを読み込む（台詞の無い区間用）。</summary>
        private void PreloadUpcoming(double time){
            IReadOnlyList<AsteriaVoiceLine> lines=this.manifest.Lines;
            for(int i=0;i<lines.Count;i++){
                if(!(lines[i].Start>time)){continue;}
                for(int k=i;k<Math.Min(lines.Count,i+WebPreloadAhead+1);k++){
                    if(this.clips.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(lines[k].File),out AudioClip c)&&c.loadState==AudioDataLoadState.Unloaded){c.LoadAudioData();}
                }
                return;
            }
        }

        /// <summary>Web: いまの台詞と、先の WebPreloadAhead 本の音声データを読み込み、2 本より前の台詞の音声データは捨てる（デコード後の PCM でメモリを使い切らない）。</summary>
        private void ManageWebLoading(AsteriaVoiceLine current){
            IReadOnlyList<AsteriaVoiceLine> lines=this.manifest.Lines;
            int index=-1;
            for(int i=0;i<lines.Count;i++){if(ReferenceEquals(lines[i],current)){index=i;break;}}
            if(index<0){return;}
            for(int i=Math.Max(0,index-6);i<Math.Min(lines.Count,index+WebPreloadAhead+1);i++){
                if(!this.clips.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(lines[i].File),out AudioClip c)){continue;}
                if(i>=index&&i<=index+WebPreloadAhead){if(c.loadState==AudioDataLoadState.Unloaded){c.LoadAudioData();}}
                else if(i<index-2&&c.loadState==AudioDataLoadState.Loaded){c.UnloadAudioData();}
            }
        }

        private void ApplyTreatment(AsteriaVoiceLine line){
            if(line!=null&&!AsteriaVoiceTreatment.IsKnown(line.Sound)){Debug.LogWarning("[Asteria] 声の音の印が未知です（加工しません）: "+line.Id+" "+line.Sound);}
            AsteriaVoiceTreatmentSettings t=AsteriaVoiceTreatment.For(line?.Sound);
            this.CurrentTreatment=t;
            this.source.volume=this.m_Volume*t.Gain;
            if(this.highPass==null){return;}
            this.highPass.cutoffFrequency=t.HighPassHz;
            this.lowPass.cutoffFrequency=t.LowPassHz;
            this.reverb.reverbPreset=t.Reverb;
            if(t.Reverb!=AudioReverbPreset.Off){this.reverb.reverbLevel=t.ReverbLevel;}
            this.reverb.enabled=t.Reverb!=AudioReverbPreset.Off;
            this.distortion.distortionLevel=t.Distortion;
            this.distortion.enabled=t.Distortion>0;
            this.source.volume=this.m_Volume*t.Gain;
        }

        private void OnGUI(){
            if(!this.playing||this.timeline?.Current==null){return;}
            bool japanese=this.Japanese;
            float scale=Screen.height/1080f;
            this.EnsureStyles(japanese,scale);
            string text=this.CurrentSubtitle;
            float width=Screen.width*0.7f;
            Rect box=new(Screen.width*0.15f,Screen.height-150*scale,width,110*scale);
            GUI.color=new Color(0,0,0,0.55f);
            GUI.DrawTexture(box,Texture2D.whiteTexture);
            GUI.color=Color.white;
            Outlined(box,text,this.subtitleStyle,Mathf.Max(1f,2*scale));
            string credit=this.CreditText;
            // Web は日本語のフォントを同梱しないので、クレジット（VOICEVOX:日本語の話者名）はブラウザの文字で出す（Update で渡す）
            if(credit.Length>0&&Application.platform!=RuntimePlatform.WebGLPlayer){Outlined(new Rect(Screen.width-760*scale,12*scale,740*scale,26*scale),credit,this.creditStyle,Mathf.Max(1f,scale));}
        }

        /// <summary>輪郭つきの文字（星と混ざらないよう、緑系の文字に黒の輪郭を付ける。HUD の規則）。</summary>
        private static void Outlined(Rect rect,string text,GUIStyle style,float width){
            Color color=style.normal.textColor;
            style.normal.textColor=Color.black;
            foreach(Vector2 d in new[]{new Vector2(-1,0),new Vector2(1,0),new Vector2(0,-1),new Vector2(0,1)}){
                GUI.Label(new Rect(rect.x+d.x*width,rect.y+d.y*width,rect.width,rect.height),text,style);
            }
            style.normal.textColor=color;
            GUI.Label(rect,text,style);
        }

        private void EnsureStyles(bool japanese,float scale){
            int size=Mathf.RoundToInt(30*scale),creditSize=Mathf.RoundToInt(15*scale);
            if(this.subtitleStyle!=null&&this.subtitleStyle.fontSize==size){return;}
            Font font=null;
            if(japanese){
                this.japaneseFont??=Font.CreateDynamicFontFromOSFont(new[]{"Yu Gothic UI","Meiryo UI","Meiryo","MS UI Gothic","Noto Sans CJK JP","Arial"},size);
                font=this.japaneseFont;
            }
            this.subtitleStyle=new GUIStyle(GUI.skin.label){fontSize=size,alignment=TextAnchor.MiddleCenter,wordWrap=true,font=font};
            this.subtitleStyle.normal.textColor=new Color(0.82f,1f,0.86f);
            this.creditStyle=new GUIStyle(GUI.skin.label){fontSize=creditSize,alignment=TextAnchor.MiddleRight,font=font};
            this.creditStyle.normal.textColor=new Color(0.7f,0.95f,0.75f,0.9f);
        }

        private void OnDestroy(){
            if(this.japaneseFont!=null){Destroy(this.japaneseFont);}
        }
    }
}
