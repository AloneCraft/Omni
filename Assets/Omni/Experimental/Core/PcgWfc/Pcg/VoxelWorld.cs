using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// ブロックのチャンクを並べた立方体の、データだけ(管理されたオブジェクトを持たない、unmanaged の struct)。
    /// 全チャンクのビット列を 1 つの <see cref="NativeArray{T}"/> に持ち、チャンクごとのブロック数と、変更の印(メッシュが古い)を持つ。
    /// Job・Burst・DOTS の System から、そのまま読み書きできる(コピーしても、同じメモリを指す)。
    /// ブロックの番号(cell)は、立方体の最小の角を原点とする、ブロック単位の整数。チャンクの番号は、cell の 5 ビット右(32 で割る)。
    /// </summary>
    public struct VoxelWorld:IDisposable{
        public const int Words=VoxelChunk.Words;
        public const int ChunkSize=VoxelChunk.Size;

        /// <summary>チャンクの数(各軸)。</summary>
        public int3 ChunkCounts;
        /// <summary>全チャンクのビット列(チャンク番号 × <see cref="Words"/> から、チャンクごとに <see cref="Words"/> 個)。</summary>
        public NativeArray<ulong> Bits;
        /// <summary>チャンクごとの、埋まったブロックの数。</summary>
        public NativeArray<int> Counts;
        /// <summary>
        /// チャンクごとの印(1 バイト)。bit 0: 変更があり、メッシュが古い。bit 1〜3: あるべき距離のレベル(<see cref="VoxelLod"/>。0 が細かいブロック、大きいほど大きなブロック)。
        /// bit 4〜6: いまのメッシュを作ったときのレベル。(レベルを別の配列にすると、構造体の並びが変わり、Burst の古い結果が残って読み違えたので、1 バイトにまとめた。)
        /// </summary>
        public NativeArray<byte> Flags;
        /// <summary>[0] 埋まったブロックの総数、[1] メッシュが古いチャンクの数。</summary>
        public NativeArray<long> Totals;

        private const byte DirtyBit=1;
        private const int WantedShift=1,BuiltShift=4;
        private const int WantedMask=7<<WantedShift,BuiltMask=7<<BuiltShift;

        public VoxelWorld(int3 chunkCounts,Allocator allocator){
            if(math.any(chunkCounts<1)){throw new ArgumentOutOfRangeException(nameof(chunkCounts),"チャンクの数は、各軸 1 以上にします。");}
            ChunkCounts=chunkCounts;
            int count=chunkCounts.x*chunkCounts.y*chunkCounts.z;
            Bits=new NativeArray<ulong>(count*Words,allocator,NativeArrayOptions.ClearMemory);
            Counts=new NativeArray<int>(count,allocator,NativeArrayOptions.ClearMemory);
            Flags=new NativeArray<byte>(count,allocator,NativeArrayOptions.ClearMemory);
            Totals=new NativeArray<long>(2,allocator,NativeArrayOptions.ClearMemory);
        }

        public bool IsCreated=>Bits.IsCreated;
        public int ChunkCount=>ChunkCounts.x*ChunkCounts.y*ChunkCounts.z;
        /// <summary>立方体の一辺のブロックの数(各軸)。</summary>
        public int3 CellCounts=>ChunkCounts*ChunkSize;
        /// <summary>埋まったブロックの総数。</summary>
        public long TotalBlocks=>Totals[0];
        /// <summary>メッシュが古いチャンクの数。</summary>
        public int DirtyCount=>(int)Totals[1];

        public int ChunkIndex(int3 chunk)=>chunk.x+ChunkCounts.x*(chunk.y+ChunkCounts.y*chunk.z);

        public int3 ChunkCoord(int index){
            int x=index%ChunkCounts.x;
            int rest=index/ChunkCounts.x;
            return new int3(x,rest%ChunkCounts.y,rest/ChunkCounts.y);
        }

        public bool InRange(int3 cell)=>math.all(cell>=0)&&math.all(cell<CellCounts);

        public bool ChunkInRange(int3 chunk)=>math.all(chunk>=0)&&math.all(chunk<ChunkCounts);

        /// <summary>チャンク index のビット列の「見方」。持ち主ではない(<see cref="VoxelChunk.Dispose"/> を呼ばないこと)。</summary>
        public VoxelChunk Chunk(int index)=>new VoxelChunk{Bits=Bits.GetSubArray(index*Words,Words)};

        public bool Get(int3 cell){
            if(!InRange(cell)){return false;}
            int chunk=ChunkIndex(cell>>5);
            if(Counts[chunk]==0){return false;}
            int3 local=cell&31;
            int bit=VoxelChunk.Index(local.x,local.y,local.z);
            return ((Bits[chunk*Words+(bit>>6)]>>(bit&63))&1UL)!=0;
        }

        /// <summary>
        /// ブロックを埋める・消す。変わったら true。触れたチャンクと、境目なら、隣のチャンク(隣のメッシュの面が変わるため)に、変更の印を立てる。
        /// </summary>
        public bool Set(int3 cell,bool solid){
            if(!InRange(cell)){return false;}
            int3 chunkCoord=cell>>5,local=cell&31;
            int chunk=ChunkIndex(chunkCoord);
            int bit=VoxelChunk.Index(local.x,local.y,local.z);
            int word=chunk*Words+(bit>>6);
            ulong mask=1UL<<(bit&63);
            bool current=(Bits[word]&mask)!=0;
            if(current==solid){return false;}
            Bits[word]=solid?Bits[word]|mask:Bits[word]&~mask;
            Counts[chunk]+=solid?1:-1;
            Totals[0]+=solid?1:-1;
            MarkDirty(chunk);
            for(int axis=0;axis<3;axis++){
                if(local[axis]==0){MarkNeighborDirty(chunkCoord,axis,-1);}
                if(local[axis]==ChunkSize-1){MarkNeighborDirty(chunkCoord,axis,1);}
            }
            return true;
        }

        private void MarkNeighborDirty(int3 chunkCoord,int axis,int sign){
            int3 n=chunkCoord;n[axis]+=sign;
            if(!ChunkInRange(n)){return;}
            int index=ChunkIndex(n);
            if(Counts[index]>0){MarkDirty(index);}
        }

        public bool IsDirty(int chunk)=>(Flags[chunk]&DirtyBit)!=0;

        public void MarkDirty(int chunk){
            if((Flags[chunk]&DirtyBit)!=0){return;}
            Flags[chunk]=(byte)(Flags[chunk]|DirtyBit);
            Totals[1]+=1;
        }

        /// <summary>
        /// チャンクの、あるべきレベルを決める。いまのメッシュのレベルと違い、中身があれば、メッシュを作り直す印を立てる。
        /// </summary>
        public void SetWantedLevel(int chunk,int level){
            level=math.clamp(level,0,VoxelLod.MaxLevel);
            Flags[chunk]=(byte)((Flags[chunk]&~WantedMask)|(level<<WantedShift));
            if(Counts[chunk]>0&&BuiltLevel(chunk)!=level){MarkDirty(chunk);}
        }

        /// <summary>チャンクの、あるべきレベル。</summary>
        public int WantedLevel(int chunk)=>(Flags[chunk]&WantedMask)>>WantedShift;

        /// <summary>チャンクの、いまのメッシュを作ったときのレベル。</summary>
        public int BuiltLevel(int chunk)=>(Flags[chunk]&BuiltMask)>>BuiltShift;

        /// <summary>いまのメッシュを作ったときのレベルを記録する。</summary>
        public void SetBuiltLevel(int chunk,int level){
            level=math.clamp(level,0,VoxelLod.MaxLevel);
            int before=BuiltLevel(chunk);
            Flags[chunk]=(byte)((Flags[chunk]&~BuiltMask)|(level<<BuiltShift));
            if(before==level){return;}
            // 隣のチャンクのメッシュは、このチャンクが描くレベルで、面を隠すかを決めている。レベルが変わったら、隣も作り直す。
            int3 coord=ChunkCoord(chunk);
            for(int s=0;s<6;s++){
                int3 n=coord;
                n[s>>1]+=(s&1)==0?-1:1;
                if(!ChunkInRange(n)){continue;}
                int index=ChunkIndex(n);
                if(Counts[index]>0){MarkDirty(index);}
            }
        }

        /// <summary>
        /// メッシュの入力(<see cref="AssembleMeshInput"/> の 7 スロット)を、レベルに合わせて粗くする。本体(スロット 0)は bodyLevel、
        /// 隣(スロット 1〜6)は、その隣が実際に描いているレベル(<see cref="BuiltLevel"/>)。無い隣は空なので、何も起きない。
        /// </summary>
        public void CoarsenMeshInput(int3 chunkCoord,NativeArray<ulong> input,int bodyLevel){
            VoxelLod.CoarsenSlot(input,0,bodyLevel);
            for(int s=0;s<6;s++){
                int3 n=chunkCoord;
                n[s>>1]+=(s&1)==0?-1:1;
                if(!ChunkInRange(n)){continue;}
                int index=ChunkIndex(n);
                if(Counts[index]==0){continue;}
                VoxelLod.CoarsenSlot(input,s+1,BuiltLevel(index));
            }
        }

        public void ClearDirty(int chunk){
            if((Flags[chunk]&DirtyBit)==0){return;}
            Flags[chunk]=(byte)(Flags[chunk]&~DirtyBit);
            Totals[1]-=1;
        }

        /// <summary>チャンクのビット列から、ブロック数を数え直す(区画から塗った後に呼ぶ)。総数と、変更の印も合わせる。</summary>
        public void RecountChunk(int chunk){
            int count=0;
            int offset=chunk*Words;
            for(int i=0;i<Words;i++){count+=math.countbits(Bits[offset+i]);}
            Totals[0]+=count-Counts[chunk];
            Counts[chunk]=count;
            if(count>0){MarkDirty(chunk);}
        }

        /// <summary>
        /// メッシュの入力(<see cref="GreedyMeshJob.Bits"/>)を、destination(長さ 7 × <see cref="Words"/>)へそろえる。
        /// スロット 0 が本体、1〜6 が -X・+X・-Y・+Y・-Z・+Z の隣(立方体の外・空のチャンクは 0)。
        /// </summary>
        public void AssembleMeshInput(int3 chunkCoord,NativeArray<ulong> destination){
            for(int i=0;i<destination.Length;i++){destination[i]=0;}
            int body=ChunkIndex(chunkCoord);
            NativeArray<ulong>.Copy(Bits,body*Words,destination,0,Words);
            for(int s=0;s<6;s++){
                int3 n=chunkCoord;
                n[s>>1]+=(s&1)==0?-1:1;
                if(!ChunkInRange(n)){continue;}
                int index=ChunkIndex(n);
                if(Counts[index]>0){NativeArray<ulong>.Copy(Bits,index*Words,destination,(s+1)*Words,Words);}
            }
        }

        public void Dispose(){
            if(Bits.IsCreated){Bits.Dispose();}
            if(Counts.IsCreated){Counts.Dispose();}
            if(Flags.IsCreated){Flags.Dispose();}
            if(Totals.IsCreated){Totals.Dispose();}
        }
    }

    /// <summary>
    /// 中心 Center・半径 Radius(どちらも、立方体の最小の角を原点とする長さ)の球の中の、埋まったブロックを消し、消したブロックの番号を Removed に足す
    /// (最大 Max 個。z、y、x の順に調べる)。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct VoxelRemoveSphereJob:IJob{
        public VoxelWorld World;
        public double3 Center;
        public double Radius;
        public double BlockSize;
        public int Max;
        public NativeList<int3> Removed;

        public void Execute(){
            int before=Removed.Length;
            int3 counts=World.CellCounts;
            int3 lo=math.max((int3)math.floor((Center-Radius)/BlockSize),0),hi=math.min((int3)math.floor((Center+Radius)/BlockSize),counts-1);
            double r2=Radius*Radius;
            for(int z=lo.z;z<=hi.z;z++){
                for(int y=lo.y;y<=hi.y;y++){
                    for(int x=lo.x;x<=hi.x;x++){
                        if(Removed.Length-before>=Max){return;}
                        var cell=new int3(x,y,z);
                        double3 d=((double3)cell+0.5)*BlockSize-Center;
                        if(math.lengthsq(d)>r2||!World.Get(cell)){continue;}
                        World.Set(cell,false);
                        Removed.Add(cell);
                    }
                }
            }
        }
    }
}
