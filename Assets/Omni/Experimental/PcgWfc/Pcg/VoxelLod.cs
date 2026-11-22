using Unity.Collections;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// 遠いチャンクを、大きなブロックで表すための、ビット列の粗く(coarsen)する処理。
    /// レベル L のとき、2^L 個ずつ(各軸)のまとまりを、1 つでも埋まっていれば全部埋める(大きなブロック 1 つにする)。
    /// そのあとで同じメッシュの処理(<see cref="MinimalMeshJob"/>)に渡すと、大きなブロックの面が 1 つの多角形にまとまり、頂点がさらに減る。
    /// まとまりは、チャンクの角に合っているので、隣のチャンクのビット列(<see cref="GreedyMeshJob.Bits"/> の 7 スロット)にも、同じレベルを掛けると、
    /// 境目の面の判定がそろう。最大のレベルは 5(32 ブロック = チャンク全体で 1 つの大きなブロック)。
    /// </summary>
    public static class VoxelLod{
        public const int MaxLevel=5;

        /// <summary>bits(スロット 7 つ、各 <see cref="VoxelChunk.Words"/>)の、先頭から slots 個のスロットを、すべてレベル level で粗くする。level が 0 以下なら何もしない。</summary>
        public static void Coarsen(NativeArray<ulong> bits,int slots,int level){
            if(level<=0){return;}
            for(int slot=0;slot<slots;slot++){CoarsenSlot(bits,slot,level);}
        }

        /// <summary>
        /// スロット slot だけを、レベル level で粗くする。メッシュの入力は、本体(スロット 0)は本体のレベル、隣(スロット 1〜6)は、その隣が実際に描いているレベルで
        /// 粗くする。そうすると、境目の細かい 1 マスごとに、「片方の面が描かれ、もう片方は描かれない」が、隙間も重なりもなく決まる。
        /// </summary>
        public static void CoarsenSlot(NativeArray<ulong> bits,int slot,int level){
            if(level<=0){return;}
            level=math.min(level,MaxLevel);
            int size=VoxelChunk.Size;
            int groups=size>>level;
            int offset=slot*VoxelChunk.Words;
            bool any=false;
            for(int w=0;w<VoxelChunk.Words;w++){if(bits[offset+w]!=0){any=true;break;}}
            if(!any){return;}
            var occupied=new NativeArray<byte>(groups*groups*groups,Allocator.Temp);
            for(int z=0;z<size;z++){
                for(int y=0;y<size;y++){
                    for(int x=0;x<size;x++){
                        int i=VoxelChunk.Index(x,y,z);
                        if(((bits[offset+(i>>6)]>>(i&63))&1UL)!=0){
                            occupied[((z>>level)*groups+(y>>level))*groups+(x>>level)]=1;
                        }
                    }
                }
            }
            for(int z=0;z<size;z++){
                for(int y=0;y<size;y++){
                    for(int x=0;x<size;x++){
                        int i=VoxelChunk.Index(x,y,z);
                        ulong bit=1UL<<(i&63);
                        if(occupied[((z>>level)*groups+(y>>level))*groups+(x>>level)]!=0){bits[offset+(i>>6)]|=bit;}
                        else{bits[offset+(i>>6)]&=~bit;}
                    }
                }
            }
            occupied.Dispose();
        }

        /// <summary>
        /// 視点からの距離 distance(m)の、チャンクのレベル。distance が baseDistance より近ければ 0。基準の 2 倍までがレベル 1、4 倍までが 2、…(最大 maxLevel)。
        /// 大きなブロック 1 つの画面上の大きさが、ほぼ一定になる。
        /// </summary>
        public static int LevelForDistance(double distance,double baseDistance,int maxLevel){
            if(!(distance>baseDistance)||baseDistance<=0){return 0;}
            int level=(int)math.ceil(math.log2(distance/baseDistance));
            return math.clamp(level,0,math.min(maxLevel,MaxLevel));
        }
    }
}
