using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// ブロックのチャンク。32×32×32 ブロックのビット列(4 KB)。ブロックの番号は x + 32·(y + 32·z)。
    /// 位置の意味(ブロックの大きさ・チャンクの原点)は持たない。呼び出し側が決める(例: ブロック 0.5 m、チャンク 16 m)。
    /// </summary>
    public struct VoxelChunk:IDisposable{
        public const int Size=32;
        public const int Cells=Size*Size*Size;
        public const int Words=Cells/64;
        public NativeArray<ulong> Bits;

        public VoxelChunk(Allocator allocator){
            Bits=new NativeArray<ulong>(Words,allocator,NativeArrayOptions.ClearMemory);
        }

        public bool IsCreated=>Bits.IsCreated;

        public static int Index(int x,int y,int z)=>x+Size*(y+Size*z);

        public bool Get(int x,int y,int z){
            int i=Index(x,y,z);
            return ((Bits[i>>6]>>(i&63))&1UL)!=0;
        }

        public void Set(int x,int y,int z,bool solid){
            int i=Index(x,y,z);
            ulong bit=1UL<<(i&63);
            Bits[i>>6]=solid?Bits[i>>6]|bit:Bits[i>>6]&~bit;
        }

        /// <summary>埋まっているブロックの数。</summary>
        public int Count(){
            int sum=0;
            for(int i=0;i<Words;i++){sum+=math.countbits(Bits[i]);}
            return sum;
        }

        public void Clear(){
            for(int i=0;i<Words;i++){Bits[i]=0;}
        }

        /// <summary>ビット列を、7 チャンクぶんの置き場(<see cref="GreedyMeshJob"/> の入力)の slot 番目へ写す。</summary>
        public void CopyTo(NativeArray<ulong> destination,int slot){
            NativeArray<ulong>.Copy(Bits,0,destination,slot*Words,Words);
        }

        public void Dispose(){
            if(Bits.IsCreated){Bits.Dispose();}
        }
    }

    /// <summary>
    /// 箱の点の列(<see cref="SubdivideNode"/> の出力)を、チャンクへ塗る。箱は World が中心、Scale が 3 辺。
    /// ブロックの中心が箱の中(最小の面を含み、最大の面を含まない)にあるブロックを埋める。区画の外へはみ出した分は無視する。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct VoxelFillJob:IJob{
        public VoxelChunk Chunk;
        public PointSet Points;
        /// <summary>チャンクの最小の角(配置の空間の座標)。</summary>
        public double3 Origin;
        /// <summary>ブロックの 1 辺。</summary>
        public double BlockSize;

        public void Execute(){
            for(int p=0;p<Points.Length;p++){
                double3 half=(double3)Points.Scale[p]*0.5;
                double3 center=Points.World[p];
                double3 a=(center-half-Origin)/BlockSize-0.5,b=(center+half-Origin)/BlockSize-0.5;
                int3 lo=math.max((int3)math.ceil(a),0),hi=math.min((int3)math.ceil(b),VoxelChunk.Size);
                for(int z=lo.z;z<hi.z;z++){
                    for(int y=lo.y;y<hi.y;y++){
                        for(int x=lo.x;x<hi.x;x++){
                            int i=VoxelChunk.Index(x,y,z);
                            Chunk.Bits[i>>6]|=1UL<<(i&63);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// チャンクのメッシュ(隣り合う同じ向きの面をまとめた長方形、貪欲法)を作る。
    /// 入力 Bits は 7 チャンクぶん(各 <see cref="VoxelChunk.Words"/>): 0 が本体、1〜6 が -X・+X・-Y・+Y・-Z・+Z の隣。無い隣は 0 で埋めておく(境目の面が出る)。
    /// 面の向きは <see cref="BoxSurface"/> と同じ(0 +X、1 -X、2 +Y、3 -Y、4 +Z、5 -Z)で、頂点の回り方も同じ。
    /// 位置は、チャンクの最小の角からの差(ブロックの数 × BlockSize)。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct GreedyMeshJob:IJob{
        [ReadOnly] public NativeArray<ulong> Bits;
        public float BlockSize;
        public NativeList<float3> Vertices;
        public NativeList<float3> Normals;
        public NativeList<int> Indices;

        private const int Size=VoxelChunk.Size;

        public void Execute(){
            // 面の向きごとの、面に沿う軸(U、V)と、法線の軸と向き。
            var uAxis=new int3(1,2,2);var uAxis2=new int3(0,0,1);
            var vAxis=new int3(2,1,0);var vAxis2=new int3(2,1,0);
            var mask=new NativeArray<uint>(Size,Allocator.Temp);
            for(int d=0;d<6;d++){
                int axis=d>>1;
                int sign=(d&1)==0?1:-1;
                int ua=d<3?uAxis[d]:uAxis2[d-3];
                int va=d<3?vAxis[d]:vAxis2[d-3];
                for(int slice=0;slice<Size;slice++){
                    // 面のあるブロック(埋まっていて、向きの先が空)を、行ごとのビットに集める。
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
                    // 同じ幅の行が続く間、縦にもまとめる。
                    for(int v=0;v<Size;v++){
                        while(mask[v]!=0){
                            int u0=math.tzcnt(mask[v]);
                            int w=math.tzcnt(~(mask[v]>>u0));
                            uint run=w>=32?uint.MaxValue:((1u<<w)-1)<<u0;
                            int h=1;
                            while(v+h<Size&&(mask[v+h]&run)==run){mask[v+h]&=~run;h++;}
                            mask[v]&=~run;
                            AppendQuad(axis,sign,ua,va,slice,u0,v,w,h);
                        }
                    }
                }
            }
            mask.Dispose();
        }

        private void AppendQuad(int axis,int sign,int ua,int va,int slice,int u0,int v0,int w,int h){
            float plane=(slice+(sign>0?1:0))*BlockSize;
            float3 p00=default,p10=default,p11=default,p01=default;
            p00[axis]=p10[axis]=p11[axis]=p01[axis]=plane;
            p00[ua]=u0*BlockSize;p00[va]=v0*BlockSize;
            p10[ua]=(u0+w)*BlockSize;p10[va]=v0*BlockSize;
            p11[ua]=(u0+w)*BlockSize;p11[va]=(v0+h)*BlockSize;
            p01[ua]=u0*BlockSize;p01[va]=(v0+h)*BlockSize;
            float3 normal=default;normal[axis]=sign;
            int start=Vertices.Length;
            Vertices.Add(p00);Vertices.Add(p10);Vertices.Add(p11);Vertices.Add(p01);
            Normals.Add(normal);Normals.Add(normal);Normals.Add(normal);Normals.Add(normal);
            Indices.Add(start);Indices.Add(start+1);Indices.Add(start+2);
            Indices.Add(start);Indices.Add(start+2);Indices.Add(start+3);
        }

        /// <summary>本体のブロック(範囲の外は、面で隣り合うチャンク)が埋まっているか。2 軸以上が外のときは空とする(面の判定では起きない)。</summary>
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
