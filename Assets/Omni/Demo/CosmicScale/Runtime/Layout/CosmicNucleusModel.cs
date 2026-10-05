using System;
using System.Collections.Generic;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>
    /// 鉄 56 の原子核の模型（陽子 26 個、中性子 30 個。教科書の、玉を詰めた図解の形）。
    /// 核子は陽子の電荷半径（0.8414 fm、CODATA 2018）の球で、中心どうしの最近接の間隔は 2.0 fm の面心立方格子です
    /// （原子核の密度 約 0.17 個/fm³。球の間に少し隙間が残る）。格子の点のうち、少しずらした中心に近い 56 個を取り、重心を原点に合わせます（決定的）。
    /// 梯子の先頭の陽子（<c>Proton</c> の段）は、u = 0 のカメラに向いた側でいちばん外の核子です。陽子の段の物はこの位置に置き、
    /// 原子核の模型のメッシュはこの 1 個を除いて作ります（同じ場所に二重に描かない）。
    /// </summary>
    public static class CosmicNucleusModel{
        public const int ProtonCount=26,NeutronCount=30,NucleonCount=ProtonCount+NeutronCount;
        /// <summary>核子の球の半径（メートル）。陽子の電荷半径。</summary>
        public const double NucleonRadiusMeters=0.8414e-15;
        /// <summary>核子の中心どうしの最近接の間隔（メートル）。</summary>
        public const double SpacingMeters=2.0e-15;
        /// <summary>陽子の段の陽子（<see cref="Positions"/> の番号）。</summary>
        public static readonly int StageProtonIndex;

        private static readonly CosmicVector[] s_Positions;
        private static readonly bool[] s_IsProton;

        /// <summary>核子の中心（メートル、原子核の物体の向きの座標。原子核の中心が原点）。</summary>
        public static IReadOnlyList<CosmicVector> Positions=>s_Positions;
        public static bool IsProton(int index)=>s_IsProton[index];

        /// <summary>核子の球まで含めた外側の半径（メートル）。</summary>
        public static double OuterRadiusMeters{get{double r=0;foreach(CosmicVector p in s_Positions){r=Math.Max(r,p.Length);}return r+NucleonRadiusMeters;}}

        /// <summary>陽子の段の陽子の中心の、原子核の中心からの差（メートル、世界の向き）。nucleusRotation は原子核の Logical の向き。</summary>
        public static CosmicVector StageProtonOffset(Q nucleusRotation)=>CosmicVector.Rotate(nucleusRotation,s_Positions[StageProtonIndex]);

        static CosmicNucleusModel(){
            // 面心立方格子（立方体の辺 c = 間隔 × √2）。中心を少しずらして、対称な殻の並びを崩します。
            double c=SpacingMeters*Math.Sqrt(2);
            var shift=new CosmicVector(0.13*SpacingMeters,0.07*SpacingMeters,0.21*SpacingMeters);
            var basis=new[]{new CosmicVector(0,0,0),new CosmicVector(0.5*c,0.5*c,0),new CosmicVector(0.5*c,0,0.5*c),new CosmicVector(0,0.5*c,0.5*c)};
            var candidates=new List<CosmicVector>();
            for(int x=-4;x<=4;x++){
                for(int y=-4;y<=4;y++){
                    for(int z=-4;z<=4;z++){
                        foreach(CosmicVector b in basis){candidates.Add(new CosmicVector(x*c,y*c,z*c)+b-shift);}
                    }
                }
            }
            candidates.Sort((a,b)=>a.Length.CompareTo(b.Length));
            var picked=candidates.GetRange(0,NucleonCount);
            CosmicVector centroid=new CosmicVector(0,0,0);
            foreach(CosmicVector p in picked){centroid=centroid+p;}
            centroid=centroid*(1.0/NucleonCount);
            s_Positions=new CosmicVector[NucleonCount];
            for(int i=0;i<NucleonCount;i++){s_Positions[i]=picked[i]-centroid;}

            // u = 0 のカメラは、注視点から Euler(ピッチ, 最初のヨー) の向きの後ろにいます。原子核の物体の向きへ戻して、
            // カメラの側へいちばん出ている核子を陽子の段の陽子にします。
            Q view=Q.Euler((float)CosmicShot.PitchDegrees,(float)CosmicShot.BaseYawDegrees,0);
            CosmicVector toCamera=CosmicVector.Rotate(view,new CosmicVector(0,0,-1));
            Q nucleus=CosmicLayout.OrientationOf(CosmicCatalog.Find("FeNucleus"));
            CosmicVector local=CosmicVector.Rotate(Q.Inverse(nucleus),toCamera);
            int stage=0;double best=double.NegativeInfinity;
            for(int i=0;i<NucleonCount;i++){
                double d=s_Positions[i].X*local.X+s_Positions[i].Y*local.Y+s_Positions[i].Z*local.Z;
                if(d>best){best=d;stage=i;}
            }
            StageProtonIndex=stage;

            // 陽子 26 個: 陽子の段の 1 個と、残りから決まった乱数で選んだ 25 個。
            s_IsProton=new bool[NucleonCount];
            s_IsProton[stage]=true;
            var others=new List<int>();
            for(int i=0;i<NucleonCount;i++){if(i!=stage){others.Add(i);}}
            var random=new Random(56);
            for(int i=others.Count-1;i>0;i--){int j=random.Next(i+1);(others[i],others[j])=(others[j],others[i]);}
            for(int i=0;i<ProtonCount-1;i++){s_IsProton[others[i]]=true;}
        }
    }
}
