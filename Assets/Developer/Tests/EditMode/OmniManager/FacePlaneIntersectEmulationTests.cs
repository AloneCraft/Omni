using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// GPU の <c>OmniFacePlaneIntersect</c>(RadialFacePlane.hlsl の物体座標の経路)を、CPU が実際に GPU へ渡す値
    /// (float の基底の行と共通の指数、視点の物体座標の上位と下位)で float のまま C# でなぞり、
    /// 傾けたとても長い柱(D06 の段 3)の側面の近くで、正しい交点と三角形の内外を返すことを確かめます。
    /// 設計: DevelopmentDocs/refactoring-designs/20261114-0130-long-triangle-near-camera-coverage.md。
    /// </summary>
    public sealed class FacePlaneIntersectEmulationTests{
        private const double Width=0.8;

        private static Omni.Logical.Scalar S(double value){
            Assert.That(Omni.Logical.Scalar.TryFromDouble(value,out var result),Is.True,value.ToString("R"));
            return result;
        }

        private struct F3{
            public float x,y,z;
            public F3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
            public static F3 operator+(F3 a,F3 b)=>new F3(a.x+b.x,a.y+b.y,a.z+b.z);
            public static F3 operator-(F3 a,F3 b)=>new F3(a.x-b.x,a.y-b.y,a.z-b.z);
            public static F3 operator*(F3 a,float s)=>new F3(a.x*s,a.y*s,a.z*s);
            public static F3 operator/(F3 a,float s)=>new F3(a.x/s,a.y/s,a.z/s);
            public static float Dot(F3 a,F3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
            public static F3 Cross(F3 a,F3 b)=>new F3(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
        }

        /// <summary>OmniFacePlaneDirectionToObject のなぞり。</summary>
        private static F3 DirectionToObject(Vector4 r0,Vector4 r1,Vector4 r2,float exponent,F3 direction){
            var column0=new F3(r0.x,r1.x,r2.x);
            var column1=new F3(r0.y,r1.y,r2.y);
            var column2=new F3(r0.z,r1.z,r2.z);
            static float Max(F3 c)=>Math.Max(Math.Max(Math.Abs(c.x),Math.Abs(c.y)),Math.Abs(c.z));
            var size=new F3(Max(column0),Max(column1),Max(column2));
            F3 c0=column0/size.x,c1=column1/size.y,c2=column2/size.z;
            F3 cof0=F3.Cross(c1,c2),cof1=F3.Cross(c2,c0),cof2=F3.Cross(c0,c1);
            float determinant=F3.Dot(c0,cof0);
            var normalized=new F3(F3.Dot(cof0,direction),F3.Dot(cof1,direction),F3.Dot(cof2,direction))/determinant;
            float scale=(float)Math.Pow(2.0,exponent);
            return new F3(normalized.x/(size.x*scale),normalized.y/(size.y*scale),normalized.z/(size.z*scale));
        }

        /// <summary>OmniFacePlaneIntersect の物体座標の経路のなぞり。重心座標と、カメラ相対の交点を返す。</summary>
        private static bool Intersect(F3 v0,F3 v1,F3 v2,F3 ray,Vector4 r0,Vector4 r1,Vector4 r2,float exponent,
            Vector4 eyeHigh,Vector4 eyeLow,out F3 barycentric,out F3 relative){
            barycentric=default;relative=default;
            F3 crossOS=F3.Cross(v1-v0,v2-v0);
            F3 rayOS=DirectionToObject(r0,r1,r2,exponent,ray);
            var high=new F3(eyeHigh.x,eyeHigh.y,eyeHigh.z);
            var low=new F3(eyeLow.x,eyeLow.y,eyeLow.z);
            F3 p0=(v0-high)-low,p1=(v1-high)-low,p2=(v2-high)-low;
            float d0=F3.Dot(p0,p0),d1=F3.Dot(p1,p1),d2=F3.Dot(p2,p2);
            F3 nearest=d0<=d1&&d0<=d2?p0:(d1<=d2?p1:p2);
            float distance=F3.Dot(crossOS,nearest);
            float denominator=F3.Dot(crossOS,rayOS);
            if(!(Math.Abs(denominator)>0f)) return false;
            float t=distance/denominator;
            if(!(t>0f)) return false;
            relative=ray*t;
            F3 e0=p1-p0,e1=p2-p0,ex=rayOS*t-p0;
            float d00=F3.Dot(e0,e0),d01=F3.Dot(e0,e1),d11=F3.Dot(e1,e1),d20=F3.Dot(ex,e0),d21=F3.Dot(ex,e1);
            float denominatorB=d00*d11-d01*d01;
            float b1=(d11*d20-d01*d21)/denominatorB,b2=(d00*d21-d01*d20)/denominatorB;
            barycentric=new F3(1f-b1-b2,b1,b2);
            return true;
        }

        /// <summary>
        /// 30° 傾けた長さ L・太さ 0.8 m の柱(±0.5 の立方体 × 倍率)の前の面を、面から 4 m の視点で見る。
        /// 面の上の点(視点の正面から幅方向・長さ方向へ ±0.3 m)へ向かう視線で、なぞった GPU の計算が
        /// その点(1 cm 以内)と、その点を含む三角形の内側(重心座標 ≥ -10⁻³)を返す。
        /// </summary>
        [Test, Category("Unit")]
        public void 傾けた長い柱の前の面を4mで見た交点が正しい(
            [Values(1.0e6,1.0e9,1.0e12)] double length,
            [Values(-0.3,0.0,0.3)] double across,
            [Values(-0.3,0.3)] double along){
            double angle=30.0*Math.PI/180.0,c=Math.Cos(angle),s=Math.Sin(angle);
            // 回転(x 軸まわり)の列: ex=(1,0,0)、ey=(0,c,s)、ez=(0,-s,c)。基底 = 回転 × diag(W, L, W)。
            double[,] rotation={{1,0,0},{0,c,-s},{0,s,c}};
            double[] scale={Width,length,Width};
            var m=new Omni.Logical.Scalar[9];
            for(int row=0;row<3;row++) for(int col=0;col<3;col++) m[row*3+col]=S(rotation[row,col]*scale[col]);
            var basis=new Omni.Logical.Matrix3x3(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8]);

            // 柱の軸は軸点(原点)を通り、物の原点は軸点から長さ方向へ -L/4。
            // 視点 = 軸点 + ez·(-(W/2 + 4))(前の面 z = -0.5 から 4 m)。
            double[] objectOrigin={0,-length*0.25*c,-length*0.25*s};
            double eyeOffset=-(Width*0.5+4.0);
            double[] eye={0,-s*eyeOffset,c*eyeOffset};
            var objectMinusCenter=new Omni.Logical.Vector3(
                S(objectOrigin[0]-eye[0]),S(objectOrigin[1]-eye[1]),S(objectOrigin[2]-eye[2]));
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreateBasisPacket(basis,out var packet),Is.True);
            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(basis,objectMinusCenter,out Vector4 eyeHigh,out Vector4 eyeLow),Is.True);

            // 目標の点 = 軸点 + ex·across + ey·along + ez·(-W/2)。視線 = 目標 - 視点。
            double[] target={across,c*along-s*(-Width*0.5),s*along+c*(-Width*0.5)};
            double[] rayD={target[0]-eye[0],target[1]-eye[1],target[2]-eye[2]};
            var ray=new F3((float)rayD[0],(float)rayD[1],(float)rayD[2]);

            // 前の面(z = -0.5)の 2 枚の三角形。目標の物体座標の長さ方向は 0.25 + along / L、幅方向は across / W。
            var a=new F3(-0.5f,-0.5f,-0.5f);var b=new F3(0.5f,-0.5f,-0.5f);var cc=new F3(0.5f,0.5f,-0.5f);var d=new F3(-0.5f,0.5f,-0.5f);
            double u=across/Width,v=0.25+along/length;
            bool lower=v<=u; // 対角線 a→cc(u = v)より下なら a,b,cc
            F3 v0=a,v1=lower?b:cc,v2=lower?cc:d;

            Assert.That(Intersect(v0,v1,v2,ray,packet.Row0,packet.Row1,packet.Row2,packet.Exponent,eyeHigh,eyeLow,
                out F3 bary,out F3 relative),Is.True);
            double error=Math.Sqrt(Math.Pow(relative.x-rayD[0],2)+Math.Pow(relative.y-rayD[1],2)+Math.Pow(relative.z-rayD[2],2));
            float minimum=Math.Min(Math.Min(bary.x,bary.y),bary.z);
            TestContext.WriteLine($"L={length:E0} across={across} along={along} error={error:E3} m bary=({bary.x:R},{bary.y:R},{bary.z:R}) eyeHigh={eyeHigh} eyeLow={eyeLow} exp={packet.Exponent}");
            Assert.That(error,Is.LessThan(0.01),"交点の位置");
            Assert.That(minimum,Is.GreaterThanOrEqualTo(-1.0e-3f),"三角形の内側");
        }
    }
}
