using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 倍精度の3x3回転行列（行優先、列ベクトルへ左から掛ける能動回転）。天体固定座標から黄道座標などへの変換に使います。
    /// </summary>
    public readonly struct Matrix3{
        public readonly double M00,M01,M02,M10,M11,M12,M20,M21,M22;
        public Matrix3(double m00,double m01,double m02,double m10,double m11,double m12,double m20,double m21,double m22){
            this.M00=m00;this.M01=m01;this.M02=m02;this.M10=m10;this.M11=m11;this.M12=m12;this.M20=m20;this.M21=m21;this.M22=m22;
        }
        public static Matrix3 Identity=>new Matrix3(1,0,0,0,1,0,0,0,1);
        /// <summary>x 軸まわりに角度（ラジアン）だけ反時計回りに回す能動回転。</summary>
        public static Matrix3 RotationX(double radians){
            double c=Math.Cos(radians),s=Math.Sin(radians);
            return new Matrix3(1,0,0,0,c,-s,0,s,c);
        }
        /// <summary>z 軸まわりに角度（ラジアン）だけ反時計回りに回す能動回転。</summary>
        public static Matrix3 RotationZ(double radians){
            double c=Math.Cos(radians),s=Math.Sin(radians);
            return new Matrix3(c,-s,0,s,c,0,0,0,1);
        }
        public static Matrix3 operator*(Matrix3 a,Matrix3 b)=>new Matrix3(
            a.M00*b.M00+a.M01*b.M10+a.M02*b.M20,a.M00*b.M01+a.M01*b.M11+a.M02*b.M21,a.M00*b.M02+a.M01*b.M12+a.M02*b.M22,
            a.M10*b.M00+a.M11*b.M10+a.M12*b.M20,a.M10*b.M01+a.M11*b.M11+a.M12*b.M21,a.M10*b.M02+a.M11*b.M12+a.M12*b.M22,
            a.M20*b.M00+a.M21*b.M10+a.M22*b.M20,a.M20*b.M01+a.M21*b.M11+a.M22*b.M21,a.M20*b.M02+a.M21*b.M12+a.M22*b.M22);
        public static Double3 operator*(Matrix3 m,Double3 v)=>new Double3(
            m.M00*v.X+m.M01*v.Y+m.M02*v.Z,m.M10*v.X+m.M11*v.Y+m.M12*v.Z,m.M20*v.X+m.M21*v.Y+m.M22*v.Z);
        public Matrix3 Transposed=>new Matrix3(this.M00,this.M10,this.M20,this.M01,this.M11,this.M21,this.M02,this.M12,this.M22);
        public double Determinant=>this.M00*(this.M11*this.M22-this.M12*this.M21)-this.M01*(this.M10*this.M22-this.M12*this.M20)+this.M02*(this.M10*this.M21-this.M11*this.M20);

        /// <summary>
        /// 右手系の黄道座標での回転を、y と z を入れ替えた Unity 座標での回転へ写します（S·R·S、S は入れ替え行列）。
        /// S は鏡映ですが、両側から掛けるので結果は真の回転（行列式 +1）です。
        /// </summary>
        public Matrix3 SwapYZConjugated=>new Matrix3(this.M00,this.M02,this.M01,this.M20,this.M22,this.M21,this.M10,this.M12,this.M11);

        /// <summary>回転行列を単位四元数 (x, y, z, w) へ変換します（Shepperd の方法、w ≥ 0 に正規化）。</summary>
        public void ToQuaternion(out double x,out double y,out double z,out double w){
            double trace=this.M00+this.M11+this.M22;
            if(trace>0){
                double s=Math.Sqrt(trace+1.0)*2;
                w=0.25*s;x=(this.M21-this.M12)/s;y=(this.M02-this.M20)/s;z=(this.M10-this.M01)/s;
            }else if(this.M00>this.M11&&this.M00>this.M22){
                double s=Math.Sqrt(1.0+this.M00-this.M11-this.M22)*2;
                w=(this.M21-this.M12)/s;x=0.25*s;y=(this.M01+this.M10)/s;z=(this.M02+this.M20)/s;
            }else if(this.M11>this.M22){
                double s=Math.Sqrt(1.0+this.M11-this.M00-this.M22)*2;
                w=(this.M02-this.M20)/s;x=(this.M01+this.M10)/s;y=0.25*s;z=(this.M12+this.M21)/s;
            }else{
                double s=Math.Sqrt(1.0+this.M22-this.M00-this.M11)*2;
                w=(this.M10-this.M01)/s;x=(this.M02+this.M20)/s;y=(this.M12+this.M21)/s;z=0.25*s;
            }
            double length=Math.Sqrt(x*x+y*y+z*z+w*w);
            if(w<0){length=-length;}
            x/=length;y/=length;z/=length;w/=length;
        }
    }
}
