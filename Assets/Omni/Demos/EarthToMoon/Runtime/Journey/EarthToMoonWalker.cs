using System;
using UnityEngine;
using UnityEngine.InputSystem;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 歩行モード(P10)。自由カメラ中にGで切り替え、地球(島・パッド・施設)か月面の地表から2km以内なら、その真下へ降りて目線1.7mで歩きます。
    /// 接地は描画と同じ高さ正本(EarthToMoonEarthSurface/EarthToMoonMoonSurface)へdoubleで投影し、施設はEarthToMoonWalkSurfaceの塊で表します。
    /// Unityの物理は使いません。歩き1.4m/s、Shiftで走り4m/s、Spaceでジャンプ、右ドラッグで見回し。重力は地球9.81、月1.62で、月では歩くと小さく跳ねます。
    /// 海には入れません(地形の標高が海面以下の所へは進みません)。姿勢はEarthToMoonDirector.MoveFreeで書き、「演出へ復帰」の経路にも残します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonWalker:MonoBehaviour{
        public const double EyeHeight=1.7,WalkSpeed=1.4,RunSpeed=4,EarthGravity=9.81,MoonGravity=1.62,JumpSpeed=2.6,MoonHopSpeed=1.1,MaximumEntryClearance=2000,SeaLevel=0.02;
        private const float LookSensitivity=0.12f,MaximumPitch=85;
        [SerializeField]private EarthToMoonDirector m_Director;
        [SerializeField]private EarthToMoonEarthSurface m_Earth;
        [SerializeField]private EarthToMoonMoonSurface m_Moon;
        [SerializeField]private L.Transform m_EarthFrame;
        [SerializeField]private L.Transform m_MoonFrame;
        private EarthToMoonWalkSurface earthFacility,moonFacility;
        private bool onMoon,grounded,look;
        private double feet,verticalSpeed;
        private V automationMove;
        private bool automationRun,automationJump;
        private double automationUntil;
        /// <summary>歩行中ならtrueです。</summary>
        public bool Active{get;private set;}
        /// <summary>月面を歩いているならtrueです。</summary>
        public bool OnMoon=>this.onMoon;
        /// <summary>直前にGを押したが歩けなかった理由(HUD表示用、空なら理由なし)です。</summary>
        public string LastRefusal{get;private set;}=string.Empty;

        /// <summary>Builderから参照を設定します。</summary>
        public void Configure(EarthToMoonDirector director,EarthToMoonEarthSurface earth,EarthToMoonMoonSurface moon,L.Transform earthFrame,L.Transform moonFrame){
            this.m_Director=director;this.m_Earth=earth;this.m_Moon=moon;this.m_EarthFrame=earthFrame;this.m_MoonFrame=moonFrame;
        }

        /// <summary>
        /// 足元の高さfeet(地形からのメートル)と上下の速さを、重力gravityで時間dtだけ進めます。groundTopは足元の歩行面の高さです。
        /// 空中なら落下し、歩行面に達したら着地します(速さ0)。接地中は段差分だけ歩行面へ合わせます。
        /// </summary>
        public static void StepVertical(ref double feet,ref double speed,ref bool grounded,double groundTop,double gravity,double dt){
            if(grounded&&speed<=0&&feet<=groundTop+1e-3){
                feet=groundTop;speed=0;return;
            }
            grounded=false;
            speed-=gravity*dt;
            feet+=speed*dt;
            if(feet<=groundTop){feet=groundTop;speed=0;grounded=true;}
        }

        /// <summary>
        /// 水平の一歩を受け入れるかを決め、足元の高さを時間dtだけ進めます。戻り値は一歩を受け入れたかどうかです(実行時の歩行と受入テストが同じ規則を使います)。
        /// currentTop/candidateTopは今の位置と一歩先の歩行面の高さで、一歩先が海か、段差StepHeightMetersより高ければ動きません。
        /// jumpなら接地中に跳び、hop(月面)なら接地中に動いたとき小さく跳ねます。
        /// </summary>
        public static bool StepFeet(double currentTop,double candidateTop,bool candidateWater,ref double feet,ref double speed,ref bool grounded,double gravity,double dt,bool jump,bool hop){
            bool moved=!candidateWater&&candidateTop-feet<=EarthToMoonWalkSurface.StepHeightMeters;
            double groundTop=currentTop;
            if(moved){groundTop=candidateTop;}
            if(grounded&&jump){speed=JumpSpeed;grounded=false;}
            else if(grounded&&hop&&moved){speed=MoonHopSpeed;grounded=false;}
            StepVertical(ref feet,ref speed,ref grounded,groundTop,gravity,dt);
            return moved;
        }

        private void Update(){
            if(!Application.isPlaying||this.m_Director==null){return;}
            Keyboard k=Keyboard.current;
            if(k!=null&&k.gKey.wasPressedThisFrame&&!this.m_Director.Returning){this.Toggle();}
            if(!this.m_Director.Free){this.LastRefusal=string.Empty;}
            if(this.Active&&(!this.m_Director.Free||this.m_Director.Returning)){this.Stop();}
            if(this.Active){this.Walk(Math.Min(UnityEngine.Time.unscaledDeltaTime,0.1),k,Mouse.current);}
        }

        /// <summary>
        /// 受入の自動操作用です。seconds秒間、キーボードの代わりに移動入力(x右、z前)を与え、jumpなら次の歩行フレームで1回跳びます。
        /// 毎フレームのUpdate、段差、接地、MoveFreeは実キーと同じ経路を通ります。
        /// </summary>
        public void SetAutomationInput(V move,bool run,bool jump,double seconds){
            this.automationMove=move;this.automationRun=run;this.automationJump=jump;
            this.automationUntil=UnityEngine.Time.realtimeSinceStartupAsDouble+seconds;
        }

        /// <summary>受入用の状態(足元の高さ、接地、施設の局所座標と歩行面の高さ、目線の地表クリアランス)です。</summary>
        public string DescribeState(){
            if(this.m_Director==null){return "director=null";}
            L.Vector3 p=this.m_Director.CameraPose.LocalPosition;
            L.Transform frame=this.m_EarthFrame;
            if(this.onMoon){frame=this.m_MoonFrame;}
            EarthToMoonMath.TryToLocal(p,frame,out double x,out double y,out double z);
            double clearance=double.NaN;
            if(this.onMoon&&this.m_Moon!=null){clearance=this.m_Moon.GetSurfaceClearanceMeters(p);}
            if(!this.onMoon&&this.m_Earth!=null){clearance=this.m_Earth.GetSurfaceClearanceMeters(p);}
            return FormattableString.Invariant($"active={this.Active}; onMoon={this.onMoon}; feet={this.feet:F3}; grounded={this.grounded}; verticalSpeed={this.verticalSpeed:F3}; local=({x:F2},{y:F2},{z:F2}); top={this.TopAt(p):F2}; eyeClearance={clearance:F3}; refusal={this.LastRefusal}");
        }

        /// <summary>歩行と浮遊を切り替えます。</summary>
        public void Toggle(){
            if(this.Active){this.Stop();return;}
            this.TryStart();
        }

        /// <summary>近い方の天体の地表から2km以内なら、真下の歩行面へ降りて歩き始めます。</summary>
        public bool TryStart(){
            if(this.m_Director==null){return false;}
            if(!this.m_Director.Free){this.m_Director.EnterFree();}
            L.Vector3 p=this.m_Director.CameraPose.LocalPosition;
            double earth=double.PositiveInfinity,moon=double.PositiveInfinity;
            if(this.m_Earth!=null&&this.m_Earth.isActiveAndEnabled){earth=this.m_Earth.GetSurfaceClearanceMeters(p);}
            if(this.m_Moon!=null&&this.m_Moon.isActiveAndEnabled){moon=this.m_Moon.GetSurfaceClearanceMeters(p);}
            if(Math.Min(earth,moon)>MaximumEntryClearance){this.LastRefusal=EarthToMoonText.Tr("Press G within 2 km of the surface to walk.","地表から2km以内でGを押すと歩けます。");return false;}
            this.onMoon=moon<earth;
            double top=this.TopAt(p);
            if(top>=EarthToMoonWalkSurface.SolidHeightMeters){this.LastRefusal=EarthToMoonText.Tr("You cannot walk directly on top of the tower or tether. Move a little away and press G.","塔やテザーの真上では歩けません。少し離れてからGを押してください。");return false;}
            if(!this.onMoon&&top<=0&&this.m_Earth.GetSurfaceHeightMeters(p)<=SeaLevel){this.LastRefusal=EarthToMoonText.Tr("You cannot walk on the sea. Press G over the island.","海の上では歩けません。島の上でGを押してください。");return false;}
            this.feet=top;this.verticalSpeed=0;this.grounded=true;this.look=false;
            this.m_Director.ExternalFreeMotion=true;this.Active=true;this.LastRefusal=string.Empty;
            this.m_Director.MoveFree(this.Project(p,this.feet),this.Level(EarthToMoonMath.UnityRotation(this.m_Director.CameraPose.LocalRotation),this.Up(p)));
            return true;
        }

        /// <summary>浮遊へ戻ります。</summary>
        public void Stop(){
            this.Active=false;
            if(this.m_Director!=null){this.m_Director.ExternalFreeMotion=false;}
        }

        private void OnDisable(){this.Stop();}

        private void Walk(double dt,Keyboard k,Mouse m){
            L.Vector3 p=this.m_Director.CameraPose.LocalPosition;
            V up=this.Up(p);
            Q rotation=EarthToMoonMath.UnityRotation(this.m_Director.CameraPose.LocalRotation);
            if(m!=null){
                if(m.rightButton.wasPressedThisFrame){this.look=!this.m_Director.PointerOverUi;}
                if(!m.rightButton.isPressed){this.look=false;}
                if(this.look){
                    Vector2 delta=m.delta.ReadValue();
                    rotation=Q.AngleAxis(delta.x*LookSensitivity,up)*rotation*Q.AngleAxis(-delta.y*LookSensitivity,V.right);
                }
            }
            rotation=this.Level(rotation,up);

            V input=V.zero;bool run=false,jump=false;
            if(k!=null){
                if(k.wKey.isPressed){input.z+=1;}
                if(k.sKey.isPressed){input.z-=1;}
                if(k.aKey.isPressed){input.x-=1;}
                if(k.dKey.isPressed){input.x+=1;}
                run=k.leftShiftKey.isPressed;jump=k.spaceKey.wasPressedThisFrame;
            }
            if(UnityEngine.Time.realtimeSinceStartupAsDouble<this.automationUntil){input=this.automationMove;run=this.automationRun;}
            if(this.automationJump){jump=true;this.automationJump=false;}
            L.Vector3 candidate=p;
            double currentTop=this.TopAt(p),candidateTop=currentTop;
            bool water=false;
            if(input.sqrMagnitude>0){
                V forward=V.ProjectOnPlane(rotation*V.forward,up).normalized;
                V right=V.Cross(up,forward).normalized;
                double speed=WalkSpeed;if(run){speed=RunSpeed;}
                V direction=(forward*input.z+right*input.x).normalized;
                candidate=EarthToMoonMath.Add(p,EarthToMoonMath.Scale(EarthToMoonMath.Local(direction.x,direction.y,direction.z),EarthToMoonMath.Number(speed*dt)));
                candidateTop=this.TopAt(candidate);
                water=!this.onMoon&&candidateTop<=0&&this.m_Earth.GetSurfaceHeightMeters(candidate)<=SeaLevel;
            }
            double gravity=EarthGravity;if(this.onMoon){gravity=MoonGravity;}
            bool moved=StepFeet(currentTop,candidateTop,water,ref this.feet,ref this.verticalSpeed,ref this.grounded,gravity,dt,jump,this.onMoon&&input.sqrMagnitude>0);
            if(!moved){candidate=p;}
            this.m_Director.MoveFree(this.Project(candidate,this.feet),rotation);
        }

        /// <summary>地形(描画と同じ高さ正本)から、足元+目線の高さへ投影します。</summary>
        private L.Vector3 Project(L.Vector3 position,double feetHeight){
            if(this.onMoon){return this.m_Moon.SetParentSpaceSurfaceClearance(position,feetHeight+EyeHeight);}
            return this.m_Earth.SetParentSpaceSurfaceClearance(position,feetHeight+EyeHeight);
        }

        /// <summary>施設の局所座標での歩行面の高さです。施設のframeがなければ地形の上(0)です。</summary>
        private double TopAt(L.Vector3 position){
            L.Transform frame=this.m_EarthFrame;
            if(this.onMoon){frame=this.m_MoonFrame;}
            if(frame==null||!EarthToMoonMath.TryToLocal(position,frame,out double x,out double _,out double z)){return 0;}
            if(this.onMoon){
                if(this.moonFacility==null){this.moonFacility=EarthToMoonWalkSurface.MoonArrival();}
                return this.moonFacility.TopAt(x,z);
            }
            if(this.earthFacility==null){this.earthFacility=EarthToMoonWalkSurface.EarthAnchor();}
            return this.earthFacility.TopAt(x,z);
        }

        /// <summary>天体の中心からカメラへ向かう上方向です(double差分を正規化してfloatへ)。</summary>
        private V Up(L.Vector3 position){
            L.Vector3 center=L.Vector3.Zero;
            if(this.onMoon){center=EarthToMoonMath.MoonCenter;}
            L.Vector3 d=EarthToMoonMath.Subtract(position,center);
            double x=EarthToMoonMath.Read(d.X),y=EarthToMoonMath.Read(d.Y),z=EarthToMoonMath.Read(d.Z),length=Math.Sqrt(x*x+y*y+z*z);
            if(length<=0){return V.up;}
            return new V((float)(x/length),(float)(y/length),(float)(z/length));
        }

        /// <summary>視線を保ったまま、上方向をupへ揃え(横倒しをなくし)、見上げ・見下ろしを85度までに制限します。</summary>
        private Q Level(Q rotation,V up){
            V forward=rotation*V.forward;
            float elevation=90-V.Angle(forward,up);
            if(Mathf.Abs(elevation)>MaximumPitch){
                V flat=V.ProjectOnPlane(forward,up);
                if(flat.sqrMagnitude<1e-8f){flat=V.ProjectOnPlane(rotation*V.up,up);}
                flat.Normalize();
                float clamped=Mathf.Clamp(elevation,-MaximumPitch,MaximumPitch)*Mathf.Deg2Rad;
                forward=flat*Mathf.Cos(clamped)+up*Mathf.Sin(clamped);
            }
            return Q.LookRotation(forward,up);
        }
    }
}
