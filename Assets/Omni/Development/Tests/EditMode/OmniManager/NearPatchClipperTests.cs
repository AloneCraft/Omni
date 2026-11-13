using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 長い三角形の視点の近くを double で切り出す計算(<see cref="Omni.NearPatchClipper"/>)を確かめます。
    /// 30° 傾けた長さ L・太さ 0.8 m の柱(±0.5 の立方体 × 倍率)の前の面を、面から 4 m の視点で見る(D06 の段 3 と同じ形)。
    /// 設計: Docs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
    /// </summary>
    public sealed class NearPatchClipperTests{
        private const double Width=0.8;

        private static (Vector3[] positions,int[] triangles) Cube(){
            var p=new List<Vector3>();
            var t=new List<int>();
            void Face(Vector3 n,Vector3 u,Vector3 v){
                int b=p.Count;
                p.Add((n-u-v)*0.5f); p.Add((n+u-v)*0.5f); p.Add((n+u+v)*0.5f); p.Add((n-u+v)*0.5f);
                t.AddRange(new[]{b,b+2,b+1,b,b+3,b+2});
            }
            Face(Vector3.back,Vector3.right,Vector3.up);
            Face(Vector3.forward,Vector3.left,Vector3.up);
            Face(Vector3.left,Vector3.back,Vector3.up);
            Face(Vector3.right,Vector3.forward,Vector3.up);
            Face(Vector3.up,Vector3.right,Vector3.forward);
            Face(Vector3.down,Vector3.right,Vector3.back);
            return (p.ToArray(),t.ToArray());
        }

        private static Omni.NearPatchClipper.Input Pillar(double length,double reach,Vector3[] positions,int[] triangles,out double[] eyeToFront){
            double angle=30.0*Math.PI/180.0,c=Math.Cos(angle),s=Math.Sin(angle);
            // 基底 = 回転(x 軸まわり)× diag(W, L, W)。物の原点は軸点から長さ方向へ -L/4。視点は軸点 + ez·(-(W/2 + 4))。
            double[] basis={Width,0,0, 0,c*length,-s*Width, 0,s*length,c*Width};
            double[] origin={0,-length*0.25*c,-length*0.25*s};
            double e=-(Width*0.5+4.0);
            double[] eye={0,-s*e,c*e};
            // 視点から、正面の前の面の点(軸点 + ez·(-W/2))への向き。
            double[] front={0,-s*(-Width*0.5),c*(-Width*0.5)};
            eyeToFront=new[]{front[0]-eye[0],front[1]-eye[1],front[2]-eye[2]};
            return new Omni.NearPatchClipper.Input{
                Positions=positions,Triangles=triangles,TriangleSubmesh=new int[triangles.Length/3],
                // 視点の物体座標 = 軸点 (0, 0.25, 0) + 前の面の外へ e / W。
                Basis=basis,EyeObject=new[]{0.0,0.25,e/Width},
                Reach=reach,LongEdge=1.0e5,
            };
        }

        /// <summary>切り出した頂点は箱の中、前の面の上にあり、視点の正面の点を覆う。</summary>
        [Test, Category("Unit")]
        public void 傾けた長い柱の前の面を視点の近くで切り出す([Values(1.0e9,1.0e12,1.0e15)] double length){
            (Vector3[] positions,int[] triangles)=Cube();
            const double reach=10.0;
            var input=Pillar(length,reach,positions,triangles,out double[] eyeToFront);
            var outPositions=new List<Vector3>();
            var indices=new List<List<int>>();
            Assert.That(Omni.NearPatchClipper.Clip(input,1,outPositions,new List<Vector3>(),new List<Vector4>(),new List<Vector2>(),indices),Is.True);
            Assert.That(indices[0].Count%3,Is.EqualTo(0));
            foreach(Vector3 v in outPositions){
                Assert.That(Mathf.Abs(v.x),Is.LessThanOrEqualTo(reach+1e-3));
                Assert.That(Mathf.Abs(v.y),Is.LessThanOrEqualTo(reach+1e-3));
                Assert.That(Mathf.Abs(v.z),Is.LessThanOrEqualTo(reach+1e-3));
            }
            // 視点の正面の点(4 m 先)を、前の面(法線 (0, s, -c))の上で覆う三角形があること。
            double angle=30.0*Math.PI/180.0;
            var target=new Vector3((float)eyeToFront[0],(float)eyeToFront[1],(float)eyeToFront[2]);
            var normal=new Vector3(0f,(float)Math.Sin(angle),(float)-Math.Cos(angle));
            bool covered=false;
            for(int i=0;i<indices[0].Count;i+=3){
                Vector3 a=outPositions[indices[0][i]],b=outPositions[indices[0][i+1]],c=outPositions[indices[0][i+2]];
                Vector3 n=Vector3.Cross(b-a,c-a);
                if(Mathf.Abs(Vector3.Dot(n.normalized,normal))<0.999f) continue;
                // 平行な面は前の面と裏の面(0.8 m 奥)の 2 つ。距離で分ける。
                float offset=Mathf.Abs(Vector3.Dot(a-target,normal));
                if(offset>0.4f) continue;
                Assert.That(offset,Is.LessThan(1e-3f),"前の面の上");
                if(Inside(target,a,b,c)) covered=true;
            }
            Assert.That(covered,Is.True,"視点の正面の点を覆う");
        }

        /// <summary>視点から箱の外にしか無い物(柱から 100 km 離れた視点)は切り出さない。</summary>
        [Test, Category("Unit")]
        public void 箱に届かない物は切り出さない(){
            (Vector3[] positions,int[] triangles)=Cube();
            var input=Pillar(1.0e9,10.0,positions,triangles,out _);
            input.EyeObject[0]+=1.0e5/Width;
            var outPositions=new List<Vector3>();
            Assert.That(Omni.NearPatchClipper.Clip(input,1,outPositions,new List<Vector3>(),new List<Vector4>(),new List<Vector2>(),new List<List<int>>()),Is.False);
            Assert.That(outPositions.Count,Is.EqualTo(0));
        }

        /// <summary>double の丸めが 1 m を超える長さ(10¹⁸ m)は切り出さない(Geometry Shader の覆いに任せる)。</summary>
        [Test, Category("Unit")]
        public void doubleで足りない長さは切り出さない(){
            (Vector3[] positions,int[] triangles)=Cube();
            var input=Pillar(1.0e18,10.0,positions,triangles,out _);
            var outPositions=new List<Vector3>();
            Assert.That(Omni.NearPatchClipper.Clip(input,1,outPositions,new List<Vector3>(),new List<Vector4>(),new List<Vector2>(),new List<List<int>>()),Is.False);
        }

        private static bool Inside(Vector3 p,Vector3 a,Vector3 b,Vector3 c){
            Vector3 n=Vector3.Cross(b-a,c-a);
            float d0=Vector3.Dot(Vector3.Cross(b-a,p-a),n),d1=Vector3.Dot(Vector3.Cross(c-b,p-b),n),d2=Vector3.Dot(Vector3.Cross(a-c,p-c),n);
            return (d0>=0&&d1>=0&&d2>=0)||(d0<=0&&d1<=0&&d2<=0);
        }
    }
}
