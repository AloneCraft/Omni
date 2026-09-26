using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>暦計算用の倍精度3次元ベクトル。座標系は利用側の型名・引数名で明示します。</summary>
    public readonly struct Double3:IEquatable<Double3>{
        public readonly double X,Y,Z;
        public Double3(double x,double y,double z){this.X=x;this.Y=y;this.Z=z;}
        public static Double3 Zero=>new Double3(0,0,0);
        public static Double3 operator+(Double3 a,Double3 b)=>new Double3(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static Double3 operator-(Double3 a,Double3 b)=>new Double3(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static Double3 operator-(Double3 a)=>new Double3(-a.X,-a.Y,-a.Z);
        public static Double3 operator*(Double3 a,double s)=>new Double3(a.X*s,a.Y*s,a.Z*s);
        public static Double3 operator*(double s,Double3 a)=>new Double3(a.X*s,a.Y*s,a.Z*s);
        public static double Dot(Double3 a,Double3 b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        public static Double3 Cross(Double3 a,Double3 b)=>new Double3(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        public double Length=>Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
        public Double3 Normalized{
            get{
                double length=this.Length;
                if(!(length>0)||double.IsInfinity(length)){throw new ArithmeticException("長さ0または非有限のベクトルは正規化できません。");}
                return this*(1.0/length);
            }
        }
        public bool IsFinite=>!(double.IsNaN(this.X)||double.IsNaN(this.Y)||double.IsNaN(this.Z)||double.IsInfinity(this.X)||double.IsInfinity(this.Y)||double.IsInfinity(this.Z));
        /// <summary>右手系の J2000 黄道座標と Unity 座標（左手系、Y 上）の間で y と z を入れ替えます。自身が逆変換です。</summary>
        public Double3 SwapYZ=>new Double3(this.X,this.Z,this.Y);
        public bool Equals(Double3 other)=>this.X==other.X&&this.Y==other.Y&&this.Z==other.Z;
        public override bool Equals(object obj)=>obj is Double3 other&&this.Equals(other);
        public override int GetHashCode()=>HashCode.Combine(this.X,this.Y,this.Z);
        public override string ToString()=>FormattableString.Invariant($"({this.X:R}, {this.Y:R}, {this.Z:R})");
    }
}
