using System;
using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>倍精度の 3 次元ベクトル(接地の計算用)。</summary>
    public readonly struct PlanetDouble3{
        public readonly double X,Y,Z;
        public PlanetDouble3(double x,double y,double z){this.X=x;this.Y=y;this.Z=z;}
        public static PlanetDouble3 operator+(PlanetDouble3 a,PlanetDouble3 b)=>new PlanetDouble3(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static PlanetDouble3 operator-(PlanetDouble3 a,PlanetDouble3 b)=>new PlanetDouble3(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static PlanetDouble3 operator-(PlanetDouble3 a)=>new PlanetDouble3(-a.X,-a.Y,-a.Z);
        public static PlanetDouble3 operator*(PlanetDouble3 a,double s)=>new PlanetDouble3(a.X*s,a.Y*s,a.Z*s);
        public static PlanetDouble3 operator/(PlanetDouble3 a,double s)=>new PlanetDouble3(a.X/s,a.Y/s,a.Z/s);
        public static double Dot(PlanetDouble3 a,PlanetDouble3 b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        public static PlanetDouble3 Cross(PlanetDouble3 a,PlanetDouble3 b)=>new PlanetDouble3(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        public double Length=>Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
        public PlanetDouble3 Normalized{get{double l=this.Length;return l>0?this*(1.0/l):this;}}
        public override string ToString()=>"("+this.X.ToString("R")+", "+this.Y.ToString("R")+", "+this.Z.ToString("R")+")";
    }

    /// <summary>三角形の集まり(頂点と、3 つずつの頂点番号)。</summary>
    public sealed class PlanetTriangleSoup{
        public readonly List<PlanetDouble3> Vertices=new List<PlanetDouble3>();
        public readonly List<int> Indices=new List<int>();
        public int TriangleCount=>this.Indices.Count/3;
        public void Clear(){this.Vertices.Clear();this.Indices.Clear();}
        public int AddVertex(PlanetDouble3 v){this.Vertices.Add(v);return this.Vertices.Count-1;}
        public void AddTriangle(int a,int b,int c){this.Indices.Add(a);this.Indices.Add(b);this.Indices.Add(c);}
    }

    /// <summary>接地の結果。</summary>
    public readonly struct PlanetContactResult{
        /// <summary>物体を落下方向へ動かす距離(m)。物体はこの距離だけ動かした位置で、地形の三角形に初めて触れる。</summary>
        public readonly double Travel;
        /// <summary>接点(入力の座標系、動かした後)。</summary>
        public readonly PlanetDouble3 Point;
        /// <summary>接点の種類(0: 物体の頂点と地形の面、1: 地形の頂点と物体の面、2: 辺と辺)。</summary>
        public readonly int Kind;
        /// <summary>計算に使った物体の三角形と地形の三角形の数(診断用)。</summary>
        public readonly int BodyTriangles,TerrainTriangles;
        public PlanetContactResult(double travel,PlanetDouble3 point,int kind,int bodyTriangles,int terrainTriangles){
            this.Travel=travel;this.Point=point;this.Kind=kind;this.BodyTriangles=bodyTriangles;this.TerrainTriangles=terrainTriangles;
        }
    }

    /// <summary>
    /// 物体の三角形メッシュを方向 d へまっすぐ動かしたとき、地形の三角形メッシュに初めて触れる距離を厳密に求める(どちらも描く三角形そのもの)。
    /// 区分的に平らな面どうしの最初の接触は、(1) 物体の頂点と地形の面、(2) 地形の頂点と物体の面、(3) 物体の辺と地形の辺 のどれかで起きるので、
    /// それぞれの距離の最小値が答えになる(凹んだ形、斜面、細かい起伏でも成り立つ。球を真上から置くときの斜面の食い込み r(√(1+s²)−1) も無い)。
    /// 速くするため、d に垂直な面へ写した 2 次元の格子で候補を絞る。また、物体の最も低い点から、地形の高さの幅より上にある部分は触れようがないので除く。
    /// 入力は倍精度で、呼び出し側が同じ基準点からの相対位置にそろえる(地形の頂点は Cell の原点との Logical の差 + 描く float の頂点)。
    /// </summary>
    public static class PlanetTerrainContact{
        /// <summary>直近の <see cref="TrySolve"/> の段階ごとの時間（ミリ秒、診断用）: 格子・種・頂点・地形の頂点・辺。</summary>
        public static string LastTimings{get;private set;}

        public static bool TrySolve(PlanetTriangleSoup body,PlanetTriangleSoup terrain,PlanetDouble3 direction,out PlanetContactResult result){
            long start0=System.Diagnostics.Stopwatch.GetTimestamp();
            double Ms(long from)=>(System.Diagnostics.Stopwatch.GetTimestamp()-from)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            double gridMs=0,seedMs=0,vertexMs=0,terrainMs=0;
            result=default;
            if(body==null||terrain==null||body.TriangleCount==0||terrain.TriangleCount==0){return false;}
            PlanetDouble3 d=direction.Normalized;
            if(!(d.Length>0.5)){return false;}
            Basis(d,out PlanetDouble3 e1,out PlanetDouble3 e2);
            var terrainGrid=new Grid2(terrain,null,e1,e2,d);
            var bodyGrid=new Grid2(body,null,e1,e2,d);
            gridMs=Ms(start0);long mark=System.Diagnostics.Stopwatch.GetTimestamp();
            // 深さ = d 方向の成分（大きいほど低い）。
            var bodyDepth=new double[body.Vertices.Count];
            for(int i=0;i<bodyDepth.Length;i++){bodyDepth[i]=PlanetDouble3.Dot(body.Vertices[i],d);}
            double best=double.PositiveInfinity;PlanetDouble3 point=default;int kind=-1;
            // 枝刈りの考え方: これまでに見つけた最小の距離 best より遠い接触しか出さない特徴は調べない。
            // 物体の頂点 v は、その柱の地形の最も高い所まで動いても best に届かなければ飛ばす（zv + best < 柱の地形の最小の深さ）。
            // (0) まず、最も低い物体の頂点から best の上界を作る（頂点の上位 2% ほど。どの特徴の距離も上界なので、真の最小以上であれば枝刈りは正しい）。
            var order=new int[bodyDepth.Length];
            for(int i=0;i<order.Length;i++){order[i]=i;}
            Array.Sort(order,(left,right)=>bodyDepth[right].CompareTo(bodyDepth[left]));
            int seeds=Math.Min(order.Length,Math.Max(64,order.Length/50));
            for(int n=0;n<seeds;n++){
                int index=order[n];PlanetDouble3 v=body.Vertices[index];
                foreach(int t in terrainGrid.Query(v)){
                    if(RayTriangle(v,d,terrain,t,out double s)&&s<best){best=s;point=v+d*s;kind=0;}
                }
            }
            seedMs=Ms(mark);mark=System.Diagnostics.Stopwatch.GetTimestamp();
            // (1) 物体の頂点から d へ伸ばした半直線と地形の面。
            for(int index=0;index<body.Vertices.Count;index++){
                PlanetDouble3 v=body.Vertices[index];
                List<int> candidates=terrainGrid.Query(v);
                if(candidates.Count==0){continue;}
                double highest=double.PositiveInfinity;
                foreach(int t in candidates){highest=Math.Min(highest,terrainGrid.MinDepth[t]);}
                if(bodyDepth[index]+best<highest){continue;}
                foreach(int t in candidates){
                    if(RayTriangle(v,d,terrain,t,out double s)&&s<best){best=s;point=v+d*s;kind=0;}
                }
            }
            vertexMs=Ms(mark);mark=System.Diagnostics.Stopwatch.GetTimestamp();
            // (2) 地形の頂点から −d へ伸ばした半直線と物体の面。
            PlanetDouble3 up=-d;
            for(int index=0;index<terrain.Vertices.Count;index++){
                PlanetDouble3 w=terrain.Vertices[index];
                List<int> candidates=bodyGrid.Query(w);
                if(candidates.Count==0){continue;}
                double lowest=double.NegativeInfinity;
                foreach(int t in candidates){lowest=Math.Max(lowest,bodyGrid.MaxDepth[t]);}
                double depth=PlanetDouble3.Dot(w,d);
                // この頂点が物体の面に届くまでの距離は、物体の面の最も低い所との差以上。
                if(depth-lowest>=best){continue;}
                foreach(int t in candidates){
                    if(RayTriangle(w,up,body,t,out double s)&&s<best){best=s;point=w;kind=1;}
                }
            }
            terrainMs=Ms(mark);mark=System.Diagnostics.Stopwatch.GetTimestamp();
            // (3) 辺と辺。物体の辺 a+u(b−a) を s·d 動かすと地形の辺 c+w(e−c) と交わる s。
            var visited=new HashSet<long>();
            for(int t0=0;t0<body.TriangleCount;t0++){
                for(int k=0;k<3;k++){
                    int ia=body.Indices[t0*3+k],ib=body.Indices[t0*3+(k+1)%3];
                    PlanetDouble3 a=body.Vertices[ia],b=body.Vertices[ib];
                    // まず格子の最小の深さだけで枝刈りする（候補の三角形の一覧を作らずに済む）。
                    if(Math.Max(bodyDepth[ia],bodyDepth[ib])+best<terrainGrid.MinDepthOverSegment(a,b)){continue;}
                    long key=ia<ib?((long)ia<<32)|(uint)ib:((long)ib<<32)|(uint)ia;
                    if(!visited.Add(key)){continue;}
                    List<int> candidates=terrainGrid.QuerySegment(a,b);
                    if(candidates.Count==0){continue;}
                    double highest=double.PositiveInfinity;
                    foreach(int u in candidates){highest=Math.Min(highest,terrainGrid.MinDepth[u]);}
                    if(Math.Max(bodyDepth[ia],bodyDepth[ib])+best<highest){continue;}
                    foreach(int u in candidates){
                        for(int m=0;m<3;m++){
                            PlanetDouble3 c=terrain.Vertices[terrain.Indices[u*3+m]],e=terrain.Vertices[terrain.Indices[u*3+(m+1)%3]];
                            if(EdgeEdge(a,b,c,e,d,out double s,out PlanetDouble3 at)&&s<best){best=s;point=at;kind=2;}
                        }
                    }
                }
            }
            LastTimings="grid="+gridMs.ToString("0")+" seed="+seedMs.ToString("0")+" bodyVertices="+vertexMs.ToString("0")+" terrainVertices="+terrainMs.ToString("0")+" edges="+Ms(mark).ToString("0")+" total="+Ms(start0).ToString("0")+"ms";
            if(kind<0||double.IsInfinity(best)){return false;}
            result=new PlanetContactResult(best,point,kind,body.TriangleCount,terrain.TriangleCount);
            return true;
        }

        /// <summary>
        /// 物体を travel だけ動かした後の、物体と地形の d 方向の最小の隙間(正なら離れている、負ならめり込み)。<see cref="TrySolve"/> と独立に、
        /// 物体の頂点と地形の頂点の半直線だけで測る(検証用。辺と辺の接触は数えないので、TrySolve の答えでは 0 以上になる)。
        /// </summary>
        public static double VertexGap(PlanetTriangleSoup body,PlanetTriangleSoup terrain,PlanetDouble3 direction,double travel){
            PlanetDouble3 d=direction.Normalized;
            Basis(d,out PlanetDouble3 e1,out PlanetDouble3 e2);
            var terrainGrid=new Grid2(terrain,null,e1,e2,d);
            var moved=new PlanetTriangleSoup();
            foreach(PlanetDouble3 v in body.Vertices){moved.AddVertex(v+d*travel);}
            moved.Indices.AddRange(body.Indices);
            var bodyGrid=new Grid2(moved,null,e1,e2,d);
            double gap=double.PositiveInfinity;
            foreach(PlanetDouble3 v in moved.Vertices){
                foreach(int t in terrainGrid.Query(v)){
                    if(RayTriangle(v,d,terrain,t,out double s,true)){gap=Math.Min(gap,s);}
                }
            }
            for(int index=0;index<terrain.Vertices.Count;index++){
                PlanetDouble3 w=terrain.Vertices[index];
                foreach(int t in bodyGrid.Query(w)){
                    if(RayTriangle(w,-d,moved,t,out double s,true)){gap=Math.Min(gap,s);}
                }
            }
            return gap;
        }

        private static void Basis(PlanetDouble3 d,out PlanetDouble3 e1,out PlanetDouble3 e2){
            PlanetDouble3 reference=Math.Abs(d.X)<0.6?new PlanetDouble3(1,0,0):new PlanetDouble3(0,1,0);
            e1=PlanetDouble3.Cross(d,reference).Normalized;
            e2=PlanetDouble3.Cross(d,e1);
        }

        // 原点 o・方向 d の直線と三角形 t の交点の距離 s(Möller–Trumbore)。allowNegative が false なら s ≥ 0 だけ。
        private static bool RayTriangle(PlanetDouble3 o,PlanetDouble3 d,PlanetTriangleSoup soup,int t,out double s,bool allowNegative=false){
            s=0;
            PlanetDouble3 a=soup.Vertices[soup.Indices[t*3]],b=soup.Vertices[soup.Indices[t*3+1]],c=soup.Vertices[soup.Indices[t*3+2]];
            PlanetDouble3 ab=b-a,ac=c-a;
            PlanetDouble3 p=PlanetDouble3.Cross(d,ac);
            double det=PlanetDouble3.Dot(ab,p);
            // 面積 0 の三角形(UV 球の極など)と、d に平行な三角形は交わらないとする(行列式が丸めの大きさのときの見かけの交点を拾わない)。
            if(!(Math.Abs(det)>1e-12*ab.Length*ac.Length)){return false;}
            double inverse=1.0/det;
            PlanetDouble3 q=o-a;
            double u=PlanetDouble3.Dot(q,p)*inverse;
            if(u<0||u>1){return false;}
            PlanetDouble3 r=PlanetDouble3.Cross(q,ab);
            double v=PlanetDouble3.Dot(d,r)*inverse;
            if(v<0||u+v>1){return false;}
            s=PlanetDouble3.Dot(ac,r)*inverse;
            return allowNegative||s>=0;
        }

        // a + u·(b−a) + s·d = c + w·(e−c)、u・w は 0〜1、s ≥ 0。
        private static bool EdgeEdge(PlanetDouble3 a,PlanetDouble3 b,PlanetDouble3 c,PlanetDouble3 e,PlanetDouble3 d,out double s,out PlanetDouble3 at){
            s=0;at=default;
            PlanetDouble3 ab=b-a,ce=e-c,ac=c-a;
            // u·ab − w·ce + s·d = ac。列 (ab, −ce, d) の行列式。
            PlanetDouble3 minusCe=-ce;
            double det=PlanetDouble3.Dot(ab,PlanetDouble3.Cross(minusCe,d));
            double scale=ab.Length*ce.Length;
            if(!(Math.Abs(det)>1e-12*scale)){return false;}
            double inverse=1.0/det;
            double u=PlanetDouble3.Dot(ac,PlanetDouble3.Cross(minusCe,d))*inverse;
            if(u<0||u>1){return false;}
            double w=PlanetDouble3.Dot(ab,PlanetDouble3.Cross(ac,d))*inverse;
            if(w<0||w>1){return false;}
            s=PlanetDouble3.Dot(ab,PlanetDouble3.Cross(minusCe,ac))*inverse;
            if(s<0){return false;}
            at=c+ce*w;
            return true;
        }

        // d に垂直な面へ写した三角形の 2 次元の一様格子。
        private sealed class Grid2{
            private readonly PlanetDouble3 e1,e2;
            private readonly double minimumX,minimumY,cell;
            private readonly int width,height;
            private readonly List<int>[] cells;
            private readonly double[] cellMinDepth;
            private readonly List<int> result=new List<int>();
            private readonly HashSet<int> seen=new HashSet<int>();

            /// <summary>三角形ごとの d 方向の最小・最大の深さ（枝刈りに使う）。</summary>
            public readonly double[] MinDepth,MaxDepth;

            public Grid2(PlanetTriangleSoup soup,List<int> subset,PlanetDouble3 e1,PlanetDouble3 e2,PlanetDouble3 d){
                this.e1=e1;this.e2=e2;
                this.MinDepth=new double[soup.TriangleCount];this.MaxDepth=new double[soup.TriangleCount];
                for(int t=0;t<this.MinDepth.Length;t++){
                    double lo=double.PositiveInfinity,hi=double.NegativeInfinity;
                    for(int k=0;k<3;k++){double z=PlanetDouble3.Dot(soup.Vertices[soup.Indices[t*3+k]],d);lo=Math.Min(lo,z);hi=Math.Max(hi,z);}
                    this.MinDepth[t]=lo;this.MaxDepth[t]=hi;
                }
                int count=subset?.Count??soup.TriangleCount;
                double lowX=double.PositiveInfinity,lowY=double.PositiveInfinity,highX=double.NegativeInfinity,highY=double.NegativeInfinity;
                double edgeSum=0;
                for(int n=0;n<count;n++){
                    int t=subset!=null?subset[n]:n;
                    for(int k=0;k<3;k++){
                        PlanetDouble3 v=soup.Vertices[soup.Indices[t*3+k]];
                        double x=PlanetDouble3.Dot(v,e1),y=PlanetDouble3.Dot(v,e2);
                        lowX=Math.Min(lowX,x);lowY=Math.Min(lowY,y);highX=Math.Max(highX,x);highY=Math.Max(highY,y);
                    }
                    PlanetDouble3 a=soup.Vertices[soup.Indices[t*3]],b=soup.Vertices[soup.Indices[t*3+1]];
                    edgeSum+=(b-a).Length;
                }
                double mean=count>0?edgeSum/count:1;
                double span=Math.Max(highX-lowX,highY-lowY);
                this.cell=Math.Max(mean*2,span/1024+1e-12);
                this.minimumX=lowX-this.cell*0.5;this.minimumY=lowY-this.cell*0.5;
                this.width=Math.Max(1,(int)Math.Ceiling((highX-this.minimumX)/this.cell)+1);
                this.height=Math.Max(1,(int)Math.Ceiling((highY-this.minimumY)/this.cell)+1);
                this.cells=new List<int>[this.width*this.height];
                this.cellMinDepth=new double[this.cells.Length];
                for(int c=0;c<this.cellMinDepth.Length;c++){this.cellMinDepth[c]=double.PositiveInfinity;}
                for(int n=0;n<count;n++){
                    int t=subset!=null?subset[n]:n;
                    double x0=double.PositiveInfinity,y0=double.PositiveInfinity,x1=double.NegativeInfinity,y1=double.NegativeInfinity;
                    for(int k=0;k<3;k++){
                        PlanetDouble3 v=soup.Vertices[soup.Indices[t*3+k]];
                        double x=PlanetDouble3.Dot(v,e1),y=PlanetDouble3.Dot(v,e2);
                        x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
                    }
                    this.Range(x0,y0,x1,y1,out int i0,out int j0,out int i1,out int j1);
                    for(int j=j0;j<=j1;j++){
                        for(int i=i0;i<=i1;i++){
                            int cell=j*this.width+i;
                            (this.cells[cell]??=new List<int>()).Add(t);
                            if(this.MinDepth[t]<this.cellMinDepth[cell]){this.cellMinDepth[cell]=this.MinDepth[t];}
                        }
                    }
                }
            }

            private void Range(double x0,double y0,double x1,double y1,out int i0,out int j0,out int i1,out int j1){
                // 境界の点は両側の格子に入れる(丸めで取りこぼさない)。
                double pad=this.cell*1e-6;
                i0=Math.Clamp((int)Math.Floor((x0-pad-this.minimumX)/this.cell),0,this.width-1);
                j0=Math.Clamp((int)Math.Floor((y0-pad-this.minimumY)/this.cell),0,this.height-1);
                i1=Math.Clamp((int)Math.Floor((x1+pad-this.minimumX)/this.cell),0,this.width-1);
                j1=Math.Clamp((int)Math.Floor((y1+pad-this.minimumY)/this.cell),0,this.height-1);
            }

            public List<int> Query(PlanetDouble3 p){
                double x=PlanetDouble3.Dot(p,this.e1),y=PlanetDouble3.Dot(p,this.e2);
                return this.Collect(x,y,x,y);
            }

            /// <summary>線分 a–b の 2 次元の外接の長方形に掛かる格子の、三角形の最小の深さの最小（掛かる三角形が無ければ +∞）。</summary>
            public double MinDepthOverSegment(PlanetDouble3 a,PlanetDouble3 b){
                double ax=PlanetDouble3.Dot(a,this.e1),ay=PlanetDouble3.Dot(a,this.e2),bx=PlanetDouble3.Dot(b,this.e1),by=PlanetDouble3.Dot(b,this.e2);
                double x0=Math.Min(ax,bx),y0=Math.Min(ay,by),x1=Math.Max(ax,bx),y1=Math.Max(ay,by);
                if(x1<this.minimumX||y1<this.minimumY||x0>this.minimumX+this.width*this.cell||y0>this.minimumY+this.height*this.cell){return double.PositiveInfinity;}
                this.Range(x0,y0,x1,y1,out int i0,out int j0,out int i1,out int j1);
                double lowest=double.PositiveInfinity;
                for(int j=j0;j<=j1;j++){for(int i=i0;i<=i1;i++){lowest=Math.Min(lowest,this.cellMinDepth[j*this.width+i]);}}
                return lowest;
            }

            public List<int> QuerySegment(PlanetDouble3 a,PlanetDouble3 b){
                double ax=PlanetDouble3.Dot(a,this.e1),ay=PlanetDouble3.Dot(a,this.e2),bx=PlanetDouble3.Dot(b,this.e1),by=PlanetDouble3.Dot(b,this.e2);
                return this.Collect(Math.Min(ax,bx),Math.Min(ay,by),Math.Max(ax,bx),Math.Max(ay,by));
            }

            private List<int> Collect(double x0,double y0,double x1,double y1){
                this.result.Clear();this.seen.Clear();
                if(x1<this.minimumX||y1<this.minimumY||x0>this.minimumX+this.width*this.cell||y0>this.minimumY+this.height*this.cell){return this.result;}
                this.Range(x0,y0,x1,y1,out int i0,out int j0,out int i1,out int j1);
                for(int j=j0;j<=j1;j++){
                    for(int i=i0;i<=i1;i++){
                        List<int> list=this.cells[j*this.width+i];
                        if(list==null){continue;}
                        foreach(int t in list){if(this.seen.Add(t)){this.result.Add(t);}}
                    }
                }
                return this.result;
            }
        }
    }
}
