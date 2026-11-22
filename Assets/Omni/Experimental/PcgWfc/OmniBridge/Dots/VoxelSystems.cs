using PcgWfc.Pcg;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Omni.PcgWfc.Dots{
    /// <summary>書き戻せなかった理由。</summary>
    public enum DropReason:byte{
        None=0,
        /// <summary>着地した場所が、チャンクの立方体の外だった。</summary>
        OutOfRange=1,
        /// <summary>探す範囲の中に、空いた場所が無かった。</summary>
        NoSpace=2,
    }

    /// <summary>
    /// 着地した所の、書き戻す先の空いたブロックを探す(Burst から呼べる。管理されたオブジェクトを使わない)。
    /// </summary>
    public static class VoxelLanding{
        /// <summary>横に広げて探す最大の距離(セル)。</summary>
        public const int MaxSearchRing=8;

        /// <summary>
        /// 面の向き(法線のいちばん大きい軸)を上とし、球の中心(面から probeRadius 離れた所)を含む場所から、同じ高さで近い順に横へ
        /// (最大 <see cref="MaxSearchRing"/> セル)広げ、空いていなければ 1 段ずつ上へ(最大 5 段)、最後に斜面のため下へ(2 段)探す。
        /// 下に静的なブロックがある(支えのある)場所を先に選び、無ければ、最初に見つかった空いた場所を使う。見つからなければ、理由を返して false。
        /// </summary>
        public static bool TryFindFreeCell(in VoxelWorld world,double3 origin,in DebrisLanding landing,out int3 cell,out DropReason reason){
            float3 normal=landing.HitNormal;
            float3 absolute=math.abs(normal);
            int axis=absolute.x>=absolute.y&&absolute.x>=absolute.z?0:(absolute.y>=absolute.z?1:2);
            int3 up=default;up[axis]=normal[axis]>=0f?1:-1;
            int lateralA=(axis+1)%3,lateralB=(axis+2)%3;
            int3 start=(int3)math.floor(((double3)landing.HitPosition-origin)/VoxelArena.BlockSize);
            reason=DropReason.None;
            if(!world.InRange(start)){cell=default;reason=DropReason.OutOfRange;return false;}
            bool haveFree=false;int3 firstFree=default;
            for(int stepIndex=0;stepIndex<8;stepIndex++){
                int step=stepIndex<=5?stepIndex:-(stepIndex-5);
                for(int ring=0;ring<=MaxSearchRing;ring++){
                    for(int da=-ring;da<=ring;da++){
                        for(int db=-ring;db<=ring;db++){
                            if(math.max(math.abs(da),math.abs(db))!=ring){continue;}
                            int3 candidate=start+up*step;
                            candidate[lateralA]+=da;candidate[lateralB]+=db;
                            if(!world.InRange(candidate)||world.Get(candidate)){continue;}
                            if(world.Get(candidate-up)){cell=candidate;return true;}
                            if(!haveFree){haveFree=true;firstFree=candidate;}
                        }
                    }
                }
            }
            cell=firstFree;
            if(!haveFree){reason=DropReason.NoSpace;}
            return haveFree;
        }
    }

    /// <summary>チャンクの立方体(singleton)。<see cref="VoxelWorld"/> の中身は、駆動する側(<see cref="VoxelArena"/>)と共有する(同じメモリを指す)。</summary>
    public struct VoxelWorldData:IComponentData{
        public VoxelWorld World;
        /// <summary>立方体の最小の角(配置の空間の座標)。</summary>
        public double3 Origin;
    }

    /// <summary>書き戻しの設定と、結果の数(singleton)。</summary>
    public struct VoxelWriteStats:IComponentData{
        /// <summary>1 フレームに書き戻す着地の数の上限(超えた分は、次のフレームへ回す。引っかかりを防ぐ)。</summary>
        public int MaxLandingsPerFrame;
        public long Written;
        public long DroppedOutOfRange;
        public long DroppedNoSpace;
    }

    /// <summary>メッシュの作り直しの設定(singleton)。</summary>
    public struct VoxelMeshSettings:IComponentData{
        /// <summary>1 フレームに作り直すチャンクの数の上限。</summary>
        public int ChunksPerFrame;
        /// <summary>1 なら、最小メッシュの代わりに、貪欲法で作る(検証用: 頂点を省いたことによる画素の隙間を、画像で比べるため)。</summary>
        public int UseGreedy;
    }

    /// <summary>作り直したチャンク 1 つのメッシュの場所(<see cref="VoxelMeshOutput"/> の配列の中)。頂点が 0 個なら、メッシュは空。</summary>
    public struct VoxelMeshItem{
        public int Chunk;
        public int VertexStart,VertexCount,IndexStart,IndexCount;
    }

    /// <summary>
    /// 作り直したメッシュの出力(singleton、unmanaged)。管理されたオブジェクト(Mesh)に載せるのは、駆動する側(<see cref="VoxelArena.ApplyMeshOutput"/>)。
    /// 載せたら、駆動する側が、列を空にする。
    /// </summary>
    public struct VoxelMeshOutput:IComponentData{
        public UnsafeList<VoxelMeshItem> Items;
        public UnsafeList<float3> Vertices;
        public UnsafeList<float3> Normals;
        public UnsafeList<int> Indices;
    }

    /// <summary>
    /// 着地を、静的な塊へ書き戻す System(Burst)。<see cref="DebrisBuffers"/> の着地の列から、1 フレームに最大
    /// <see cref="VoxelWriteStats.MaxLandingsPerFrame"/> 個を取り、空いた場所を探して、<see cref="VoxelWorld"/> に埋める。
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    [UpdateAfter(typeof(DebrisMoveSystem))]
    public partial struct VoxelLandingSystem:ISystem{
        [BurstCompile]
        public void OnCreate(ref SystemState state){
            state.RequireForUpdate<VoxelWorldData>();
            state.RequireForUpdate<DebrisBuffers>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state){
            RefRW<VoxelWorldData> data=SystemAPI.GetSingletonRW<VoxelWorldData>();
            RefRW<VoxelWriteStats> stats=SystemAPI.GetSingletonRW<VoxelWriteStats>();
            RefRW<DebrisBuffers> buffersRef=SystemAPI.GetSingletonRW<DebrisBuffers>();
            ref DebrisBuffers buffers=ref buffersRef.ValueRW;
            VoxelWorld world=data.ValueRO.World;
            double3 origin=data.ValueRO.Origin;
            int budget=stats.ValueRO.MaxLandingsPerFrame;
            int processed=0;
            while(processed<budget&&buffers.Landings.Length>0){
                DebrisLanding landing=buffers.Landings[buffers.Landings.Length-1];
                buffers.Landings.Length--;
                processed++;
                if(VoxelLanding.TryFindFreeCell(in world,origin,in landing,out int3 cell,out DropReason reason)&&world.Set(cell,true)){
                    stats.ValueRW.Written++;
                }else if(reason==DropReason.OutOfRange){
                    stats.ValueRW.DroppedOutOfRange++;
                }else{
                    stats.ValueRW.DroppedNoSpace++;
                }
            }
        }
    }

    /// <summary>
    /// 変更の印があるチャンクの、メッシュ(貪欲法)を、1 フレームに最大 <see cref="VoxelMeshSettings.ChunksPerFrame"/> 個作り直す System(Burst)。
    /// 結果は <see cref="VoxelMeshOutput"/> に足す(Mesh への取り込みは、管理されたオブジェクトを触るので、駆動する側)。
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    [UpdateAfter(typeof(VoxelLandingSystem))]
    public partial struct VoxelMeshSystem:ISystem{
        [BurstCompile]
        public void OnCreate(ref SystemState state){
            state.RequireForUpdate<VoxelWorldData>();
            state.RequireForUpdate<VoxelMeshOutput>();
        }

        [BurstCompile]
        public unsafe void OnUpdate(ref SystemState state){
            VoxelWorld world=SystemAPI.GetSingleton<VoxelWorldData>().World;
            if(world.DirtyCount==0){return;}
            VoxelMeshSettings settings=SystemAPI.GetSingleton<VoxelMeshSettings>();
            int budget=settings.ChunksPerFrame;
            bool useGreedy=settings.UseGreedy!=0;
            RefRW<VoxelMeshOutput> outputRef=SystemAPI.GetSingletonRW<VoxelMeshOutput>();
            ref VoxelMeshOutput output=ref outputRef.ValueRW;
            var input=new NativeArray<ulong>(7*VoxelWorld.Words,Allocator.Temp,NativeArrayOptions.UninitializedMemory);
            var vertices=new NativeList<float3>(4096,Allocator.Temp);
            var normals=new NativeList<float3>(4096,Allocator.Temp);
            var indices=new NativeList<int>(6144,Allocator.Temp);
            int done=0;
            for(int chunk=0;chunk<world.ChunkCount&&done<budget;chunk++){
                if(!world.IsDirty(chunk)){continue;}
                world.AssembleMeshInput(world.ChunkCoord(chunk),input);
                vertices.Clear();normals.Clear();indices.Clear();
                int level=world.WantedLevel(chunk);
                if(world.Counts[chunk]>0){
                    // 遠いチャンクは、大きなブロックにまとめてから、頂点がいちばん少なくなるメッシュを作る。
                    world.CoarsenMeshInput(world.ChunkCoord(chunk),input,level);
                    if(useGreedy){
                        new GreedyMeshJob{Bits=input,BlockSize=(float)VoxelArena.BlockSize,Vertices=vertices,Normals=normals,Indices=indices}.Execute();
                    }else{
                        new MinimalMeshJob{Bits=input,BlockSize=(float)VoxelArena.BlockSize,Vertices=vertices,Normals=normals,Indices=indices}.Execute();
                    }
                }
                world.SetBuiltLevel(chunk,level);
                output.Items.Add(new VoxelMeshItem{
                    Chunk=chunk,VertexStart=output.Vertices.Length,VertexCount=vertices.Length,IndexStart=output.Indices.Length,IndexCount=indices.Length,
                });
                output.Vertices.AddRange(vertices.GetUnsafeReadOnlyPtr(),vertices.Length);
                output.Normals.AddRange(normals.GetUnsafeReadOnlyPtr(),normals.Length);
                output.Indices.AddRange(indices.GetUnsafeReadOnlyPtr(),indices.Length);
                world.ClearDirty(chunk);
                done++;
            }
        }
    }
}
