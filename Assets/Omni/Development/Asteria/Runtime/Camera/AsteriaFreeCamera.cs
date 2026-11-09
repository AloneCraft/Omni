using System;
using Omni.PlanetSurface;
using UnityEngine;
using UnityEngine.InputSystem;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 自由カメラ（物語の後の探検、M3）。Asteria.unity の FreeCamera（惑星の中心の Logical Transform、回転なし）に付き、Main Camera を動かします。
    /// キー: W/S 前後、A/D 左右、E/Space 上、Q/左 Ctrl 下、左 Shift で 4 倍、右ボタンを押しながらマウスで見回し、ホイールで速さの倍率。
    /// 1・2 で名所の塔の空中通路へ（飛行に戻る）、3 で夜の通りの歩行へ（通りの原点 s = 0・x = 0、北向き。通りが置かれているときだけ。置かれていなければ入らず <see cref="LastWalkRefusal"/> に残す）。歩行の間は上下の入力が効かず、ホイールの倍率は 0.5〜2。
    /// 入力があるフレームだけ動かし、入力が無いフレームはカメラの姿勢に触れない（撮影の自動化や物語の進行がカメラを置いても、次の入力で引き継ぐ）。
    /// 計算は AsteriaFreeCameraModel（高さに比例した速度、中央都市区の外は高度 20 km の下限。歩行は AsteriaWalkArea の範囲と障害物）。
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

        /// <summary>歩行の間のホイールの倍率の範囲。</summary>
        public const double WalkScaleMin=0.5,WalkScaleMax=2;

        private AsteriaFreeCameraModel m_Model;
        private AsteriaHeightSource m_Height;
        private bool m_Engaged;
        private double m_SpeedScale=1,m_WalkScale=1;
        private AsteriaWalkArea m_WalkArea;
        private AsteriaStreet m_Street;
        private Func<bool> m_StreetPresence;

        /// <summary>直近の歩行に入れなかった理由・歩行をやめた理由（記録。入れたら null）。</summary>
        public string LastWalkRefusal{get;private set;}

        /// <summary>計算の状態（Play 中、Start の後）。</summary>
        public AsteriaFreeCameraModel Model=>this.m_Model;
        /// <summary>入力で動かしている最中か。</summary>
        public bool Engaged=>this.m_Engaged;
        /// <summary>速さの倍率（ホイール。歩行の間は歩行の倍率）。</summary>
        public double SpeedScale=>this.Walking?this.m_WalkScale:this.m_SpeedScale;
        /// <summary>歩行の状態か。</summary>
        public bool Walking=>this.m_Model!=null&&this.m_Model.Walking;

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

        /// <summary>試験用: Start（Scene の参照と地形）の代わりに、計算の状態・視点・歩ける範囲・夜の通りが置かれているかの問い合わせを与える（省略すると Scene の AsteriaStreet を探す）。</summary>
        internal void ConfigureForTests(AsteriaFreeCameraModel model,L.Transform viewer,AsteriaWalkArea walkArea,Func<bool> streetPresence=null){
            this.m_Model=model;this.m_Viewer=viewer;this.m_WalkArea=walkArea;this.m_StreetPresence=streetPresence;
        }

        /// <summary>
        /// 夜の通りが置かれているか。歩行の障害物（<see cref="AsteriaStreetLayout.WalkSolids"/>）は通りの設備の配置から決まるので、通りが無い（置いていない・片付けた）ときに歩くと、
        /// 何も見えない所で見えない障害物に止められる。そのため通りが無いときは歩行に入らず、歩行中に通りが無くなれば飛行へ戻る。
        /// </summary>
        public bool StreetPresent{
            get{
                if(this.m_StreetPresence!=null){return this.m_StreetPresence();}
                if(this.m_Street==null){this.m_Street=FindAnyObjectByType<AsteriaStreet>();}
                return this.m_Street!=null&&this.m_Street.Shown;
            }
        }

        private void Update(){
            this.ProcessInput(Keyboard.current,Mouse.current,Time.unscaledDeltaTime);
        }

        /// <summary>
        /// 1 フレーム分の入力（Input System の機器の状態）を処理する。Update が今の機器で呼ぶ（試験は InputTestFixture の機器で同じ経路を呼ぶ）。
        /// </summary>
        internal void ProcessInput(Keyboard keyboard,Mouse mouse,double dt){
            if(this.m_Model==null){return;}
            if(this.Walking&&!this.StreetPresent){
                // 通りが片付けられた（street:off、物語の片付け）: 見えない障害物で止められないよう、飛行へ戻る
                this.ExitWalk();this.m_Engaged=false;
                this.LastWalkRefusal="夜の通りが片付けられたので歩行をやめました。";
            }
            if(keyboard==null&&mouse==null){this.m_Engaged=false;return;}
            Vector3 move=Vector3.zero;
            double boost=1;
            if(keyboard!=null){
                // 1・2: 歩行をやめ、名所の塔の空中通路（900 m、1,600 m）の真ん中へ移る（スパイアを見る）
                if(keyboard.digit1Key.wasPressedThisFrame){this.ExitWalk();this.GoToWalkway(0);return;}
                if(keyboard.digit2Key.wasPressedThisFrame){this.ExitWalk();this.GoToWalkway(1);return;}
                // 3: 夜の通りの歩行（通りの原点、北向き）
                if(keyboard.digit3Key.wasPressedThisFrame){this.EnterWalk(0,0,0);return;}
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
                if(scroll!=0){
                    double step=Math.Pow(1.2,Math.Sign(scroll));
                    if(this.Walking){this.m_WalkScale=Math.Clamp(this.m_WalkScale*step,WalkScaleMin,WalkScaleMax);}
                    else{this.m_SpeedScale=Math.Clamp(this.m_SpeedScale*step,0.05,50);}
                }
            }
            if(move==Vector3.zero&&look==Vector2.zero){this.m_Engaged=false;return;}
            this.Drive(move,look,boost*this.SpeedScale,dt);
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
            m.Up(out double ux,out double uy,out double uz);
            var up=new Vector3((float)ux,(float)uy,(float)uz);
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
            if(this.m_Model==null||this.m_Shading==null||index<0||index>=AsteriaViewpoints.WalkwayCount(this.m_Shading.World)){return false;}
            AsteriaViewpoint v=AsteriaViewpoints.Walkway(this.m_Shading.World,this.m_Shading.Layout,this.m_Height,index);
            this.m_Model.Teleport(v.X,v.Y,v.Z,v.Yaw,v.Pitch);
            this.m_Engaged=true;
            this.Apply();
            return true;
        }

        /// <summary>次の入力で、いまのカメラの姿勢から引き継ぎ直す（撮影の自動化がカメラを置いたあと。歩行の間は通りの範囲へ写して引き継ぐ）。</summary>
        public void Release(){
            this.m_Engaged=false;
        }

        /// <summary>夜の通りの歩ける範囲（名所の塔の Site から作る。Site が無ければ false で歩行に入らない）。</summary>
        public bool TryGetWalkArea(out AsteriaWalkArea area){
            if(this.m_WalkArea==null&&this.m_Shading!=null&&
               AsteriaStreetFrame.TryFromLandmarks(FindAnyObjectByType<AsteriaLandmarks>(),this.m_Shading.World,out AsteriaStreetFrame frame)){
                this.m_WalkArea=AsteriaWalkArea.ForStreet(frame);
            }
            area=this.m_WalkArea;
            return area!=null;
        }

        /// <summary>
        /// 夜の通りの歩行に入る: 通りの局所 s（北、m）・x（東、m）に、方位 yawRadians（通りの北 0・東 +）・仰角 pitchRadians で立つ（目の高さは床 + 1.7 m）。
        /// 範囲の外・障害物の内側は寄せる。入れなければ false で、状態は変えず、理由を <see cref="LastWalkRefusal"/> に残す:
        /// Play 中で通りの枠が作れない、夜の通りが置かれていない（<see cref="StreetPresent"/>）、歩ける所が無い。
        /// </summary>
        public bool EnterWalk(double s,double x,double yawRadians,double pitchRadians=0){
            if(this.m_Model==null){return false;}
            if(!this.StreetPresent){
                this.LastWalkRefusal="夜の通りが置かれていないので歩行に入れません（street:on か物語の D2 で置いてから）。";
                return false;
            }
            if(!this.TryGetWalkArea(out AsteriaWalkArea area)){
                this.LastWalkRefusal="通りの枠を作れません（名所の塔の Site がありません）。";
                return false;
            }
            if(!this.m_Model.EnterWalk(area,x,s,yawRadians,pitchRadians)){
                this.LastWalkRefusal=area.LastSettleFailure;
                return false;
            }
            this.LastWalkRefusal=null;
            this.m_Engaged=true;
            this.Apply();
            return true;
        }

        /// <summary>歩行をやめて飛行へ戻る（位置と向きはそのまま）。</summary>
        public void ExitWalk(){
            this.m_Model?.ExitWalk();
        }

        private static float Axis(bool positive,bool negative)=>(positive?1f:0f)-(negative?1f:0f);
    }
}
