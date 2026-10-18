using System;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.Omni{
    /// <summary>接触の組。</summary>
    public enum MoonContactPair{
        /// <summary>普通月（メッシュの球）と VG 月 A。</summary>
        OrdinaryAndVgA=0,
        /// <summary>VG 月 A と VG 月 B。</summary>
        VgAAndVgB=1,
    }

    /// <summary>
    /// 月の接触シーンの幾何（倍精度）。3 つの月は同じ半径 R（月の平均半径 1737.4 km）で、世界の Y 軸に積む:
    /// VG 月 A が原点、普通月が A の +Y 側（中心間 2R）、VG 月 B が A の −Y 側（中心間 2R）。
    /// 接触点は A の北極 (0, R, 0)（普通月と接する）と南極 (0, −R, 0)（B と接する）。
    /// 普通月は <c>CosmicSphere</c>（直径 1 の単位球で、極が ±Y）を直径 2R に拡大したもので、回転を掛けずに南極の頂点が接触軸の −Y を向く。
    /// メッシュは球に内接するので、極の頂点が接していれば周りの面は球の内側にあり、埋まらない。それでも、float の頂点と面の形で
    /// 実際に埋まるかを、メッシュの三角形から倍精度で測る（<see cref="MeshSphereGap"/>）。埋まるなら、その分だけ普通月を軸に沿って離す。
    /// </summary>
    public static class MoonContactLayout{
        /// <summary>月の平均半径（m）。CosmicScale の月（NASA Moon Fact Sheet の平均半径 1737.4 km）と同じ。</summary>
        public const double MoonRadius=1737400.0;
        public const int PairCount=2;
        /// <summary>ボールの半径（m）。CosmicScale のサッカーボールと同じ 0.11 m。</summary>
        public const double BallRadius=0.11;
        /// <summary>「触れている」と見なす隙間の許容（m）。倍精度の丸めと、メッシュの内接の誤差より十分小さい。</summary>
        public const double TouchToleranceMeters=1e-9;

        public static readonly string[] PairNames={"普通月 ↔ VG 月 A","VG 月 A ↔ VG 月 B"};

        public static double3 VgACenter=>double3.zero;

        /// <summary>VG 月 B の中心（A の −Y 側、中心間 2R）。</summary>
        public static double3 VgBCenter=>new double3(0,-2*MoonRadius,0);

        /// <summary>普通月の中心（A の +Y 側、中心間 2R に extraSeparation を足す）。</summary>
        public static double3 OrdinaryCenter(double extraSeparation)=>new double3(0,2*MoonRadius+extraSeparation,0);

        /// <summary>接触点（A と接する側）。普通月は離しても、接触点は A の北極のまま。</summary>
        public static double3 ContactPoint(MoonContactPair pair)=>pair==MoonContactPair.OrdinaryAndVgA?new double3(0,MoonRadius,0):new double3(0,-MoonRadius,0);

        /// <summary>接触点の惑星ローカルの基準点（VG の格子の基準。どちらの VG 月でも、その月のローカルの北極/南極）。</summary>
        public static double3 LocalReferencePoint(MoonContactPair pair,bool forVgA)=>forVgA?ContactPoint(pair):new double3(0,MoonRadius,0);

        /// <summary>2 つの球の隙間（m）。正は離れている、負は埋まっている。</summary>
        public static double SurfaceGap(double3 centerA,double radiusA,double3 centerB,double radiusB){
            return math.length(centerA-centerB)-radiusA-radiusB;
        }

        /// <summary>
        /// 点から球の表面までの符号付きの距離（m。正は外側）。
        /// </summary>
        public static double SignedDistanceToSphere(double3 point,double3 center,double radius)=>math.length(point-center)-radius;

        /// <summary>
        /// テレポートの視点: 接触点から世界の −Z 側へ distance だけ離れ、+Z（yaw 0）へ水平に向く。ボールは接触点に置く（視点から distance 先）。
        /// </summary>
        public static double3 TeleportCameraPosition(MoonContactPair pair,double distance)=>ContactPoint(pair)-new double3(0,0,distance);

        /// <summary>
        /// 普通月のメッシュを、A に埋まらないように +Y へ離す距離（m）を求める。メッシュの三角形が A の球（半径 R）の外側に出るまで繰り返す。
        /// 返す値は extraSeparation（0 以上）。収束しなければ false（上限の反復で止める）。
        /// </summary>
        public static bool TrySolveOrdinarySeparation(Vector3[] unitVertices,int[] triangles,out double extraSeparation,out double residualGap){
            extraSeparation=0;residualGap=0;
            if(unitVertices==null||triangles==null||triangles.Length<3){return false;}
            double scale=2*MoonRadius;
            for(int iteration=0;iteration<64;iteration++){
                double3 center=OrdinaryCenter(extraSeparation);
                residualGap=MeshSphereGap.MinimumGap(unitVertices,triangles,center,scale,VgACenter,MoonRadius);
                if(residualGap>=-TouchToleranceMeters){return true;}
                extraSeparation+=-residualGap;
            }
            return false;
        }
    }

    /// <summary>メッシュ（原点中心、頂点に scale を掛け center へ置く）と球の隙間を、三角形ごとの最近点から倍精度で測る。</summary>
    public static class MeshSphereGap{
        /// <summary>全三角形の、球の中心からの最短距離 − 半径（m。負は球に埋まっている）。</summary>
        public static double MinimumGap(Vector3[] vertices,int[] triangles,double3 meshCenter,double meshScale,double3 sphereCenter,double sphereRadius){
            double best=double.PositiveInfinity;
            for(int i=0;i+2<triangles.Length;i+=3){
                double3 a=meshCenter+ToDouble(vertices[triangles[i]])*meshScale;
                double3 b=meshCenter+ToDouble(vertices[triangles[i+1]])*meshScale;
                double3 c=meshCenter+ToDouble(vertices[triangles[i+2]])*meshScale;
                double3 closest=ClosestPointOnTriangle(sphereCenter,a,b,c);
                double d=math.length(closest-sphereCenter);
                if(d<best){best=d;}
            }
            return best-sphereRadius;
        }

        private static double3 ToDouble(Vector3 v)=>new double3(v.x,v.y,v.z);

        /// <summary>三角形 abc 上の、点 p にいちばん近い点（Ericson, Real-Time Collision Detection 5.1.5）。</summary>
        public static double3 ClosestPointOnTriangle(double3 p,double3 a,double3 b,double3 c){
            double3 ab=b-a,ac=c-a,ap=p-a;
            double d1=math.dot(ab,ap),d2=math.dot(ac,ap);
            if(d1<=0&&d2<=0){return a;}
            double3 bp=p-b;
            double d3=math.dot(ab,bp),d4=math.dot(ac,bp);
            if(d3>=0&&d4<=d3){return b;}
            double vc=d1*d4-d3*d2;
            if(vc<=0&&d1>=0&&d3<=0){double v=d1/(d1-d3);return a+v*ab;}
            double3 cp=p-c;
            double d5=math.dot(ab,cp),d6=math.dot(ac,cp);
            if(d6>=0&&d5<=d6){return c;}
            double vb=d5*d2-d1*d6;
            if(vb<=0&&d2>=0&&d6<=0){double w=d2/(d2-d6);return a+w*ac;}
            double va=d3*d6-d5*d4;
            if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0){double w=(d4-d3)/((d4-d3)+(d5-d6));return b+w*(c-b);}
            double denom=1.0/(va+vb+vc);
            double vv=vb*denom,ww=vc*denom;
            return a+ab*vv+ac*ww;
        }
    }
}
