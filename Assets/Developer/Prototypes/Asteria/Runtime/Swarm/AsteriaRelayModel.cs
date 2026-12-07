using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>送電ビームの 1 区間: 中継の板の中心からの距離（m）の始点と長さ、両端の半径（m）。</summary>
    public readonly struct AsteriaBeamSegment{
        public readonly double Start,Length,RadiusStart,RadiusEnd;
        public AsteriaBeamSegment(double start,double length,double radiusStart,double radiusEnd){this.Start=start;this.Length=length;this.RadiusStart=radiusStart;this.RadiusEnd=radiusEnd;}
        public double End=>this.Start+this.Length;
    }

    /// <summary>
    /// 送電中継（寸法表 swarm.relay）とビームの純粋な部分。中継は主星と惑星の L1 付近（惑星から約 231 万 km、惑星のヒル半径）にある幅 40 km の格子状の板（スウォームの集光板と同じ形）で、
    /// 惑星の北極の中枢（polarHub）へ細いビームを送り続ける。ビームは中継の板の中心から北極の点までの、不透明な発光の細い管（BRG は加算合成を描けない）。
    /// 全長が 23 億 m あるので、float の頂点では細い管が潰れる（2e9 の float の刻みは 256 m）。管を区間に分け、区間ごとに局所のメッシュ（長さ ≤ 約 3 億 m）を作り、
    /// 区間の位置は Logical（倍精度）で置く。区間は板の近くで短く、遠くで長い（等比）。半径は板の近くで 100 m、遠くへ向かって太くする
    /// （遠景でも 1〜数画素に見えるように。ビームは見えるように描いた〔演出〕）。
    /// </summary>
    public static class AsteriaRelayModel{
        /// <summary>管の最初の区間の長さ（m）、区間の数、板の近くの半径（m）と、惑星の端での半径（m）。</summary>
        public const double FirstSegmentLength=2000;
        public const int SegmentCount=40;
        public const double RadiusNear=100,RadiusFar=50000;
        /// <summary>ビームの部位（AsteriaStructure シェーダーの集光板の枝。UV1.x）。</summary>
        public const float BeamPart=16f;
        public const int Sides=8;

        /// <summary>全長 totalLength（m）のビームを区間に分ける。長さは等比（最初は FirstSegmentLength）で、合計が totalLength と一致する。</summary>
        public static AsteriaBeamSegment[] Segments(double totalLength){
            if(!(totalLength>FirstSegmentLength*SegmentCount)){throw new ArgumentOutOfRangeException(nameof(totalLength),"ビームの長さが短すぎます。");}
            // 最初が FirstSegmentLength、比 q の等比 N 項の和が totalLength: first (q^N − 1)/(q − 1) = total。q を二分法で求める。
            double lo=1.0000001,hi=4;
            for(int i=0;i<200;i++){
                double mid=0.5*(lo+hi);
                double sum=FirstSegmentLength*(Math.Pow(mid,SegmentCount)-1)/(mid-1);
                if(sum<totalLength){lo=mid;}else{hi=mid;}
            }
            double q=0.5*(lo+hi);
            var segments=new AsteriaBeamSegment[SegmentCount];
            double start=0,length=FirstSegmentLength;
            for(int i=0;i<SegmentCount;i++){
                double end=i==SegmentCount-1?totalLength:start+length;
                segments[i]=new AsteriaBeamSegment(start,end-start,Radius(start,totalLength),Radius(end,totalLength));
                start=end;length*=q;
            }
            return segments;
        }

        /// <summary>板の中心から距離 distance（m）での管の半径。</summary>
        public static double Radius(double distance,double totalLength){
            double t=Math.Clamp(distance/totalLength,0,1);
            return RadiusNear+(RadiusFar-RadiusNear)*t*t;
        }

        /// <summary>
        /// 1 区間の管のメッシュ（局所座標: Z 軸が管の向きで、−長さ/2 から +長さ/2。中心が原点）。側面だけ（端は閉じない）。UV0.y は区間の始点からの長さ、UV1.x は BeamPart。
        /// </summary>
        public static Mesh BuildSegmentMesh(AsteriaBeamSegment segment){
            var vertices=new List<Vector3>();
            var normals=new List<Vector3>();
            var uvs=new List<Vector2>();
            var parts=new List<Vector2>();
            var triangles=new List<int>();
            float half=(float)(segment.Length*0.5);
            for(int k=0;k<Sides;k++){
                float a0=2*Mathf.PI*k/Sides,a1=2*Mathf.PI*(k+1)/Sides;
                Vector3 d0=new(Mathf.Cos(a0),Mathf.Sin(a0),0),d1=new(Mathf.Cos(a1),Mathf.Sin(a1),0);
                Vector3 normal=(d0+d1).normalized;
                int start=vertices.Count;
                vertices.Add(d0*(float)segment.RadiusStart+new Vector3(0,0,-half));
                vertices.Add(d1*(float)segment.RadiusStart+new Vector3(0,0,-half));
                vertices.Add(d1*(float)segment.RadiusEnd+new Vector3(0,0,half));
                vertices.Add(d0*(float)segment.RadiusEnd+new Vector3(0,0,half));
                for(int i=0;i<4;i++){normals.Add(normal);parts.Add(new Vector2(BeamPart,0));}
                uvs.Add(new Vector2(0,0));uvs.Add(new Vector2(1,0));uvs.Add(new Vector2(1,(float)segment.Length));uvs.Add(new Vector2(0,(float)segment.Length));
                // 外向き（normal）が表になる巻き方
                Vector3 face=Vector3.Cross(vertices[start+1]-vertices[start],vertices[start+3]-vertices[start]);
                if(Vector3.Dot(face,normal)>=0){triangles.AddRange(new[]{start,start+1,start+3,start+1,start+2,start+3});}
                else{triangles.AddRange(new[]{start,start+3,start+1,start+1,start+3,start+2});}
            }
            var mesh=new Mesh{name="AsteriaBeamSegment",hideFlags=HideFlags.DontSave,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uvs);
            mesh.SetUVs(1,parts);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
