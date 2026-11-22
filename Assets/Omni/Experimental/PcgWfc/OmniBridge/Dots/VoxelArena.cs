using System;
using PcgWfc;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using PhysicsCollider=Unity.Physics.Collider;
using PhysicsMeshCollider=Unity.Physics.MeshCollider;

namespace Omni.PcgWfc.Dots{
    /// <summary>
    /// 巨大構造物の一部(32×32×32 ブロックのチャンクを並べた立方体)を、0.5 m のブロックのチャンクとして持つ。
    /// 形の正本は <see cref="SubdivideNode"/>(区画で切り取るモード)。チャンクごとにメッシュ(貪欲法)と、Unity Physics の静的な当たり判定を持ち、
    /// ブロックを消す・足すと、触れたチャンクだけを(1 フレームに決まった数ずつ)作り直す。
    /// ブロックの番号(cell)は、立方体の最小の角を原点とするブロック単位の整数。位置は cell から決まる(<see cref="CellCenter"/>)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoxelArena:MonoBehaviour{
        public const double BlockSize=0.5;
        public const int ChunkBlocks=VoxelChunk.Size;
        public const double ChunkSize=BlockSize*ChunkBlocks;
        private const uint NodeId=1;
        private const int MaxDivision=13;

        [Header("世界の鍵(VoidMegastructure と同じ値にする)")]
        [SerializeField] private uint version=1;
        [SerializeField] private long seed=20261122;
        [SerializeField,Min(1)] private double cellSize=4096;

        [Header("チャンクの立方体")]
        [Tooltip("チャンクにする箱の分割数。分割数 8 で、4096 m の箱は 16 m(32 ブロック)になる。")]
        [SerializeField,Range(0,13)] private int chunkDivision=8;
        [Tooltip("立方体の最小のチャンクの、分割数 chunkDivision の区画の番号。")]
        [SerializeField] private Vector3Int minChunk;
        [SerializeField] private Vector3Int chunkCounts=new Vector3Int(8,8,8);
        [Tooltip("原点のまわり ±4 km 全体の静的ブロックの数の推定(Scene を作るときに数えて保存する)。0 なら未計算。")]
        [SerializeField] private double estimatedTotalBlocks;

        [Header("見た目")]
        [SerializeField] private Material material;
        [SerializeField,Min(1)] private int meshesPerFrame=8;

        private GridLayout3D layout;
        private Chunk[] chunks;
        private double3 arenaOrigin;
        private long totalBlocks;
        private int dirtyCount;
        private bool worldDirty;
        private bool physicsCreated;
        private Unity.Physics.PhysicsWorld physicsWorld;
        private NativeArray<ulong> scratchBits;
        private NativeList<float3> scratchVertices;
        private NativeList<float3> scratchNormals;
        private NativeList<int> scratchIndices;

        private sealed class Chunk{
            public VoxelChunk Bits;
            public int Count;
            public GameObject Go;
            public Mesh Mesh;
            public BlobAssetReference<PhysicsCollider> Collider;
            public bool Dirty;
            /// <summary>当たり判定が、いまの形と合っていない(作り直しが要る)。作るのは、問い合わせが要るとき(<see cref="RefreshPhysicsWorld"/>)まで後回しにする。</summary>
            public bool ColliderStale;
            public double3 Origin;
        }

        public GenerationKey Key=>new GenerationKey(version,unchecked((ulong)seed));
        public Material Material{get=>material;set=>material=value;}
        public Vector3Int MinChunk{get=>minChunk;set=>minChunk=value;}
        public Vector3Int ChunkCounts{get=>chunkCounts;set=>chunkCounts=value;}
        public double EstimatedTotalBlocks{get=>estimatedTotalBlocks;set=>estimatedTotalBlocks=value;}
        public bool IsGenerated=>chunks!=null;
        /// <summary>立方体の一辺のブロックの数。</summary>
        public int3 CellCounts=>new int3(chunkCounts.x,chunkCounts.y,chunkCounts.z)*ChunkBlocks;
        /// <summary>いま埋まっているブロックの数(この立方体の中。正確な値)。</summary>
        public long TotalBlocks=>totalBlocks;
        /// <summary>メッシュの作り直しを待つチャンクの数。</summary>
        public int DirtyCount=>dirtyCount;
        /// <summary>立方体の最小の角(配置の空間の座標)。</summary>
        public double3 Origin=>arenaOrigin;
        public Unity.Physics.PhysicsWorld PhysicsWorld=>physicsWorld;
        public bool HasPhysicsWorld=>physicsCreated;

        /// <summary>立方体の外接の箱(世界の座標)。</summary>
        public Bounds WorldBounds{
            get{
                double3 size=(double3)CellCounts*BlockSize;
                double3 center=arenaOrigin+size*0.5;
                return new Bounds((Vector3)(float3)center,(Vector3)(float3)size);
            }
        }

        /// <summary>ブロックの中心の位置(配置の空間の座標)。</summary>
        public float3 CellCenter(int3 cell)=>(float3)(arenaOrigin+((double3)cell+0.5)*BlockSize);

        /// <summary>位置を含むブロックの番号。</summary>
        public int3 CellOf(float3 position)=>(int3)math.floor(((double3)position-arenaOrigin)/BlockSize);

        public bool InRange(int3 cell)=>math.all(cell>=0)&&math.all(cell<CellCounts);

        private void OnDestroy(){Release();}

        private void Update(){
            RebuildDirty(meshesPerFrame);
        }

        /// <summary>チャンクを作る(前の物は捨てる)。失敗したら理由つきの例外。</summary>
        public void Generate(){
            Release();
            if(material==null){throw new InvalidOperationException("材料(Material)がありません。");}
            layout=new GridLayout3D(cellSize);
            if(Math.Abs(layout.RegionSize(chunkDivision)-ChunkSize)>1e-9){throw new InvalidOperationException("チャンクの分割数 "+chunkDivision+" の箱は "+layout.RegionSize(chunkDivision)+" m です。"+ChunkSize+" m にしてください。");}
            if(chunkCounts.x<1||chunkCounts.y<1||chunkCounts.z<1){throw new InvalidOperationException("チャンクの数が 1 未満です。");}
            SubdivisionRules rules=SubdivisionRules.Megastructure();
            var node=new SubdivideNode(NodeId,layout,rules,MaxDivision,MaxDivision-chunkDivision,500_000,true);
            int count=chunkCounts.x*chunkCounts.y*chunkCounts.z;
            chunks=new Chunk[count];
            scratchBits=new NativeArray<ulong>(7*VoxelChunk.Words,Allocator.Persistent,NativeArrayOptions.ClearMemory);
            scratchVertices=new NativeList<float3>(4096,Allocator.Persistent);
            scratchNormals=new NativeList<float3>(4096,Allocator.Persistent);
            scratchIndices=new NativeList<int>(6144,Allocator.Persistent);
            using(var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline,4096)){
                for(int cz=0;cz<chunkCounts.z;cz++){
                    for(int cy=0;cy<chunkCounts.y;cy++){
                        for(int cx=0;cx<chunkCounts.x;cx++){
                            RegionId region=layout.Region(chunkDivision,minChunk.x+cx,minChunk.y+cy,minChunk.z+cz);
                            RegionBounds bounds=layout.Bounds(region);
                            generator.Begin(Key,region,bounds);
                            if(generator.Step()!=PcgStatus.Ready){throw new InvalidOperationException("チャンク "+region+" を作れません: "+generator.FailureReason);}
                            var chunk=new Chunk{Bits=new VoxelChunk(Allocator.Persistent),Origin=bounds.Min};
                            new VoxelFillJob{Chunk=chunk.Bits,Points=generator.Points,Origin=bounds.Min,BlockSize=BlockSize}.Run();
                            chunk.Count=chunk.Bits.Count();
                            chunk.Dirty=chunk.Count>0;
                            if(chunk.Dirty){dirtyCount++;}
                            totalBlocks+=chunk.Count;
                            chunks[ChunkIndex(cx,cy,cz)]=chunk;
                            if(cx==0&&cy==0&&cz==0){arenaOrigin=bounds.Min;}
                        }
                    }
                }
            }
        }

        private int ChunkIndex(int cx,int cy,int cz)=>cx+chunkCounts.x*(cy+chunkCounts.y*cz);

        private bool TryChunk(int3 cell,out Chunk chunk,out int3 local,out int3 chunkCoord){
            chunk=null;local=default;chunkCoord=default;
            if(chunks==null||!InRange(cell)){return false;}
            chunkCoord=cell>>5;local=cell&31;
            chunk=chunks[ChunkIndex(chunkCoord.x,chunkCoord.y,chunkCoord.z)];
            return chunk!=null;
        }

        public bool IsSolid(int3 cell){
            return TryChunk(cell,out Chunk chunk,out int3 local,out _)&&chunk.Count>0&&chunk.Bits.Get(local.x,local.y,local.z);
        }

        /// <summary>ブロックを埋める・消す。変わったら true(触れたチャンクと、境目なら隣のチャンクも作り直しに回す)。</summary>
        public bool SetBlock(int3 cell,bool solid){
            if(!TryChunk(cell,out Chunk chunk,out int3 local,out int3 coord)){return false;}
            if(chunk.Bits.Get(local.x,local.y,local.z)==solid){return false;}
            chunk.Bits.Set(local.x,local.y,local.z,solid);
            chunk.Count+=solid?1:-1;
            totalBlocks+=solid?1:-1;
            MarkDirty(chunk);
            for(int axis=0;axis<3;axis++){
                if(local[axis]==0){MarkNeighborDirty(coord,axis,-1);}
                if(local[axis]==ChunkBlocks-1){MarkNeighborDirty(coord,axis,1);}
            }
            return true;
        }

        private void MarkNeighborDirty(int3 coord,int axis,int sign){
            int3 n=coord;n[axis]+=sign;
            if(n.x<0||n.y<0||n.z<0||n.x>=chunkCounts.x||n.y>=chunkCounts.y||n.z>=chunkCounts.z){return;}
            Chunk chunk=chunks[ChunkIndex(n.x,n.y,n.z)];
            if(chunk!=null&&chunk.Count>0){MarkDirty(chunk);}
        }

        private void MarkDirty(Chunk chunk){
            if(chunk.Dirty){return;}
            chunk.Dirty=true;dirtyCount++;
        }

        /// <summary>中心 center・半径 radius(m)の球の中の、埋まったブロックを消し、消したブロックの番号を removed に足す(最大 max 個)。消した数を返す。</summary>
        public int RemoveSphere(float3 center,float radius,NativeList<int3> removed,int max){
            int before=removed.Length;
            double3 c=(double3)center-arenaOrigin;
            int3 lo=math.max((int3)math.floor((c-radius)/BlockSize),0),hi=math.min((int3)math.floor((c+radius)/BlockSize),CellCounts-1);
            double r2=(double)radius*radius;
            for(int z=lo.z;z<=hi.z;z++){
                for(int y=lo.y;y<=hi.y;y++){
                    for(int x=lo.x;x<=hi.x;x++){
                        if(removed.Length-before>=max){return removed.Length-before;}
                        var cell=new int3(x,y,z);
                        double3 d=((double3)cell+0.5)*BlockSize-c;
                        if(math.lengthsq(d)>r2||!IsSolid(cell)){continue;}
                        SetBlock(cell,false);
                        removed.Add(cell);
                    }
                }
            }
            return removed.Length-before;
        }

        /// <summary>
        /// 柱 (x, z) を上から見て、最初に出会う埋まったブロックの番号(いちばん上の面)を返す。見つからなければ false。
        /// </summary>
        public bool TryFindTop(int x,int z,out int3 cell){
            cell=default;
            for(int y=CellCounts.y-1;y>=0;y--){
                var c=new int3(x,y,z);
                if(IsSolid(c)){cell=c;return true;}
            }
            return false;
        }

        /// <summary>
        /// 作り直しを待つチャンクのメッシュ(と、静的な当たり判定)を、最大 budget 個作り直す。作り直した数を返す。
        /// </summary>
        public int RebuildDirty(int budget){
            if(chunks==null||dirtyCount==0){return 0;}
            int done=0;
            for(int cz=0;cz<chunkCounts.z&&done<budget;cz++){
                for(int cy=0;cy<chunkCounts.y&&done<budget;cy++){
                    for(int cx=0;cx<chunkCounts.x&&done<budget;cx++){
                        Chunk chunk=chunks[ChunkIndex(cx,cy,cz)];
                        if(chunk==null||!chunk.Dirty){continue;}
                        BuildMesh(chunk,cx,cy,cz);
                        chunk.Dirty=false;dirtyCount--;done++;
                    }
                }
            }
            return done;
        }

        /// <summary>チャンクの貪欲法のメッシュを、scratch の 3 つの配列へ作る(Mesh にも当たり判定にも使う)。</summary>
        private void FillScratch(Chunk chunk,int cx,int cy,int cz){
            // 本体(スロット 0)と、-X・+X・-Y・+Y・-Z・+Z の隣(スロット 1〜6)のビット列をそろえる。無い隣は空。
            for(int i=0;i<scratchBits.Length;i++){scratchBits[i]=0;}
            chunk.Bits.CopyTo(scratchBits,0);
            int3[] offsets={new int3(-1,0,0),new int3(1,0,0),new int3(0,-1,0),new int3(0,1,0),new int3(0,0,-1),new int3(0,0,1)};
            for(int s=0;s<6;s++){
                int nx=cx+offsets[s].x,ny=cy+offsets[s].y,nz=cz+offsets[s].z;
                if(nx<0||ny<0||nz<0||nx>=chunkCounts.x||ny>=chunkCounts.y||nz>=chunkCounts.z){continue;}
                Chunk neighbor=chunks[ChunkIndex(nx,ny,nz)];
                if(neighbor!=null&&neighbor.Count>0){neighbor.Bits.CopyTo(scratchBits,s+1);}
            }
            scratchVertices.Clear();scratchNormals.Clear();scratchIndices.Clear();
            if(chunk.Count>0){
                new GreedyMeshJob{Bits=scratchBits,BlockSize=(float)BlockSize,Vertices=scratchVertices,Normals=scratchNormals,Indices=scratchIndices}.Run();
            }
        }

        private void BuildMesh(Chunk chunk,int cx,int cy,int cz){
            FillScratch(chunk,cx,cy,cz);
            // 当たり判定は、いまの形と合わなくなる。作り直すのは、問い合わせが要るときまで後回しにする(木の構築が重いため)。
            if(chunk.Collider.IsCreated){chunk.Collider.Dispose();chunk.Collider=default;}
            chunk.ColliderStale=scratchVertices.Length>0;
            if(scratchVertices.Length==0){
                if(chunk.Go!=null){chunk.Go.SetActive(false);}
                worldDirty=true;
                return;
            }
            if(chunk.Go==null){
                chunk.Go=new GameObject("Chunk "+cx+","+cy+","+cz);
                chunk.Go.hideFlags=HideFlags.DontSave;
                chunk.Go.transform.SetParent(transform,false);
                chunk.Go.transform.position=(Vector3)(float3)chunk.Origin;
                chunk.Mesh=new Mesh{name="Chunk "+cx+","+cy+","+cz,indexFormat=IndexFormat.UInt32};
                chunk.Go.AddComponent<MeshFilter>().sharedMesh=chunk.Mesh;
                chunk.Go.AddComponent<MeshRenderer>().sharedMaterial=material;
            }
            chunk.Go.SetActive(true);
            chunk.Mesh.Clear();
            chunk.Mesh.SetVertices(scratchVertices.AsArray());
            chunk.Mesh.SetNormals(scratchNormals.AsArray());
            chunk.Mesh.SetIndices(scratchIndices.AsArray(),MeshTopology.Triangles,0,false);
            chunk.Mesh.bounds=new Bounds(new Vector3(8,8,8),new Vector3(16,16,16));
            worldDirty=true;
        }

        /// <summary>当たり判定が古ければ、作り直す。</summary>
        private void EnsureCollider(Chunk chunk,int cx,int cy,int cz){
            if(!chunk.ColliderStale){return;}
            FillScratch(chunk,cx,cy,cz);
            if(chunk.Collider.IsCreated){chunk.Collider.Dispose();chunk.Collider=default;}
            if(scratchVertices.Length>0){
                chunk.Collider=PhysicsMeshCollider.Create(scratchVertices.AsArray(),scratchIndices.AsArray().Reinterpret<int3>(UnsafeUtility.SizeOf<int>()));
            }
            chunk.ColliderStale=false;
            worldDirty=true;
        }

        /// <summary>
        /// 静的なチャンクの当たり判定だけで、Unity Physics の世界(<see cref="PhysicsWorld"/>)を作り直す(毎フレームの物理計算は動かさない。問い合わせだけに使う)。
        /// 作り直しを待つチャンクがあれば、先に全部作り直す。作り直したら true。
        /// </summary>
        public bool RefreshPhysicsWorld(){
            if(chunks==null){return false;}
            RebuildDirty(int.MaxValue);
            for(int cz=0;cz<chunkCounts.z;cz++){for(int cy=0;cy<chunkCounts.y;cy++){for(int cx=0;cx<chunkCounts.x;cx++){
                Chunk chunk=chunks[ChunkIndex(cx,cy,cz)];
                if(chunk!=null&&chunk.ColliderStale){EnsureCollider(chunk,cx,cy,cz);}
            }}}
            if(physicsCreated&&!worldDirty){return false;}
            if(physicsCreated){physicsWorld.Dispose();physicsCreated=false;}
            int n=0;
            foreach(Chunk chunk in chunks){if(chunk!=null&&chunk.Collider.IsCreated){n++;}}
            worldDirty=false;
            if(n==0){return true;}
            physicsWorld=new Unity.Physics.PhysicsWorld(n,0,0);
            NativeArray<Unity.Physics.RigidBody> bodies=physicsWorld.StaticBodies;
            int index=0;
            foreach(Chunk chunk in chunks){
                if(chunk==null||!chunk.Collider.IsCreated){continue;}
                bodies[index++]=new Unity.Physics.RigidBody{
                    WorldFromBody=new Unity.Mathematics.RigidTransform(quaternion.identity,(float3)chunk.Origin),
                    Collider=chunk.Collider,Entity=Entity.Null,CustomTags=0,Scale=1f,
                };
            }
            physicsWorld.CollisionWorld.BuildBroadphase(ref physicsWorld,1f/60f,float3.zero);
            physicsCreated=true;
            return true;
        }

        private void Release(){
            if(physicsCreated){physicsWorld.Dispose();physicsCreated=false;}
            if(chunks!=null){
                foreach(Chunk chunk in chunks){
                    if(chunk==null){continue;}
                    chunk.Bits.Dispose();
                    if(chunk.Collider.IsCreated){chunk.Collider.Dispose();}
                    if(chunk.Mesh!=null){if(Application.isPlaying){Destroy(chunk.Mesh);}else{DestroyImmediate(chunk.Mesh);}}
                    if(chunk.Go!=null){if(Application.isPlaying){Destroy(chunk.Go);}else{DestroyImmediate(chunk.Go);}}
                }
                chunks=null;
            }
            if(scratchBits.IsCreated){scratchBits.Dispose();}
            if(scratchVertices.IsCreated){scratchVertices.Dispose();}
            if(scratchNormals.IsCreated){scratchNormals.Dispose();}
            if(scratchIndices.IsCreated){scratchIndices.Dispose();}
            totalBlocks=0;dirtyCount=0;worldDirty=false;
        }

        /// <summary>
        /// 原点のまわりで、チャンクの立方体を置く場所を探す。分割数 searchDivision の区画(1 辺 chunkCounts 個のチャンク分)のうち、
        /// 箱の体積の割合が 0.5 にいちばん近い(中身も外も十分ある)区画を選ぶ。決まった鍵と規則なら、毎回同じ場所になる。
        /// </summary>
        public static bool FindBalancedArena(GenerationKey key,double cellSize,int chunkDivision,int chunksPerAxis,int searchExtent,out Vector3Int minChunk,out double fillFraction){
            minChunk=default;fillFraction=0;
            Vector3Int fallbackChunk=default;double fallbackFraction=0;double fallbackScore=-1;
            int log=(int)math.round(math.log2(chunksPerAxis));
            if(1<<log!=chunksPerAxis){throw new ArgumentException("1 辺のチャンクの数は 2 のべき乗にします。");}
            int arenaDivision=chunkDivision-log;
            if(arenaDivision<0){return false;}
            var layout=new GridLayout3D(cellSize);
            SubdivisionRules rules=SubdivisionRules.Megastructure();
            int probeDivision=Math.Min(MaxDivision,arenaDivision+4);
            var node=new SubdivideNode(NodeId,layout,rules,MaxDivision,probeDivision-arenaDivision,500_000,true);
            double arenaSize=layout.RegionSize(arenaDivision),arenaVolume=arenaSize*arenaSize*arenaSize;
            double bestScore=-1;bool found=false;
            using var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline,4096);
            // 粗い区画で、箱のある所だけを先に探し、その子孫の中を調べる。
            int coarse=Math.Max(0,arenaDivision-2);
            var coarseNode=new SubdivideNode(NodeId,layout,rules,MaxDivision,0,500_000,false);
            using var coarseGenerator=new PcgGenerator(new PcgGraph(coarseNode),PcgExecutionMode.Inline,16);
            long coarseExtent=(long)math.ceil(searchExtent/layout.RegionSize(coarse));
            int step=arenaDivision-coarse;
            for(long z=-coarseExtent;z<coarseExtent;z++){for(long y=-coarseExtent;y<coarseExtent;y++){for(long x=-coarseExtent;x<coarseExtent;x++){
                RegionId parent=layout.Region(coarse,x,y,z);
                coarseGenerator.Begin(key,parent,layout.Bounds(parent));
                if(coarseGenerator.Step()!=PcgStatus.Ready||coarseGenerator.Points.Length==0){continue;}
                long side=1L<<step;
                for(long dz=0;dz<side;dz++){for(long dy=0;dy<side;dy++){for(long dx=0;dx<side;dx++){
                    RegionId region=layout.Region(arenaDivision,x*side+dx,y*side+dy,z*side+dz);
                    generator.Begin(key,region,layout.Bounds(region));
                    if(generator.Step()!=PcgStatus.Ready){continue;}
                    PointSet points=generator.Points;
                    double volume=0;
                    for(int i=0;i<points.Length;i++){float3 s=points.Scale[i];volume+=(double)s.x*s.y*s.z;}
                    double fraction=volume/arenaVolume;
                    double score=fraction*(1-fraction);
                    // 上の 4 分の 1 の高さが、ほぼ空いていること(上から切り出せる面があること)。
                    RegionBounds bounds=layout.Bounds(region);
                    double topStart=bounds.Max.y-arenaSize*0.25,topVolume=0;
                    for(int i=0;i<points.Length;i++){
                        double3 half=(double3)points.Scale[i]*0.5;
                        double3 lo=points.World[i]-half,hi=points.World[i]+half;
                        double overlap=Math.Max(0,Math.Min(hi.y,bounds.Max.y)-Math.Max(lo.y,topStart));
                        topVolume+=overlap*(hi.x-lo.x)*(hi.z-lo.z);
                    }
                    bool headroom=topVolume/(arenaVolume*0.25)<=0.15;
                    long chunksPerRegion=1L<<log;
                    var candidate=new Vector3Int((int)(region.A*chunksPerRegion),(int)(region.B*chunksPerRegion),(int)(region.C*chunksPerRegion));
                    if(score>fallbackScore){fallbackScore=score;fallbackChunk=candidate;fallbackFraction=fraction;}
                    if(headroom&&score>bestScore){
                        bestScore=score;found=true;fillFraction=fraction;minChunk=candidate;
                    }
                }}}
            }}}
            if(!found&&fallbackScore>=0){found=true;minChunk=fallbackChunk;fillFraction=fallbackFraction;}
            return found;
        }

        /// <summary>
        /// 原点のまわり ±extent(m)の静的ブロックの数を見積もる。分割数 estimateDivision で割った形の箱の体積の合計 ÷ ブロックの体積。
        /// 細かい所の欠けは、estimateDivision より細かい形を見ないので、「推定」とする。
        /// </summary>
        public static double EstimateTotalBlocks(GenerationKey key,double cellSize,int regionDivision,int estimateDivision,int extent){
            var layout=new GridLayout3D(cellSize);
            SubdivisionRules rules=SubdivisionRules.Megastructure();
            var node=new SubdivideNode(NodeId,layout,rules,MaxDivision,estimateDivision-regionDivision,2_000_000,true);
            using var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline,4096);
            double size=layout.RegionSize(regionDivision);
            long n=(long)math.ceil(extent/size);
            double volume=0;
            for(long z=-n;z<n;z++){for(long y=-n;y<n;y++){for(long x=-n;x<n;x++){
                RegionId region=layout.Region(regionDivision,x,y,z);
                generator.Begin(key,region,layout.Bounds(region));
                if(generator.Step()!=PcgStatus.Ready){continue;}
                PointSet points=generator.Points;
                for(int i=0;i<points.Length;i++){float3 s=points.Scale[i];volume+=(double)s.x*s.y*s.z;}
            }}}
            return volume/(BlockSize*BlockSize*BlockSize);
        }
    }
}
