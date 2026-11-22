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
using LogicalPosition3=Omni.Logical.Position3;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;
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
    public sealed class VoxelArena:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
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
        [Header("距離ごとの大きさ(LOD)")]
        [Tooltip("遠いチャンクを、大きなブロックにまとめて描く。Radial でしか表せない遠距離ほど、頂点が減る。")]
        [SerializeField] private bool lodEnabled=true;
        [Tooltip("この距離(m)より近いチャンクは、細かいブロックのまま。以後、距離が 2 倍になるごとに、ブロックの大きさが 2 倍になる。")]
        [SerializeField,Min(1f)] private float lodBaseDistance=48f;
        [Tooltip("ブロックの大きさの最大の倍率(2 の何乗か。5 で、チャンク全体が 1 つのブロック)。")]
        [SerializeField,Range(0,5)] private int maxLodLevel=5;
        [SerializeField,Min(1)] private int lodUpdateFrames=10;

        private GridLayout3D layout;
        /// <summary>チャンクの立方体のデータ(ビット列・ブロック数・変更の印)。管理されたオブジェクトを持たない。Job と System から、そのまま読み書きできる。</summary>
        private VoxelWorld voxels;
        /// <summary>チャンクごとの、見た目と当たり判定(管理されたオブジェクト)。データは <see cref="voxels"/> にある。</summary>
        private Chunk[] chunks;
        private double3 arenaOrigin;
        private Transform anchor;
        /// <summary>Logical の位置に足す差(検証用: 塊を、float で表せない遠くへ動かす)。アリーナの中の局所の座標・当たり判定・物理は、この差に関わらない。</summary>
        private double3 logicalOffset;
        private bool worldDirty;
        private bool physicsCreated;
        private Unity.Physics.PhysicsWorld physicsWorld;
        private NativeArray<ulong> scratchBits;
        private NativeList<float3> scratchVertices;
        private NativeList<float3> scratchNormals;
        private NativeList<int> scratchIndices;

        private sealed class Chunk{
            public GameObject Go;
            public Mesh Mesh;
            public BlobAssetReference<PhysicsCollider> Collider;
            /// <summary>当たり判定が、いまの形と合っていない(作り直しが要る)。作るのは、問い合わせが要るとき(<see cref="RefreshPhysicsWorld"/>)まで後回しにする。</summary>
            public bool ColliderStale;
            public double3 Origin;
            /// <summary>いまのメッシュの頂点の数。</summary>
            public int VertexCount;
        }

        public GenerationKey Key=>new GenerationKey(version,unchecked((ulong)seed));
        public Material Material{get=>material;set=>material=value;}

        /// <summary>チャンクの Renderer は Play で初めて作られる。Edit での sidecar の生成に、チャンクの Material(永続の資産)を知らせる。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
            if(material!=null){destination.Add(material);}
        }
        public Vector3Int MinChunk{get=>minChunk;set=>minChunk=value;}
        public Vector3Int ChunkCounts{get=>chunkCounts;set=>chunkCounts=value;}
        public double EstimatedTotalBlocks{get=>estimatedTotalBlocks;set=>estimatedTotalBlocks=value;}
        public bool IsGenerated=>chunks!=null&&voxels.IsCreated;
        /// <summary>チャンクの立方体のデータ。Job や、DOTS の System に渡して、読み書きできる(メッシュと当たり判定は、<see cref="RebuildDirty"/> が、変更の印から作り直す)。</summary>
        public VoxelWorld Voxels=>voxels;
        /// <summary>立方体の一辺のブロックの数。</summary>
        public int3 CellCounts=>new int3(chunkCounts.x,chunkCounts.y,chunkCounts.z)*ChunkBlocks;
        /// <summary>いま埋まっているブロックの数(この立方体の中。正確な値)。</summary>
        public long TotalBlocks=>voxels.IsCreated?voxels.TotalBlocks:0;
        /// <summary>メッシュの作り直しを待つチャンクの数。</summary>
        public int DirtyCount=>voxels.IsCreated?voxels.DirtyCount:0;
        /// <summary>チャンクの数(空のチャンクも含む)。</summary>
        public int ChunkTotal=>voxels.IsCreated?voxels.ChunkCount:0;
        /// <summary>立方体の最小の角(配置の空間の座標)。</summary>
        public double3 Origin=>arenaOrigin;
        /// <summary>
        /// アリーナの原点(立方体の最小の角)に置いた、Logical の Transform(<see cref="Omni.Logical.Transform"/>)を持つ GameObject。
        /// アリーナの中の位置(チャンクの番号・ブロックの位置・動くブロックの位置)は、これからの差で決まる。Radial の描画は、この姿勢を基準にする。
        /// </summary>
        public Transform Anchor=>anchor;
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

        /// <summary>1 フレームに作り直すチャンクの数(自分で作り直すとき。DOTS の System に任せるときは、System の設定)。</summary>
        public int MeshesPerFrame=>meshesPerFrame;

        /// <summary>true なら、メッシュの作り直しを DOTS の System(<see cref="VoxelMeshSystem"/>)に任せ、自分では作り直さない。</summary>
        public bool MeshesDrivenBySystem{get;set;}

        private void Update(){
            if(lodEnabled&&voxels.IsCreated&&Time.frameCount%lodUpdateFrames==0){UpdateLevelsFromCamera();}
            if(MeshesDrivenBySystem){return;}
            RebuildDirty(meshesPerFrame);
        }

        /// <summary>
        /// 検証用: 塊の、Logical の位置を、delta(m)だけ動かす(アンカーとチャンクの GameObject)。float で表せない遠距離を作る。
        /// 距離のレベルは、アンカーの Logical 位置から測るので、遠くなる。アリーナの中の座標・当たり判定は変わらない。
        /// </summary>
        public void TranslateLogical(double3 delta){
            logicalOffset+=delta;
            if(anchor!=null){PlaceLogical(anchor.gameObject,arenaOrigin+logicalOffset);}
            if(chunks==null){return;}
            foreach(Chunk chunk in chunks){
                if(chunk!=null&&chunk.Go!=null){PlaceLogical(chunk.Go,chunk.Origin+logicalOffset);}
            }
        }

        /// <summary>遠距離の大きなブロック(LOD)を使うか。変えたあとは、<see cref="UpdateLevelsFromCamera"/> でレベルが変わり、メッシュが作り直される。</summary>
        public bool LodEnabled{get=>lodEnabled;set=>lodEnabled=value;}

        /// <summary>検証用: true なら、見た目のメッシュを貪欲法で作る(最小メッシュと画像で比べるため)。変えたあと、全チャンクを作り直す印を立てる。</summary>
        public bool UseGreedyMesher{
            get=>useGreedyMesher;
            set{
                if(useGreedyMesher==value){return;}
                useGreedyMesher=value;
                if(!voxels.IsCreated){return;}
                for(int i=0;i<voxels.ChunkCount;i++){if(voxels.Counts[i]>0){voxels.MarkDirty(i);}}
            }
        }
        private bool useGreedyMesher;

        /// <summary>
        /// 比較用: 同じチャンクを、細かいブロックのまま、貪欲法(長方形のまとめ、頂点は 1 長方形あたり 4 つ)で作ったときの頂点の総数。
        /// 頂点がどれだけ減ったかを測るためのもので、メッシュは作らない(中身のあるチャンクの数だけ、ジョブを走らせるので重い)。
        /// </summary>
        public long GreedyVertexCount(){
            long sum=0;
            if(!voxels.IsCreated){return 0;}
            for(int i=0;i<voxels.ChunkCount;i++){
                if(voxels.Counts[i]==0){continue;}
                int3 coord=voxels.ChunkCoord(i);
                voxels.AssembleMeshInput(coord,scratchBits);
                scratchVertices.Clear();scratchNormals.Clear();scratchIndices.Clear();
                new GreedyMeshJob{Bits=scratchBits,BlockSize=(float)BlockSize,Vertices=scratchVertices,Normals=scratchNormals,Indices=scratchIndices}.Run();
                sum+=scratchVertices.Length;
            }
            return sum;
        }

        /// <summary>メッシュの頂点の総数(いまのレベルの、チャンクの合計)。</summary>
        public long TotalVertexCount{
            get{
                long sum=0;
                if(chunks!=null){foreach(Chunk chunk in chunks){if(chunk!=null){sum+=chunk.VertexCount;}}}
                return sum;
            }
        }

        /// <summary>レベルごとの、中身のあるチャンクの数(0 〜 5)。</summary>
        public int[] LevelCounts(){
            var counts=new int[VoxelLod.MaxLevel+1];
            if(!voxels.IsCreated){return counts;}
            for(int i=0;i<voxels.ChunkCount;i++){
                if(voxels.Counts[i]>0){counts[voxels.WantedLevel(i)]++;}
            }
            return counts;
        }

        /// <summary>
        /// 視点(アリーナの原点からの位置、m)から、チャンクごとの距離を測り、レベルを決める。変わったチャンクは、メッシュの作り直しに回る。
        /// 決めたレベルの違うチャンクの数を返す。
        /// </summary>
        public int UpdateLevels(double3 viewerLocal){
            if(!voxels.IsCreated){return 0;}
            int changed=0;
            for(int i=0;i<voxels.ChunkCount;i++){
                if(voxels.Counts[i]==0){continue;}
                int3 coord=voxels.ChunkCoord(i);
                double3 center=((double3)coord+0.5)*ChunkSize;
                int level=lodEnabled?VoxelLod.LevelForDistance(math.length(center-viewerLocal),lodBaseDistance,maxLodLevel):0;
                if(voxels.WantedLevel(i)!=level){changed++;}
                voxels.SetWantedLevel(i,level);
            }
            return changed;
        }

        /// <summary>
        /// メインのカメラから、視点を決めてレベルを更新する。Radial のカメラでは、Logical の差(アリーナのアンカーとカメラの目)から測るので、
        /// float で表せない遠距離でも、距離が正しい。Radial でなければ、Unity の位置から測る。
        /// </summary>
        /// <summary>直近の <see cref="UpdateLevelsFromCamera"/> が、視点を何から決めたか(診断用)。</summary>
        public string ViewerSource{get;private set;}="-";

        public int UpdateLevelsFromCamera(){
            ViewerSource="camera なし";
            Camera camera=Camera.main;
            if(camera==null||anchor==null){return 0;}
            double3 viewer=(double3)(float3)camera.transform.position-arenaOrigin;
            ViewerSource="Unity の位置(Radial の値なし)";
            if(Omni.RadialViewRegistry.TryGetLatest(camera.GetEntityId(),out Omni.Rendering.Radial.ViewSnapshot snapshot)){
                if(!snapshot.IsRadialActive){ViewerSource="Unity の位置(Radial が無効)";}
                else if(!Omni.Logical.RenderPose.TryResolve(anchor,out Omni.Logical.RenderPose pose)){ViewerSource="Unity の位置(アンカーの姿勢を取れない)";}
                else if(!Omni.Logical.Position3.TryDifference(snapshot.Eye,pose.Position,out Omni.Logical.Vector3 difference)){ViewerSource="Unity の位置(Logical の差を取れない)";}
                else if(!difference.TryToFloat3(out float3 local)){ViewerSource="Unity の位置(差を float にできない)";}
                else{viewer=local;ViewerSource="Logical の差(Radial)";}
            }
            return UpdateLevels(viewer);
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
            voxels=new VoxelWorld(new int3(chunkCounts.x,chunkCounts.y,chunkCounts.z),Allocator.Persistent);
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
                            int index=voxels.ChunkIndex(new int3(cx,cy,cz));
                            new VoxelFillJob{Chunk=voxels.Chunk(index),Points=generator.Points,Origin=bounds.Min,BlockSize=BlockSize}.Run();
                            voxels.RecountChunk(index);
                            chunks[index]=new Chunk{Origin=bounds.Min};
                            if(cx==0&&cy==0&&cz==0){arenaOrigin=bounds.Min;}
                        }
                    }
                }
            }
            EnsureAnchor();
        }

        public bool IsSolid(int3 cell)=>voxels.IsCreated&&voxels.Get(cell);

        /// <summary>ブロックを埋める・消す。変わったら true(触れたチャンクと、境目なら隣のチャンクも作り直しに回す)。</summary>
        public bool SetBlock(int3 cell,bool solid)=>voxels.IsCreated&&voxels.Set(cell,solid);

        /// <summary>中心 center・半径 radius(m)の球の中の、埋まったブロックを消し、消したブロックの番号を removed に足す(最大 max 個)。消した数を返す。</summary>
        public int RemoveSphere(float3 center,float radius,NativeList<int3> removed,int max){
            int before=removed.Length;
            new VoxelRemoveSphereJob{
                World=voxels,Center=(double3)center-arenaOrigin,Radius=radius,BlockSize=BlockSize,Max=max,Removed=removed,
            }.Run();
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
            if(chunks==null||!voxels.IsCreated||voxels.DirtyCount==0){return 0;}
            int done=0;
            for(int index=0;index<chunks.Length&&done<budget;index++){
                if(!voxels.IsDirty(index)){continue;}
                int3 coord=voxels.ChunkCoord(index);
                BuildMesh(chunks[index],index,coord.x,coord.y,coord.z);
                voxels.ClearDirty(index);done++;
            }
            return done;
        }

        /// <summary>
        /// チャンクのメッシュを、scratch の 3 つの配列へ作る。display が true なら、見た目用: レベルに応じて大きなブロックにまとめ、頂点がいちばん少ない形(<see cref="MinimalMeshJob"/>)。
        /// false なら、当たり判定用: 細かいブロックのままの貪欲法(<see cref="GreedyMeshJob"/>)。
        /// </summary>
        private void FillScratch(int index,int cx,int cy,int cz,bool display=false){
            // 本体(スロット 0)と、-X・+X・-Y・+Y・-Z・+Z の隣(スロット 1〜6)のビット列をそろえる。無い隣は空。
            voxels.AssembleMeshInput(new int3(cx,cy,cz),scratchBits);
            scratchVertices.Clear();scratchNormals.Clear();scratchIndices.Clear();
            if(voxels.Counts[index]>0){
                if(display&&!useGreedyMesher){
                    voxels.CoarsenMeshInput(new int3(cx,cy,cz),scratchBits,voxels.WantedLevel(index));
                    new MinimalMeshJob{Bits=scratchBits,BlockSize=(float)BlockSize,Vertices=scratchVertices,Normals=scratchNormals,Indices=scratchIndices}.Run();
                }else{
                    new GreedyMeshJob{Bits=scratchBits,BlockSize=(float)BlockSize,Vertices=scratchVertices,Normals=scratchNormals,Indices=scratchIndices}.Run();
                }
            }
        }

        private void BuildMesh(Chunk chunk,int index,int cx,int cy,int cz){
            FillScratch(index,cx,cy,cz,true);
            voxels.SetBuiltLevel(index,voxels.WantedLevel(index));
            ApplyMesh(chunk,index,scratchVertices.AsArray(),scratchNormals.AsArray(),scratchIndices.AsArray());
        }

        /// <summary>
        /// DOTS の System(<see cref="VoxelMeshSystem"/>)が作ったメッシュを、チャンクの GameObject と Mesh へ載せる(管理されたオブジェクトに触るのは、ここだけ)。
        /// 載せたら、出力の列を空にする。載せたチャンクの数を返す。
        /// </summary>
        public unsafe int ApplyMeshOutput(ref VoxelMeshOutput output){
            int applied=0;
            try{
            if(chunks!=null){
                for(int i=0;i<output.Items.Length;i++){
                    VoxelMeshItem item=output.Items[i];
                    // Mesh へは、安全装置のある NativeList(作業用)へ写してから渡す(UnsafeList の見方のままでは、Mesh が受け付けない)。
                    scratchVertices.Clear();scratchNormals.Clear();scratchIndices.Clear();
                    if(item.VertexCount>0){
                        scratchVertices.AddRange(output.Vertices.Ptr+item.VertexStart,item.VertexCount);
                        scratchNormals.AddRange(output.Normals.Ptr+item.VertexStart,item.VertexCount);
                        scratchIndices.AddRange(output.Indices.Ptr+item.IndexStart,item.IndexCount);
                    }
                    ApplyMesh(chunks[item.Chunk],item.Chunk,scratchVertices.AsArray(),scratchNormals.AsArray(),scratchIndices.AsArray());
                    applied++;
                }
            }
            }finally{
                // 例外が出ても、列は空にする(出さないと、毎フレーム増え続ける)。
                output.Items.Clear();output.Vertices.Clear();output.Normals.Clear();output.Indices.Clear();
            }
            return applied;
        }

        private void ApplyMesh(Chunk chunk,int index,NativeArray<float3> vertices,NativeArray<float3> normals,NativeArray<int> indices){
            int cx=voxels.ChunkCoord(index).x,cy=voxels.ChunkCoord(index).y,cz=voxels.ChunkCoord(index).z;
            // 当たり判定は、いまの形と合わなくなる。作り直すのは、問い合わせが要るときまで後回しにする(木の構築が重いため)。
            if(chunk.Collider.IsCreated){chunk.Collider.Dispose();chunk.Collider=default;}
            chunk.ColliderStale=vertices.Length>0;
            chunk.VertexCount=vertices.Length;
            if(vertices.Length==0){
                if(chunk.Go!=null){chunk.Go.SetActive(false);}
                worldDirty=true;
                return;
            }
            if(chunk.Go==null){
                chunk.Go=new GameObject("Chunk "+cx+","+cy+","+cz);
                chunk.Go.hideFlags=HideFlags.DontSave;
                chunk.Go.transform.SetParent(transform,false);
                PlaceLogical(chunk.Go,chunk.Origin+logicalOffset);
                chunk.Mesh=new Mesh{name="Chunk "+cx+","+cy+","+cz,indexFormat=IndexFormat.UInt32};
                chunk.Go.AddComponent<MeshFilter>().sharedMesh=chunk.Mesh;
                chunk.Go.AddComponent<MeshRenderer>().sharedMaterial=material;
            }
            chunk.Go.SetActive(true);
            chunk.Mesh.Clear();
            chunk.Mesh.SetVertices(vertices);
            chunk.Mesh.SetNormals(normals);
            chunk.Mesh.SetIndices(indices,MeshTopology.Triangles,0,false);
            chunk.Mesh.bounds=new Bounds(new Vector3(8,8,8),new Vector3(16,16,16));
            worldDirty=true;
        }

        /// <summary>当たり判定が古ければ、作り直す。</summary>
        private void EnsureCollider(Chunk chunk,int index,int cx,int cy,int cz){
            if(!chunk.ColliderStale){return;}
            FillScratch(index,cx,cy,cz);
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
            for(int i=0;i<chunks.Length;i++){
                Chunk stale=chunks[i];
                if(stale==null||!stale.ColliderStale){continue;}
                int3 coord=voxels.ChunkCoord(i);
                EnsureCollider(stale,i,coord.x,coord.y,coord.z);
            }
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

        /// <summary>GameObject の Logical の位置を position(配置の空間の座標、double)に決め、Unity の Transform を合わせる。決められなければ理由を例外で返す。</summary>
        private static void PlaceLogical(GameObject go,double3 position){
            // 親に LogicalTransform が無くても、確認の画面を出さずに足す専用の入口(AGENTS.md)。
            LogicalTransform logical=LogicalTransform.AddTo(go);
            if(!LogicalScalar.TryFromDouble(position.x,out LogicalScalar x)||!LogicalScalar.TryFromDouble(position.y,out LogicalScalar y)||!LogicalScalar.TryFromDouble(position.z,out LogicalScalar z)){
                throw new InvalidOperationException(go.name+" の位置 "+position+" を Logical の値にできません。");
            }
            var logicalPosition=new LogicalPosition3(new LogicalVector3(x,y,z));
            if(!logical.SetWorld(in logicalPosition,LogicalQuaternion.Identity,new LogicalVector3(LogicalScalar.One,LogicalScalar.One,LogicalScalar.One))){
                throw new InvalidOperationException(go.name+" の Logical の位置を決められません。");
            }
            logical.SyncUnityTransform();
        }

        private void EnsureAnchor(){
            if(anchor!=null){return;}
            var go=new GameObject("Arena Anchor"){hideFlags=HideFlags.DontSave};
            go.transform.SetParent(transform,false);
            PlaceLogical(go,arenaOrigin+logicalOffset);
            anchor=go.transform;
        }

        private void Release(){
            if(anchor!=null){if(Application.isPlaying){Destroy(anchor.gameObject);}else{DestroyImmediate(anchor.gameObject);}anchor=null;}
            if(physicsCreated){physicsWorld.Dispose();physicsCreated=false;}
            if(chunks!=null){
                foreach(Chunk chunk in chunks){
                    if(chunk==null){continue;}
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
            if(voxels.IsCreated){voxels.Dispose();}
            worldDirty=false;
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
