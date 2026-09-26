using System;
using System.Globalization;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.InputSystem;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem.unity の進行役（"SolarSystem Director"）。1フレームを「時計 → 暦 → 天体 → カメラ → 照明」の順に一括で処理します。
    /// 天体・カメラの Logical 位置はここだけが書き、HUD（SolarSystemHud）と自動化（SolarSystemAutomation）はこの API を通して操作します。
    /// 操作: WASD/QE 移動、右ドラッグ 視点、ホイール 速度、Shift 加速、1〜8 惑星・9 月・0 太陽へジャンプ、Esc 追従解除、
    /// , . 時間倍率、/ 逆行、Space 停止、Backspace 現在時刻、L ラベル表示。
    /// 起動時の時刻は現在の UTC。起動引数・URL クエリ solar-epoch=&lt;ISO 8601&gt; / solar-timescale=&lt;倍率&gt;、または m_EpochOverrideUtc で固定できます。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class SolarSystemDirector:MonoBehaviour,SolarSystemCameraController.IBodyState{
        public const string EpochArgument="solar-epoch=";
        public const string TimeScaleArgument="solar-timescale=";
        [SerializeField]private SolarSystemBody[] m_Bodies=new SolarSystemBody[SolarBodies.Count];
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private Light m_Sun;
        [Tooltip("空なら起動時の UTC。ISO 8601（例 2026-09-26T00:00:00Z）を入れるとその時刻から始めます。")]
        [SerializeField]private string m_EpochOverrideUtc="";
        [SerializeField]private double m_InitialTimeScale=24;
        [SerializeField]private SolarBody m_StartTarget=SolarBody.Earth;
        [SerializeField]private double m_MinimumAltitudeFraction=0.02;
        [SerializeField]private double m_ExposureCompensation=SolarSystemLighting.DefaultExposureCompensation;
        [SerializeField]private double m_IntensityAt1Au=SolarSystemLighting.DefaultIntensityAt1Au;

        private SolarSystemClock m_Clock;
        private SolarSystemSimulation m_Simulation;
        private readonly SolarSystemCameraController m_CameraController=new SolarSystemCameraController();
        private readonly SolarSystemLighting m_Lighting=new SolarSystemLighting();
        private bool m_RightLook,m_Started;
        private SolarSystemInputSnapshot? m_InjectedInput;

        public SolarSystemClock Clock=>this.m_Clock;
        public SolarSystemSimulation Simulation=>this.m_Simulation;
        public SolarSystemCameraController CameraController=>this.m_CameraController;
        public SolarSystemLighting Lighting=>this.m_Lighting;
        public Camera RenderCamera=>this.m_Camera;
        public L.Transform CameraPose=>this.m_CameraPose;
        public SolarSystemBody[] Bodies=>this.m_Bodies;
        public bool Started=>this.m_Started;
        /// <summary>HUD がポインタの下にあると true。視点操作とホイールを止めます。</summary>
        public bool PointerOverUi{get;set;}
        /// <summary>画面の下端を HUD が覆う高さの比（SolarSystemHud がレイアウトのたびに設定します）。遠景の構図で除きます。</summary>
        public float BottomOccludedFraction{get;set;}
        public bool LabelsVisible{get;set;}=true;
        /// <summary>軌道線（惑星は日心、月は地心の楕円）を表示するか。O キーで切り替えます。</summary>
        public bool OrbitsVisible{get;set;}=true;
        /// <summary>true の間は Input System を読まず、<see cref="InjectInput"/> の値だけを使います（自動化の固定ショット用）。</summary>
        public bool InputSuppressed{get;set;}

        /// <summary>SolarSystemSceneBuilder が同じ Scene の参照を設定します。</summary>
        public void Configure(SolarSystemBody[] bodies,L.Transform cameraPose,Camera renderCamera,Light sun){
            this.m_Bodies=bodies;this.m_CameraPose=cameraPose;this.m_Camera=renderCamera;this.m_Sun=sun;
        }

        public L.Vector3 Position(SolarBody body)=>this.m_Simulation.Position(body);
        public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;

        private void Start(){
            if(!Application.isPlaying){return;}
            this.m_Simulation=new SolarSystemSimulation(SolarSystemSimulation.MoonMassFractionFromCatalog());
            this.m_Clock=new SolarSystemClock(ResolveEpoch(this.m_EpochOverrideUtc,Environment.GetCommandLineArgs(),Application.absoluteURL));
            this.m_Clock.SetScale(ResolveTimeScale(this.m_InitialTimeScale,Environment.GetCommandLineArgs(),Application.absoluteURL));
            this.m_CameraController.MinimumAltitudeFraction=this.m_MinimumAltitudeFraction;
            this.m_Lighting.ExposureCompensation=this.m_ExposureCompensation;this.m_Lighting.IntensityAt1Au=this.m_IntensityAt1Au;
            this.EvaluateAndApply();
            this.m_CameraController.PlaceRelative(this.m_StartTarget,SolarSystemCameraController.ArrivalOffset(this.m_StartTarget,this),this);
            this.WriteCamera();
            this.UpdateLight(0);
            this.m_Started=true;
            if(!Application.isEditor){QualitySettings.vSyncCount=1;Application.targetFrameRate=-1;}
        }

        private void Update(){
            if(!Application.isPlaying||!this.m_Started){return;}
            float dt=UnityEngine.Time.unscaledDeltaTime;
            SolarSystemInputSnapshot input=this.m_InjectedInput??(this.InputSuppressed?new SolarSystemInputSnapshot():this.ReadInput());
            this.m_InjectedInput=null;input.DeltaTime=dt;
            if(input.Overview.HasValue){this.ShowOverview(input.Overview.Value);input.Overview=null;}
            this.m_Clock.Advance(dt);
            this.EvaluateAndApply();
            this.m_CameraController.Update(input,this);
            this.WriteCamera();
            this.UpdateLight(dt);
        }

        /// <summary>次のフレームの入力を差し替えます（自動化・テスト用）。</summary>
        public void InjectInput(SolarSystemInputSnapshot input){this.m_InjectedInput=input;}

        /// <summary>時刻を移して、その時刻の配置を直ちに反映します。</summary>
        public void SetEpoch(DateTime utc){this.m_Clock.SetUtc(utc);this.EvaluateAndApply();this.RefreshCamera();}
        public void JumpTo(SolarBody body){this.InjectInput(new SolarSystemInputSnapshot{Jump=body});}

        /// <summary>遠景へ移動します。Sun は太陽全体、惑星はその軌道全体（遠日点距離の円）が画面に入る位置で、到着後は太陽を追従します。</summary>
        public void ShowOverview(SolarBody scope){
            if(scope==SolarBody.Moon){throw new ArgumentOutOfRangeException(nameof(scope));}
            double extent=scope==SolarBody.Sun?this.Radius(SolarBody.Sun):
                PlanetEphemeris.AphelionDistance(scope,this.m_Clock.TtSeconds/(36525.0*86400.0));
            Double3 hint=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(SolarBody.Sun));
            Double3 offset=SolarSystemCameraController.OverviewOffset(extent,this.m_Camera.fieldOfView,this.m_Camera.aspect,hint,
                1-2*Mathf.Clamp(this.BottomOccludedFraction,0,0.45f));
            this.m_CameraController.TravelTo(SolarBody.Sun,offset,this);
        }

        /// <summary>
        /// 固定ショット用に、天体から見た配置へカメラを置いて追従します。
        /// distanceInRadii: 天体中心からの距離（赤道半径の倍数）。phaseDegrees: 太陽方向から黄道北まわりに回した角度（0 で昼側の真正面）。
        /// elevationDegrees: 黄道面から北への仰角。lookYawDegrees: 天体中心を向いた後に黄道北まわりに振る角度（縁を画面に入れる調査用）。
        /// </summary>
        public void PlaceShot(SolarBody body,double distanceInRadii,double phaseDegrees,double elevationDegrees,double lookYawDegrees=0){
            Double3 sunward=body==SolarBody.Sun?new Double3(0,0,-1):SolarSystemMath.Difference(this.Position(SolarBody.Sun),this.Position(body)).Normalized;
            V around=Q.AngleAxis((float)phaseDegrees,V.up)*SolarSystemMath.ToVector3(sunward);
            V axis=V.Cross(V.up,around);if(axis.sqrMagnitude<1e-8f){axis=V.right;}
            V direction=Q.AngleAxis(-(float)elevationDegrees,axis.normalized)*around;
            this.m_CameraController.PlaceRelative(body,SolarSystemMath.ToDouble3(direction.normalized)*(this.Radius(body)*distanceInRadii),this);
            if(lookYawDegrees!=0){this.m_CameraController.SetRotation(Q.AngleAxis((float)lookYawDegrees,V.up)*this.m_CameraController.Rotation);}
            this.WriteCamera();this.UpdateLight(1);
        }

        private void RefreshCamera(){
            if(this.m_CameraController.CurrentMode!=SolarSystemCameraController.Mode.Free){
                this.m_CameraController.Update(new SolarSystemInputSnapshot(),this);
            }
            this.WriteCamera();this.UpdateLight(1);
        }

        private void EvaluateAndApply(){
            this.m_Simulation.Evaluate(this.m_Clock.TtSeconds);
            this.m_Simulation.Apply(this.m_Bodies);
        }

        private void WriteCamera(){
            if(this.m_CameraPose==null){return;}
            this.m_CameraPose.LocalPosition=this.m_CameraController.Position;
            this.m_CameraPose.LocalRotation=SolarSystemMath.Rotation(this.m_CameraController.Rotation);
            this.m_CameraPose.SyncUnityTransform();
        }

        private void UpdateLight(double dt){
            this.m_Lighting.Update(this.m_CameraController.Position,this,dt);
            if(this.m_Sun==null){return;}
            this.m_Sun.transform.rotation=Q.LookRotation(SolarSystemMath.ToVector3(this.m_Lighting.Direction));
            this.m_Sun.intensity=(float)this.m_Lighting.Intensity;
        }

        private SolarSystemInputSnapshot ReadInput(){
            var input=new SolarSystemInputSnapshot();
            Keyboard k=Keyboard.current;Mouse m=Mouse.current;
            if(k!=null){
                V move=V.zero;
                if(k.wKey.isPressed){move.z+=1;}
                if(k.sKey.isPressed){move.z-=1;}
                if(k.aKey.isPressed){move.x-=1;}
                if(k.dKey.isPressed){move.x+=1;}
                if(k.qKey.isPressed){move.y-=1;}
                if(k.eKey.isPressed){move.y+=1;}
                input.Move=move;input.Boost=k.leftShiftKey.isPressed||k.rightShiftKey.isPressed;
                SolarBody? digit=JumpKey(k);
                if(digit.HasValue&&input.Boost){if(digit.Value!=SolarBody.Moon){input.Overview=digit;}}
                else{input.Jump=digit;}
                input.Release=k.escapeKey.wasPressedThisFrame;
                if(k.commaKey.wasPressedThisFrame){this.m_Clock.Slower();}
                if(k.periodKey.wasPressedThisFrame){this.m_Clock.Faster();}
                if(k.slashKey.wasPressedThisFrame){this.m_Clock.ToggleReverse();}
                if(k.spaceKey.wasPressedThisFrame){this.m_Clock.TogglePause();}
                if(k.backspaceKey.wasPressedThisFrame){this.m_Clock.SetUtc(DateTime.UtcNow);}
                if(k.lKey.wasPressedThisFrame){this.LabelsVisible=!this.LabelsVisible;}
                if(k.oKey.wasPressedThisFrame){this.OrbitsVisible=!this.OrbitsVisible;}
            }
            if(m!=null){
                if(m.rightButton.wasPressedThisFrame){this.m_RightLook=!this.PointerOverUi;}
                if(!m.rightButton.isPressed){this.m_RightLook=false;}
                if(this.m_RightLook){input.LookDelta=m.delta.ReadValue();}
                if(!this.PointerOverUi){input.Scroll=Mathf.Sign(m.scroll.ReadValue().y)*(Mathf.Abs(m.scroll.ReadValue().y)>0?1:0);}
            }
            return input;
        }

        private static SolarBody? JumpKey(Keyboard k){
            if(k.digit1Key.wasPressedThisFrame||k.numpad1Key.wasPressedThisFrame){return SolarBody.Mercury;}
            if(k.digit2Key.wasPressedThisFrame||k.numpad2Key.wasPressedThisFrame){return SolarBody.Venus;}
            if(k.digit3Key.wasPressedThisFrame||k.numpad3Key.wasPressedThisFrame){return SolarBody.Earth;}
            if(k.digit4Key.wasPressedThisFrame||k.numpad4Key.wasPressedThisFrame){return SolarBody.Mars;}
            if(k.digit5Key.wasPressedThisFrame||k.numpad5Key.wasPressedThisFrame){return SolarBody.Jupiter;}
            if(k.digit6Key.wasPressedThisFrame||k.numpad6Key.wasPressedThisFrame){return SolarBody.Saturn;}
            if(k.digit7Key.wasPressedThisFrame||k.numpad7Key.wasPressedThisFrame){return SolarBody.Uranus;}
            if(k.digit8Key.wasPressedThisFrame||k.numpad8Key.wasPressedThisFrame){return SolarBody.Neptune;}
            if(k.digit9Key.wasPressedThisFrame||k.numpad9Key.wasPressedThisFrame){return SolarBody.Moon;}
            if(k.digit0Key.wasPressedThisFrame||k.numpad0Key.wasPressedThisFrame){return SolarBody.Sun;}
            return null;
        }

        /// <summary>起動時刻: 起動引数・URL クエリの solar-epoch、次に Scene の上書き値、どちらも無ければ現在の UTC。</summary>
        public static DateTime ResolveEpoch(string sceneOverride,string[] arguments,string url){
            string text=FindArgument(EpochArgument,arguments,url);
            if(string.IsNullOrEmpty(text)){text=sceneOverride;}
            if(!string.IsNullOrWhiteSpace(text)&&DateTime.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out DateTime parsed)){
                return DateTime.SpecifyKind(parsed,DateTimeKind.Utc);
            }
            return DateTime.UtcNow;
        }

        public static double ResolveTimeScale(double fallback,string[] arguments,string url){
            string text=FindArgument(TimeScaleArgument,arguments,url);
            if(!string.IsNullOrEmpty(text)&&double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)&&!double.IsNaN(value)&&!double.IsInfinity(value)){return value;}
            return fallback;
        }

        private static string FindArgument(string prefix,string[] arguments,string url){
            if(arguments!=null){
                foreach(string argument in arguments){
                    string trimmed=argument.TrimStart('-');
                    if(trimmed.StartsWith(prefix,StringComparison.Ordinal)){return trimmed.Substring(prefix.Length);}
                }
            }
            if(!string.IsNullOrEmpty(url)){
                int query=url.IndexOf('?');
                if(query>=0){
                    foreach(string pair in url.Substring(query+1).Split('&')){
                        if(pair.StartsWith(prefix,StringComparison.Ordinal)){return Uri.UnescapeDataString(pair.Substring(prefix.Length));}
                    }
                }
            }
            return null;
        }
    }
}
