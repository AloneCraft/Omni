using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// 点を出す(XZ 平面)。区画によらない全体の格子(間隔 Spacing)の升目ごとに 1 つ、升目の中でずらした候補を作る。
    /// 候補の位置・順位・ID は升目の番号だけから決まるので、どの区画から作っても同じ。
    /// 区画は「位置が自分の範囲に入る候補」だけを出す(境目で重なりも抜けも起きない)。
    /// MinDistance が 0 より大きいときは、間隔を空ける: 半径の中に、自分より順位の高い候補があれば捨てる。
    /// この判定は近くの候補だけで決まるので、区画の外の候補も同じに作って比べれば、区画をまたいでも同じ結果になる。
    /// 残った点は、どの順位で切っても互いの距離が MinDistance 以上になる(細かさの段と両立する)。
    /// 位置と距離の判定は、升目を 65,536 等分した整数の座標で行う(浮動小数の違いで結果が変わらないように)。
    /// </summary>
    public sealed class ScatterNode:PcgNode{
        public const long FixedScale=65536;
        public double Spacing{get;}
        public double MinDistance{get;}

        public ScatterNode(uint id,double spacing,double minDistance=0):base(id){
            if(!(spacing>0)||double.IsInfinity(spacing)){throw new ArgumentOutOfRangeException(nameof(spacing));}
            if(!(minDistance>=0)||double.IsInfinity(minDistance)){throw new ArgumentOutOfRangeException(nameof(minDistance));}
            Spacing=spacing;MinDistance=minDistance;
        }

        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            var job=new ScatterJob{
                NodeState=context.Key.NodeState(Id),Spacing=Spacing,
                RadiusFixed=(long)math.ceil(MinDistance/Spacing*FixedScale),
                Margin=MinDistance>0?(int)math.ceil(MinDistance/Spacing)+1:0,
                Min=context.Bounds.Min,Max=context.Bounds.Max,Points=buffers.Points,
            };
            long cells=CountCells(job);
            if(cells>16_000_000){throw new InvalidOperationException("候補が多すぎます(升目 "+cells+")。Spacing を大きくするか、区画を細かくします。");}
            if(inline){job.Run();return default;}
            return job.Schedule();
        }

        private static long CountCells(in ScatterJob job){
            ScatterJob.Range(job.Min,job.Max,job.Spacing,job.Margin,out long i0,out long i1,out long k0,out long k1);
            return (i1-i0+1)*(k1-k0+1);
        }

        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
        private struct ScatterJob:IJob{
            public ulong NodeState;
            public double Spacing;
            public long RadiusFixed;
            public int Margin;
            public double3 Min,Max;
            public PointSet Points;

            public static void Range(double3 min,double3 max,double spacing,int margin,out long i0,out long i1,out long k0,out long k1){
                i0=(long)math.floor(min.x/spacing)-margin;i1=(long)math.floor(max.x/spacing)+margin;
                k0=(long)math.floor(min.z/spacing)-margin;k1=(long)math.floor(max.z/spacing)+margin;
            }

            public void Execute(){
                Range(Min,Max,Spacing,Margin,out long i0,out long i1,out long k0,out long k1);
                int nx=(int)(i1-i0+1),nz=(int)(k1-k0+1),count=nx*nz;
                // 区画の範囲(整数の座標)。隣の区画と同じ式・同じ値から求めるので、境目の値は両側で一致する。
                long minX=(long)math.floor(Min.x/Spacing*FixedScale),maxX=(long)math.floor(Max.x/Spacing*FixedScale);
                long minZ=(long)math.floor(Min.z/Spacing*FixedScale),maxZ=(long)math.floor(Max.z/Spacing*FixedScale);
                var fx=new NativeArray<long>(count,Allocator.Temp,NativeArrayOptions.UninitializedMemory);
                var fz=new NativeArray<long>(count,Allocator.Temp,NativeArrayOptions.UninitializedMemory);
                var rank=new NativeArray<uint>(count,Allocator.Temp,NativeArrayOptions.UninitializedMemory);
                var id=new NativeArray<ulong>(count,Allocator.Temp,NativeArrayOptions.UninitializedMemory);
                for(int k=0;k<nz;k++){
                    for(int i=0;i<nx;i++){
                        long ci=i0+i,ck=k0+k;int index=k*nx+i;
                        ulong h=PcgHash.Hash(NodeState,PcgHash.Bits(ci),PcgHash.Bits(ck));
                        fx[index]=ci*FixedScale+(long)(h&0xFFFF);
                        fz[index]=ck*FixedScale+(long)((h>>16)&0xFFFF);
                        rank[index]=(uint)(PcgHash.Mix(h)>>32);
                        id[index]=h;
                    }
                }
                long r2=RadiusFixed*RadiusFixed;
                double unit=Spacing/FixedScale;
                for(int k=0;k<nz;k++){
                    for(int i=0;i<nx;i++){
                        int index=k*nx+i;
                        long x=fx[index],z=fz[index];
                        if(x<minX||x>=maxX||z<minZ||z>=maxZ){continue;}
                        if(Margin>0&&HasStrongerNeighbor(index,i,k,nx,nz,fx,fz,rank,id,r2)){continue;}
                        double3 world=new double3(x*unit,Min.y,z*unit);
                        Points.Add(world,(float3)(world-Min),rank[index],id[index]);
                    }
                }
            }

            private bool HasStrongerNeighbor(int index,int i,int k,int nx,int nz,NativeArray<long> fx,NativeArray<long> fz,NativeArray<uint> rank,NativeArray<ulong> id,long r2){
                uint myRank=rank[index];ulong myId=id[index];long x=fx[index],z=fz[index];
                int a0=math.max(0,i-Margin),a1=math.min(nx-1,i+Margin),b0=math.max(0,k-Margin),b1=math.min(nz-1,k+Margin);
                for(int b=b0;b<=b1;b++){
                    for(int a=a0;a<=a1;a++){
                        int other=b*nx+a;
                        if(other==index){continue;}
                        long dx=fx[other]-x,dz=fz[other]-z;
                        if(dx*dx+dz*dz>=r2){continue;}
                        uint r=rank[other];
                        if(r>myRank||(r==myRank&&id[other]>myId)){return true;}
                    }
                }
                return false;
            }
        }
    }

    /// <summary>
    /// 細かさの段で間引く。段 FinestLevel ですべての点を使い、段が 1 つ粗いごとに、順位の高い 1/4 だけを残す。
    /// 粗い段に残る点は、細かい段にも必ず残る(近づいても物が入れ替わらない)。判定は順位の整数だけで行う。
    /// </summary>
    public sealed class LevelFilterNode:PcgNode{
        public int FinestLevel{get;}
        public LevelFilterNode(uint id,int finestLevel):base(id){FinestLevel=finestLevel;}

        /// <summary>段 level で残す順位の下限(この値以上を残す)。</summary>
        public static ulong Threshold(int finestLevel,int level){
            long d=math.max(0L,(long)finestLevel-level);
            if(d==0){return 0;}
            d=math.min(d,15);
            return (1UL<<32)-(1UL<<(int)(32-2*d));
        }

        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            var job=new LevelJob{Threshold=Threshold(FinestLevel,context.Level),Points=buffers.Points};
            if(inline){job.Run();return default;}
            return job.Schedule();
        }

        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
        private struct LevelJob:IJob{
            public ulong Threshold;
            public PointSet Points;
            public void Execute(){
                int kept=0;
                for(int i=0;i<Points.Length;i++){
                    if(Points.Rank[i]<Threshold){continue;}
                    Points.Move(i,kept);kept++;
                }
                Points.Truncate(kept);
            }
        }
    }

    /// <summary>向き(Y 軸まわり)と大きさを、点の ID と部品の番号から決める(連続の値なので float で決める)。</summary>
    public sealed class RandomizeNode:PcgNode{
        public float MinScale{get;}
        public float MaxScale{get;}
        public bool RandomYaw{get;}
        public RandomizeNode(uint id,float minScale=1,float maxScale=1,bool randomYaw=true):base(id){
            if(!(minScale>0)||!(maxScale>=minScale)||float.IsInfinity(maxScale)){throw new ArgumentOutOfRangeException(nameof(maxScale));}
            MinScale=minScale;MaxScale=maxScale;RandomYaw=randomYaw;
        }
        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            var job=new RandomizeJob{NodeState=context.Key.NodeState(Id),MinScale=MinScale,MaxScale=MaxScale,RandomYaw=RandomYaw,Points=buffers.Points};
            if(inline){job.Run();return default;}
            return job.Schedule();
        }
        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
        private struct RandomizeJob:IJob{
            public ulong NodeState;
            public float MinScale,MaxScale;
            public bool RandomYaw;
            public PointSet Points;
            public void Execute(){
                for(int i=0;i<Points.Length;i++){
                    ulong id=Points.StableId[i];
                    if(RandomYaw){Points.Rotation[i]=quaternion.RotateY(PcgHash.Unit(PcgHash.Hash(NodeState,id,0))*(2f*math.PI));}
                    float s=math.lerp(MinScale,MaxScale,PcgHash.Unit(PcgHash.Hash(NodeState,id,1)));
                    Points.Scale[i]=new float3(s);
                }
            }
        }
    }

    /// <summary>
    /// 置く: 原型を重み(整数)で選び、置いた記録を出す。選択は点の ID と部品の番号だけから整数で決める。
    /// </summary>
    public sealed class SpawnNode:PcgNode{
        private readonly int[] prototypes;
        private readonly int[] weights;
        public SpawnNode(uint id,int[] prototypes,int[] weights=null):base(id){
            if(prototypes==null||prototypes.Length==0){throw new ArgumentException("原型が 1 つもありません。",nameof(prototypes));}
            weights??=Ones(prototypes.Length);
            if(weights.Length!=prototypes.Length){throw new ArgumentException("原型と重みの数が違います。",nameof(weights));}
            long total=0;
            foreach(int w in weights){if(w<0){throw new ArgumentOutOfRangeException(nameof(weights));}total+=w;}
            if(total<=0||total>int.MaxValue){throw new ArgumentOutOfRangeException(nameof(weights),"重みの合計は 1 以上、int の範囲にします。");}
            this.prototypes=(int[])prototypes.Clone();this.weights=(int[])weights.Clone();
        }
        private static int[] Ones(int count){var w=new int[count];for(int i=0;i<count;i++){w[i]=1;}return w;}

        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            // 原型と重みは Job の間だけ使う。Temp ではなく TempJob で確保し、Job の終わりで自動で手放す。
            var cumulative=new NativeArray<int>(weights.Length,Allocator.TempJob);
            var ids=new NativeArray<int>(prototypes.Length,Allocator.TempJob);
            int sum=0;
            for(int i=0;i<weights.Length;i++){sum+=weights[i];cumulative[i]=sum;ids[i]=prototypes[i];}
            var job=new SpawnJob{NodeState=context.Key.NodeState(Id),Region=context.Region,Cumulative=cumulative,Prototypes=ids,Points=buffers.Points,Instances=buffers.Instances};
            if(inline){job.Run();cumulative.Dispose();ids.Dispose();return default;}
            JobHandle handle=job.Schedule();
            JobHandle dispose=cumulative.Dispose(handle);
            return ids.Dispose(dispose);
        }

        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
        private struct SpawnJob:IJob{
            public ulong NodeState;
            public RegionId Region;
            [ReadOnly]public NativeArray<int> Cumulative;
            [ReadOnly]public NativeArray<int> Prototypes;
            public PointSet Points;
            public NativeList<PcgInstance> Instances;
            public void Execute(){
                int total=Cumulative[Cumulative.Length-1];
                for(int i=0;i<Points.Length;i++){
                    ulong id=Points.StableId[i];
                    int pick=PcgHash.Below(PcgHash.Hash(NodeState,id),total);
                    int slot=0;
                    while(Cumulative[slot]<=pick){slot++;}
                    int prototype=Prototypes[slot];
                    Points.Prototype[i]=prototype;
                    Instances.Add(new PcgInstance{
                        Region=Region,LocalPosition=Points.Position[i],Rotation=Points.Rotation[i],Scale=Points.Scale[i],
                        Prototype=prototype,StableId=id,Rank=Points.Rank[i],
                    });
                }
            }
        }
    }
}
