using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Earth.Demo{
    /// <summary>
    /// 決まった飛行(R5)を再生する。Play に入ると <see cref="EarthFlightPath"/> の道筋をたどり、同じ GameObject の <see cref="EarthOrbitCamera"/> の姿勢を決める。
    /// 数字キー・マウスのボタン・ホイールで手で動かすと止まる。F キーで最初から飛び直す。
    /// カメラの部品より先に動かし(<c>DefaultExecutionOrder</c>)、同じフレームのうちに姿勢が書かれるようにする。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EarthOrbitCamera))]
    public sealed class EarthFlight:MonoBehaviour{
        [SerializeField] private bool playOnStart=true;
        [SerializeField,Min(0.01f)] private float speed=1f;

        private EarthOrbitCamera orbit;
        private double time;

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
        }

        private void Update(){
            Keyboard keyboard=Keyboard.current;
            if(keyboard!=null&&keyboard.fKey.wasPressedThisFrame){this.Play();return;}
            if(!this.Playing){return;}
            if(ManualInput(keyboard,Mouse.current)){this.Stop();return;}
            this.Step(UnityEngine.Time.deltaTime*this.speed);
        }

        private static bool ManualInput(Keyboard keyboard,Mouse mouse){
            if(keyboard!=null){
                for(int i=0;i<EarthOrbitCamera.Presets.Length;i++){
                    if(keyboard[Key.Digit1+i].wasPressedThisFrame){return true;}
                }
            }
            return mouse!=null&&(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.scroll.ReadValue().y!=0f);
        }

        private void Step(double dt){
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            this.time+=dt;
            if(this.time>=EarthFlightPath.Duration){this.time=EarthFlightPath.Duration;this.Playing=false;}
            EarthFlightPath.Pose p=EarthFlightPath.Evaluate(this.time);
            this.orbit.SetPose(p.Latitude,p.Longitude,p.AltitudeMeters,p.Heading,p.Pitch);
        }
    }
}
