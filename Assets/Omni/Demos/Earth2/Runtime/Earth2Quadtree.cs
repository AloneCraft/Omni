using System;
using Unity.Mathematics;

namespace Omni.Earth2{
    /// <summary>選んだ区画 1 つ(立方体の面・段・面の中の番号と、球の上の中心と囲む球の半径。位置は天体の局所、単位は天体の局所の長さ)。</summary>
    public struct Earth2Tile{
        public int Face,Level,X,Y;
        public double3 Center;
        public double BoundRadius;
    }

    /// <summary>区画の選び方の決まり(値だけ)。</summary>
    public struct Earth2SelectionSettings{
        /// <summary>球の半径(天体の局所の長さ。地球なら m)。</summary>
        public double Radius;
        /// <summary>区画を分ける距離の倍率(区画の目安の大きさの何倍より近ければ分けるか)。<see cref="Earth2Quadtree.MinimumSplitDistance"/> 以上。</summary>
        public double SplitDistance;
        /// <summary>段の上限(0 が面 1 枚)。</summary>
        public int MaxLevel;
        /// <summary>全部の区画に足す、地面の高さの下限と上限(球の半径からの差)。視野と地平線で省く判定にだけ使う(分けるかどうかには使わない)。高さ 0 の球なら両方 0。</summary>
        public double MinHeight,MaxHeight;
        /// <summary>地平線を作る、遮る球の高さ(球の半径からの差。地面の最も低い所。海を海面にそろえるなら海面の高さ)。</summary>
        public double OccluderHeight;
        /// <summary>地平線の向こうを省かない(試験で、全部の区画が球を覆うことを確かめるため)。</summary>
        public bool SkipHorizonCulling;
    }

    /// <summary>区画の地面の高さの範囲を答える(視野と地平線で省くため)。値は基準の球(Earth2SelectionSettings.Radius)からの差。</summary>
    public interface IEarth2TileHeights{
        /// <param name="key">区画の番号(<see cref="Earth2Quadtree.TileKey"/>。答えを覚えるのに使ってよい)。</param>
        void Range(long key,int level,double3 up,double size,out double low,out double high);
    }

    /// <summary>高さ 0 の球。</summary>
    public struct FlatHeights:IEarth2TileHeights{
        public void Range(long key,int level,double3 up,double size,out double low,out double high){low=0;high=0;}
    }

    /// <summary>選んだ結果の数(診断用)。</summary>
    public struct Earth2SelectionStats{
        public int Visited,FrustumCulled,HorizonCulled,Selected,DeepestLevel;
        /// <summary>入れ物が足りず、選べなかった区画があったか。</summary>
        public bool Overflow;
    }

    /// <summary>
    /// 立方体 6 面の 4 分木で、描く区画を選ぶ(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「区画の選び方」)。
    /// 値だけを受け取り、呼び出す側が渡した配列へ詰める静的な関数(DevelopmentDocs/Plans/0.2.0/BurstReadyCores.md の決まり)。
    /// 区画は全部同じ格子(<see cref="GridCells"/>×<see cref="GridCells"/> マス)。分けるかは「目から囲む球までの距離 &lt; 倍率 × 区画の目安の大きさ」だけで決める。
    /// 細かさの境目は、頂点シェーダーが距離から粗い側の位置へ寄せる(CDLOD の寄せ方)。寄せ始め・寄せ終わりの距離は <see cref="MorphRange"/>。
    /// この決まりで、隣どうしの段の差は 1 までになり、細かい側は境目で寄せ終わり、粗い側は境目でまだ寄せ始めていない(試験で確かめる)。
    /// 面の向き: +Y 北極、+X 経度 0、+Z 東経 90 度(EarthDefinition と同じ)。面の点 = 法線 + u·U + v·V(u, v は −1〜1)。
    /// 外から見て U が右、V が上(Unity の左手系で Cross(U, V) = −法線)。三角形は外から見て時計回り。
    /// </summary>
    public static class Earth2Quadtree{
        /// <summary>区画の格子のマスの数(1 辺)。頂点は 1 辺 65 個。</summary>
        public const int GridCells=64;
        /// <summary>
        /// 区画の目安の大きさに対する、囲む球の半径の上限の比。面の点 (1, u, v) を球へ写すと、弧の長さは u が 1 増えるごとに最大で半径(面の中央)なので、
        /// 1 辺の弧は目安の大きさ以下、囲む球の半径は対角の半分(約 0.707 倍)以下になる。少し余裕を見た値(試験で全部の段を確かめる)。
        /// </summary>
        public const double BoundToSize=0.75;
        /// <summary>寄せ終わる距離の、分ける距離に対する比(2 未満。粗い隣は分ける距離の 2 倍より遠くにある)。</summary>
        public const double MorphEndRatio=1.9;
        /// <summary>分ける距離の倍率の下限(寄せ始め &lt; 寄せ終わりになる値)。</summary>
        public const double MinimumSplitDistance=2.0;
        /// <summary>段の上限の上限(面の番号が int に収まり、uv の 1 マスが float で表せる範囲)。</summary>
        public const int LevelLimit=24;

        // 面ごとの法線・U・V(上の説明の向き)。
        private static readonly double3[] Normals={new double3(1,0,0),new double3(-1,0,0),new double3(0,1,0),new double3(0,-1,0),new double3(0,0,1),new double3(0,0,-1)};
        private static readonly double3[] Us={new double3(0,0,1),new double3(0,0,-1),new double3(1,0,0),new double3(1,0,0),new double3(-1,0,0),new double3(1,0,0)};
        private static readonly double3[] Vs={new double3(0,1,0),new double3(0,1,0),new double3(0,0,1),new double3(0,0,-1),new double3(0,1,0),new double3(0,1,0)};

        public static double3 FaceNormal(int face)=>Normals[face];
        public static double3 FaceU(int face)=>Us[face];
        public static double3 FaceV(int face)=>Vs[face];

        /// <summary>段 level の区画の uv の幅(面は −1〜1 なので段 0 で 2)。</summary>
        public static double TileUvSize(int level)=>2.0/(1L<<level);

        /// <summary>段 level の区画の目安の大きさ(弧の長さの上限。半径 × uv の幅)。</summary>
        public static double NominalSize(double radius,int level)=>radius*TileUvSize(level);

        /// <summary>区画の中心の uv。</summary>
        public static double2 TileCenterUv(int level,int x,int y){
            double size=TileUvSize(level);
            return new double2(-1.0+(x+0.5)*size,-1.0+(y+0.5)*size);
        }

        /// <summary>面の点(球へ写す前。長さは 1 以上)。</summary>
        public static double3 CubePoint(int face,double u,double v)=>Normals[face]+u*Us[face]+v*Vs[face];

        /// <summary>面の点を、半径 radius + height の球の上へ写した位置。</summary>
        public static double3 SpherePoint(int face,double u,double v,double radius,double height=0){
            double3 q=CubePoint(face,u,v);
            return q*((radius+height)/math.length(q));
        }

        /// <summary>寄せ始めと寄せ終わりの倍率(分ける距離の倍率 split に対する、区画の目安の大きさの倍数)。</summary>
        public static void MorphRatios(double split,out double start,out double end){
            // 寄せ始め: 細かい隣が隣接する所(分けた区画の中)の最も遠い点 = 分ける距離 + 囲む球の直径 より遠く。少し余裕を足す。
            start=split+2.0*BoundToSize+0.05*split;
            end=split*MorphEndRatio;
        }

        /// <summary>段 level の区画の、寄せ始め・寄せ終わりの距離(目から頂点まで)。段 0 は寄せない(とても遠い値)。</summary>
        public static void MorphRange(in Earth2SelectionSettings settings,int level,out double start,out double end){
            if(level<=0){start=1e30;end=2e30;return;}
            MorphRatios(settings.SplitDistance,out double a,out double b);
            double size=NominalSize(settings.Radius,level);
            start=a*size;end=b*size;
        }

        /// <summary>設定が使えるか(使えなければ理由)。</summary>
        public static string Validate(in Earth2SelectionSettings settings){
            if(!(settings.Radius>0)||double.IsInfinity(settings.Radius)){return "半径が正の有限の値ではない。";}
            if(!(settings.SplitDistance>=MinimumSplitDistance)){return "分ける距離の倍率が "+MinimumSplitDistance+" より小さい。";}
            if(settings.MaxLevel<0||settings.MaxLevel>LevelLimit){return "段の上限が 0〜"+LevelLimit+" の外。";}
            if(!(settings.MaxHeight>=settings.MinHeight)){return "高さの上限が下限より小さい。";}
            MorphRatios(settings.SplitDistance,out double a,out double b);
            if(!(a<b)){return "寄せ始めが寄せ終わりより遠い(分ける距離の倍率が小さすぎる)。";}
            return null;
        }

        /// <summary>
        /// 区画の中心(中心の uv を球へ写した点)と、区画の全部の点(高さの範囲を含む)を囲む球の半径。
        /// 角・辺の中点・中心を高さの下限と上限で調べ、少し余裕を足す(全部の頂点が入ることは試験で確かめる)。
        /// </summary>
        public static void TileBounds(int face,int level,int x,int y,double radius,double minHeight,double maxHeight,out double3 center,out double boundRadius){
            double size=TileUvSize(level);
            double u0=-1.0+x*size,v0=-1.0+y*size;
            center=SpherePoint(face,u0+size*0.5,v0+size*0.5,radius);
            double farthest=0;
            for(int j=0;j<=2;j++){
                for(int i=0;i<=2;i++){
                    double3 q=CubePoint(face,u0+i*size*0.5,v0+j*size*0.5);
                    double3 n=q/math.length(q);
                    farthest=math.max(farthest,math.distance(center,n*(radius+minHeight)));
                    farthest=math.max(farthest,math.distance(center,n*(radius+maxHeight)));
                }
            }
            boundRadius=farthest*1.02;
        }

        /// <summary>
        /// 描く区画を選び、tiles へ詰める(前の中身は捨てる)。返り値は詰めた数。
        /// eye は天体の局所の目の位置。視野の外を省くときは planes(6 枚、目が原点の世界の軸で、法線の側が内)と localToWorld(天体の局所 → 世界の軸の回転と拡大)を渡す。
        /// planes が null なら視野で省かない。stack は作業用(長さ 4 × (段の上限 + 2) 以上)。
        /// </summary>
        public static int Select(in Earth2SelectionSettings settings,double3 eye,float4[] planes,double3x3 localToWorld,Earth2Tile[] tiles,int4[] stack,out Earth2SelectionStats stats){
            var flat=new FlatHeights();
            return Select(in settings,eye,planes,localToWorld,tiles,stack,ref flat,out stats);
        }

        /// <summary>
        /// 高さのある地面で選ぶ。分けるかどうか・寄せ方は高さ 0 の球(半径 = settings.Radius。呼ぶ側が目の真下の地面の高さを足した基準の球)で決め、
        /// 視野と地平線で省く判定だけ、heights が答える区画の高さの範囲(基準の球からの差)を含めた球で行う。
        /// こうすると、境目の決まり(隣の段の差が 1 まで、寄せ終わり・寄せ始め)は高さ 0 のときと同じに保たれる。
        /// </summary>
        public static int Select<THeights>(in Earth2SelectionSettings settings,double3 eye,float4[] planes,double3x3 localToWorld,Earth2Tile[] tiles,int4[] stack,ref THeights heights,out Earth2SelectionStats stats) where THeights:struct,IEarth2TileHeights{
            stats=default;
            int count=0;
            double radius=settings.Radius;
            double eyeRadius=math.length(eye);
            // 地平線: 目から見える最も遠い点までの距離 = 目から遮る球への接線の長さ + 区画の最も高い点から遮る球への接線の長さ。
            // 遮る球は地面の下限より少し小さくする(粗い区画の平らな三角形は球の内側へ入るため。地平線あたりの区画の弦の深さは 高度 ÷ (4 × 倍率²) ほど)。
            double altitude=math.max(0.0,eyeRadius-radius);
            double occluder=radius+settings.OccluderHeight-(altitude/(settings.SplitDistance*settings.SplitDistance)+10.0);
            bool horizon=!settings.SkipHorizonCulling&&occluder>0&&eyeRadius>occluder;
            double eyeHorizon=horizon?math.sqrt(eyeRadius*eyeRadius-occluder*occluder):0;
            double scale=math.max(math.length(localToWorld.c0),math.max(math.length(localToWorld.c1),math.length(localToWorld.c2)));
            int top=0;
            for(int face=5;face>=0;face--){stack[top++]=new int4(face,0,0,0);}
            while(top>0){
                int4 item=stack[--top];
                int face=item.x,level=item.y,x=item.z,y=item.w;
                stats.Visited++;
                TileBounds(face,level,x,y,radius,0,0,out double3 center,out double bound);
                double3 fromEye=center-eye;
                double distance=math.length(fromEye);
                // 省く判定の球: 区画の高さの範囲(基準の球からの差)と設定の範囲を合わせ、中心を外向きにずらして半径を広げる。
                double3 up=center/math.length(center);
                heights.Range(TileKey(face,level,x,y),level,up,NominalSize(radius,level),out double low,out double high);
                low=math.min(low,settings.MinHeight);high=math.max(high,settings.MaxHeight);
                double3 cullCenter=center+up*((low+high)*0.5);
                double cullBound=bound+(high-low)*0.5;
                double3 cullFromEye=cullCenter-eye;
                double cullDistance=math.length(cullFromEye);
                if(horizon){
                    double topRadius=math.length(cullCenter)+cullBound;
                    double tileHorizon=topRadius>occluder?math.sqrt(topRadius*topRadius-occluder*occluder):0;
                    if(cullDistance-cullBound>eyeHorizon+tileHorizon){stats.HorizonCulled++;continue;}
                }
                if(planes!=null&&!InsideFrustum(planes,math.mul(localToWorld,cullFromEye),cullBound*scale)){stats.FrustumCulled++;continue;}
                double nearest=distance-bound;
                if(level<settings.MaxLevel&&nearest<settings.SplitDistance*NominalSize(radius,level)){
                    if(top+4>stack.Length){stats.Overflow=true;continue;}
                    int cx=x*2,cy=y*2,cl=level+1;
                    stack[top++]=new int4(face,cl,cx+1,cy+1);
                    stack[top++]=new int4(face,cl,cx,cy+1);
                    stack[top++]=new int4(face,cl,cx+1,cy);
                    stack[top++]=new int4(face,cl,cx,cy);
                    continue;
                }
                if(count>=tiles.Length){stats.Overflow=true;continue;}
                tiles[count++]=new Earth2Tile{Face=face,Level=level,X=x,Y=y,Center=center,BoundRadius=bound};
                stats.DeepestLevel=math.max(stats.DeepestLevel,level);
            }
            stats.Selected=count;
            return count;
        }

        /// <summary>区画の番号(面 3 bit・段 5 bit・x と y 各 28 bit)。</summary>
        public static long TileKey(int face,int level,int x,int y)=>((long)face<<61)|((long)level<<56)|((long)x<<28)|(long)y;

        /// <summary>作業用の stack に要る長さ。</summary>
        public static int StackLength(int maxLevel)=>4*(maxLevel+2)+8;

        // 球(目が原点の世界の軸の中心と半径)が、平面のどれかの完全に外側なら false。
        private static bool InsideFrustum(float4[] planes,double3 center,double boundRadius){
            for(int i=0;i<planes.Length;i++){
                float4 p=planes[i];
                if(p.x*center.x+p.y*center.y+p.z*center.z+p.w<-boundRadius){return false;}
            }
            return true;
        }

        /// <summary>
        /// 区画を GPU の一覧の 3 つの float4 へ書く(シェーダーの Earth2Height.hlsl と同じ並び)。
        /// 0: 中心の目からの差(天体の局所の軸)と 1 マスの uv の幅、1: 中心の面の点(球へ写す前)と寄せ始めの距離、2: 寄せ終わりの距離・面・段・0。
        /// 中心の目からの差は倍精度で引いてから float にする(描画の境でだけ float)。
        /// </summary>
        public static void WriteInstance(in Earth2SelectionSettings settings,in Earth2Tile tile,double3 eye,float4[] data,int index){
            double size=TileUvSize(tile.Level);
            double2 uv=TileCenterUv(tile.Level,tile.X,tile.Y);
            double3 q=CubePoint(tile.Face,uv.x,uv.y);
            double3 fromEye=tile.Center-eye;
            MorphRange(in settings,tile.Level,out double start,out double end);
            data[index*3]=new float4((float)fromEye.x,(float)fromEye.y,(float)fromEye.z,(float)(size/GridCells));
            data[index*3+1]=new float4((float)q.x,(float)q.y,(float)q.z,(float)start);
            data[index*3+2]=new float4((float)end,tile.Face,tile.Level,0);
        }
    }
}
