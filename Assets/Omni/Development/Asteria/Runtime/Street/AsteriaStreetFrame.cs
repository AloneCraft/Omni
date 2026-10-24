using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 夜の通りの枠: 通りの局所座標（x = 東、y = 上、s = 北。床の上面が y = 0）と天体座標（惑星の中心が原点、m）の対応。
    /// 原点 O は名所の塔の Site（<see cref="AsteriaLandmarks.HeroSite"/>）の局所 (0, SiteY, SiteZ) m で、発着台の中心の真下の床の上面
    /// （SiteZ = <see cref="AsteriaLandmarkModel.PadNorthOffset"/>、SiteY は床の上面を O で地面 + <see cref="FloorLift"/> にする高さ）。
    /// 向きは Site と同じ（float の四元数を倍精度の行列にして使う）。夜の通り（<see cref="AsteriaStreet"/>）・自由歩行・物語の D2（昇降台の降下）が同じ枠を使う。
    /// </summary>
    public readonly struct AsteriaStreetFrame{
        /// <summary>原点 O での床の上面の、地面からの高さ（m。床が地形と重ならないように）。</summary>
        public const double FloorLift=0.05;

        /// <summary>原点 O の天体座標（m）。</summary>
        public readonly double OriginX,OriginY,OriginZ;
        /// <summary>通りの向き（Site と同じ。局所 X = 東、Y = 上、Z = 北）。</summary>
        public readonly Quaternion Rotation;
        /// <summary>原点 O の、名所の塔の Site の局所での高さと北への距離（m）。</summary>
        public readonly double SiteY,SiteZ;
        /// <summary>通りの東・上・北の単位ベクトル（天体座標、倍精度）。</summary>
        public readonly double EastX,EastY,EastZ,UpX,UpY,UpZ,NorthX,NorthY,NorthZ;

        public AsteriaStreetFrame(double originX,double originY,double originZ,Quaternion rotation,double siteY=0,double siteZ=0){
            if(!double.IsFinite(originX)||!double.IsFinite(originY)||!double.IsFinite(originZ)){throw new ArgumentException("通りの原点が不正です。");}
            double n=(double)rotation.x*rotation.x+(double)rotation.y*rotation.y+(double)rotation.z*rotation.z+(double)rotation.w*rotation.w;
            if(!(n>1e-12)||!double.IsFinite(n)){throw new ArgumentException("通りの向きが不正です。");}
            this.OriginX=originX;this.OriginY=originY;this.OriginZ=originZ;
            this.Rotation=rotation;this.SiteY=siteY;this.SiteZ=siteZ;
            RotateDouble(rotation,1,0,0,out this.EastX,out this.EastY,out this.EastZ);
            RotateDouble(rotation,0,1,0,out this.UpX,out this.UpY,out this.UpZ);
            RotateDouble(rotation,0,0,1,out this.NorthX,out this.NorthY,out this.NorthZ);
        }

        /// <summary>
        /// 名所の塔の Site（地面の中心の天体座標 site、向き rotation、地面の高さ ground、基準半径 radius）から、北へ northOffset m の原点 O の枠を作る。
        /// Site の局所の水平面は塔の中心での接平面なので、北へ離れた O では球面が sagitta だけ下がる。O の床の上面を地面 + FloorLift にする。
        /// </summary>
        public static AsteriaStreetFrame FromSite(double siteX,double siteY,double siteZ,Quaternion rotation,double ground,double radius,double northOffset){
            double r=radius+ground;
            double localY=FloorLift-(r-Math.Sqrt(r*r-northOffset*northOffset));
            RotateDouble(rotation,0.0,localY,northOffset,out double ox,out double oy,out double oz);
            return new AsteriaStreetFrame(siteX+ox,siteY+oy,siteZ+oz,rotation,localY,northOffset);
        }

        /// <summary>名所の塔の Site（AsteriaLandmarks の Start の後）から枠を作る。Site が無ければ false（Fail Closed: 通りを置かない・歩行に入らない）。</summary>
        public static bool TryFromLandmarks(AsteriaLandmarks landmarks,AsteriaWorld world,out AsteriaStreetFrame frame){
            frame=default;
            if(landmarks==null||world==null||landmarks.HeroSite.Transform==null){return false;}
            AsteriaLandmarks.SiteFrame site=landmarks.HeroSite;
            frame=FromSite(site.X,site.Y,site.Z,site.Rotation,site.Ground,site.Radius,AsteriaLandmarkModel.PadNorthOffset(world));
            return true;
        }

        /// <summary>四元数 q（float）を倍精度の回転行列にして (x, y, z) を回す（原点 O は Site から 226 m 離れるので、float の回転の積では 0.01 mm 程度の丸めが出る）。</summary>
        public static void RotateDouble(Quaternion q,double x,double y,double z,out double rx,out double ry,out double rz){
            double qx=q.x,qy=q.y,qz=q.z,qw=q.w;
            double n=Math.Sqrt(qx*qx+qy*qy+qz*qz+qw*qw);
            qx/=n;qy/=n;qz/=n;qw/=n;
            rx=(1-2*(qy*qy+qz*qz))*x+2*(qx*qy-qz*qw)*y+2*(qx*qz+qy*qw)*z;
            ry=2*(qx*qy+qz*qw)*x+(1-2*(qx*qx+qz*qz))*y+2*(qy*qz-qx*qw)*z;
            rz=2*(qx*qz-qy*qw)*x+2*(qy*qz+qx*qw)*y+(1-2*(qx*qx+qy*qy))*z;
        }

        /// <summary>枠が作られているか（default ではない）。</summary>
        public bool IsValid=>this.UpX!=0||this.UpY!=0||this.UpZ!=0;

        /// <summary>通りの局所 (x, y, s) → 天体座標（倍精度）。</summary>
        public void ToBody(double x,double y,double s,out double bx,out double by,out double bz){
            bx=this.OriginX+this.EastX*x+this.UpX*y+this.NorthX*s;
            by=this.OriginY+this.EastY*x+this.UpY*y+this.NorthY*s;
            bz=this.OriginZ+this.EastZ*x+this.UpZ*y+this.NorthZ*s;
        }

        /// <summary>天体座標 → 通りの局所 (x, y, s)（倍精度。軸は正規直交なので内積で戻す）。</summary>
        public void ToLocal(double bx,double by,double bz,out double x,out double y,out double s){
            double dx=bx-this.OriginX,dy=by-this.OriginY,dz=bz-this.OriginZ;
            x=dx*this.EastX+dy*this.EastY+dz*this.EastZ;
            y=dx*this.UpX+dy*this.UpY+dz*this.UpZ;
            s=dx*this.NorthX+dy*this.NorthY+dz*this.NorthZ;
        }

        /// <summary>天体座標の向き → 通りの局所の向きの成分（東・上・北）。</summary>
        public void DirectionToLocal(double fx,double fy,double fz,out double east,out double up,out double north){
            east=fx*this.EastX+fy*this.EastY+fz*this.EastZ;
            up=fx*this.UpX+fy*this.UpY+fz*this.UpZ;
            north=fx*this.NorthX+fy*this.NorthY+fz*this.NorthZ;
        }
    }
}
