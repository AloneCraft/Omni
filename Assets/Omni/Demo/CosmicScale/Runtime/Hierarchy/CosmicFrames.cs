using System;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>倍精度の 3x3 行列（列ベクトルで保持）。天文の座標系どうしの回転と、ワールドへの写像だけに使います。</summary>
    public readonly struct CosmicMatrix3{
        public readonly CosmicVector C0,C1,C2;
        public CosmicMatrix3(CosmicVector c0,CosmicVector c1,CosmicVector c2){this.C0=c0;this.C1=c1;this.C2=c2;}
        public static CosmicMatrix3 FromRows(CosmicVector r0,CosmicVector r1,CosmicVector r2)=>new CosmicMatrix3(new CosmicVector(r0.X,r1.X,r2.X),new CosmicVector(r0.Y,r1.Y,r2.Y),new CosmicVector(r0.Z,r1.Z,r2.Z));
        public CosmicVector Row0=>new CosmicVector(this.C0.X,this.C1.X,this.C2.X);
        public CosmicVector Row1=>new CosmicVector(this.C0.Y,this.C1.Y,this.C2.Y);
        public CosmicVector Row2=>new CosmicVector(this.C0.Z,this.C1.Z,this.C2.Z);
        public CosmicVector Transform(CosmicVector v)=>this.C0*v.X+this.C1*v.Y+this.C2*v.Z;
        public CosmicMatrix3 Transposed=>new CosmicMatrix3(this.Row0,this.Row1,this.Row2);
        public static CosmicMatrix3 operator*(CosmicMatrix3 a,CosmicMatrix3 b)=>new CosmicMatrix3(a.Transform(b.C0),a.Transform(b.C1),a.Transform(b.C2));
        public static CosmicMatrix3 RotationX(double radians){double c=Math.Cos(radians),s=Math.Sin(radians);return new CosmicMatrix3(new CosmicVector(1,0,0),new CosmicVector(0,c,s),new CosmicVector(0,-s,c));}
        public static CosmicMatrix3 RotationZ(double radians){double c=Math.Cos(radians),s=Math.Sin(radians);return new CosmicMatrix3(new CosmicVector(c,s,0),new CosmicVector(-s,c,0),new CosmicVector(0,0,1));}
    }

    /// <summary>倍精度の回転（四元数 x,y,z,w）。Logical の回転（小数126bit）へ float を経由せずに渡すために使います。</summary>
    public readonly struct CosmicRotation{
        public readonly double X,Y,Z,W;
        public CosmicRotation(double x,double y,double z,double w){this.X=x;this.Y=y;this.Z=z;this.W=w;}
        public static readonly CosmicRotation Identity=new CosmicRotation(0,0,0,1);
        public Q ToUnity()=>new Q((float)this.X,(float)this.Y,(float)this.Z,(float)this.W);
        public Omni.Logical.Quaternion ToLogical()=>CosmicMath.Rotation(this.X,this.Y,this.Z,this.W);
        public CosmicVector Rotate(CosmicVector value){
            var q=new CosmicVector(this.X,this.Y,this.Z);
            CosmicVector t=CosmicVector.Cross(q,value)*2;
            return value+t*this.W+CosmicVector.Cross(q,t);
        }

        /// <summary>
        /// Unity のワールド軸（左手系）で、物体の +X が <paramref name="right"/>、+Y が <paramref name="up"/> を向く回転。
        /// up は保ち、right は up に直交化します。+Z は right × up（成分の外積の式）です。
        /// </summary>
        public static CosmicRotation FromAxes(CosmicVector right,CosmicVector up){
            CosmicVector u=up.Normalized;
            CosmicVector r=(right-u*CosmicVector.Dot(right,u)).Normalized;
            if(r.Length<0.5){r=CosmicVector.Cross(u,Math.Abs(u.X)<0.9?new CosmicVector(1,0,0):new CosmicVector(0,0,1)).Normalized;}
            CosmicVector f=CosmicVector.Cross(r,u);
            // 列 (r, u, f) の回転行列から四元数（Shepperd の方法）。
            double m00=r.X,m10=r.Y,m20=r.Z,m01=u.X,m11=u.Y,m21=u.Z,m02=f.X,m12=f.Y,m22=f.Z;
            double trace=m00+m11+m22;
            double x,y,z,w;
            if(trace>0){double s=Math.Sqrt(trace+1)*2;w=0.25*s;x=(m21-m12)/s;y=(m02-m20)/s;z=(m10-m01)/s;}
            else if(m00>m11&&m00>m22){double s=Math.Sqrt(1+m00-m11-m22)*2;w=(m21-m12)/s;x=0.25*s;y=(m01+m10)/s;z=(m02+m20)/s;}
            else if(m11>m22){double s=Math.Sqrt(1+m11-m00-m22)*2;w=(m02-m20)/s;x=(m01+m10)/s;y=0.25*s;z=(m12+m21)/s;}
            else{double s=Math.Sqrt(1+m22-m00-m11)*2;w=(m10-m01)/s;x=(m02+m20)/s;y=(m12+m21)/s;z=0.25*s;}
            double length=Math.Sqrt(x*x+y*y+z*z+w*w);
            return new CosmicRotation(x/length,y/length,z/length,w/length);
        }
    }

    /// <summary>
    /// 天文の座標系（すべて右手系）と、Unity のワールド（左手系）への写像。数値は公表されている定義です。
    /// ・赤道座標（ICRS/J2000）→ 銀河座標: Hipparcos の変換行列（ESA 1997, The Hipparcos Catalogue Vol.1 §1.5.3。北銀極 α=192.85948°, δ=27.12825°）。
    /// ・黄道座標: J2000 の平均黄道傾斜角 ε = 84381.448″（IAU 1976）で赤道座標を x 軸まわりに回したもの。
    /// ・超銀河座標: de Vaucouleurs らの定義（RC3）。北超銀河極は銀河座標 (l=47.37°, b=+6.32°)、原点の方向は (l=137.37°, b=0°)。
    /// ワールドの向きは、CosmicSky の天の川の帯（銀河の北の向きが固定）と天の川の円盤が一致するよう、銀河の北をその向きへ合わせ、
    /// 銀河中心の方向をワールドの +X に近い向きにしています（ワールドの向きそのものに天文学的な意味はありません）。
    /// 右手系から左手系へは、2つ目の軸を e2 = e1 × e3（成分の外積の式）にして向きを保ちます（鏡像にしない）。
    /// </summary>
    public static class CosmicFrames{
        public const double ObliquityDegrees=23.4392911;
        /// <summary>CosmicSkyFunctions.hlsl の天の川の帯の北（ワールド）。</summary>
        public static readonly CosmicVector SkyGalacticNorth=new CosmicVector(0.25,0.92,0.3).Normalized;

        public static readonly CosmicMatrix3 GalacticFromEquatorial=CosmicMatrix3.FromRows(
            new CosmicVector(-0.0548755604162154,-0.8734370902348850,-0.4838350155487132),
            new CosmicVector(0.4941094278755837,-0.4448296299600112,0.7469822444972189),
            new CosmicVector(-0.8676661490190047,-0.1980763734312015,0.4559837761750669));
        public static readonly CosmicMatrix3 EquatorialFromEcliptic=CosmicMatrix3.RotationX(ObliquityDegrees*Math.PI/180);
        public static readonly CosmicMatrix3 SupergalacticFromGalactic=BuildSupergalactic();
        public static readonly CosmicMatrix3 WorldFromGalactic=BuildWorld();
        public static readonly CosmicMatrix3 WorldFromEquatorial=WorldFromGalactic*GalacticFromEquatorial;
        public static readonly CosmicMatrix3 WorldFromEcliptic=WorldFromEquatorial*EquatorialFromEcliptic;
        public static readonly CosmicMatrix3 WorldFromSupergalactic=WorldFromGalactic*SupergalacticFromGalactic.Transposed;

        /// <summary>赤経・赤緯（度）の単位ベクトル（赤道座標）。</summary>
        public static CosmicVector Equatorial(double raDegrees,double decDegrees){
            double ra=raDegrees*Math.PI/180,dec=decDegrees*Math.PI/180;
            return new CosmicVector(Math.Cos(dec)*Math.Cos(ra),Math.Cos(dec)*Math.Sin(ra),Math.Sin(dec));
        }
        /// <summary>銀経・銀緯（度）の単位ベクトル（銀河座標）。</summary>
        public static CosmicVector Galactic(double lDegrees,double bDegrees)=>Equatorial(lDegrees,bDegrees);

        /// <summary>赤経・赤緯・距離（メートル）の天体の、太陽からの位置（ワールド）。</summary>
        public static CosmicVector Heliocentric(double raDegrees,double decDegrees,double meters)=>WorldFromEquatorial.Transform(Equatorial(raDegrees,decDegrees))*meters;

        private static CosmicMatrix3 BuildSupergalactic(){
            CosmicVector x=Galactic(137.37,0),z=Galactic(47.37,6.32);
            CosmicVector y=CosmicVector.Cross(z,x);
            return CosmicMatrix3.FromRows(x,y,z);
        }

        private static CosmicMatrix3 BuildWorld(){
            CosmicVector e3=SkyGalacticNorth;
            CosmicVector e1=(new CosmicVector(1,0,0)-e3*e3.X).Normalized;
            // 左手系のワールドで右手系の向きを保つ（e1 × e2 が −e3 になる）。
            CosmicVector e2=CosmicVector.Cross(e1,e3);
            return new CosmicMatrix3(e1,e2,e3);
        }
    }
}
