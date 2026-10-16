using System;
using Omni.PlanetSurface;
using UnityEngine;
using UnityEngine.InputSystem;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 自由カメラ（物語の後の探検、M3）。Asteria.unity の FreeCamera（惑星の中心の Logical Transform、回転なし）に付き、Main Camera を動かします。
    /// キー: W/S 前後、A/D 左右、E/Space 上、Q/左 Ctrl 下、左 Shift で 4 倍、右ボタンを押しながらマウスで見回し、ホイールで速さの倍率。
    /// 入力があるフレームだけ動かし、入力が無いフレームはカメラの姿勢に触れない（撮影の自動化や物語の進行がカメラを置いても、次の入力で引き継ぐ）。
    /// 計算は AsteriaFreeCameraModel（高さに比例した速度、中央都市区の外は高度 20 km の下限）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaFreeCamera:MonoBehaviour{
        /// <summary>マウスの 1 画素あたりの視線の変化（ラジアン）。</summary>
        public const double LookRadiansPerPixel=0.0025;
        /// <summary>走る（左 Shift）の倍率。</summary>
        public const double BoostFactor=4;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private L.Transform m_Viewer;

        private AsteriaFreeCameraModel m_Model;
        private AsteriaHeightSource m_Height;
        private bool m_Engaged;
        private double m_SpeedScale=1;

        /// <summary>計算の状態（Play 中、Start の後）。</summary>
        public AsteriaFreeCameraModel Model=>this.m_Model;
        /// <summary>入力で動かしている最中か。</summary>
        public bool Engaged=>this.m_Engaged;
        /// <summary>速さの倍率（ホイール）。</summary>
        public double SpeedScale=>this.m_SpeedScale;

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,L.Transform viewer){
            this.m_Shading=shading;
            this.m_Viewer=viewer;
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Viewer==null){
                Debug.LogError("[Asteria] 自由カメラの参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            AsteriaLayout layout=this.m_Shading.Layout;
            this.m_Height=new AsteriaHeightSource(this.m_Shading.World,layout);
            this.m_Model=new AsteriaFreeCameraModel(layout.Radius,AsteriaLayout.CentralCityRadius,
                (x,y,z)=>this.m_Height.SampleHeightMeters(new SurfaceVector(x,y,z),0),
                (x,y,z)=>{
                    AsteriaFrames.BodyToLayout(x,y,z,out double lx,out double ly,out double lz);
                    return layout.Distance(lx,ly,lz,layout.Spire);
                });
        }

        private void Update(){
            if(this.m_Model==null){return;}
            Keyboard keyboard=Keyboard.current;
            Mouse mouse=Mouse.current;
            if(keyboard==null&&mouse==null){this.m_Engaged=false;return;}
            Vector3 move=Vector3.zero;
            double boost=1;
            if(keyboard!=null){
                // 1・2: 名所の塔の空中通路（900 m、1,600 m）の真ん中へ移る（スパイアを見る）
                if(keyboard.digit1Key.wasPressedThisFrame){this.GoToWalkway(0);return;}
                if(keyboard.digit2Key.wasPressedThisFrame){this.GoToWalkway(1);return;}
                move.z=Axis(keyboard.wKey.isPressed,keyboard.sKey.isPressed);
                move.x=Axis(keyboard.dKey.isPressed,keyboard.aKey.isPressed);
                move.y=Axis(keyboard.eKey.isPressed||keyboard.spaceKey.isPressed,keyboard.qKey.isPressed||keyboard.leftCtrlKey.isPressed);
                if(keyboard.leftShiftKey.isPressed){boost=BoostFactor;}
            }
            Vector2 look=Vector2.zero;
            if(mouse!=null){
                if(mouse.rightButton.isPressed){
                    Vector2 delta=mouse.delta.ReadValue();
                    look=new Vector2((float)(delta.x*LookRadiansPerPixel),(float)(delta.y*LookRadiansPerPixel));
                }
                float scroll=mouse.scroll.ReadValue().y;
                if(scroll!=0){this.m_SpeedScale=Math.Clamp(this.m_SpeedScale*Math.Pow(1.2,Math.Sign(scroll)),0.05,50);}
            }
            if(move==Vector3.zero&&look==Vector2.zero){this.m_Engaged=false;return;}
            this.Drive(move,look,boost*this.m_SpeedScale,Time.unscaledDeltaTime);
        }

        /// <summary>
        /// 入力 1 回分（dt 秒）を、いまのカメラの姿勢から（動いていなければ引き継いで）進めて、カメラへ書きます。キー入力と同じ経路（撮影の自動化の fly も使う）。
        /// 引き継げない（位置が求められない）ときは false。
        /// </summary>
        public bool Drive(Vector3 move,Vector2 look,double boost,double dt){
            if(this.m_Model==null){return false;}
            if(!this.m_Engaged){
                if(!this.TrySync()){return false;}
                this.m_Engaged=true;
            }
            this.m_Model.Step(dt,move,look,boost);
            this.Apply();
            return true;
        }

        /// <summary>いまのカメラの姿勢から状態を引き継ぎます。</summary>
        private bool TrySync(){
            if(!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 center)||
               !AsteriaMath.TryDifference(eye,center,out double x,out double y,out double z)||!(Math.Sqrt(x*x+y*y+z*z)>0)){return false;}
            Vector3 forward=this.m_Viewer.transform.forward;
            this.m_Model.SyncFrom(x,y,z,forward.x,forward.y,forward.z);
            return true;
        }

        private void Apply(){
            AsteriaFreeCameraModel m=this.m_Model;
            m.Forward(out double fx,out double fy,out double fz);
            double r=Math.Sqrt(m.X*m.X+m.Y*m.Y+m.Z*m.Z);
            var up=new Vector3((float)(m.X/r),(float)(m.Y/r),(float)(m.Z/r));
            this.m_Viewer.LocalPosition=AsteriaMath.Vector(m.X,m.Y,m.Z);
            this.m_Viewer.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(new Vector3((float)fx,(float)fy,(float)fz),up));
            this.m_Viewer.SyncUnityTransform();
        }

        /// <summary>位置（天体座標、m）と向き（方位・仰角、ラジアン）へ移る。</summary>
        public bool Teleport(double x,double y,double z,double yaw,double pitch){
            if(this.m_Model==null){return false;}
            this.m_Model.Teleport(x,y,z,yaw,pitch);
            this.m_Engaged=true;
            this.Apply();
            return true;
        }

        /// <summary>名所の塔の index 番目の空中通路の真ん中へ移る（AsteriaViewpoints.Walkway）。通路が無ければ false。</summary>
        public bool GoToWalkway(int index){
            if(this.m_Model==null||index<0||index>=AsteriaViewpoints.WalkwayCount(this.m_Shading.World)){return false;}
            AsteriaViewpoint v=AsteriaViewpoints.Walkway(this.m_Shading.World,this.m_Shading.Layout,this.m_Height,index);
            this.m_Model.Teleport(v.X,v.Y,v.Z,v.Yaw,v.Pitch);
            this.m_Engaged=true;
            this.Apply();
            return true;
        }

        /// <summary>次の入力で、いまのカメラの姿勢から引き継ぎ直す（撮影の自動化がカメラを置いたあと）。</summary>
        public void Release(){
            this.m_Engaged=false;
        }

        private static float Axis(bool positive,bool negative)=>(positive?1f:0f)-(negative?1f:0f);
    }
}
