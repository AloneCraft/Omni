using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 自由カメラの動きの計算（Unity にも入力にも依存しない純粋な部分）。位置は惑星の中心からの天体座標（m、倍精度）、向きは地表の局所座標（北・東・上）での
    /// 方位（yaw、北 0・東 90、ラジアン）と仰角（pitch、上向きが正）。速度は地面からの高さに比例する（高いほど速く、地面の近くは歩く速さ）ので、
    /// 惑星の遠景から着陸までを同じ操作で行ける。
    /// 高度の下限（設計書 AsteriaDesign.md、2026-10-06 のユーザー判断）: 中央都市区（スパイアから半径 CityRadius）の中は地面から EyeHeight まで降りられ、
    /// それより外は OrbitFloor（約 20 km）で止める。境は CityFade の幅でなめらかにつなぐ（急に押し上げられない）。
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

        /// <summary>位置と向き（天体座標の前方ベクトル）から状態を作ります（自由カメラが動き始めるとき、いまのカメラの姿勢を引き継ぐ）。</summary>
        public void SyncFrom(double x,double y,double z,double forwardX,double forwardY,double forwardZ){
            double r=Math.Sqrt(x*x+y*y+z*z);
            if(!(r>0)||!double.IsFinite(r)){throw new ArgumentException("位置が不正です。");}
            this.X=x;this.Y=y;this.Z=z;
            Basis(x/r,y/r,z/r,out double ex,out double ey,out double ez,out double nx,out double ny,out double nz);
            double ux=x/r,uy=y/r,uz=z/r;
            double up=forwardX*ux+forwardY*uy+forwardZ*uz;
            this.Pitch=Math.Clamp(Math.Asin(Math.Clamp(up,-1,1)),-PitchLimit,PitchLimit);
            double east=forwardX*ex+forwardY*ey+forwardZ*ez,north=forwardX*nx+forwardY*ny+forwardZ*nz;
            this.Yaw=(east==0&&north==0)?this.Yaw:Math.Atan2(east,north);
        }

        /// <summary>位置と向き（方位・仰角、ラジアン）をそのまま置きます（決まった視点へ移るとき）。下限より下なら押し上げる。</summary>
        public void Teleport(double x,double y,double z,double yaw,double pitch){
            double r=Math.Sqrt(x*x+y*y+z*z);
            if(!(r>0)||!double.IsFinite(r)||!double.IsFinite(yaw)||!double.IsFinite(pitch)){throw new ArgumentException("位置か向きが不正です。");}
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

        /// <summary>
        /// dt 秒進めます。move は (右、上、前) の入力（-1〜1。前は向いている方向、上は地面から離れる向き）、look は視線の変化（ラジアン。x が右、y が上）、
        /// boost は速度の倍率（走る・止まるの調整）。位置は有限のまま、下限の高さより下へは入らない。
        /// </summary>
        public void Step(double dt,Vector3 move,Vector2 look,double boost=1){
            if(!(dt>0)||!double.IsFinite(dt)){return;}
            this.Yaw=Wrap(this.Yaw+look.x);
            this.Pitch=Math.Clamp(this.Pitch+look.y,-PitchLimit,PitchLimit);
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
            double r=Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
            ux=this.X/r;uy=this.Y/r;uz=this.Z/r;
            Basis(ux,uy,uz,out double ex,out double ey,out double ez,out double nx,out double ny,out double nz);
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
