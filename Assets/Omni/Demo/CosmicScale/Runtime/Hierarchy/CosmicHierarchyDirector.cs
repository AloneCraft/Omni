using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicHierarchy.unity の進行役（"CosmicHierarchy Director"）。再生位置 u を時間で進め、時刻 T（J2000.0 からの秒）を場面ごとの倍率で進め、
    /// <see cref="CosmicHierarchyShot.Evaluate"/> の結果をカメラ・動くノード（太陽・地球・月）・軌道線の Logical Transform と shader の global へ書きます。
    /// 露出（Post Process の postExposure）と BGM もここで扱います（CosmicScale の部品は CosmicScaleDirector 専用のため）。
    /// 起動引数・URL クエリ: cosmic-u=&lt;再生位置&gt;、cosmic-autoplay=0、cosmic-epoch=&lt;ISO 8601 の UTC、または J2000 からの秒&gt;、cosmic-lang=ja|en、cosmic-music=0。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class CosmicHierarchyDirector:MonoBehaviour{
        public const string EpochArgument="cosmic-epoch=";
        /// <summary>自動再生の1場面あたりの秒数。</summary>
        public const double SegmentSeconds=14.0;
        public const double OpeningHoldSeconds=4.0,EndingHoldSeconds=12.0;
        public const double TravelSpeed=1.2;
        public const double TimeWrapSeconds=3600.0;
        /// <summary>ドラッグ 1 画素あたりの回転（度）。</summary>
        public const double DragDegreesPerPixel=0.15;

        private static readonly int StateId=Shader.PropertyToID("_CosmicState");
        private static readonly int TimeId=Shader.PropertyToID("_CosmicTime");
        private static readonly int KeyLightId=Shader.PropertyToID("_CosmicKeyLight");
        private static readonly int SkyId=Shader.PropertyToID("_CosmicSky");

        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [Tooltip("階層のノード（CosmicHierarchyCatalog の順）。親からの相対位置を書きます。")]
        [SerializeField]private L.Transform[] m_Nodes=Array.Empty<L.Transform>();
        [Tooltip("ノードの本体（向きを書く。無ければ null）。")]
        [SerializeField]private L.Transform[] m_Bodies=Array.Empty<L.Transform>();
        [Tooltip("軌道線（月・地球・太陽）。")]
        [SerializeField]private L.Transform[] m_OrbitLines=Array.Empty<L.Transform>();
        [SerializeField]private Volume m_PostProcess;
        [SerializeField]private AudioSource m_Music;
        [SerializeField]private GameObject m_Observer;
        [SerializeField]private double m_StartU;
        [SerializeField,Range(0f,1f)]private float m_MusicVolume=0.4f;

        private CosmicHierarchyModel m_Model;
        private CosmicHierarchyState m_State;
        private readonly Vector4[] m_GlobalState=new Vector4[CosmicScaleDirector.MaxBodies];
        private ColorAdjustments m_Adjustments;
        private double m_U,m_Hold,m_Seconds,m_SimulationTime,m_DragYaw,m_DragPitch;
        private double? m_Target;
        private bool m_Playing=true,m_Started,m_MusicDisabled;

        public void Configure(L.Transform cameraPose,Camera camera,L.Transform[] nodes,L.Transform[] bodies,L.Transform[] orbitLines){
            this.m_CameraPose=cameraPose;this.m_Camera=camera;this.m_Nodes=nodes;this.m_Bodies=bodies;this.m_OrbitLines=orbitLines;
        }
        public void ConfigurePresentation(Volume postProcess,AudioSource music,GameObject observer){this.m_PostProcess=postProcess;this.m_Music=music;this.m_Observer=observer;}

        public bool Started=>this.m_Started;
        public bool Playing{get=>this.m_Playing;set=>this.m_Playing=value;}
        public double U=>this.m_U;
        public double SimulationTime=>this.m_SimulationTime;
        public CosmicHierarchyModel Model=>this.m_Model;
        public CosmicHierarchyState State=>this.m_State;
        public Camera RenderCamera=>this.m_Camera;
        public GameObject Observer=>this.m_Observer;
        public bool UiHidden{get;set;}
        public bool TechVisible{get;set;}
        public bool MusicMuted{get;set;}
        public bool AnyInputSeen{get;private set;}
        public bool InputSuppressed{get;set;}
        public event Action LanguageToggleRequested;
        /// <summary>今の再生位置で重力レンズの描画が要るか（CosmicLensPass が読む）。</summary>
        public static bool LensActive{get;private set;}

        private void Start(){
            this.m_Model=CosmicHierarchyModel.Default;
            this.m_State=new CosmicHierarchyState();
            string[] arguments=Environment.GetCommandLineArgs();
            string start=CosmicScaleDirector.FindArgument(CosmicScaleDirector.StartArgument,arguments,Application.absoluteURL);
            this.m_U=start!=null&&double.TryParse(start,NumberStyles.Float,CultureInfo.InvariantCulture,out double u)?u:this.m_StartU;
            if(CosmicScaleDirector.FindArgument(CosmicScaleDirector.AutoplayArgument,arguments,Application.absoluteURL)=="0"){this.m_Playing=false;}
            this.m_SimulationTime=ParseEpoch(CosmicScaleDirector.FindArgument(EpochArgument,arguments,Application.absoluteURL),DateTime.UtcNow);
            this.m_Hold=this.m_U<=0?OpeningHoldSeconds:0;
            this.m_MusicDisabled=CosmicScaleMusic.IsDisabledByArguments(arguments,Application.absoluteURL);
            if(this.m_Music!=null){this.m_Music.loop=true;this.m_Music.playOnAwake=false;this.m_Music.spatialBlend=0;this.m_Music.volume=this.m_MusicVolume;}
            this.m_Started=true;
            this.WriteStaticNodes();
            this.Apply();
        }

        private void OnDisable(){LensActive=false;}

        /// <summary>開始時刻（J2000.0 からの秒）。ISO 8601 の UTC か秒の数値。読めなければ <paramref name="fallback"/>。</summary>
        public static double ParseEpoch(string text,DateTime fallback){
            if(!string.IsNullOrEmpty(text)){
                if(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)){return seconds;}
                if(DateTime.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out DateTime utc)){return CosmicOrbit.SecondsSinceJ2000(utc);}
            }
            return CosmicOrbit.SecondsSinceJ2000(fallback);
        }

        private void Update(){
            if(!this.m_Started){return;}
            double dt=Math.Min(Time.unscaledDeltaTime,0.1);
            this.m_Seconds=(this.m_Seconds+dt)%TimeWrapSeconds;
            if(!this.InputSuppressed){this.ReadInput();}
            this.Advance(dt);
            if(this.m_Playing||this.m_Target.HasValue){this.m_SimulationTime+=this.m_State.TimeRate*dt;}
            this.Apply();
            this.UpdateMusic();
        }

        /// <summary>再生位置を直接設定します（自動化・受入）。</summary>
        public void Seek(double u){this.m_U=Math.Clamp(u,0,CosmicHierarchyShot.MaxU);this.m_Target=null;this.m_Hold=0;this.Apply();}
        /// <summary>時刻（J2000.0 からの秒）を直接設定します（自動化・受入の再現のため）。</summary>
        public void SetSimulationTime(double seconds){this.m_SimulationTime=seconds;this.Apply();}
        public void TravelTo(double u){this.m_Target=Math.Clamp(u,0,CosmicHierarchyShot.MaxU);this.m_Hold=0;}
        public void Restart(){this.m_U=0;this.m_Target=null;this.m_Hold=OpeningHoldSeconds;this.m_Playing=true;this.m_DragYaw=0;this.m_DragPitch=0;}
        public void SetDrag(double yaw,double pitch){this.m_DragYaw=yaw;this.m_DragPitch=Math.Clamp(pitch,-80,80);this.Apply();}
        public double DragYaw=>this.m_DragYaw;
        public double DragPitch=>this.m_DragPitch;

        private void Advance(double dt){
            if(this.m_Target.HasValue){
                double delta=this.m_Target.Value-this.m_U;
                double step=TravelSpeed*dt*Math.Max(0.25,Math.Min(1,Math.Abs(delta)));
                if(Math.Abs(delta)<=step){this.m_U=this.m_Target.Value;this.m_Target=null;}
                else{this.m_U+=Math.Sign(delta)*step;}
                return;
            }
            if(!this.m_Playing){return;}
            if(this.m_Hold>0){
                this.m_Hold-=dt;
                if(this.m_Hold<=0&&this.m_U>=CosmicHierarchyShot.MaxU){this.Restart();}
                return;
            }
            this.m_U=Math.Min(CosmicHierarchyShot.MaxU,this.m_U+dt/SegmentSeconds);
            if(this.m_U>=CosmicHierarchyShot.MaxU){this.m_Hold=EndingHoldSeconds;}
        }

        private void ReadInput(){
            Keyboard k=Keyboard.current;Mouse m=Mouse.current;
            if(k!=null){
                if(k.spaceKey.wasPressedThisFrame){this.m_Playing=!this.m_Playing;}
                if(k.rightArrowKey.wasPressedThisFrame){this.TravelTo(Math.Floor(this.m_U+0.5)+1);}
                if(k.leftArrowKey.wasPressedThisFrame){this.TravelTo(Math.Ceiling(this.m_U-0.5)-1);}
                if(k.homeKey.wasPressedThisFrame){this.Restart();}
                if(k.hKey.wasPressedThisFrame){this.UiHidden=!this.UiHidden;}
                if(k.f3Key.wasPressedThisFrame){this.TechVisible=!this.TechVisible;}
                if(k.lKey.wasPressedThisFrame){this.LanguageToggleRequested?.Invoke();}
                if(k.oKey.wasPressedThisFrame&&this.m_Observer!=null){this.m_Observer.SetActive(!this.m_Observer.activeSelf);}
                if(k.mKey.wasPressedThisFrame){this.MusicMuted=!this.MusicMuted;}
                if(k.anyKey.wasPressedThisFrame){this.AnyInputSeen=true;}
            }
            if(m==null){return;}
            float wheel=m.scroll.ReadValue().y;
            if(m.leftButton.wasPressedThisFrame||m.rightButton.wasPressedThisFrame||Math.Abs(wheel)>0.01f){this.AnyInputSeen=true;}
            if(Math.Abs(wheel)>0.01f){
                // ホイール 1 段（120）で 0.1 場面。前（上）へ回すと近づく。
                this.m_Playing=false;this.m_Target=null;
                this.m_U=Math.Clamp(this.m_U-wheel/120.0*0.1,0,CosmicHierarchyShot.MaxU);
            }
            if(m.leftButton.isPressed){
                // 左ドラッグで注視点のまわりに視点を回します（台本の向きに足すずれ。Home で戻ります）。
                Vector2 delta=m.delta.ReadValue();
                if(delta.sqrMagnitude>0){
                    this.m_DragYaw+=delta.x*DragDegreesPerPixel;
                    this.m_DragPitch=Math.Clamp(this.m_DragPitch-delta.y*DragDegreesPerPixel,-80,80);
                }
            }
        }

        /// <summary>カメラ・動くノード・軌道線の Logical 姿勢と shader の global を、今の u・T で書きます。</summary>
        public void Apply(){
            if(this.m_State==null){return;}
            CosmicHierarchyShot.Evaluate(this.m_Model,this.m_U,this.m_SimulationTime,this.m_DragYaw,this.m_DragPitch,this.m_State);
            double t=this.m_SimulationTime;
            foreach(string id in new[]{"Sun","Earth","Moon"}){
                int i=CosmicHierarchyCatalog.IndexOf(id);
                L.Transform node=Get(this.m_Nodes,i);
                if(node!=null){node.LocalPosition=CosmicMath.Vector(this.m_Model.LocalPosition(i,t));node.SyncUnityTransform();}
                L.Transform body=Get(this.m_Bodies,i);
                if(body!=null){body.LocalRotation=this.m_Model.Rotation(i,t).ToLogical();body.SyncUnityTransform();}
            }
            for(int line=0;line<CosmicHierarchyModel.OrbitLineCount;line++){
                L.Transform pose=Get(this.m_OrbitLines,line);
                if(pose==null){continue;}
                WriteOrbitLine(pose,this.m_Model.OrbitLine(line,t));
            }
            if(this.m_CameraPose!=null){
                this.m_CameraPose.LocalPosition=this.m_State.CameraPosition;
                this.m_CameraPose.LocalRotation=this.m_State.CameraRotation.ToLogical();
                this.m_CameraPose.SyncUnityTransform();
            }
            if(this.m_Camera!=null){this.m_Camera.fieldOfView=(float)CosmicHierarchyShot.VerticalFovDegrees;}
            LensActive=this.m_State.LensActive;
            WriteGlobals(this.m_Model,this.m_State,this.m_Seconds,this.m_GlobalState);
            this.ApplyExposure();
        }

        /// <summary>静的なノードの相対位置と向き（Scene の保存値と同じ。カタログを変えたときの食い違いを防ぐため起動時にも書きます）。</summary>
        private void WriteStaticNodes(){
            double t=this.m_SimulationTime;
            for(int i=0;i<CosmicHierarchyCatalog.Count;i++){
                L.Transform node=Get(this.m_Nodes,i);
                if(node!=null){node.LocalPosition=CosmicMath.Vector(this.m_Model.LocalPosition(i,t));node.SyncUnityTransform();}
                L.Transform body=Get(this.m_Bodies,i);
                if(body!=null){body.LocalRotation=this.m_Model.Rotation(i,t).ToLogical();body.SyncUnityTransform();}
            }
        }

        public static void WriteOrbitLine(L.Transform pose,CosmicOrbitLinePlacement placement){
            pose.LocalPosition=CosmicMath.Vector(placement.Center);
            pose.LocalRotation=placement.Rotation.ToLogical();
            L.Scalar scale=CosmicMath.Number(placement.SemiMajorAxis);
            pose.LocalScale=new L.Vector3(scale,scale,scale);
            pose.SyncUnityTransform();
        }

        private static L.Transform Get(L.Transform[] array,int index)=>array!=null&&index>=0&&index<array.Length?array[index]:null;

        /// <summary>shader の global を書きます（Edit モードの見た目を整えるため Scene Builder からも呼びます）。</summary>
        public static void WriteGlobals(CosmicHierarchyModel model,CosmicHierarchyState state,double seconds,Vector4[] buffer){
            CosmicNoiseVolume.EnsureGlobal();
            for(int i=0;i<buffer.Length;i++){
                buffer[i]=i<state.Fade.Length?new Vector4(state.Fade[i],state.Emission[i],state.Angle[i],state.Glow[i]):Vector4.zero;
            }
            Shader.SetGlobalVectorArray(StateId,buffer);
            Shader.SetGlobalVector(TimeId,new Vector4((float)seconds,(float)(seconds/60.0),0,0));
            // 主光源: 地球から太陽への実際の向き（月の満ち欠けと地球の昼夜が今の配置どおりになります）。
            CosmicVector sun=model.SunDirectionFromEarth(state.Time);
            Shader.SetGlobalVector(KeyLightId,new Vector4((float)sun.X,(float)sun.Y,(float)sun.Z,1.05f));
            // 空: 天の川の中では星と天の川の帯（帯の向きは銀河の円盤と一致）、外へ出たら淡い遠方の銀河の場、大規模構造では黒。
            int milkyWay=CosmicHierarchyCatalog.IndexOf("MilkyWay");
            double inside=CosmicMath.Difference(state.CameraPosition,state.World[milkyWay]).Length/CosmicHierarchyCatalog.All[milkyWay].Radius;
            float stars=(float)(1-CosmicMath.SmoothStep(1.0,1.6,inside));
            float field=(float)((1-stars)*(1-CosmicMath.SmoothStep(7.5,8.5,state.U)));
            Shader.SetGlobalVector(SkyId,new Vector4(stars,field*0.6f,(float)CosmicMath.SmoothStep(7.5,8.5,state.U),0));
        }

        private void ApplyExposure(){
            if(!Application.isPlaying||this.m_PostProcess==null){return;}
            if(this.m_Adjustments==null){
                // profile は実行時の複製を返すので、資産の値を書き換えません。
                if(!this.m_PostProcess.profile.TryGet(out this.m_Adjustments)){return;}
                this.m_Adjustments.postExposure.overrideState=true;
            }
            this.m_Adjustments.postExposure.value=this.m_State.ExposureEv;
        }

        private void UpdateMusic(){
            if(this.m_Music==null||this.m_Music.clip==null||this.m_MusicDisabled){return;}
            this.m_Music.mute=this.MusicMuted;
            bool gestureRequired=Application.platform==RuntimePlatform.WebGLPlayer;
            if(!this.m_Music.isPlaying&&(!gestureRequired||this.AnyInputSeen)){this.m_Music.Play();}
        }
    }
}
