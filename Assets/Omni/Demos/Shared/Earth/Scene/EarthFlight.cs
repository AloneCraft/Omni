using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Earth.Demo{
    /// <summary>
    /// 決まった飛行(R5)を再生する。Play に入ると <see cref="EarthFlightPath"/> の道筋をたどり、同じ GameObject の <see cref="EarthOrbitCamera"/> の姿勢を決める。
    /// 数字キー・マウスのボタン・ホイールで手で動かすと止まる。F キーで最初から飛び直す。
    /// 画面の下にシークバーを出す: つまみで道筋の上の時刻を選ぶ(その場で止まる)。時刻(秒)と高度を表示する。
    /// 再生/一時停止ボタンかスペースキー、左右キーで 0.1 秒(Shift で 1 秒)ずつ動かす、H キーでバーを隠す・出す。
    /// カメラの部品より先に動かし(<c>DefaultExecutionOrder</c>)、同じフレームのうちに姿勢が書かれるようにする。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EarthOrbitCamera))]
    public sealed class EarthFlight:MonoBehaviour{
        [SerializeField] private bool playOnStart=true;
        [SerializeField,Min(0.01f)] private float speed=1f;

        [SerializeField] private bool showSeekBar=true;

        private EarthOrbitCamera orbit;
        private double time;
        private double altitudeMeters;
        private static bool pointerOverBar;

        /// <summary>マウスがシークバーの上にあるか。カメラの操作(<see cref="EarthOrbitCamera"/>)がバーへの操作で動かないように見る。</summary>
        public static bool PointerOverBar=>pointerOverBar;

        /// <summary>再生中か。</summary>
        public bool Playing{get;private set;}
        /// <summary>道筋の上の時刻(秒)。</summary>
        public double Time=>this.time;

        /// <summary>最初から飛ぶ。</summary>
        public void Play(){this.time=0;this.Playing=true;this.Step(0);}
        /// <summary>止める(姿勢はそのまま)。</summary>
        public void Stop(){this.Playing=false;}

        private void Start(){
#if UNITY_EDITOR
            // 撮影の道具(EarthCapture)が動いている間は自動で飛ばない(撮る姿勢を上書きしないように)
            if(UnityEditor.SessionState.GetBool("EarthCapture.Active",false)){return;}
#endif
            if(this.playOnStart){this.Play();}
#if UNITY_EDITOR
            this.ApplyEditorFlags();
#endif
        }

#if UNITY_EDITOR
        // 点滅などの原因を層ごとに切り分けるための Editor 用の旗(Temp/EarthPlayFlags.txt の行)。ファイルが無ければ何もしない。
        //   seek=49.76     その時刻(秒)へ移って止まって始める(再現用)
        //   trees=off      木(近く・遠く)を止める
        //   rocks=off      岩を止める
        //   post=off       カメラの後処理(ブルーム・レンズフレアなど)を切る
        private void ApplyEditorFlags(){
            string path=System.IO.Path.Combine("Temp","EarthPlayFlags.txt");
            if(!System.IO.File.Exists(path)){return;}
            foreach(string line in System.IO.File.ReadAllLines(path)){
                string flag=line.Trim().ToLowerInvariant();
                if(flag.StartsWith("seek=",StringComparison.Ordinal)&&double.TryParse(flag.Substring(5),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)){this.Seek(seconds);}
                else if(flag=="post=off"){
                    // カメラの後処理(ブルーム・レンズフレアなど)を切る。URP を直に参照しないよう、名前で探して設定する。
                    Camera camera=Camera.main;
                    Component data=camera!=null?camera.GetComponent("UniversalAdditionalCameraData"):null;
                    System.Reflection.PropertyInfo property=data!=null?data.GetType().GetProperty("renderPostProcessing"):null;
                    if(property!=null){property.SetValue(data,false);}
                }
                else if(flag=="trees=off"||flag=="rocks=off"){
                    foreach(EarthGroundScatter item in FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Include,FindObjectsSortMode.None)){
                        bool isTree=item.gameObject.name.IndexOf("Tree",StringComparison.OrdinalIgnoreCase)>=0;
                        if((flag=="trees=off")==isTree){item.gameObject.SetActive(false);}
                    }
                }
            }
        }
#endif

        private void Update(){
            Keyboard keyboard=Keyboard.current;
            Mouse mouse=Mouse.current;
            pointerOverBar=this.showSeekBar&&mouse!=null&&BarRect().Contains(new Vector2(mouse.position.x.ReadValue(),Screen.height-mouse.position.y.ReadValue()));
            if(keyboard!=null){
                if(keyboard.fKey.wasPressedThisFrame){this.Play();return;}
                if(keyboard.hKey.wasPressedThisFrame){this.showSeekBar=!this.showSeekBar;}
                if(keyboard.spaceKey.wasPressedThisFrame){this.TogglePlay();}
                bool shift=keyboard.shiftKey.isPressed;
                if(keyboard.leftArrowKey.wasPressedThisFrame){this.Seek(this.time-(shift?1.0:0.1));}
                if(keyboard.rightArrowKey.wasPressedThisFrame){this.Seek(this.time+(shift?1.0:0.1));}
            }
            if(!this.Playing){return;}
            if(ManualInput(keyboard,mouse)){this.Stop();return;}
            this.Step(UnityEngine.Time.deltaTime*this.speed);
        }

        private static bool ManualInput(Keyboard keyboard,Mouse mouse){
            if(keyboard!=null){
                for(int i=0;i<EarthOrbitCamera.Presets.Length;i++){
                    if(keyboard[Key.Digit1+i].wasPressedThisFrame){return true;}
                }
            }
            // バーの上での操作は、手でカメラを動かす操作ではない
            if(pointerOverBar){return false;}
            return mouse!=null&&(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.scroll.ReadValue().y!=0f);
        }

        private void Step(double dt){
            this.time+=dt;
            if(this.time>=EarthFlightPath.Duration){this.time=EarthFlightPath.Duration;this.Playing=false;}
            this.ApplyPose();
        }

        private void ApplyPose(){
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            EarthFlightPath.Pose p=EarthFlightPath.Evaluate(this.time);
            this.altitudeMeters=p.AltitudeMeters;
            this.orbit.SetPose(p.Latitude,p.Longitude,p.AltitudeMeters,p.Heading,p.Pitch);
        }

        /// <summary>道筋の上の時刻(秒)へ移り、そこで止める。</summary>
        public void Seek(double seconds){
            this.Playing=false;
            this.time=Math.Clamp(seconds,0.0,EarthFlightPath.Duration);
            this.ApplyPose();
        }

        private void TogglePlay(){
            if(this.Playing){this.Stop();return;}
            if(this.time>=EarthFlightPath.Duration-1e-6){this.Play();}else{this.Playing=true;}
        }

        // 画面の大きさに合わせた倍率(高さ 720 画素で 1 倍)
        private static float Scale=>Mathf.Max(1f,Screen.height/720f);

        // 画面(左上が原点)の中のバーの長方形
        private static Rect BarRect(){
            float s=Scale;
            float height=100f*s;
            return new Rect(16f*s,Screen.height-height-16f*s,Screen.width-32f*s,height);
        }

        private void OnGUI(){
            if(!this.showSeekBar||!Application.isPlaying){return;}
            float s=Scale;
            Rect bar=BarRect();
            GUI.Box(bar,GUIContent.none);
            GUIStyle label=new GUIStyle(GUI.skin.label){fontSize=Mathf.RoundToInt(16*s),alignment=TextAnchor.MiddleLeft,richText=false};
            GUIStyle button=new GUIStyle(GUI.skin.button){fontSize=Mathf.RoundToInt(16*s)};
            float pad=10f*s;
            Rect buttonRect=new Rect(bar.x+pad,bar.y+pad,92f*s,26f*s);
            if(GUI.Button(buttonRect,this.Playing?"一時停止":"再生",button)){this.TogglePlay();}
            string altitude=this.altitudeMeters>=1000.0?(this.altitudeMeters/1000.0).ToString("0.00")+" km":this.altitudeMeters.ToString("0.0")+" m";
            string text="時刻 "+this.time.ToString("0.00")+" / "+EarthFlightPath.Duration.ToString("0.0")+" 秒    高度 "+altitude+"    (左右キー 0.1 秒、Shift 1 秒、スペース 再生/停止、H 隠す)";
            GUI.Label(new Rect(buttonRect.xMax+pad,bar.y+pad,bar.width-buttonRect.width-3f*pad,26f*s),text,label);
            // 今のカメラの姿勢。そのまま撮影(EarthCapture の -earthPoses)へ貼れる形(名前=緯度,経度,高度km,向き,俯角)で出す。
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            string pose="姿勢 p="+this.orbit.LatitudeDegrees.ToString("0.0000")+","+this.orbit.LongitudeDegrees.ToString("0.0000")+","+(this.orbit.AltitudeMeters/1000.0).ToString("0.0000")+","+this.orbit.HeadingDegrees.ToString("0.0")+","+this.orbit.PitchDegrees.ToString("0.0")+"    (緯度,経度,高度km,向き,俯角)";
            GUI.Label(new Rect(bar.x+pad,bar.y+pad+28f*s,bar.width-2f*pad,26f*s),pose,label);
            Rect sliderRect=new Rect(bar.x+pad,bar.y+pad+62f*s,bar.width-2f*pad,24f*s);
            float value=GUI.HorizontalSlider(sliderRect,(float)this.time,0f,(float)EarthFlightPath.Duration);
            if(Mathf.Abs(value-(float)this.time)>1e-4f){this.Seek(value);}
        }
    }
}
