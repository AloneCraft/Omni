using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using Omni.PcgWfc.VirtualObject;
using Material=UnityEngine.Material;
using PhysicsCollider=Unity.Physics.Collider;

namespace Omni.PcgWfc.Dots{
    /// <summary>1 回の切り出しの結果。</summary>
    public struct DebrisLaunchStats{
        public int Blocks;
        public float Radius;
        public float3 Center;
        public double RemoveMilliseconds;
        public double PhysicsMilliseconds;
        public double PlanMilliseconds;
        public double LandingMilliseconds;
        public double EntityMilliseconds;
        public double TotalMilliseconds;
        /// <summary>静的な塊に当たって着地するブロックの数。</summary>
        public int Landing;
        public string Failure;
    }

    /// <summary>負荷試験の 1 段階の記録。</summary>
    [Serializable]
    public sealed class DebrisStressStage{
        public float radius;
        public int blocks;
        public int peakActive;
        public double planMs;
        public double frameP50Ms;
        public double frameP95Ms;
        public double frameMaxMs;
        /// <summary>frameP50Ms から、基準の中央値を引いた値(動くブロックが足した時間)。</summary>
        public double extraP50Ms;
        public double jobP50Ms;
        public double jobP95Ms;
        public double uploadP50Ms;
        public double uploadP95Ms;
        /// <summary>ヒープ全体の増減(<c>GC.GetTotalMemory</c>)を、フレーム数で割った値。GC の回収で 0 になり、Editor 側の確保も混ざるので、確保の測定ではない。</summary>
        public long gcBytesPerFrame;
        /// <summary>主スレッドの、1 フレームの GC.Alloc の回数の平均(<c>ProfilerRecorder</c>)。確保そのものの測定。Editor 側の確保(自動操作・ログ)も混ざる。</summary>
        public long gcAllocatedBytesPerFrame;
        /// <summary>主スレッドの、1 フレームの GC.Alloc の回数の最大。</summary>
        public long gcAllocatedBytesMax;
        public int landed;
        public int dropped;
        public int droppedOutOfRange;
        public int droppedNoSpace;
    }

    [Serializable]
    public sealed class DebrisStressReport{
        public string startedUtc;
        public int arenaChunks;
        public long staticBlocksBefore;
        public double estimatedTotalStaticBlocks;
        /// <summary>何も動かしていないときの、毎フレームの時間(ms)。Editor の Game ビューの描画を含む、この環境の基準。</summary>
        public double baselineFrameP50Ms;
        public double baselineFrameP95Ms;
        public List<DebrisStressStage> stages=new List<DebrisStressStage>();
        /// <summary>基準(何も動かさない時)との差の中央値が 16.7 ms 以下だった、いちばん多い同時のブロック数。</summary>
        public int limit60Blocks;
        /// <summary>基準との差の中央値が 33.3 ms 以下だった、いちばん多い同時のブロック数。</summary>
        public int limit30Blocks;
        public string stopReason;
    }

    /// <summary>
    /// 見本「静的なブロックの塊から切り出して、DOTS で動かす」。
    /// 専用の World(<c>VoidDebris</c>)に、動くブロックの System だけを置く(他の Scene・World に影響しない)。
    /// 切り出し: 面の 1 点を中心に球を選び、中のブロックを静的な塊から消し、軌道を計算して、Entity にする(<see cref="LaunchCut"/>)。
    /// 着地: 静的な塊に当たったブロックは、当たった所のすぐ手前の空いた場所に、静的なブロックとして書き戻す。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DebrisDemo:MonoBehaviour{
        [SerializeField] private VoxelArena arena;
        [SerializeField] private VoidMegastructure megastructure;
        [SerializeField] private Material debrisMaterial;
        [Header("軌道")]
        [Tooltip("面での打ち出しの速さ(m/秒)。広がりの中心は、面から十分下に置く。")]
        [SerializeField,Min(0.1f)] private float launchSpeed=18f;
        [Tooltip("速度の揺らぎの大きさ(保証される上限の何割か。0〜1)。")]
        [SerializeField,Range(0f,1f)] private float jitterRatio=0.8f;
        [SerializeField,Min(0f)] private float maxSpin=3f;
        [SerializeField] private Vector3 gravity=new Vector3(0,-9.8f,0);
        [SerializeField,Min(1f)] private float maxFlightSeconds=14f;
        [SerializeField,Min(1f)] private float deathDepth=120f;
        [Tooltip("当たり判定の球の半径(m)。ブロックの半分(0.25)より少し小さくして、面に接した最初の位置で当たらないようにする。")]
        [SerializeField,Range(0.05f,0.25f)] private float probeRadius=0.2f;
        [SerializeField,Min(0.01f)] private float castStep=0.05f;
        [SerializeField] private int seed=7;

        /// <summary>動くブロックの System を、専用の World に置いて動かす窓口。</summary>
        private DebrisSimulation simulation;
        /// <summary>動くブロックの描画(境界)。今は <see cref="IndirectDebrisRenderer"/>。</summary>
        private IDebrisRenderer debrisRenderer;
        [Tooltip("Radial のカメラで、Omni の外部描画経路(自前の描画の段)で描く。静的チャンクが Radial の描画で描かれているときだけ true にする(Editor の VoxelArenaRadialMaterialSource が、チャンクの Material を Radial への切り替えの対象にする)。")]
        [SerializeField] private bool radialPass=true;
        private float clock;
        private int launchCount;
        private bool hasPendingCenter;
        private float3 pendingCenter;
        private float pendingRadius;
        private BlobAssetReference<PhysicsCollider> probe;
        private readonly Queue<float> frameMs=new Queue<float>();
        private readonly List<float> jobMs=new List<float>();
        private readonly List<float> uploadMs=new List<float>();
        private readonly List<float> frames=new List<float>();
        private int peakActive;
        private double lastRealTime;
        [Tooltip("1 フレームに書き戻す着地の数の上限(超えた分は、次のフレームへ回す。引っかかりを防ぐ)。")]
        [SerializeField,Min(1)] private int maxLandingsPerFrame=40000;

        // 負荷試験
        private DebrisStressReport stress;
        private int stressStage;
        private float stressStageStart;
        private bool stressWaiting;
        private bool stressRunning;
        private bool stressBaseline;
        private static readonly float[] StressRadii={3,4,5,6,8,10,12,15,18,22,26,30,36,42,50,58};
        private long gcStart;
        private int framesInStage;
        private Unity.Profiling.ProfilerRecorder gcRecorder;
        private long gcAllocatedSum,gcAllocatedMax;
        /// <summary>切り出しの直後の引っかかり(軌道の計算・チャンクの作り直し)を避けるため、測り始めるまでの秒数。</summary>
        private const float StressSkipSeconds=0.35f;
        /// <summary>測る長さ(秒)。ほぼ全部のブロックが空中にある間だけを測る(着地の書き戻しを含めない)。</summary>
        private const float StressWindowSeconds=1.0f;
        private bool stressSampling;

        public DebrisLaunchStats LastLaunch{get;private set;}
        public float Clock=>clock;
        public int ActiveBlocks=>simulation!=null?simulation.InstanceCount:0;
        public int LandedTotal=>simulation!=null?(int)simulation.WriteStats.Written:0;
        /// <summary>着地したのに、空いた場所が見つからず、書き戻せなかったブロックの数。</summary>
        public int DroppedTotal=>DroppedOutOfRange+DroppedNoSpace;
        /// <summary>書き戻せなかった理由の内訳: 立方体の外。</summary>
        public int DroppedOutOfRange=>simulation!=null?(int)simulation.WriteStats.DroppedOutOfRange:0;
        /// <summary>書き戻せなかった理由の内訳: 探す範囲に空きが無かった。</summary>
        public int DroppedNoSpace=>simulation!=null?(int)simulation.WriteStats.DroppedNoSpace:0;
        /// <summary>書き戻しを待っている着地の数。</summary>
        public int PendingLandings=>simulation!=null?simulation.PendingLandings:0;
        public int LaunchCount=>launchCount;
        public bool IsStressRunning=>stressRunning;
        public DebrisStressReport StressReport=>stress;
        public string StressReportPath{get;private set;}
        public VoxelArena Arena{get=>arena;set=>arena=value;}
        public Material DebrisMaterial{get=>debrisMaterial;set=>debrisMaterial=value;}
        public VoidMegastructure Megastructure{get=>megastructure;set=>megastructure=value;}
        /// <summary>直近の切り出しの中心(撮影のカメラを置くのに使う)。まだ切り出していなければ、次に切り出す中心。</summary>
        public float3 FocusCenter=>hasPendingCenter?pendingCenter:LastLaunch.Center;
        /// <summary><see cref="FocusCenter"/> の球の半径(m)。</summary>
        public float FocusRadius=>hasPendingCenter?pendingRadius:LastLaunch.Radius;

        private void Start(){
            if(arena==null){arena=GetComponent<VoxelArena>();}
            if(arena==null){throw new InvalidOperationException("VoxelArena がありません。");}
            if(!arena.IsGenerated){arena.Generate();}
            CreateWorld();
            gcRecorder=new Unity.Profiling.ProfilerRecorder(Unity.Profiling.ProfilerCategory.Memory,"GC.Alloc",1,
                Unity.Profiling.ProfilerRecorderOptions.WrapAroundWhenCapacityReached|Unity.Profiling.ProfilerRecorderOptions.SumAllSamplesInFrame|Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            gcRecorder.Start();
            debrisRenderer=new IndirectDebrisRenderer(debrisMaterial);
            debrisRenderer.UseRadialPass=radialPass;
            debrisRenderer.SetAnchor(arena.Anchor,(float3)arena.Origin);
            probe=SphereColliderFactory.Create(probeRadius);
            arena.RebuildDirty(int.MaxValue);
            arena.RefreshPhysicsWorld();
            megastructure?.SuppressRegions(arena.WorldBounds);
        }

        private void CreateWorld(){
            simulation=new DebrisSimulation("VoidDebris");
            simulation.AttachVoxelWorld(arena.Voxels,arena.Origin,maxLandingsPerFrame,arena.MeshesPerFrame);
            arena.MeshesDrivenBySystem=true;
        }

        private void OnEnable(){
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering+=OnBeginCameraRendering;
        }

        private void OnDisable(){
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering-=OnBeginCameraRendering;
        }

        /// <summary>カメラが描き始めるたびに、動くブロックの描画を積む(撮影用のカメラ、Scene ビューにも出る)。</summary>
        private void OnBeginCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context,Camera camera){
            if(debrisRenderer==null||simulation==null||arena==null||!arena.IsGenerated){return;}
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            debrisRenderer.Submit(DrawBounds(),camera);
        }

        private Bounds DrawBounds(){
            Bounds bounds=arena.WorldBounds;
            bounds.Expand(Mathf.Max(400f,maxFlightSeconds*launchSpeed*2f));
            return bounds;
        }

        private void OnDestroy(){
            if(gcRecorder.Valid){gcRecorder.Dispose();}
            if(arena!=null){arena.MeshesDrivenBySystem=false;}
            simulation?.Dispose();
            simulation=null;
            if(probe.IsCreated){probe.Dispose();}
            debrisRenderer?.Dispose();
            debrisRenderer=null;
        }

        private void Update(){
            float dt=Time.deltaTime;
            // 毎フレームの時間は、実測する(Time.deltaTime は 0.1 秒で切られるため、遅いフレームを正しく測れない)。
            double realNow=Time.realtimeSinceStartupAsDouble;
            float frameMilliseconds=lastRealTime>0?(float)((realNow-lastRealTime)*1000.0):dt*1000f;
            lastRealTime=realNow;
            if(simulation==null){return;}
            UpdatePlayerLaunch(dt);
            clock+=dt;
            simulation.Clock=clock;simulation.Gravity=(float3)gravity;
            long writtenBefore=simulation.WriteStats.Written;
            simulation.Update();
            simulation.FlushMeshOutput(arena);
            VoxelWriteStats writeStats=simulation.WriteStats;
            int landed=(int)(writeStats.Written-writtenBefore);
            debrisRenderer.Upload(simulation.Positions,simulation.Rotations,simulation.InstanceCount);
            peakActive=Mathf.Max(peakActive,simulation.InstanceCount);
            RecordFrame(frameMilliseconds,landed);
            if(stressRunning){UpdateStress();}
        }

        [Header("Player の切り出し(Editor では動かさない。自動操作・試験と干渉しないため)")]
        [Tooltip("Player で、この秒数ごとに自動で切り出す。0 なら自動では切り出さない。")]
        [SerializeField,Min(0f)] private float playerAutoLaunchSeconds=6f;
        [Tooltip("Player で、マウスの左ボタンまたは画面タップで切り出す。")]
        [SerializeField] private bool playerClickLaunch=true;
        [Tooltip("Player での切り出しの半径(m)。")]
        [SerializeField,Min(0.5f)] private float playerLaunchRadius=14f;
        [Tooltip("Player での 1 回の切り出しの個数の上限(60 フレーム/秒を保てる限界の目安)。")]
        [SerializeField,Min(1000)] private int playerMaxBlocks=56000;
        [Tooltip("Player で、視点から切り出しの中心までの水平の距離(m)。近いほど、飛ぶブロックが大きく見える。")]
        [SerializeField,Min(2f)] private float playerLaunchDistance=16f;
        [Tooltip("Player で、視点がゆっくり回る速さ(度/秒)。回りながら、まわり一面で切り出す。")]
        [SerializeField] private float playerYawDegreesPerSecond=8f;
        private float playerSinceLaunch;
        private float playerYaw;
        private bool playerPlaced;

        /// <summary>
        /// Player だけで、視点を塊の中心の上に置き、ゆっくり回し、クリックと一定間隔の自動で、視点の先の近くを切り出す
        /// (Editor では何もしない。自動操作・試験と干渉しないため)。
        /// </summary>
        private void UpdatePlayerLaunch(float dt){
            if(Application.isEditor||stressRunning){return;}
            Camera camera=Camera.main;
            if(camera==null){return;}
            if(!playerPlaced){playerPlaced=PlacePlayerCamera(camera);if(!playerPlaced){return;}}
            playerYaw+=playerYawDegreesPerSecond*dt;
            camera.transform.rotation=Quaternion.Euler(8f,playerYaw,0f);
            playerSinceLaunch+=dt;
            bool click=false;
            if(playerClickLaunch){
                var mouse=UnityEngine.InputSystem.Mouse.current;
                var touch=UnityEngine.InputSystem.Touchscreen.current;
                click=(mouse!=null&&mouse.leftButton.wasPressedThisFrame)||(touch!=null&&touch.primaryTouch.press.wasPressedThisFrame);
            }
            bool auto=playerAutoLaunchSeconds>0f&&playerSinceLaunch>=playerAutoLaunchSeconds;
            if(!click&&!auto){return;}
            playerSinceLaunch=0f;
            Vector3 forward=Quaternion.Euler(0f,playerYaw,0f)*Vector3.forward;
            PlanCenterAt((float3)(camera.transform.position+forward*playerLaunchDistance),playerLaunchRadius);
            DebrisLaunchStats launch=LaunchCut(playerLaunchRadius,playerMaxBlocks);
            Debug.Log("[VoidDebris] 切り出し: "+launch.Blocks+" 個"+(string.IsNullOrEmpty(launch.Failure)?"":"("+launch.Failure+")"));
        }

        /// <summary>視点を、塊の中心の柱のいちばん上の少し上に置く。置けたら true。</summary>
        private bool PlacePlayerCamera(Camera camera){
            if(!arena.IsGenerated){return false;}
            int3 counts=(int3)arena.CellCounts;
            if(!arena.TryFindTop(counts.x/2,counts.z/2,out int3 top)){return false;}
            // 検証用の飛行カメラ(別の asmdef)を型で参照せず、名前で見つけて止める。止めないと視点の向きを上書きされる。
            foreach(Behaviour behaviour in camera.GetComponents<Behaviour>()){
                if(behaviour!=null&&behaviour.GetType().Name=="OmniVerificationFlyCamera"){behaviour.enabled=false;}
            }
            camera.transform.position=(Vector3)arena.CellCenter(top)+Vector3.up*6f;
            return true;
        }

        /// <summary>指した点の柱のいちばん上を、次に切り出す球の中心にする。柱が無ければ <see cref="PlanCenter"/> と同じ乱数で選ぶ。</summary>
        public float3 PlanCenterAt(float3 point,float radius){
            int3 cell=arena.CellOf(point);
            if(arena.InRange(cell)&&arena.TryFindTop(cell.x,cell.z,out int3 top)){
                float3 center=arena.CellCenter(top)+new float3(0,(float)VoxelArena.BlockSize*0.5f,0);
                pendingCenter=center;pendingRadius=radius;hasPendingCenter=true;
                return center;
            }
            return PlanCenter(radius);
        }

        /// <summary>
        /// Editor から camera.Render() で撮る直前に呼ぶ。いまの位置を送り直す(描画を積むのは、カメラが描き始める合図の中)。
        /// </summary>
        public void DrawForCapture(){
            if(simulation==null||debrisRenderer==null){return;}
            debrisRenderer.Upload(simulation.Positions,simulation.Rotations,simulation.InstanceCount);
        }

        /// <summary>横に広げて探す最大の距離(セル)。</summary>
        public const int MaxSearchRing=VoxelLanding.MaxSearchRing;

        public bool TryFindFreeCell(DebrisLanding landing,out int3 cell)=>TryFindFreeCell(landing,out cell,out _);

        /// <summary>当たった所の、空いたブロックの番号を探す(System が使うのと同じ <see cref="VoxelLanding.TryFindFreeCell"/>)。</summary>
        public bool TryFindFreeCell(DebrisLanding landing,out int3 cell,out DropReason reason)
            =>VoxelLanding.TryFindFreeCell(arena.Voxels,arena.Origin,in landing,out cell,out reason);

        /// <summary>次に切り出す球の中心を決める(面を上から見て、決まった乱数で選んだ柱のいちばん上)。決まった後は、<see cref="FocusCenter"/> で分かる。</summary>
        public float3 PlanCenter(float radius){
            var rng=new System.Random(seed*7919+launchCount);
            int3 counts=(int3)arena.CellCounts;
            int margin=Mathf.CeilToInt(radius/(float)VoxelArena.BlockSize)+2;
            for(int attempt=0;attempt<64;attempt++){
                int x=margin>=counts.x-margin?counts.x/2:rng.Next(margin,counts.x-margin);
                int z=margin>=counts.z-margin?counts.z/2:rng.Next(margin,counts.z-margin);
                if(arena.TryFindTop(x,z,out int3 top)){
                    float3 center=arena.CellCenter(top)+new float3(0,(float)VoxelArena.BlockSize*0.5f,0);
                    pendingCenter=center;pendingRadius=radius;hasPendingCenter=true;
                    return center;
                }
            }
            return float3.zero;
        }

        /// <summary>
        /// 面の 1 点を中心に、半径 radius(m)の球の中の静的なブロックを切り出し、DOTS で動かす。maxBlocks を超える分は切り出さない。
        /// </summary>
        public DebrisLaunchStats LaunchCut(float radius,int maxBlocks=int.MaxValue){
            var stats=new DebrisLaunchStats{Radius=radius};
            var total=System.Diagnostics.Stopwatch.StartNew();
            if(simulation==null||!arena.IsGenerated){stats.Failure="まだ準備ができていません。";LastLaunch=stats;return stats;}
            if(!hasPendingCenter||math.abs(pendingRadius-radius)>1e-4f){PlanCenter(radius);}
            float3 center=pendingCenter;hasPendingCenter=false;
            stats.Center=center;
            launchCount++;

            var watch=System.Diagnostics.Stopwatch.StartNew();
            var cells=new NativeList<int3>(1024,Allocator.TempJob);
            try{
                arena.RemoveSphere(center,radius,cells,maxBlocks);
                stats.RemoveMilliseconds=watch.Elapsed.TotalMilliseconds;
                int n=cells.Length;
                stats.Blocks=n;
                if(n==0){stats.Failure="切り出せるブロックがありません。";LastLaunch=stats;return stats;}

                watch.Restart();
                arena.RefreshPhysicsWorld();
                stats.PhysicsMilliseconds=watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                var cellArray=cells.AsArray();
                var positions=new NativeArray<float3>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var velocities=new NativeArray<float3>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var spinAxes=new NativeArray<float3>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var spinRates=new NativeArray<float>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var spinStarts=new NativeArray<float>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var endTimes=new NativeArray<float>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var lands=new NativeArray<byte>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var hitPositions=new NativeArray<float3>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                var hitNormals=new NativeArray<float3>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                int3 gridMin=new int3(int.MaxValue),gridMax=new int3(int.MinValue);
                for(int i=0;i<n;i++){
                    positions[i]=arena.CellCenter(cellArray[i]);
                    gridMin=math.min(gridMin,cellArray[i]);gridMax=math.max(gridMax,cellArray[i]);
                }
                int3 gridSize=gridMax-gridMin+1;
                var grid=new NativeArray<int>(gridSize.x*gridSize.y*gridSize.z,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
                try{
                    for(int i=0;i<grid.Length;i++){grid[i]=-1;}
                    for(int i=0;i<n;i++){
                        int3 g=cellArray[i]-gridMin;
                        grid[g.x+gridSize.x*(g.y+gridSize.y*g.z)]=i;
                    }
                    DebrisSettings settings=MakeSettings(center,radius);
                    new AssignVelocityJob{Cells=cellArray,Positions=positions,Settings=settings,Velocities=velocities,SpinAxes=spinAxes,SpinRates=spinRates}.Schedule(n,4096).Complete();
                    new SpinStartJob{Cells=cellArray,Velocities=velocities,Grid=grid,GridMin=gridMin,GridSize=gridSize,SpinStart=spinStarts}.Schedule(n,4096).Complete();
                    stats.PlanMilliseconds=watch.Elapsed.TotalMilliseconds;

                    watch.Restart();
                    if(arena.HasPhysicsWorld){
                        new LandingJob{
                            World=arena.PhysicsWorld.CollisionWorld,Probe=probe,Settings=settings,Step=castStep,
                            Positions=positions,Velocities=velocities,EndTimes=endTimes,Lands=lands,HitPositions=hitPositions,HitNormals=hitNormals,
                        }.Schedule(n,256).Complete();
                    }else{
                        // 静的な塊が無い: 何にも当たらず、虚空へ落ちる。
                        for(int i=0;i<n;i++){
                            endTimes[i]=settings.MaxTime;lands[i]=0;hitPositions[i]=positions[i];hitNormals[i]=new float3(0,1,0);
                        }
                    }
                    stats.LandingMilliseconds=watch.Elapsed.TotalMilliseconds;
                    for(int i=0;i<n;i++){if(lands[i]!=0){stats.Landing++;}}

                    watch.Restart();
                    NativeArray<Entity> entities=simulation.CreateBlocks(n,Allocator.TempJob);
                    try{
                        ComponentLookup<DebrisBlock> lookup=simulation.BlockLookup();
                        new FillEntitiesJob{
                            Entities=entities,Positions=positions,Velocities=velocities,SpinAxes=spinAxes,SpinRates=spinRates,SpinStarts=spinStarts,
                            EndTimes=endTimes,Lands=lands,HitPositions=hitPositions,HitNormals=hitNormals,LaunchTime=clock,Blocks=lookup,
                        }.Schedule(n,4096).Complete();
                    }finally{entities.Dispose();}
                    stats.EntityMilliseconds=watch.Elapsed.TotalMilliseconds;
                }finally{
                    grid.Dispose();positions.Dispose();velocities.Dispose();spinAxes.Dispose();spinRates.Dispose();spinStarts.Dispose();
                    endTimes.Dispose();lands.Dispose();hitPositions.Dispose();hitNormals.Dispose();
                }
            }finally{cells.Dispose();}
            stats.TotalMilliseconds=total.Elapsed.TotalMilliseconds;
            LastLaunch=stats;
            return stats;
        }

        /// <summary>切り出しの軌道の設定。広がりの中心は、面から、半径の 2 倍(最低 20 m)下に置く。</summary>
        public DebrisSettings MakeSettings(float3 center,float radius){
            float depth=math.max(2f*radius,20f);
            float k=launchSpeed/depth;
            return new DebrisSettings{
                ExpansionCenter=center-new float3(0,depth,0),
                K=k,Jitter=DebrisPlanner.MaxGuaranteedJitter(k)*jitterRatio,MaxSpin=maxSpin,
                Gravity=(float3)gravity,DeathY=(float)arena.Origin.y-deathDepth,MaxTime=maxFlightSeconds,
                Seed=(ulong)(seed*131+launchCount),
            };
        }

        private void RecordFrame(float ms,int landed){
            frames.Add(ms);
            if(frames.Count>600){frames.RemoveAt(0);}
            jobMs.Add((float)simulation.UpdateMilliseconds);
            uploadMs.Add((float)debrisRenderer.UploadMilliseconds);
            if(jobMs.Count>600){jobMs.RemoveAt(0);uploadMs.RemoveAt(0);}
            framesInStage++;
            if(gcRecorder.Valid&&gcRecorder.Count>0){
                // 主スレッドの、そのフレームの GC.Alloc の回数(Count)。Value はバイト数とは限らないので使わない。
                long calls=gcRecorder.GetSample(0).Count;
                gcAllocatedSum+=calls;
                if(calls>gcAllocatedMax){gcAllocatedMax=calls;}
            }
        }

        private static double Percentile(List<float> values,double p){
            if(values.Count==0){return 0;}
            var sorted=new List<float>(values);sorted.Sort();
            int index=Mathf.Clamp((int)System.Math.Ceiling(p*sorted.Count)-1,0,sorted.Count-1);
            return sorted[index];
        }

        /// <summary>動くブロックが影を落とすかを切り替える(負荷の比べ用)。</summary>
        public void SetCastShadows(bool value){if(debrisRenderer!=null){debrisRenderer.CastShadows=value;}}
        /// <summary>Radial のカメラで、Omni の外部描画経路(自前の描画の段)を使うか。既定は true(チャンクの Material が Radial へ切り替わる前提。<see cref="IndirectDebrisRenderer.UseRadialPass"/> の理由)。</summary>
        public void SetRadialPass(bool value){radialPass=value;if(debrisRenderer!=null){debrisRenderer.UseRadialPass=value;}}
        public bool RadialPass=>radialPass;
        /// <summary>検証用: System のメッシュ作成を、貪欲法にする。</summary>
        public void SetGreedyMesher(bool value){simulation?.SetUseGreedyMesher(value);}
        public bool CastShadows=>debrisRenderer!=null&&debrisRenderer.CastShadows;

        /// <summary>診断用: 描画の積み方の状態。</summary>
        public string RenderText(){
            if(debrisRenderer==null){return "render=-";}
            var indirect=debrisRenderer as IndirectDebrisRenderer;
            if(indirect==null){return "render="+debrisRenderer.GetType().Name;}
            Shader shader=indirect.Material!=null?indirect.Material.shader:null;
            return "render=[submits="+indirect.SubmitCount+" "+indirect.LastSubmitInfo+" shader="+(shader!=null?shader.name+" supported="+shader.isSupported+" passes="+indirect.Material.passCount:"null")+"]";
        }

        /// <summary>診断用: 先頭と真ん中のブロックの位置(世界の座標)。</summary>
        public string SampleText(Camera camera){
            if(simulation==null||simulation.InstanceCount==0){return "sample=-";}
            var text=new StringBuilder("sample=");
            int count=simulation.InstanceCount;
            UnsafeList<float4> positionList=simulation.Positions;
            foreach(int i in new[]{0,count/2,count-1}){
                float4 p=positionList[i];
                string view="-";
                if(camera!=null){Vector3 v=camera.WorldToViewportPoint(new Vector3(p.x,p.y,p.z));view=string.Format(CultureInfo.InvariantCulture,"view({0:0.00},{1:0.00},z={2:0.0})",v.x,v.y,v.z);}
                text.Append(string.Format(CultureInfo.InvariantCulture,"[{0}:({1:0.0},{2:0.0},{3:0.0}) {4}]",i,p.x,p.y,p.z,view));
            }
            return text.ToString();
        }

        /// <summary>画面に出す 1 行の状態(撮影・診断用)。</summary>
        public string StatusLine(){
            string stat=arena!=null&&arena.IsGenerated
                ?string.Format(CultureInfo.InvariantCulture,"static={0} estimatedTotal={1:0} chunksDirty={2}",arena.TotalBlocks,arena.EstimatedTotalBlocks,arena.DirtyCount)
                :"static=-";
            return string.Format(CultureInfo.InvariantCulture,
                "launches={0} active={1} peakActive={2} landed={3} dropped={9}(range={10},space={11}) pending={12} {4} frameP95={5:0.0}ms jobP95={6:0.00}ms uploadP95={7:0.00}ms stress={8}",
                launchCount,ActiveBlocks,peakActive,LandedTotal,stat,Percentile(frames,0.95),Percentile(jobMs,0.95),Percentile(uploadMs,0.95),
                stressRunning?(stressBaseline?"baseline":"stage"+stressStage):(stress!=null?"done":"-"),DroppedTotal,DroppedOutOfRange,DroppedNoSpace,PendingLandings);
        }

        // ---- 負荷試験 ----

        /// <summary>切り出す量を段階的に増やし、毎フレームの時間と、同時に動くブロックの数を記録する。</summary>
        public void BeginStress(){
            stress=new DebrisStressReport{
                startedUtc=DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture),
                arenaChunks=arena.ChunkCounts.x*arena.ChunkCounts.y*arena.ChunkCounts.z,
                staticBlocksBefore=arena.TotalBlocks,estimatedTotalStaticBlocks=arena.EstimatedTotalBlocks,
            };
            stressStage=-1;
            StressReportPath=null;
            // まず、何も動かさずに、基準の時間を測る。
            stressRunning=true;stressBaseline=true;
            frames.Clear();jobMs.Clear();uploadMs.Clear();
            stressStageStart=clock;
        }

        private void StartStressStage(int index){
            if(index>=StressRadii.Length){FinishStress("すべての段階が終わりました。");return;}
            // 前の段階のブロックが全部終わってから、次を始める。
            stressStage=index;
            stressWaiting=true;
            stressStageStart=clock;
            frames.Clear();jobMs.Clear();uploadMs.Clear();
            peakActive=0;
        }

        private DebrisStressStage currentStage;

        private void UpdateStress(){
            if(stressBaseline){
                if(clock-stressStageStart<1.5f){return;}
                stress.baselineFrameP50Ms=Percentile(frames,0.5);
                stress.baselineFrameP95Ms=Percentile(frames,0.95);
                stressBaseline=false;
                StartStressStage(0);
                return;
            }
            if(stressWaiting){
                // 空になるまで待つ(最大 20 秒)。
                if((ActiveBlocks==0&&PendingLandings==0)||clock-stressStageStart>30f){
                    stressWaiting=false;
                    arena.RebuildDirty(int.MaxValue);
                    frames.Clear();jobMs.Clear();uploadMs.Clear();peakActive=0;framesInStage=0;gcAllocatedSum=0;gcAllocatedMax=0;stressSampling=false;
                    float radius=StressRadii[stressStage];
                    PlanCenter(radius);
                    gcStart=GC.GetTotalMemory(false);
                    DebrisLaunchStats launch=LaunchCut(radius);
                    currentStage=new DebrisStressStage{radius=radius,blocks=launch.Blocks,planMs=launch.TotalMilliseconds};
                    stressStageStart=clock;
                    if(launch.Blocks==0){FinishStress("切り出せるブロックが無くなりました(段階 "+stressStage+")。");}
                }
                return;
            }
            if(!stressSampling){
                // 切り出しの直後の引っかかりを捨てて、そこから測り始める。
                if(clock-stressStageStart<StressSkipSeconds){return;}
                frames.Clear();jobMs.Clear();uploadMs.Clear();peakActive=ActiveBlocks;framesInStage=0;gcAllocatedSum=0;gcAllocatedMax=0;stressSampling=true;
                gcStart=GC.GetTotalMemory(false);
                stressStageStart=clock;
                return;
            }
            if(clock-stressStageStart<StressWindowSeconds){return;}
            currentStage.peakActive=peakActive;
            currentStage.frameP50Ms=Percentile(frames,0.5);
            currentStage.frameP95Ms=Percentile(frames,0.95);
            currentStage.frameMaxMs=Percentile(frames,1.0);
            currentStage.extraP50Ms=currentStage.frameP50Ms-stress.baselineFrameP50Ms;
            currentStage.jobP50Ms=Percentile(jobMs,0.5);
            currentStage.jobP95Ms=Percentile(jobMs,0.95);
            currentStage.uploadP50Ms=Percentile(uploadMs,0.5);
            currentStage.uploadP95Ms=Percentile(uploadMs,0.95);
            currentStage.gcAllocatedBytesPerFrame=framesInStage>0?gcAllocatedSum/framesInStage:0;
            currentStage.gcAllocatedBytesMax=gcAllocatedMax;
            currentStage.gcBytesPerFrame=framesInStage>0?System.Math.Max(0,GC.GetTotalMemory(false)-gcStart)/framesInStage:0;
            currentStage.landed=LandedTotal;
            currentStage.dropped=DroppedTotal;
            currentStage.droppedOutOfRange=DroppedOutOfRange;
            currentStage.droppedNoSpace=DroppedNoSpace;
            stress.stages.Add(currentStage);
            if(currentStage.extraP50Ms<=1000.0/60.0){stress.limit60Blocks=currentStage.blocks;}
            if(currentStage.extraP50Ms<=1000.0/30.0){stress.limit30Blocks=currentStage.blocks;}
            if(currentStage.extraP50Ms>100.0){FinishStress("基準との差の中央値が 100 ms を超えました(段階 "+stressStage+")。");return;}
            StartStressStage(stressStage+1);
        }

        private void FinishStress(string reason){
            stress.stopReason=reason;
            stressStage=-1;stressRunning=false;
            string folder=Path.Combine("Logs","PcgWfc","Stress",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture));
            Directory.CreateDirectory(folder);
            StressReportPath=Path.Combine(folder,"stress.json");
            File.WriteAllText(StressReportPath,JsonUtility.ToJson(stress,true),new UTF8Encoding(false));
        }
    }

    /// <summary>球の当たり判定(Unity Physics)を作る小さな補助。</summary>
    internal static class SphereColliderFactory{
        public static BlobAssetReference<PhysicsCollider> Create(float radius)=>
            Unity.Physics.SphereCollider.Create(new SphereGeometry{Center=float3.zero,Radius=radius});
    }
}
