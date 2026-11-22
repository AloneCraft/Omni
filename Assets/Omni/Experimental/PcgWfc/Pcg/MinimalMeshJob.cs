using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// チャンクのメッシュを、頂点の数がいちばん少なくなるように作る(<see cref="GreedyMeshJob"/> の置き換え)。
    /// 面の向きと平面ごとに、つながった同じ向きの面(4 方向でつながるブロックの面)を、1 つの多角形(外周と穴)にまとめ、
    /// 多角形の角だけを頂点にして三角形に分ける(<see cref="PolygonTriangulator"/>)。直線の途中の頂点(隣の長方形との境目の点)は作らない。
    /// 同じ向き・同じ位置の頂点は、多角形をまたいで共有する(法線が頂点ごとに要るので、向きが違う頂点は別になる)。
    /// 入力・出力の形、面の向き、頂点の回り方は <see cref="GreedyMeshJob"/> と同じ。
    /// 限界: 境目の点(T 字)ができるので、隣り合う多角形の境目で、画素の隙間が出うる(長方形に分けたときも、頂点の共有が無ければ同じ)。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct MinimalMeshJob:IJob{
        [ReadOnly] public NativeArray<ulong> Bits;
        public float BlockSize;
        public NativeList<float3> Vertices;
        public NativeList<float3> Normals;
        public NativeList<int> Indices;

        private const int Size=VoxelChunk.Size;
        private const int Lattice=Size+1;

        private struct Loop{
            public int Start,Count;
            public long Area2;
            public int Label;
        }

        public void Execute(){
            var uAxis=new int3(1,2,2);var uAxis2=new int3(0,0,1);
            var vAxis=new int3(2,1,0);var vAxis2=new int3(2,1,0);
            var mask=new NativeArray<uint>(Size,Allocator.Temp);
            var outs=new NativeArray<byte>(Lattice*Lattice,Allocator.Temp);
            var used=new NativeArray<byte>(Lattice*Lattice,Allocator.Temp);
            var labels=new NativeArray<int>(Size*Size,Allocator.Temp);
            var stack=new NativeList<int>(64,Allocator.Temp);
            var points=new NativeList<int2>(256,Allocator.Temp);
            var loops=new NativeList<Loop>(16,Allocator.Temp);
            var localToGlobal=new NativeList<int>(256,Allocator.Temp);
            var vertexMap=new NativeHashMap<int,int>(1024,Allocator.Temp);
            var triangulator=new PolygonTriangulator(Allocator.Temp);
            for(int d=0;d<6;d++){
                int axis=d>>1;
                int sign=(d&1)==0?1:-1;
                int ua=d<3?uAxis[d]:uAxis2[d-3];
                int va=d<3?vAxis[d]:vAxis2[d-3];
                // (u,v) の向きと法線の向きの関係(三角形の回り方を合わせるため)。
                float3 eu=default,ev=default,en=default;eu[ua]=1;ev[va]=1;en[axis]=sign;
                float handed=math.dot(math.cross(eu,ev),en)>0?1f:-1f;
                for(int slice=0;slice<Size;slice++){
                    bool any=false;
                    for(int v=0;v<Size;v++){
                        uint row=0;
                        for(int u=0;u<Size;u++){
                            int3 c=default;c[axis]=slice;c[ua]=u;c[va]=v;
                            if(!Solid(c.x,c.y,c.z)){continue;}
                            int3 n=c;n[axis]+=sign;
                            if(Solid(n.x,n.y,n.z)){continue;}
                            row|=1u<<u;
                        }
                        mask[v]=row;
                        any|=row!=0;
                    }
                    if(!any){continue;}
                    BuildLoops(mask,outs,used,labels,stack,points,loops);
                    localToGlobal.Clear();
                    for(int i=0;i<points.Length;i++){localToGlobal.Add(-1);}
                    int plane=slice+(sign>0?1:0);
                    // つながった領域ごと(ラベル)に、外周と穴を三角形に分ける。
                    for(int li=0;li<loops.Length;li++){
                        if(loops[li].Area2<=0){continue;}
                        triangulator.Begin();
                        triangulator.Triangles.Clear();
                        int outer=triangulator.AddRing(points,loops[li].Start,loops[li].Count,true);
                        for(int hi=0;hi<loops.Length;hi++){
                            if(loops[hi].Area2<0&&loops[hi].Label==loops[li].Label){
                                triangulator.AddRing(points,loops[hi].Start,loops[hi].Count,false);
                            }
                        }
                        if(!triangulator.Run(outer)){
                            // 分けきれなかったときは、この領域の外周を飛ばさず、既に分けた分だけを使う(頂点・面は欠けるが、止まらない)。
                        }
                        NativeList<int> tris=triangulator.Triangles;
                        for(int t=0;t+2<tris.Length;t+=3){
                            int ia=tris[t],ib=tris[t+1],ic=tris[t+2];
                            int2 a=points[ia],b=points[ib],c=points[ic];
                            long cross=(long)(b.x-a.x)*(c.y-a.y)-(long)(b.y-a.y)*(c.x-a.x);
                            if(cross==0){continue;}
                            // 法線の向きに、反時計回りの面を表にする。
                            bool flip=(cross>0?1f:-1f)*handed<0f;
                            int va0=Vertex(localToGlobal,vertexMap,points,ia,d,plane,axis,ua,va,sign);
                            int vb0=Vertex(localToGlobal,vertexMap,points,flip?ic:ib,d,plane,axis,ua,va,sign);
                            int vc0=Vertex(localToGlobal,vertexMap,points,flip?ib:ic,d,plane,axis,ua,va,sign);
                            Indices.Add(va0);Indices.Add(vb0);Indices.Add(vc0);
                        }
                    }
                }
            }
            triangulator.Dispose();vertexMap.Dispose();localToGlobal.Dispose();loops.Dispose();points.Dispose();stack.Dispose();
            labels.Dispose();used.Dispose();outs.Dispose();mask.Dispose();
        }

        // 平面ごとに頂点を共有する。key: (向き, 平面の位置, u, v)。
        private int Vertex(NativeList<int> localToGlobal,NativeHashMap<int,int> map,NativeList<int2> points,int local,int d,int plane,int axis,int ua,int va,int sign){
            int g=localToGlobal[local];
            if(g>=0){return g;}
            int2 p=points[local];
            int key=((d*Lattice+plane)*Lattice+p.x)*Lattice+p.y;
            if(!map.TryGetValue(key,out g)){
                float3 position=default;
                position[axis]=plane*BlockSize;position[ua]=p.x*BlockSize;position[va]=p.y*BlockSize;
                float3 normal=default;normal[axis]=sign;
                g=Vertices.Length;
                Vertices.Add(position);Normals.Add(normal);
                map.Add(key,g);
            }
            localToGlobal[local]=g;
            return g;
        }

        private static bool Cell(NativeArray<uint> mask,int u,int v){
            return u>=0&&u<Size&&v>=0&&v<Size&&((mask[v]>>u)&1u)!=0;
        }

        // 方向: 0 東(+u)、1 北(+v)、2 西、3 南。面の塗られた側が、進む向きの左。
        private static int2 Delta(int dir)=>dir==0?new int2(1,0):(dir==1?new int2(0,1):(dir==2?new int2(-1,0):new int2(0,-1)));

        private static void BuildLoops(NativeArray<uint> mask,NativeArray<byte> outs,NativeArray<byte> used,NativeArray<int> labels,
            NativeList<int> stack,NativeList<int2> points,NativeList<Loop> loops){
            for(int i=0;i<outs.Length;i++){outs[i]=0;used[i]=0;}
            points.Clear();loops.Clear();
            for(int i=0;i<labels.Length;i++){labels[i]=0;}
            // 境目の辺(塗られた側が左)。
            for(int v=0;v<Size;v++){
                for(int u=0;u<Size;u++){
                    if(!Cell(mask,u,v)){continue;}
                    if(!Cell(mask,u,v-1)){outs[v*Lattice+u]|=1;}              // 下の辺: (u,v)→(u+1,v) 東
                    if(!Cell(mask,u+1,v)){outs[v*Lattice+u+1]|=2;}            // 右の辺: (u+1,v)→(u+1,v+1) 北
                    if(!Cell(mask,u,v+1)){outs[(v+1)*Lattice+u+1]|=4;}        // 上の辺: (u+1,v+1)→(u,v+1) 西
                    if(!Cell(mask,u-1,v)){outs[(v+1)*Lattice+u]|=8;}          // 左の辺: (u,v+1)→(u,v) 南
                }
            }
            // つながった領域(4 方向)のラベル。
            int label=0;
            for(int v=0;v<Size;v++){
                for(int u=0;u<Size;u++){
                    if(!Cell(mask,u,v)||labels[v*Size+u]!=0){continue;}
                    label++;
                    stack.Clear();stack.Add(v*Size+u);labels[v*Size+u]=label;
                    while(stack.Length>0){
                        int c=stack[stack.Length-1];stack.Length--;
                        int cu=c%Size,cv=c/Size;
                        for(int k=0;k<4;k++){
                            int2 dl=Delta(k);
                            int nu=cu+dl.x,nv=cv+dl.y;
                            if(Cell(mask,nu,nv)&&labels[nv*Size+nu]==0){labels[nv*Size+nu]=label;stack.Add(nv*Size+nu);}
                        }
                    }
                }
            }
            // 輪をたどる。曲がる所(角)だけを頂点にする。分かれ道では、いちばん左へ曲がる(斜めに接する別の領域を、つなげない)。
            for(int vtx=0;vtx<outs.Length;vtx++){
                for(int dir=0;dir<4;dir++){
                    int bit=1<<dir;
                    if((outs[vtx]&bit)==0||(used[vtx]&bit)!=0){continue;}
                    int start=points.Length;
                    int cur=vtx,d=dir;
                    long area2=0;
                    int firstLabel=0;
                    bool first=true;
                    int guard=0;
                    while(true){
                        used[cur]|=(byte)(1<<d);
                        int cu=cur%Lattice,cv=cur/Lattice;
                        if(first){
                            // この辺の左にある塗られたブロックのラベル。
                            int bu=d==0?cu:(d==1?cu-1:(d==2?cu-1:cu));
                            int bv=d==0?cv:(d==1?cv:(d==2?cv-1:cv-1));
                            firstLabel=labels[bv*Size+bu];
                            first=false;
                        }
                        int2 dl=Delta(d);
                        int nu=cu+dl.x,nv=cv+dl.y;
                        int nxt=nv*Lattice+nu;
                        int nd=-1;
                        int left=(d+1)&3,straight=d,right=(d+3)&3;
                        if((outs[nxt]&(1<<left))!=0){nd=left;}
                        else if((outs[nxt]&(1<<straight))!=0){nd=straight;}
                        else if((outs[nxt]&(1<<right))!=0){nd=right;}
                        if(nd<0||++guard>Lattice*Lattice*4){break;}
                        if(nd!=d){
                            int2 corner=new int2(nu,nv);
                            if(points.Length>start){
                                int2 last=points[points.Length-1];
                                area2+=(long)last.x*corner.y-(long)corner.x*last.y;
                            }
                            points.Add(corner);
                        }
                        if(nxt==vtx&&nd==dir){break;}
                        cur=nxt;d=nd;
                    }
                    int count=points.Length-start;
                    if(count>=3){
                        int2 first0=points[start],lastP=points[points.Length-1];
                        area2+=(long)lastP.x*first0.y-(long)first0.x*lastP.y;
                        loops.Add(new Loop{Start=start,Count=count,Area2=area2,Label=firstLabel});
                    }else{points.Length=start;}
                }
            }
        }

        /// <summary>本体のブロック(範囲の外は、面で隣り合うチャンク)が埋まっているか。2 軸以上が外のときは空とする。</summary>
        private bool Solid(int x,int y,int z){
            int slot=0;
            int outside=(x<0?1:0)+(x>=Size?1:0)+(y<0?1:0)+(y>=Size?1:0)+(z<0?1:0)+(z>=Size?1:0);
            if(outside>1){return false;}
            if(x<0){slot=1;x+=Size;}else if(x>=Size){slot=2;x-=Size;}
            else if(y<0){slot=3;y+=Size;}else if(y>=Size){slot=4;y-=Size;}
            else if(z<0){slot=5;z+=Size;}else if(z>=Size){slot=6;z-=Size;}
            int i=VoxelChunk.Index(x,y,z);
            return ((Bits[slot*VoxelChunk.Words+(i>>6)]>>(i&63))&1UL)!=0;
        }
    }
}
