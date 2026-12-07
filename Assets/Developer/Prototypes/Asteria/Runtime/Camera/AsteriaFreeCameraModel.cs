using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 自由カメラの動きの計算（Unity にも入力にも依存しない純粋な部分）。位置は惑星の中心からの天体座標（m、倍精度）、向きは地表の局所座標（北・東・上）での
    /// 方位（yaw、北 0・東 90、ラジアン）と仰角（pitch、上向きが正）。速度は地面からの高さに比例する（高いほど速く、地面の近くは歩く速さ）ので、
    /// 惑星の遠景から着陸までを同じ操作で行ける。
    /// 高度の下限（設計書 AsteriaDesign.md、2026-10-06 のユーザー判断）: 中央都市区（スパイアから半径 CityRadius）の中は地面から EyeHeight まで降りられ、
    /// それより外は OrbitFloor（約 20 km）で止める。境は CityFade の幅でなめらかにつなぐ（急に押し上げられない）。
    /// 歩行（夜の通り。<see cref="EnterWalk"/>）の間は、位置を通りの局所 (x, s) の倍精度で持ち、目の高さは床 + EyeHeight に固定する。方位・仰角は通りの枠
    /// （北 = 通りの s の向き）で測り、方位だけで水平に動く（見下ろしても前へ進む。上下の入力は無効）。範囲と障害物は <see cref="AsteriaWalkArea"/>。
    /// </summary>
    public sealed class AsteriaFreeCameraModel{
        /// <summary>目の高さ（m）。地面の近くで止まる高さ。</summary>
        public const double EyeHeight=1.7;
        /// <summary>中央都市区の外で止まる地面からの高さ（m）。</summary>
        public const double OrbitFloor=20000;
        /// <summary>都市の外へ向かって下限が EyeHeight から OrbitFloor へ移る幅（m）。</summary>
        public const double CityFade=20000;
        /// <summary>速度（m/s）は地面からの高さ × SpeedPerMeter を、MinimumSpeed〜MaximumSpeed に収めた値。</summary>
        public const double SpeedPerMeter=0.8,MinimumSpeed=2,MaximumSpeed=1e9;
        /// <summary>仰角の限界（ラジアン。真上・真下の手前）。</summary>
        public const double PitchLimit=89.0*Math.PI/180;

        private readonly double radius,cityRadius;
        private readonly Func<double,double,double,double> groundHeight;
        private readonly Func<double,double,double,double> distanceToCity;

        /// <summary>位置（天体座標、m）。</summary>
        public double X{get;private set;}
        public double Y{get;private set;}
        public double Z{get;private set;}
        /// <summary>方位（北 0・東 90、ラジアン）と仰角（上向きが正、ラジアン）。</summary>
        public double Yaw{get;private set;}
        public double Pitch{get;private set;}

        /// <param name="radius">惑星の基準半径（m）。</param>
        /// <param name="cityRadius">中央都市区の半径（m）。</param>
        /// <param name="groundHeight">天体座標の単位方向 → 地面の高さ（m、基準半径から）。</param>
        /// <param name="distanceToCity">天体座標の単位方向 → 都市の中心（スパイア）までの地表に沿った距離（m）。</param>
        public AsteriaFreeCameraModel(double radius,double cityRadius,Func<double,double,double,double> groundHeight,Func<double,double,double,double> distanceToCity){
            if(!(radius>0)){throw new ArgumentOutOfRangeException(nameof(radius));}
            this.radius=radius;
            this.cityRadius=cityRadius;
            this.groundHeight=groundHeight??throw new ArgumentNullException(nameof(groundHeight));
            this.distanceToCity=distanceToCity??throw new ArgumentNullException(nameof(distanceToCity));
        }

        // 歩行の状態（null なら飛行）。位置は通りの局所 (walkX, walkS)、目の高さは床 + EyeHeight
        private AsteriaWalkArea walk;
        private double walkX,walkS;

        /// <summary>歩行の状態か。</summary>
        public bool Walking=>this.walk!=null;
        /// <summary>歩ける範囲（歩行の間だけ。飛行なら null）。</summary>
        public AsteriaWalkArea WalkArea=>this.walk;
        /// <summary>歩行の位置（通りの局所 x = 東、s = 北、m）。飛行なら 0。</summary>
        public double WalkX=>this.walk!=null?this.walkX:0;
        public double WalkS=>this.walk!=null?this.walkS:0;

        /// <summary>
        /// 歩行に入る: 通りの局所 (x, s) に、方位 yaw（通りの北 0・東 +、ラジアン）・仰角 pitch で立つ。(x, s) は範囲へ収め、障害物の内側なら最も近い歩ける所へ出す
        /// （<see cref="AsteriaWalkArea.Settle"/>）。歩ける所が無ければ入らず（状態を変えず）false（<see cref="AsteriaWalkArea.LastSettleFailure"/> に理由が残る）。
        /// </summary>
        public bool EnterWalk(AsteriaWalkArea area,double x,double s,double yaw,double pitch){
            if(area==null){throw new ArgumentNullException(nameof(area));}
            if(!double.IsFinite(yaw)||!double.IsFinite(pitch)){throw new ArgumentException("向きが不正です。");}
            if(!area.Settle(ref x,ref s)){return false;}
            this.walk=area;
            this.walkX=x;this.walkS=s;
            this.Yaw=Wrap(yaw);
            this.Pitch=Math.Clamp(pitch,-PitchLimit,PitchLimit);
            this.PlaceWalker();
            return true;
        }

        /// <summary>歩行をやめて飛行へ戻る（位置と向きはそのまま。次の Step から高さに比例した速さで飛ぶ）。</summary>
        public void ExitWalk(){this.walk=null;}

        /// <summary>目の床からの高さ（m、通りの局所 y）。歩行でなければ NaN。</summary>
        public double HeightAboveFloor{
            get{
                if(this.walk==null){return double.NaN;}
                this.walk.Frame.ToLocal(this.X,this.Y,this.Z,out _,out double y,out _);
                return y;
            }
        }

        private void PlaceWalker(){
            this.walk.Frame.ToBody(this.walkX,EyeHeight,this.walkS,out double x,out double y,out double z);
            this.X=x;this.Y=y;this.Z=z;
        }

        /// <summary>
        /// 位置と向き（天体座標の前方ベクトル）から状態を作ります（自由カメラが動き始めるとき、いまのカメラの姿勢を引き継ぐ）。
        /// 歩行の間は、位置を通りの局所へ写して範囲へ収め、目の高さを床 + EyeHeight へ戻す（撮影の自動化や物語がカメラを置いた後も歩行のまま）。
        /// </summary>
        public void SyncFrom(double x,double y,double z,double forwardX,double forwardY,double forwardZ){
            double r=Math.Sqrt(x*x+y*y+z*z);
            if(!(r>0)||!double.IsFinite(r)){throw new ArgumentException("位置が不正です。");}
            if(this.walk!=null){
                AsteriaStreetFrame frame=this.walk.Frame;
                frame.ToLocal(x,y,z,out double localX,out _,out double localS);
                // 歩ける所が見つからなければ位置は動かさない（今の歩ける所のまま。向きだけ引き継ぐ）
                if(this.walk.Settle(ref localX,ref localS)){this.walkX=localX;this.walkS=localS;}
                frame.DirectionToLocal(forwardX,forwardY,forwardZ,out double fe,out double fu,out double fn);
                this.Pitch=Math.Clamp(Math.Asin(Math.Clamp(fu,-1,1)),-PitchLimit,PitchLimit);
                this.Yaw=(fe==0&&fn==0)?this.Yaw:Math.Atan2(fe,fn);
                this.PlaceWalker();
                return;
            }
            this.X=x;this.Y=y;this.Z=z;
            Basis(x/r,y/r,z/r,out double ex,out double ey,out double ez,out double nx,out double ny,out double nz);
            double ux=x/r,uy=y/r,uz=z/r;
            double up=forwardX*ux+forwardY*uy+forwardZ*uz;
            this.Pitch=Math.Clamp(Math.Asin(Math.Clamp(up,-1,1)),-PitchLimit,PitchLimit);
            double east=forwardX*ex+forwardY*ey+forwardZ*ez,north=forwardX*nx+forwardY*ny+forwardZ*nz;
            this.Yaw=(east==0&&north==0)?this.Yaw:Math.Atan2(east,north);
        }

        /// <summary>位置と向き（方位・仰角、ラジアン）をそのまま置きます（決まった視点へ移るとき。歩行はやめて飛行へ戻る）。下限より下なら押し上げる。</summary>
        public void Teleport(double x,double y,double z,double yaw,double pitch){
            double r=Math.Sqrt(x*x+y*y+z*z);
            if(!(r>0)||!double.IsFinite(r)||!double.IsFinite(yaw)||!double.IsFinite(pitch)){throw new ArgumentException("位置か向きが不正です。");}
            this.walk=null;
            this.X=x;this.Y=y;this.Z=z;
            this.Yaw=Wrap(yaw);
            this.Pitch=Math.Clamp(pitch,-PitchLimit,PitchLimit);
            this.ClampToFloor();
        }

        /// <summary>天体座標の単位方向の地面の高さ（m、基準半径から）。</summary>
        public double GroundHeightAt(double unitX,double unitY,double unitZ)=>this.groundHeight(unitX,unitY,unitZ);

        /// <summary>地面からの高さ（m、基準半径 + 地面の高さから）。</summary>
        public double HeightAboveGround{
            get{
                double r=Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
                return r-this.radius-this.groundHeight(this.X/r,this.Y/r,this.Z/r);
            }
        }

        /// <summary>いまの位置で止まる地面からの高さ（m）。都市の中は EyeHeight、外は OrbitFloor、境は CityFade の幅でなめらかに。</summary>
        public double FloorHeight(double unitX,double unitY,double unitZ){
            double d=this.distanceToCity(unitX,unitY,unitZ);
            double t=Math.Clamp((d-this.cityRadius)/CityFade,0,1);
            t=t*t*(3-2*t);
            return EyeHeight+(OrbitFloor-EyeHeight)*t;
        }

        /// <summary>いまの高さでの速度（m/s）。</summary>
        public double Speed(double heightAboveGround)=>Math.Clamp(Math.Max(heightAboveGround,0)*SpeedPerMeter,MinimumSpeed,MaximumSpeed);

        /// <summary>前方（天体座標の単位ベクトル）。</summary>
        public void Forward(out double x,out double y,out double z){
            this.Axes(out double fx,out double fy,out double fz,out _,out _,out _,out _,out _,out _);
            x=fx;y=fy;z=fz;
        }

        /// <summary>カメラの上の向き（天体座標の単位ベクトル。飛行は地表の上、歩行は通りの上）。</summary>
        public void Up(out double x,out double y,out double z){
            this.Axes(out _,out _,out _,out _,out _,out _,out double ux,out double uy,out double uz);
            x=ux;y=uy;z=uz;
        }

        /// <summary>
        /// dt 秒進めます。move は (右、上、前) の入力（-1〜1。前は向いている方向、上は地面から離れる向き）、look は視線の変化（ラジアン。x が右、y が上）、
        /// boost は速度の倍率（走る・止まるの調整）。位置は有限のまま、下限の高さより下へは入らない。
        /// 歩行の間は、方位だけで水平に WalkSpeed × boost で動き（前と右の入力の長さは 1 まで。上の入力は無視）、範囲と障害物で止まる（<see cref="AsteriaWalkArea.Move"/>）。
        /// dt は <see cref="AsteriaWalkArea.MaxStepSeconds"/> までに切る。
        /// </summary>
        public void Step(double dt,Vector3 move,Vector2 look,double boost=1){
            if(!(dt>0)||!double.IsFinite(dt)){return;}
            this.Yaw=Wrap(this.Yaw+look.x);
            this.Pitch=Math.Clamp(this.Pitch+look.y,-PitchLimit,PitchLimit);
            if(this.walk!=null){
                double mx=move.x,mz=move.z,length=Math.Sqrt(mx*mx+mz*mz);
                if(length>1){mx/=length;mz/=length;}
                double distance=AsteriaWalkArea.WalkSpeed*Math.Max(boost,0)*Math.Min(dt,AsteriaWalkArea.MaxStepSeconds);
                double sy=Math.Sin(this.Yaw),cy=Math.Cos(this.Yaw);
                // 前 = (x, s) の (sin yaw, cos yaw)、右 = (cos yaw, −sin yaw)（北を向けば東）
                this.walk.Move(ref this.walkX,ref this.walkS,(mz*sy+mx*cy)*distance,(mz*cy-mx*sy)*distance);
                this.PlaceWalker();
                return;
            }
            double height=this.HeightAboveGround;
            double speed=this.Speed(height)*Math.Max(boost,0)*dt;
            this.Axes(out double fx,out double fy,out double fz,out double rx,out double ry,out double rz,out double ux,out double uy,out double uz);
            this.X+=(rx*move.x+ux*move.y+fx*move.z)*speed;
            this.Y+=(ry*move.x+uy*move.y+fy*move.z)*speed;
            this.Z+=(rz*move.x+uz*move.y+fz*move.z)*speed;
            this.ClampToFloor();
        }

        /// <summary>地面の下限より下にいれば、その高さまで押し戻します（真上へ）。</summary>
        public void ClampToFloor(){
            double r=Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
            double ux=this.X/r,uy=this.Y/r,uz=this.Z/r;
            double minimum=this.radius+this.groundHeight(ux,uy,uz)+this.FloorHeight(ux,uy,uz);
            if(r<minimum){this.X=ux*minimum;this.Y=uy*minimum;this.Z=uz*minimum;}
        }

        private void Axes(out double fx,out double fy,out double fz,out double rx,out double ry,out double rz,out double ux,out double uy,out double uz){
            double ex,ey,ez,nx,ny,nz;
            if(this.walk!=null){
                // 歩行: 通りの枠の東・上・北（方位・仰角は通りの枠で測る）
                AsteriaStreetFrame f=this.walk.Frame;
                ux=f.UpX;uy=f.UpY;uz=f.UpZ;ex=f.EastX;ey=f.EastY;ez=f.EastZ;nx=f.NorthX;ny=f.NorthY;nz=f.NorthZ;
            }else{
                double r=Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
                ux=this.X/r;uy=this.Y/r;uz=this.Z/r;
                Basis(ux,uy,uz,out ex,out ey,out ez,out nx,out ny,out nz);
            }
            double cy=Math.Cos(this.Yaw),sy=Math.Sin(this.Yaw),cp=Math.Cos(this.Pitch),sp=Math.Sin(this.Pitch);
            // 水平の向き h = cos(yaw) 北 + sin(yaw) 東。前 = cos(pitch) h + sin(pitch) 上。右 = 上 × h（北を向けば東）
            double hx=cy*nx+sy*ex,hy=cy*ny+sy*ey,hz=cy*nz+sy*ez;
            fx=cp*hx+sp*ux;fy=cp*hy+sp*uy;fz=cp*hz+sp*uz;
            rx=uy*hz-uz*hy;ry=uz*hx-ux*hz;rz=ux*hy-uy*hx;
        }

        /// <summary>地表の局所の東と北（天体座標の単位ベクトル）。極の真上では東を X 軸にそろえる。</summary>
        public static void Basis(double ux,double uy,double uz,out double ex,out double ey,out double ez,out double nx,out double ny,out double nz){
            // 北 = Z 軸を接平面へ射影、東 = 上 × 北（経度の増える向き。AsteriaShading.DirectionFor と同じ約束）
            nx=-ux*uz;ny=-uy*uz;nz=1-uz*uz;
            double n=Math.Sqrt(nx*nx+ny*ny+nz*nz);
            if(n<1e-9){nx=1-ux*ux;ny=-uy*ux;nz=-uz*ux;n=Math.Sqrt(nx*nx+ny*ny+nz*nz);}
            nx/=n;ny/=n;nz/=n;
            ex=uy*nz-uz*ny;ey=uz*nx-ux*nz;ez=ux*ny-uy*nx;
        }

        private static double Wrap(double a){
            a%=2*Math.PI;
            if(a>Math.PI){a-=2*Math.PI;}else if(a<-Math.PI){a+=2*Math.PI;}
            return a;
        }
    }
}
