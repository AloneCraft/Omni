using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 近景の区画の Logical の置き方（親は惑星の中心、天体座標）と、天体座標の点を区画の局所座標へ直す変換（倍精度）。
    /// 峡谷の区間（AsteriaCanyonModel）など、区画ごとに Logical の子を置く近景が使います。
    /// </summary>
    public readonly struct AsteriaLocalFrame{
        /// <summary>原点（天体座標、m）。</summary>
        public readonly double X,Y,Z;
        /// <summary>回転（局所 → 天体座標）。Logical Transform にはこの値をそのまま渡します。</summary>
        public readonly Quaternion Rotation;
        private readonly double rx,ry,rz,ux,uy,uz,fx,fy,fz;
        public AsteriaLocalFrame(double x,double y,double z,Quaternion rotation){
            this.X=x;this.Y=y;this.Z=z;this.Rotation=rotation;
            Vector3 r=rotation*Vector3.right,u=rotation*Vector3.up,f=rotation*Vector3.forward;
            this.rx=r.x;this.ry=r.y;this.rz=r.z;this.ux=u.x;this.uy=u.y;this.uz=u.z;this.fx=f.x;this.fy=f.y;this.fz=f.z;
        }
        /// <summary>天体座標の点を局所座標へ。</summary>
        public Vector3 Local(double bx,double by,double bz){
            double dx=bx-this.X,dy=by-this.Y,dz=bz-this.Z;
            return new Vector3((float)(dx*this.rx+dy*this.ry+dz*this.rz),(float)(dx*this.ux+dy*this.uy+dz*this.uz),(float)(dx*this.fx+dy*this.fy+dz*this.fz));
        }
    }
}
