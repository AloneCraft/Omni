using System;
using Unity.Collections;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// 整数の格子の上の多角形(外周 1 つと、穴いくつか)を、頂点を増やさずに三角形へ分ける(ear clipping。mapbox/earcut の考え方で、
    /// 再帰を使わず、Burst で動く形にしたもの)。多角形の頂点だけを使い、三角形の頂点の番号(<c>id</c>)を <see cref="Triangles"/> に 3 つずつ足す。
    /// 座標は整数なので、面積・交差の判定に丸めが無い。穴は、外周と 1 つの頂点で接していてもよい。
    /// </summary>
    internal struct PolygonTriangulator:IDisposable{
        private NativeList<int> x,y,id,prev,next;
        private NativeList<byte> steiner;
        private NativeList<int2> work;     // (ear, pass) の作業の列(再帰の代わり)
        private NativeList<int> holes;     // 穴の、いちばん左の頂点
        /// <summary>出力: 三角形の頂点の番号(3 つずつ)。</summary>
        public NativeList<int> Triangles;
        private int iterations;
        /// <summary>1 つの多角形を分けるときの、最大の繰り返し(これを超えたら、残りを諦めて false を返す)。</summary>
        private const int MaxIterations=400000;

        public PolygonTriangulator(Allocator allocator){
            x=new NativeList<int>(256,allocator);y=new NativeList<int>(256,allocator);id=new NativeList<int>(256,allocator);
            prev=new NativeList<int>(256,allocator);next=new NativeList<int>(256,allocator);
            steiner=new NativeList<byte>(256,allocator);work=new NativeList<int2>(32,allocator);holes=new NativeList<int>(8,allocator);
            Triangles=new NativeList<int>(256,allocator);iterations=0;
        }

        public void Dispose(){
            x.Dispose();y.Dispose();id.Dispose();prev.Dispose();next.Dispose();steiner.Dispose();work.Dispose();holes.Dispose();Triangles.Dispose();
        }

        /// <summary>多角形ひとつぶん(輪を足す前)に戻す。<see cref="Triangles"/> は消さない。</summary>
        public void Begin(){
            x.Clear();y.Clear();id.Clear();prev.Clear();next.Clear();steiner.Clear();work.Clear();holes.Clear();iterations=0;
        }

        private int NewNode(int nodeId,int px,int py){
            x.Add(px);y.Add(py);id.Add(nodeId);prev.Add(-1);next.Add(-1);steiner.Add(0);
            return x.Length-1;
        }

        private int InsertNode(int nodeId,int px,int py,int last){
            int p=NewNode(nodeId,px,py);
            if(last<0){prev[p]=p;next[p]=p;}
            else{
                int n=next[last];
                next[p]=n;prev[p]=last;prev[n]=p;next[last]=p;
            }
            return p;
        }

        private void RemoveNode(int p){
            next[prev[p]]=next[p];prev[next[p]]=prev[p];
        }

        /// <summary>
        /// 輪(点 points[start..start+count)、番号は start から)を足す。外周は clockwise=true、穴は false。
        /// 外周の最後の節の番号を返す(穴は、内部で覚える)。
        /// </summary>
        public int AddRing(NativeList<int2> points,int start,int count,bool outer){
            long sum=0;
            for(int i=start,j=start+count-1;i<start+count;i++){
                sum+=(long)(points[j].x-points[i].x)*(points[i].y+points[j].y);j=i;
            }
            int last=-1;
            if(outer==(sum>0)){
                for(int i=start;i<start+count;i++){last=InsertNode(i,points[i].x,points[i].y,last);}
            }else{
                for(int i=start+count-1;i>=start;i--){last=InsertNode(i,points[i].x,points[i].y,last);}
            }
            if(last>=0&&Eq(last,next[last])){RemoveNode(last);last=next[last];}
            if(!outer&&last>=0){holes.Add(Leftmost(last));}
            return last;
        }

        /// <summary>外周(<see cref="AddRing"/> の戻り値)と、足した穴で、三角形に分ける。すべて分けられたら true。</summary>
        public bool Run(int outerNode){
            if(outerNode<0||next[outerNode]==prev[outerNode]){return true;}
            if(holes.Length>0){outerNode=EliminateHoles(outerNode);}
            work.Add(new int2(outerNode,0));
            return EarcutLinked();
        }

        private bool Eq(int a,int b)=>x[a]==x[b]&&y[a]==y[b];

        private long Area(int p,int q,int r)=>(long)(y[q]-y[p])*(x[r]-x[q])-(long)(x[q]-x[p])*(y[r]-y[q]);

        private static int Sign(long v)=>v>0?1:(v<0?-1:0);

        private int Leftmost(int start){
            int p=start,left=start;
            do{
                if(x[p]<x[left]||(x[p]==x[left]&&y[p]<y[left])){left=p;}
                p=next[p];
            }while(p!=start);
            return left;
        }

        private int FilterPoints(int start,int end){
            if(start<0){return start;}
            if(end<0){end=start;}
            int p=start;
            bool again;
            do{
                again=false;
                if(steiner[p]==0&&(Eq(p,next[p])||Area(prev[p],p,next[p])==0)){
                    RemoveNode(p);
                    p=end=prev[p];
                    if(p==next[p]){break;}
                    again=true;
                }else{p=next[p];}
            }while(again||p!=end);
            return end;
        }

        private bool EarcutLinked(){
            while(work.Length>0){
                int2 item=work[work.Length-1];work.Length--;
                int ear=item.x,pass=item.y;
                if(ear<0){continue;}
                int stop=ear;
                while(prev[ear]!=next[ear]){
                    if(++iterations>MaxIterations){return false;}
                    int pr=prev[ear],nx=next[ear];
                    if(IsEar(ear)){
                        Triangles.Add(id[pr]);Triangles.Add(id[ear]);Triangles.Add(id[nx]);
                        RemoveNode(ear);
                        ear=next[nx];stop=next[nx];
                        continue;
                    }
                    ear=nx;
                    if(ear==stop){
                        if(pass==0){work.Add(new int2(FilterPoints(ear,-1),1));}
                        else if(pass==1){
                            int e2=CureLocalIntersections(FilterPoints(ear,-1));
                            work.Add(new int2(e2,2));
                        }else{SplitEarcut(ear);}
                        break;
                    }
                }
            }
            return true;
        }

        private bool IsEar(int ear){
            int a=prev[ear],b=ear,c=next[ear];
            if(Area(a,b,c)>=0){return false;}
            int p=next[next[ear]];
            while(p!=prev[ear]){
                if(PointInTriangle(x[a],y[a],x[b],y[b],x[c],y[c],x[p],y[p])&&Area(prev[p],p,next[p])>=0){return false;}
                p=next[p];
            }
            return true;
        }

        private static bool PointInTriangle(int ax,int ay,int bx,int by,int cx,int cy,int px,int py){
            return (long)(cx-px)*(ay-py)>=(long)(ax-px)*(cy-py)&&
                   (long)(ax-px)*(by-py)>=(long)(bx-px)*(ay-py)&&
                   (long)(bx-px)*(cy-py)>=(long)(cx-px)*(by-py);
        }

        private int CureLocalIntersections(int start){
            if(start<0){return start;}
            int p=start;
            do{
                int a=prev[p],b=next[next[p]];
                if(!Eq(a,b)&&Intersects(a,p,next[p],b)&&LocallyInside(a,b)&&LocallyInside(b,a)){
                    Triangles.Add(id[a]);Triangles.Add(id[p]);Triangles.Add(id[b]);
                    RemoveNode(p);RemoveNode(next[p]);
                    p=start=b;
                }
                p=next[p];
            }while(p!=start);
            return FilterPoints(p,-1);
        }

        private void SplitEarcut(int start){
            int a=start;
            do{
                int b=next[next[a]];
                while(b!=prev[a]){
                    if(id[a]!=id[b]&&IsValidDiagonal(a,b)){
                        int c=SplitPolygon(a,b);
                        a=FilterPoints(a,next[a]);
                        c=FilterPoints(c,next[c]);
                        work.Add(new int2(a,0));work.Add(new int2(c,0));
                        return;
                    }
                    b=next[b];
                }
                a=next[a];
            }while(a!=start);
        }

        private int EliminateHoles(int outerNode){
            // 穴を、いちばん左の頂点の x の小さい順に(挿入ソート)。
            for(int i=1;i<holes.Length;i++){
                int h=holes[i];int j=i-1;
                while(j>=0&&x[holes[j]]>x[h]){holes[j+1]=holes[j];j--;}
                holes[j+1]=h;
            }
            for(int i=0;i<holes.Length;i++){outerNode=EliminateHole(holes[i],outerNode);}
            return outerNode;
        }

        private int EliminateHole(int hole,int outerNode){
            int bridge=FindHoleBridge(hole,outerNode);
            if(bridge<0){return outerNode;}
            int bridgeReverse=SplitPolygon(bridge,hole);
            FilterPoints(bridgeReverse,next[bridgeReverse]);
            return FilterPoints(bridge,next[bridge]);
        }

        private int FindHoleBridge(int hole,int outerNode){
            int p=outerNode;
            double hx=x[hole],hy=y[hole];
            double qx=double.NegativeInfinity;
            int m=-1;
            do{
                int pn=next[p];
                if(hy<=y[p]&&hy>=y[pn]&&y[pn]!=y[p]){
                    double xx=x[p]+(hy-y[p])*(x[pn]-x[p])/(y[pn]-y[p]);
                    if(xx<=hx&&xx>qx){
                        qx=xx;
                        m=x[p]<x[pn]?p:pn;
                        if(xx==hx){return m;}
                    }
                }
                p=pn;
            }while(p!=outerNode);
            if(m<0){return -1;}
            int stop=m;
            double mx=x[m],my=y[m];
            double tanMin=double.PositiveInfinity;
            p=m;
            do{
                if(hx>=x[p]&&x[p]>=mx&&hx!=x[p]&&
                   PointInTriangleD(hy<my?hx:qx,hy,mx,my,hy<my?qx:hx,hy,x[p],y[p])){
                    double tan=Math.Abs(hy-y[p])/(hx-x[p]);
                    if(LocallyInside(p,hole)&&(tan<tanMin||(tan==tanMin&&(x[p]>x[m]||(x[p]==x[m]&&SectorContainsSector(m,p)))))){
                        m=p;tanMin=tan;
                    }
                }
                p=next[p];
            }while(p!=stop);
            return m;
        }

        private static bool PointInTriangleD(double ax,double ay,double bx,double by,double cx,double cy,double px,double py){
            return (cx-px)*(ay-py)>=(ax-px)*(cy-py)&&(ax-px)*(by-py)>=(bx-px)*(ay-py)&&(bx-px)*(cy-py)>=(cx-px)*(by-py);
        }

        private bool SectorContainsSector(int m,int p)=>Area(prev[m],m,prev[p])<0&&Area(next[p],m,next[m])<0;

        private bool LocallyInside(int a,int b){
            return Area(prev[a],a,next[a])<0
                ?Area(a,b,next[a])>=0&&Area(a,prev[a],b)>=0
                :Area(a,b,prev[a])<0||Area(a,next[a],b)<0;
        }

        private bool IsValidDiagonal(int a,int b){
            return id[next[a]]!=id[b]&&id[prev[a]]!=id[b]&&!IntersectsPolygon(a,b)&&
                   ((LocallyInside(a,b)&&LocallyInside(b,a)&&MiddleInside(a,b)&&
                     (Area(prev[a],a,prev[b])!=0||Area(a,prev[b],b)!=0))||
                    (Eq(a,b)&&Area(prev[a],a,next[a])>0&&Area(prev[b],b,next[b])>0));
        }

        private bool Intersects(int p1,int q1,int p2,int q2){
            int o1=Sign(Area(p1,q1,p2)),o2=Sign(Area(p1,q1,q2)),o3=Sign(Area(p2,q2,p1)),o4=Sign(Area(p2,q2,q1));
            if(o1!=o2&&o3!=o4){return true;}
            if(o1==0&&OnSegment(p1,p2,q1)){return true;}
            if(o2==0&&OnSegment(p1,q2,q1)){return true;}
            if(o3==0&&OnSegment(p2,p1,q2)){return true;}
            if(o4==0&&OnSegment(p2,q1,q2)){return true;}
            return false;
        }

        private bool OnSegment(int p,int q,int r)=>
            x[q]<=math.max(x[p],x[r])&&x[q]>=math.min(x[p],x[r])&&y[q]<=math.max(y[p],y[r])&&y[q]>=math.min(y[p],y[r]);

        private bool IntersectsPolygon(int a,int b){
            int p=a;
            do{
                if(id[p]!=id[a]&&id[next[p]]!=id[a]&&id[p]!=id[b]&&id[next[p]]!=id[b]&&Intersects(p,next[p],a,b)){return true;}
                p=next[p];
            }while(p!=a);
            return false;
        }

        private bool MiddleInside(int a,int b){
            int p=a;
            bool inside=false;
            double px=(x[a]+x[b])/2.0,py=(y[a]+y[b])/2.0;
            do{
                int pn=next[p];
                if(((double)y[p]>py)!=((double)y[pn]>py)&&y[pn]!=y[p]&&
                   px<(double)(x[pn]-x[p])*(py-y[p])/(y[pn]-y[p])+x[p]){inside=!inside;}
                p=pn;
            }while(p!=a);
            return inside;
        }

        private int SplitPolygon(int a,int b){
            int a2=NewNode(id[a],x[a],y[a]);
            int b2=NewNode(id[b],x[b],y[b]);
            int an=next[a],bp=prev[b];
            next[a]=b;prev[b]=a;
            next[a2]=an;prev[an]=a2;
            next[b2]=a2;prev[a2]=b2;
            next[bp]=b2;prev[b2]=bp;
            return b2;
        }
    }
}
