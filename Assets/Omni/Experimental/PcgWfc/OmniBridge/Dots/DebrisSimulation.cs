using System;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Omni.PcgWfc.Dots{
    /// <summary>
    /// 動くブロックの System(<see cref="DebrisMoveSystem"/>)を、World に置いて、動かすための窓口。
    /// 自前の World を作ることも、すでにある World に置くこともできる。駆動する側(MonoBehaviour でも、別の System でも)は、
    /// 時刻を書いて <see cref="Update"/> を呼び、位置と向きの配列と、着地の記録を読むだけ。
    /// </summary>
    public sealed class DebrisSimulation:IDisposable{
        private readonly World world;
        private readonly bool ownsWorld;
        private readonly SimulationSystemGroup group;
        private readonly DebrisAccessSystem access;
        private readonly SystemHandle moveSystem;
        private readonly EntityArchetype archetype;
        private readonly Entity single;
        private Entity voxelEntity;
        private bool voxelAttached;

        /// <summary>自前の World(名前 worldName)を作って、System を置く。<see cref="Dispose"/> で World ごと手放す。</summary>
        public DebrisSimulation(string worldName):this(new World(worldName,WorldFlags.Game),true){}

        /// <summary>すでにある World の <see cref="SimulationSystemGroup"/> に、System を置く。World は手放さない。</summary>
        public DebrisSimulation(World world):this(world,false){}

        private DebrisSimulation(World world,bool ownsWorld){
            this.world=world??throw new ArgumentNullException(nameof(world));
            this.ownsWorld=ownsWorld;
            group=world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            moveSystem=world.CreateSystem<DebrisMoveSystem>();
            access=world.GetOrCreateSystemManaged<DebrisAccessSystem>();
            group.AddSystemToUpdateList(moveSystem);
            group.SortSystems();
            var componentTypes=new ComponentType[]{ComponentType.ReadWrite<DebrisBlock>()};
            archetype=world.EntityManager.CreateArchetype(componentTypes);
            using(EntityQuery query=world.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<DebrisFrame>())){single=query.GetSingletonEntity();}
        }

        public World World=>world;
        public EntityManager EntityManager=>world.EntityManager;

        /// <summary>いまの時刻(秒)。次の <see cref="Update"/> で、System に渡る。</summary>
        public float Clock{get;set;}
        public float3 Gravity{get;set;}=new float3(0,-9.8f,0);
        /// <summary>直近の <see cref="Update"/> の、System を動かした時間(ms)。</summary>
        public double UpdateMilliseconds{get;private set;}

        /// <summary>動いているブロックの数(直近の Update の時点)。</summary>
        public int InstanceCount=>world.EntityManager.GetComponentData<DebrisBuffers>(single).InstanceCount;
        /// <summary>位置の配列(先頭から <see cref="InstanceCount"/> 個が有効)。次の Update まで有効。</summary>
        public UnsafeList<float4> Positions=>world.EntityManager.GetComponentData<DebrisBuffers>(single).Positions;
        /// <summary>向き(四元数)の配列(先頭から <see cref="InstanceCount"/> 個が有効)。</summary>
        public UnsafeList<float4> Rotations=>world.EntityManager.GetComponentData<DebrisBuffers>(single).Rotations;
        /// <summary>書き戻しを待っている着地の数。</summary>
        public int PendingLandings=>world.EntityManager.GetComponentData<DebrisBuffers>(single).Landings.Length;

        /// <summary>時刻を System に渡して、1 回動かす。</summary>
        public void Update(){
            world.EntityManager.SetComponentData(single,new DebrisFrame{Clock=Clock,Gravity=Gravity});
            var watch=System.Diagnostics.Stopwatch.StartNew();
            group.Update();
            UpdateMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>着地の記録を 1 つ取り出す(取り出した分は、列から無くなる)。無ければ false。順番は決まっていない。</summary>
        public bool TryTakeLanding(out DebrisLanding landing){
            RefRW<DebrisBuffers> rw=world.EntityManager.GetComponentDataRW<DebrisBuffers>(single);
            ref DebrisBuffers buffers=ref rw.ValueRW;
            if(buffers.Landings.Length==0){landing=default;return false;}
            landing=buffers.Landings[buffers.Landings.Length-1];
            buffers.Landings.Length--;
            return true;
        }

        /// <summary>ブロックの Entity を、count 個作る(値は、<see cref="BlockLookup"/> で入れる)。</summary>
        public NativeArray<Entity> CreateBlocks(int count,Allocator allocator){
            var entities=new NativeArray<Entity>(count,allocator,NativeArrayOptions.UninitializedMemory);
            world.EntityManager.CreateEntity(archetype,entities);
            return entities;
        }

        /// <summary>部品を、並列に書き込める形で引く表。<see cref="CreateBlocks"/> の後に取る。</summary>
        public ComponentLookup<DebrisBlock> BlockLookup()=>access.BlockLookup();

        /// <summary>
        /// チャンクの立方体(<see cref="VoxelWorld"/>、同じメモリを共有する)を World に渡し、着地の書き戻し(<see cref="VoxelLandingSystem"/>)と
        /// メッシュの作り直し(<see cref="VoxelMeshSystem"/>)の System を置く。<see cref="Update"/> の中で、動きの後に続けて動く。
        /// </summary>
        public void AttachVoxelWorld(in VoxelWorld voxels,double3 origin,int maxLandingsPerFrame,int chunksPerFrame){
            if(voxelAttached){throw new InvalidOperationException("チャンクの立方体は、すでに渡してあります。");}
            SystemHandle landing=world.CreateSystem<VoxelLandingSystem>();
            SystemHandle mesh=world.CreateSystem<VoxelMeshSystem>();
            group.AddSystemToUpdateList(landing);
            group.AddSystemToUpdateList(mesh);
            group.SortSystems();
            EntityManager manager=world.EntityManager;
            voxelEntity=manager.CreateEntity();
            manager.AddComponentData(voxelEntity,new VoxelWorldData{World=voxels,Origin=origin});
            manager.AddComponentData(voxelEntity,new VoxelWriteStats{MaxLandingsPerFrame=maxLandingsPerFrame});
            manager.AddComponentData(voxelEntity,new VoxelMeshSettings{ChunksPerFrame=chunksPerFrame});
            manager.AddComponentData(voxelEntity,new VoxelMeshOutput{
                Items=new UnsafeList<VoxelMeshItem>(64,Allocator.Persistent),
                Vertices=new UnsafeList<float3>(4096,Allocator.Persistent),
                Normals=new UnsafeList<float3>(4096,Allocator.Persistent),
                Indices=new UnsafeList<int>(6144,Allocator.Persistent),
            });
            voxelAttached=true;
        }

        public bool VoxelAttached=>voxelAttached;

        /// <summary>書き戻しの結果の数と、設定。</summary>
        public VoxelWriteStats WriteStats=>world.EntityManager.GetComponentData<VoxelWriteStats>(voxelEntity);

        /// <summary>メッシュの出力(列の見方。載せる前の中身を確かめる試験用)。</summary>
        public VoxelMeshOutput MeshOutput=>world.EntityManager.GetComponentData<VoxelMeshOutput>(voxelEntity);

        /// <summary>検証用: メッシュを、最小メッシュの代わりに貪欲法で作る(true)か。</summary>
        public void SetUseGreedyMesher(bool value){
            VoxelMeshSettings settings=world.EntityManager.GetComponentData<VoxelMeshSettings>(voxelEntity);
            settings.UseGreedy=value?1:0;
            world.EntityManager.SetComponentData(voxelEntity,settings);
        }

        /// <summary>1 フレームに書き戻す着地の数の上限を変える。</summary>
        public void SetMaxLandingsPerFrame(int value){
            VoxelWriteStats stats=WriteStats;
            stats.MaxLandingsPerFrame=value;
            world.EntityManager.SetComponentData(voxelEntity,stats);
        }

        /// <summary>System が作ったメッシュを、arena の GameObject へ載せる(フレームに 1 回)。載せたチャンクの数を返す。</summary>
        public int FlushMeshOutput(VoxelArena arena){
            if(!voxelAttached){return 0;}
            RefRW<VoxelMeshOutput> rw=world.EntityManager.GetComponentDataRW<VoxelMeshOutput>(voxelEntity);
            return arena.ApplyMeshOutput(ref rw.ValueRW);
        }

        public void Dispose(){
            if(voxelAttached&&world.IsCreated){
                VoxelMeshOutput output=world.EntityManager.GetComponentData<VoxelMeshOutput>(voxelEntity);
                if(output.Items.IsCreated){output.Items.Dispose();}
                if(output.Vertices.IsCreated){output.Vertices.Dispose();}
                if(output.Normals.IsCreated){output.Normals.Dispose();}
                if(output.Indices.IsCreated){output.Indices.Dispose();}
                voxelAttached=false;
            }
            if(ownsWorld&&world.IsCreated){world.Dispose();}
        }
    }

    /// <summary>
    /// 動くブロックの描画の境界。位置と向きの配列を受け取り、カメラが描き始めるたびに、描画を積む。
    /// 今の実装は <see cref="IndirectDebrisRenderer"/>(<c>Graphics.RenderMeshIndirect</c>)。
    /// 将来、Entities Graphics などへ切り替えるときは、この境界の別の実装として置く(Omni 0.1 は Entities Graphics を止める)。
    /// </summary>
    public interface IDebrisRenderer:IDisposable{
        /// <summary>動くブロックが影を落とすか。</summary>
        bool CastShadows{get;set;}
        /// <summary>Radial のカメラで、Omni の外部描画経路(自前の描画の段)を使うか(<see cref="IndirectDebrisRenderer.UseRadialPass"/>)。</summary>
        bool UseRadialPass{get;set;}
        /// <summary>最後の Upload で、送った量(バイト)。</summary>
        long UploadedBytes{get;}
        /// <summary>最後の Upload で、送るのにかかった時間(ms)。</summary>
        double UploadMilliseconds{get;}
        /// <summary>
        /// Radial の描画の基準(アリーナのアンカー。Logical の Transform を持つ)と、そのワールド座標(Unity)を渡す。位置と向きの配列は、
        /// Unity のワールド座標のまま(Radial の描画は、ここで渡した原点を引いて、アンカーからの局所座標にする)。null で解除する。
        /// </summary>
        void SetAnchor(UnityEngine.Transform anchor,float3 worldOrigin);
        /// <summary>位置と向きの配列の先頭から count 個を、描画に送る(フレームに 1 回)。</summary>
        void Upload(in UnsafeList<float4> positions,in UnsafeList<float4> rotations,int count);
        /// <summary>送ったブロックを、描画に積む(カメラが描き始める合図の中で、カメラごとに呼ぶ)。</summary>
        void Submit(UnityEngine.Bounds bounds,UnityEngine.Camera camera);
    }
}
