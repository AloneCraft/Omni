using UnityEngine;
using UnityEngine.InputSystem;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// Earth2 の決まった飛行を再生する(<see cref="Earth2FlightPath"/>)。Play に入ると道筋をたどり、同じ GameObject の <see cref="EarthOrbitCamera"/> の姿勢を決める。
    /// 自由飛行(<see cref="Earth2FreeFlight"/>)のキーやマウスで手で動かすと止まり、F キーで最初から飛び直す。
    /// カメラの部品より先に動かし(<c>DefaultExecutionOrder</c>)、同じフレームのうちに姿勢が書かれるようにする。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EarthOrbitCamera))]
    public sealed class Earth2Flight:MonoBehaviour{
        [SerializeField] private bool playOnStart=true;
        [SerializeField,Min(0.01f)] private float speed=1f;

        private EarthOrbitCamera orbit;
        private double time;

        /// <summary>再生中か。</summary>
        public bool Playing{get;private set;}
        /// <summary>道筋の上の時刻(秒)。</summary>
        public double Time=>this.time;
        /// <summary>道筋を最後まで飛んだか。</summary>
        public bool Finished=>this.time>=Earth2FlightPath.Duration;
        public bool PlayOnStart{get=>this.playOnStart;set=>this.playOnStart=value;}

        /// <summary>最初から飛ぶ。</summary>
        public void Play(){this.time=0;this.Playing=true;this.Apply();}
        /// <summary>止める(姿勢はそのまま)。</summary>
        public void Stop(){this.Playing=false;}
        /// <summary>時刻 t へ移って止める。</summary>
        public void Seek(double t){this.time=System.Math.Clamp(t,0.0,Earth2FlightPath.Duration);this.Playing=false;this.Apply();}

        private void Start(){
#if UNITY_EDITOR
            // 撮影の道具(Earth2Capture)が動いている間は自動で飛ばない(撮る姿勢を上書きしないように)
            if(UnityEditor.SessionState.GetBool("Earth2Capture.Active",false)){return;}
#endif
            // Player の測定(起動の引数 -earth2Measure)では、記録の部品が待ちの後に飛び始める。
            if(Application.isPlaying&&Earth2FlightRecorder.RequestedOutput()!=null){this.gameObject.AddComponent<Earth2FlightRecorder>();return;}
            // 脚本つきの飛行(Earth2Cinematic)があれば、そちらが最初から飛ぶ(F キーでこの決まった飛行へ)。
            var cinematic=this.GetComponent<Earth2Cinematic>();
            if(cinematic!=null&&cinematic.PlayOnStart){return;}
            if(this.playOnStart&&Application.isPlaying){this.Play();}
        }

        private void Update(){
            if(!Application.isPlaying){return;}
            Keyboard keyboard=Keyboard.current;Mouse mouse=Mouse.current;
            if(keyboard!=null&&keyboard.fKey.wasPressedThisFrame){this.Play();return;}
            // 手で動かしたら止める(自由飛行のキー、カメラの部品のマウス操作)
            if(this.Playing&&(Earth2FreeFlight.AnyMoveKey(keyboard)||(mouse!=null&&(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.scroll.ReadValue().y!=0f)))){this.Stop();return;}
            if(!this.Playing){return;}
            this.time+=UnityEngine.Time.deltaTime*this.speed;
            if(this.time>=Earth2FlightPath.Duration){this.time=Earth2FlightPath.Duration;this.Playing=false;}
            this.Apply();
        }

        private void Apply(){
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            Earth2FlightPath.Pose p=Earth2FlightPath.Evaluate(this.time);
            this.orbit.SetPose(p.Latitude,p.Longitude,p.AltitudeMeters,p.Heading,p.Pitch);
        }
    }
}
