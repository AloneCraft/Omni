using System;
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Asteria{
    /// <summary>
    /// Web（WebGPU）の Player の入口。ブラウザは、利用者の操作より前の音の再生を許さないので、起動したら「クリックかタップで始める」の画面を出し、最初の入力で物語
    /// （AsteriaStoryDirector.PlayFrom(0)）を始める。URL の ?autostart=1 なら、ゲートを省いて始める（自動検証用。音はブラウザの制約で鳴らないことがある）。
    /// 5 秒ごとに、診断の行（[Asteria][Web] …）をコンソールへ出す: フレーム時間の最大と 95 パーセンタイル、Scene BRG の有効、惑星の地表の準備中のセル数、物語の時計。
    /// Windows・Editor では何もしない。Asteria.unity は変えない（起動時に自分で作る）。
    /// </summary>
    public sealed class AsteriaWebEntry:MonoBehaviour{
        private const float ProbeSeconds=5f;
        private AsteriaStoryDirector story;
        private AsteriaNarration narration;
        private AsteriaPlanetSurface planet;
        private AsteriaAmbientMusic music;
        private bool started,autostart,warmed,startRequested,probe,probeAdded;
        private int warmedShots;
        private float lastProbe,maxFrame;
        private readonly List<float> frames=new();
        private GUIStyle titleStyle,hintStyle;

        /// <summary>URL の問い合わせに probe=1 があるか。物語は始めず、開始ゲートも出さずに、近景の確認（<see cref="AsteriaWebProbe"/>）を準備運転のあとに行う。</summary>
        public static bool WantsProbe(string url)=>!string.IsNullOrEmpty(url)&&url.Contains("probe=1");

        /// <summary>URL の問い合わせに autostart=1 があるか（Web の Player だけ）。</summary>
        public static bool WantsAutostart(string url)=>!string.IsNullOrEmpty(url)&&(url.Contains("autostart=1")||url.Contains("autostart=true"));

#if UNITY_WEBGL&&!UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize(){
            var go=new GameObject("AsteriaWebEntry"){hideFlags=HideFlags.DontSave};
            DontDestroyOnLoad(go);
            go.AddComponent<AsteriaWebEntry>();
        }
#endif

        private void Start(){
            this.story=FindAnyObjectByType<AsteriaStoryDirector>();
            // Asteria の Scene でなければ（同じプロジェクトの他のデモの Web ビルド）、何もしない
            if(this.story==null){Destroy(this.gameObject);return;}
            this.narration=FindAnyObjectByType<AsteriaNarration>();
            this.planet=FindAnyObjectByType<AsteriaPlanetSurface>();
            this.music=FindAnyObjectByType<AsteriaAmbientMusic>();
            this.autostart=WantsAutostart(Application.absoluteURL);
            this.probe=WantsProbe(Application.absoluteURL);
            if(this.probe){this.started=true;}   // 物語を始めず、開始ゲートも出さない
            // 準備運転: 物語の各ショットの位置へ一瞬ずつカメラを置き、描画のパイプライン（WebGPU は初めて使う組合せを描くとき数百 ms〜1 秒止まる）・地表のセル・
            // 近景の区画を、開始ゲートの間に先に作っておく。URL に warmup=0 があれば省く（診断用）。
            if(this.story!=null&&!(Application.absoluteURL??string.Empty).Contains("warmup=0")){this.StartCoroutine(this.Warmup());}
            else{this.warmed=true;}
            Debug.Log("[Asteria][Web] 入口: story="+(this.story!=null)+" narration="+(this.narration!=null)+" autostart="+this.autostart+" url="+Application.absoluteURL);
        }

        private void Update(){
            float dt=Time.unscaledDeltaTime;
            this.frames.Add(dt*1000f);
            this.maxFrame=Mathf.Max(this.maxFrame,dt*1000f);
            if(this.probe&&this.warmed&&!this.probeAdded){this.probeAdded=true;this.gameObject.AddComponent<AsteriaWebProbe>();}
            if(!this.started&&this.story!=null&&(this.autostart||AnyInput())){this.startRequested=true;}
            if(!this.started&&this.startRequested&&this.warmed&&!AsteriaContentGate.Pending){this.Begin();}
            if(Time.realtimeSinceStartup-this.lastProbe>=ProbeSeconds){this.lastProbe=Time.realtimeSinceStartup;this.Probe();}
        }

        private static bool AnyInput(){
            // クリックかタップだけ（キーは自由カメラが読むので、始まった直後に物語が止まる。ブラウザの音声の解禁もマウス・タッチの操作でしか行われない）
            Mouse mouse=Mouse.current;Touchscreen touch=Touchscreen.current;
            return (mouse!=null&&mouse.leftButton.wasPressedThisFrame)||(touch!=null&&touch.primaryTouch.press.wasPressedThisFrame);
        }

        /// <summary>各ショットの始まりの少し後へ ApplyAt でカメラを置き、WarmFrames フレーム描いてから次へ。終わったら物語の始め（0 秒）へ戻す。</summary>
        private IEnumerator Warmup(){
            const int WarmFrames=4;
            IReadOnlyList<AsteriaStoryShot> shots=AsteriaStoryTimeline.All;
            float began=Time.realtimeSinceStartup;
            // 準備運転の失敗で開始を塞がない（例外はログに出る。物語は準備運転なしでも動く）
            try{
                foreach(AsteriaStoryShot shot in shots){
                    this.story.ApplyAt(shot.Start+Math.Min(1.0,shot.Length*0.5));
                    for(int i=0;i<WarmFrames;i++){yield return null;}
                    this.warmedShots++;
                }
                this.story.ApplyAt(0);
                yield return null;
            }finally{
                this.warmed=true;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,"[Asteria][Web] 準備運転が終わりました: {0} ショット、{1:0.#} 秒",shots.Count,Time.realtimeSinceStartup-began));
        }

        private void Begin(){
            this.started=true;
            bool ok=this.story.PlayFrom(0);
            Debug.Log("[Asteria][Web] 物語を始めます: PlayFrom(0)="+ok);
        }

        private void Probe(){
            this.frames.Sort();
            float p95=this.frames.Count>0?this.frames[Math.Min(this.frames.Count-1,(int)(this.frames.Count*0.95))]:0f;
            AsteriaTerrainDiagnostics d=this.planet!=null?this.planet.Diagnostics:default;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[Asteria][Web] t={0:0.#}s frames={1} p95={2:0.0}ms max={3:0.0}ms brg={4} notReadyCells={5} drawnCells={6} inFlight={7} story={8} clock={9:0.#}s voice={10} id={11} bgmClips={12} bgmGain={13:0.##}",
                Time.realtimeSinceStartup,this.frames.Count,p95,this.maxFrame,RadialSceneBatchRendererService.IsActive,d.NotReadyCells,d.DrawnCells,d.CellsInFlight,
                this.story!=null&&this.story.Active,this.narration!=null?this.narration.ClockSeconds:0.0,
                this.narration!=null&&this.narration.IsAudioPlaying,this.narration!=null?this.narration.CurrentId:"",this.music!=null?this.music.WebClipCount:-1,this.music!=null?this.music.CurrentGain:-1f));
            this.frames.Clear();
            this.maxFrame=0f;
        }

        private void OnGUI(){
            if(this.started||this.story==null){return;}
            float scale=Screen.height/1080f;
            string hint=this.warmed?"Click or tap to begin (sound on)":"Loading... "+this.warmedShots+"/"+AsteriaStoryTimeline.All.Count;
            this.titleStyle??=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter};
            this.hintStyle??=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter};
            this.titleStyle.fontSize=Mathf.RoundToInt(80*scale);this.hintStyle.fontSize=Mathf.RoundToInt(28*scale);
            // 読み込み中は不透明な黒（準備運転でカメラが動くのを見せない）
            GUI.color=new Color(0,0,0,this.warmed?0.6f:1f);
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
            GUI.color=new Color(0.82f,1f,0.86f,1f);
            GUI.Label(new Rect(0,Screen.height*0.36f,Screen.width,120*scale),"ASTERIA",this.titleStyle);
            GUI.Label(new Rect(0,Screen.height*0.36f+130*scale,Screen.width,50*scale),hint,this.hintStyle);
            GUI.color=Color.white;
        }
    }
}
