using System;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>
    /// 階層の境目で細かさが跳ばないよう、Cell の頂点を親(1 つ粗い階層)の面へ連続的に寄せる(geomorph)ための、CPU 側の純関数。
    /// 頂点 shader(<c>Shaders/PlanetMorph.hlsl</c>)が同じ規則で、4 隅の寄せる割合 m(0 = 自分の形、1 = 親の面)を格子で双線形に補間し、位置と法線を寄せる。
    /// 設計: <c>DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md</c> §2.3.4。
    /// </summary>
    public static class PlanetCellMorph{
        /// <summary>寄せる割合が 0 になる、親の画面誤差 ÷ TargetPixels。親の quad が目標の 2 倍に見えるなら、子は目標どおりなので、そのまま使う。</summary>
        public const float NoMorphAtErrorRatio=2f;

        /// <summary>2 つの球に含まれる点どうしの距離の上界。線形 morph の最大移動量として cluster のカリング半径へ加える。</summary>
        public static float DisplacementBound(Vector3 childCenter,float childRadius,Vector3 parentCenter,float parentRadius,float maximumAmount){
            return Mathf.Clamp01(maximumAmount)*(Vector3.Distance(childCenter,parentCenter)+childRadius+parentRadius);
        }

        /// <summary>
        /// 親の画面誤差 parentError(px)から、寄せる割合(0〜1)を求める。誤差が目標より下がる(合併に近い)ほど 1(親の面と同じ形)、
        /// 2 倍以上なら 0。滑らか(smoothstep)で、split・merge が起きうる範囲(目標の (1±ヒステリシス) 倍)では 1 なので、入れ替わっても形が跳ばない。
        /// </summary>
        public static float Amount(float parentError,float targetPixels,float hysteresis){
            if(!(targetPixels>0)||float.IsNaN(parentError)){return 0f;}
            float full=targetPixels*(1f+Mathf.Max(0f,hysteresis));
            float none=targetPixels*NoMorphAtErrorRatio;
            if(!(none>full)){return 0f;}
            float t=Mathf.Clamp01((parentError-full)/(none-full));
            return 1f-t*t*(3f-2f*t);
        }

        /// <summary>隅の番号: 0 = (0,0)、1 = (N,0)、2 = (0,N)、3 = (N,N)(格子の x が右、y が上)。</summary>
        public static void CornerOffsets(int corner,out int dx,out int dy){
            dx=(corner&1)==0?-1:1;
            dy=(corner&2)==0?-1:1;
        }

        /// <summary>
        /// 4 隅の寄せる割合。隅ごとに、その隅を共有する Cell(辺の隣 2 つと対角の 1 つ)のどれかが自分より粗ければ 1 にする
        /// (粗い Cell の辺・隅に細かい側を載せて、割れを作らない。隅の値は位置と階層だけで決まるので、隅を共有する同じ階層の Cell と一致する)。
        /// coverLevel は、選ばれた Cell の集合で、引数の Cell の領域を覆っている Cell の階層(祖先を含む。覆う Cell が無ければ −1)。
        /// </summary>
        public static void CornerAmounts(in PlanetCellKey key,float[] parentErrors,float targetPixels,float hysteresis,Func<PlanetCellKey,int> coverLevel,float[] result){
            for(int corner=0;corner<4;corner++){
                float amount=Amount(parentErrors[corner],targetPixels,hysteresis);
                CornerNeighbors(in key,corner,out PlanetCellKey sideX,out PlanetCellKey sideY,out PlanetCellKey diagonal);
                int x=coverLevel(sideX),y=coverLevel(sideY),d=coverLevel(diagonal);
                if(IsCoarser(x,key.Level)||IsCoarser(y,key.Level)||IsCoarser(d,key.Level)){amount=1f;}
                else if(x>key.Level||y>key.Level||d>key.Level){amount=0f;}
                result[corner]=amount;
            }
        }

        /// <summary>隅 corner を共有する他の Cell(辺の隣 2 つ・対角 1 つ)に、key より粗い階層の Cell があるか。</summary>
        public static bool TouchesCoarserCell(in PlanetCellKey key,int corner,Func<PlanetCellKey,int> coverLevel){
            CornerNeighbors(in key,corner,out PlanetCellKey sideX,out PlanetCellKey sideY,out PlanetCellKey diagonal);
            return IsCoarser(coverLevel(sideX),key.Level)||IsCoarser(coverLevel(sideY),key.Level)||IsCoarser(coverLevel(diagonal),key.Level);
        }

        private static void CornerNeighbors(in PlanetCellKey key,int corner,out PlanetCellKey sideX,out PlanetCellKey sideY,out PlanetCellKey diagonal){
            CornerOffsets(corner,out int dx,out int dy);
            sideX=key.Neighbor(dx<0?0:1);sideY=key.Neighbor(dy<0?2:3);
            // 面をまたぐと隣の u/v の向きが入れ替わる。元の v 方向を隣の面へ運んでから対角へ進む。
            // cube の頂点では 3 面だけが接するため、対角が辺の隣と重複してよい。
            Vector3Int direction=CubeSphere.V(key.Face)*dy;
            Vector3Int u=CubeSphere.U(sideX.Face),v=CubeSphere.V(sideX.Face);
            int alongU=direction.x*u.x+direction.y*u.y+direction.z*u.z;
            int alongV=direction.x*v.x+direction.y*v.y+direction.z*v.z;
            int next=alongU<0?0:alongU>0?1:alongV<0?2:3;
            diagonal=sideX.Neighbor(next);
        }

        private static bool IsCoarser(int level,int own){return level>=0&&level<own;}

        /// <summary>
        /// 子の格子の点 (i, j)(0〜n)が載る親の面を、親の頂点の参照(最大 2 つ)で表す(頂点 shader と同じ規則)。親の面は、親の三角形(格子の四角の b–c の対角線で 2 分割)。
        /// 偶数×偶数は親の頂点 1 つ、辺の中点は 2 つの平均、四角の中心は対角線 b=(x+1,y)・c=(x,y+1) の平均。
        /// quadrantX・quadrantY は、子が親の何番目の子か(0 または 1)。返す値は親の格子の座標 (pi0,pj0)・(pi1,pj1)(同じなら 1 つ)。
        /// </summary>
        public static void ParentReference(int n,int quadrantX,int quadrantY,int i,int j,out int pi0,out int pj0,out int pi1,out int pj1){
            int half=n/2;
            int pi=quadrantX*half+i/2,pj=quadrantY*half+j/2;
            bool oddI=(i&1)!=0,oddJ=(j&1)!=0;
            pi0=pi;pj0=pj;pi1=pi;pj1=pj;
            if(oddI&&!oddJ){pi1=pi+1;}
            else if(!oddI&&oddJ){pj1=pj+1;}
            else if(oddI&&oddJ){pi0=pi+1;pj0=pj;pi1=pi;pj1=pj+1;}
        }

        /// <summary>隅の 4 つの割合から、格子の点 (i, j)(0〜n)の割合(双線形)。</summary>
        public static float Interpolate(float[] corners,int n,int i,int j){
            float fx=(float)i/n,fy=(float)j/n;
            float bottom=Mathf.Lerp(corners[0],corners[1],fx),top=Mathf.Lerp(corners[2],corners[3],fx);
            return Mathf.Lerp(bottom,top,fy);
        }
    }
}
