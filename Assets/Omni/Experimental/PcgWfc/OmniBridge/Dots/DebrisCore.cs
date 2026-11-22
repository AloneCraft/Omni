using System;
using PcgWfc;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using PhysicsCollider=Unity.Physics.Collider;

namespace Omni.PcgWfc.Dots{
    /// <summary>
    /// 動くブロック 1 つ(Entity 1 つ)。位置は、打ち出した位置・初速・重力から、時間の式で決まる(毎フレームの積分をしない)。
    /// 当たり判定の結果(いつ・どこに当たるか)は、打ち出すときに決めて持つ。
    /// </summary>
    public struct DebrisBlock:IComponentData{
        public float3 P0;
        public float3 V0;
        /// <summary>打ち出した時刻(クロックの値)。</summary>
        public float T0;
        public float3 SpinAxis;
        public float SpinRate;
        /// <summary>回し始める時刻(打ち出しからの経過時間)。それまでは向きを変えない(隣のブロックと角が重ならないように)。</summary>
        public float SpinStart;
        /// <summary>消える・着地する時刻(打ち出しからの経過時間)。</summary>
        public float EndTime;
        /// <summary>1 なら静的な塊に当たって着地する(書き戻す)。0 なら何にも当たらず、虚空で消える。</summary>
        public byte Lands;
        public float3 HitPosition;
        public float3 HitNormal;
    }

    /// <summary>着地したブロックの記録(主スレッドが、静的な塊へ書き戻す)。</summary>
    public struct DebrisLanding{
        public float3 HitPosition;
        public float3 HitNormal;
    }

    /// <summary>軌道の設定。</summary>
    public struct DebrisSettings{
        /// <summary>広がりの中心(静的な塊の面の、内側のずっと下に置く。速度は中心からの距離に比例する)。</summary>
        public float3 ExpansionCenter;
        /// <summary>広がりの割合(1/秒)。速度 = K × (位置 − 中心)。</summary>
        public float K;
        /// <summary>速度の揺らぎ(m/秒)。K/4 以下なら、どの 2 つのブロックも近づかないことが、式で保証される(<see cref="DebrisPlanner"/>)。</summary>
        public float Jitter;
        public float MaxSpin;
        public float3 Gravity;
        public float DeathY;
        public float MaxTime;
        public ulong Seed;
    }

    /// <summary>
    /// 動くブロックの軌道を決める計算。
    /// どのブロックも、重力が同じなので、2 つのブロックの間の差は、時間に比例してまっすぐ動く: d(t) = d0 + (v1 − v2)·t。
    /// 速度 v = K·(p − 中心) + 揺らぎ(大きさ J)とすると、ブロックの間の最小の距離 0.5 m を使って、
    /// d0·(v1 − v2) ≥ |d0|·(K·|d0| − 2J) ≥ |d0|²·K/2(J ≤ K/4 のとき)。つまり、どの 2 つのブロックも互いに近づかず、距離は広がり続ける。
    /// 立方体の最初の向きはそろっていて、隣のブロックとは接しているだけなので、距離が対角(0.5·√3 m)に広がるまでは、向きを変えない(<see cref="SpinStartJob"/>)。
    /// 広がり続ける 2 つのブロックは、向きを変えても、外接球(半径 0.5·√3/2 m)が重ならない。
    /// </summary>
    public static class DebrisPlanner{
        public const float BlockSize=0.5f;
        /// <summary>立方体の対角(隣のブロックの中心との、回転しても重ならない距離)。</summary>
        public static readonly float Diagonal=0.5f*math.sqrt(3f);

        /// <summary>揺らぎの上限(これ以下なら、近づかないことが保証される)。</summary>
        public static float MaxGuaranteedJitter(float k)=>k*0.25f;

        /// <summary>時刻 t の位置(打ち出した位置、初速、重力から)。</summary>
        public static float3 Position(float3 p0,float3 v0,float3 gravity,float t)=>p0+v0*t+0.5f*gravity*t*t;

        /// <summary>
        /// 位置が先に決まった 2 つのブロックについて、距離が最小になる時刻と、その距離(打ち出しから tMax までの間)を返す。
        /// 式 d(t) = d0 + dv·t(重力の差は消える)で、正確に求まる。
        /// </summary>
        public static float MinimumDistance(float3 d0,float3 dv,float tMax,out float tAt){
            float a=math.dot(dv,dv);
            tAt=a>1e-12f?math.clamp(-math.dot(d0,dv)/a,0f,tMax):0f;
            return math.length(d0+dv*tAt);
        }

        /// <summary>
        /// 2 つのブロックの距離が、初めて対角以上になる時刻(広がり続けるとき)。最初から対角以上なら 0。広がらない(a が 0)なら無限大。
        /// </summary>
        public static float SeparationTime(float3 d0,float3 dv){
            float c=math.dot(d0,d0)-Diagonal*Diagonal;
            if(c>=0f){return 0f;}
            float a=math.dot(dv,dv);
            if(a<1e-12f){return float.PositiveInfinity;}
            float b=2f*math.dot(d0,dv);
            float disc=b*b-4f*a*c;
            return (-b+math.sqrt(math.max(disc,0f)))/(2f*a);
        }

        /// <summary>ブロックの番号(整数)から決まる、0〜1 の乱数 3 つ。</summary>
        public static float3 Random01(ulong seed,int3 cell){
            ulong h=PcgHash.Hash(seed,PcgHash.Bits(cell.x),PcgHash.Bits(cell.y),PcgHash.Bits(cell.z));
            ulong h2=PcgHash.Mix(h),h3=PcgHash.Mix(h2);
            return new float3((h>>40)*(1f/16777216f),(h2>>40)*(1f/16777216f),(h3>>40)*(1f/16777216f));
        }

        /// <summary>単位球の中の向き(一様でなくてよい)。</summary>
        public static float3 RandomDirection(float3 u){
            float z=u.x*2f-1f;
            float phi=u.y*(2f*math.PI);
            float r=math.sqrt(math.max(0f,1f-z*z));
            return new float3(r*math.cos(phi),z,r*math.sin(phi));
        }
    }

    /// <summary>ブロックごとの初速と、回す軸と速さを決める(ブロックの番号から決まるので、毎回同じ)。</summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct AssignVelocityJob:IJobParallelFor{
        [ReadOnly] public NativeArray<int3> Cells;
        [ReadOnly] public NativeArray<float3> Positions;
        public DebrisSettings Settings;
        [WriteOnly] public NativeArray<float3> Velocities;
        [WriteOnly] public NativeArray<float3> SpinAxes;
        [WriteOnly] public NativeArray<float> SpinRates;

        public void Execute(int i){
            float3 random=DebrisPlanner.Random01(Settings.Seed,Cells[i]);
            float3 jitterDirection=DebrisPlanner.RandomDirection(random);
            // 大きさも揺らす(0〜Jitter)。向きと大きさのどちらも、ブロックごとに違う。
            float3 jitter=jitterDirection*(Settings.Jitter*random.z);
            Velocities[i]=Settings.K*(Positions[i]-Settings.ExpansionCenter)+jitter;
            float3 axis=DebrisPlanner.RandomDirection(new float3(random.y,random.z,random.x));
            SpinAxes[i]=axis;
            SpinRates[i]=(0.3f+0.7f*random.x)*Settings.MaxSpin*(random.y>0.5f?1f:-1f);
        }
    }

    /// <summary>
    /// 回し始める時刻を決める。隣のブロック(面・辺で接した 18 個)との距離が、対角以上に広がるまでは回さない。
    /// 距離の変わり方は式で求まる(<see cref="DebrisPlanner.SeparationTime"/>)。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct SpinStartJob:IJobParallelFor{
        [ReadOnly] public NativeArray<int3> Cells;
        [ReadOnly] public NativeArray<float3> Velocities;
        /// <summary>切り出したブロックの番号を、箱の範囲の格子で引ける表(-1 なら無い)。</summary>
        [ReadOnly] public NativeArray<int> Grid;
        public int3 GridMin;
        public int3 GridSize;
        [WriteOnly] public NativeArray<float> SpinStart;

        public void Execute(int i){
            int3 cell=Cells[i];
            float start=0f;
            for(int dz=-1;dz<=1;dz++){
                for(int dy=-1;dy<=1;dy++){
                    for(int dx=-1;dx<=1;dx++){
                        int3 offset=new int3(dx,dy,dz);
                        int manhattan=math.abs(dx)+math.abs(dy)+math.abs(dz);
                        if(manhattan==0||manhattan==3){continue;}
                        int3 n=cell+offset-GridMin;
                        if(math.any(n<0)||math.any(n>=GridSize)){continue;}
                        int j=Grid[n.x+GridSize.x*(n.y+GridSize.y*n.z)];
                        if(j<0){continue;}
                        float3 d0=(float3)(-offset)*DebrisPlanner.BlockSize;
                        float t=DebrisPlanner.SeparationTime(d0,Velocities[i]-Velocities[j]);
                        start=math.max(start,math.min(t,1e4f));
                    }
                }
            }
            SpinStart[i]=start>0f?start+0.02f:0f;
        }
    }

    /// <summary>
    /// 静的な塊(Unity Physics の当たり判定の世界)に、いつ・どこで当たるかを、ブロックごとに求める。
    /// 軌道(放物線)を短い区間に分け、区間ごとに、ブロックに内接する球を投げて、最初に当たった所を使う。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct LandingJob:IJobParallelFor{
        [ReadOnly] public CollisionWorld World;
        public BlobAssetReference<PhysicsCollider> Probe;
        public DebrisSettings Settings;
        public float Step;
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Velocities;
        [WriteOnly] public NativeArray<float> EndTimes;
        [WriteOnly] public NativeArray<byte> Lands;
        [WriteOnly] public NativeArray<float3> HitPositions;
        [WriteOnly] public NativeArray<float3> HitNormals;

        public void Execute(int i){
            float3 p0=Positions[i],v0=Velocities[i];
            float t=0f;
            float3 previous=p0;
            while(t<Settings.MaxTime){
                float next=math.min(t+Step,Settings.MaxTime);
                float3 end=DebrisPlanner.Position(p0,v0,Settings.Gravity,next);
                if(end.y<Settings.DeathY){
                    EndTimes[i]=next;Lands[i]=0;HitPositions[i]=end;HitNormals[i]=new float3(0,1,0);
                    return;
                }
                var input=new ColliderCastInput(Probe,previous,end);
                if(World.CastCollider(input,out ColliderCastHit hit)){
                    float fraction=math.clamp(hit.Fraction,0f,1f);
                    EndTimes[i]=t+(next-t)*fraction;Lands[i]=1;
                    HitPositions[i]=math.lerp(previous,end,fraction);
                    HitNormals[i]=hit.SurfaceNormal;
                    return;
                }
                previous=end;t=next;
            }
            EndTimes[i]=Settings.MaxTime;Lands[i]=0;HitPositions[i]=previous;HitNormals[i]=new float3(0,1,0);
        }
    }

    /// <summary>作った Entity に、ブロックの値を入れる。</summary>
    [BurstCompile]
    public struct FillEntitiesJob:IJobParallelFor{
        [ReadOnly] public NativeArray<Entity> Entities;
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Velocities;
        [ReadOnly] public NativeArray<float3> SpinAxes;
        [ReadOnly] public NativeArray<float> SpinRates;
        [ReadOnly] public NativeArray<float> SpinStarts;
        [ReadOnly] public NativeArray<float> EndTimes;
        [ReadOnly] public NativeArray<byte> Lands;
        [ReadOnly] public NativeArray<float3> HitPositions;
        [ReadOnly] public NativeArray<float3> HitNormals;
        public float LaunchTime;
        [NativeDisableParallelForRestriction] public ComponentLookup<DebrisBlock> Blocks;

        public void Execute(int i){
            Blocks[Entities[i]]=new DebrisBlock{
                P0=Positions[i],V0=Velocities[i],T0=LaunchTime,SpinAxis=SpinAxes[i],SpinRate=SpinRates[i],SpinStart=SpinStarts[i],
                EndTime=EndTimes[i],Lands=Lands[i],HitPosition=HitPositions[i],HitNormal=HitNormals[i],
            };
        }
    }

    /// <summary>System の入力(singleton)。駆動する側が、毎フレーム、時刻を書く。</summary>
    public struct DebrisFrame:IComponentData{
        /// <summary>いまの時刻(秒。ブロックの打ち出した時刻 <see cref="DebrisBlock.T0"/> と同じ時計)。</summary>
        public float Clock;
        public float3 Gravity;
    }

    /// <summary>
    /// System の出力(singleton、unmanaged)。位置と向きは、描画用の配列(位置 float4、向き float4)で、先頭から <see cref="InstanceCount"/> 個が有効。
    /// 着地の記録は、駆動する側が、書き戻した分を末尾から取り除く(<see cref="DebrisSimulation.TryTakeLanding"/>)。
    /// </summary>
    public struct DebrisBuffers:IComponentData{
        public UnsafeList<float4> Positions;
        public UnsafeList<float4> Rotations;
        public UnsafeList<DebrisLanding> Landings;
        public int InstanceCount;
    }

    /// <summary>
    /// 毎フレーム、全ブロックの位置と向きを、時間の式から並列に計算し、描画用の配列へ書く。
    /// 終わった(着地・消える)ブロックは、Entity を消し、着地は記録の列へ入れる。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public unsafe partial struct DebrisMoveJob:IJobEntity{
        public float Time;
        public float3 Gravity;
        [NativeDisableUnsafePtrRestriction] public float4* Positions;
        [NativeDisableUnsafePtrRestriction] public float4* Rotations;
        public EntityCommandBuffer.ParallelWriter Commands;
        public UnsafeList<DebrisLanding>.ParallelWriter Landings;

        public void Execute(Entity entity,[EntityIndexInQuery] int index,in DebrisBlock block){
            float age=Time-block.T0;
            if(age>=block.EndTime){
                Commands.DestroyEntity(index,entity);
                if(block.Lands!=0){Landings.AddNoResize(new DebrisLanding{HitPosition=block.HitPosition,HitNormal=block.HitNormal});}
                // この 1 フレームは、最後の位置に置いておく(描画の配列が 1 つ空かないように)。
                age=block.EndTime;
            }
            float3 p=DebrisPlanner.Position(block.P0,block.V0,Gravity,age);
            float angle=math.max(0f,age-block.SpinStart)*block.SpinRate;
            quaternion q=quaternion.AxisAngle(block.SpinAxis,angle);
            Positions[index]=new float4(p,1f);
            Rotations[index]=q.value;
        }
    }

    /// <summary>
    /// 動くブロックの System(Burst の <see cref="ISystem"/>)。どの World にも、そのまま置ける(<see cref="DebrisSimulation"/> が、World への置き方を包む)。
    /// 状態は、singleton の部品(<see cref="DebrisFrame"/>・<see cref="DebrisBuffers"/>)だけに持つ。管理されたフィールドを持たない。
    /// 配列の大きさは、ブロックの数に合わせて、System の中で(Burst のまま)作り直す。
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct DebrisMoveSystem:ISystem{
        private EntityQuery query;

        public void OnCreate(ref SystemState state){
            query=state.GetEntityQuery(ComponentType.ReadOnly<DebrisBlock>());
            Entity single=state.EntityManager.CreateEntity(typeof(DebrisFrame),typeof(DebrisBuffers));
            state.EntityManager.SetComponentData(single,new DebrisFrame{Clock=0,Gravity=new float3(0,-9.8f,0)});
            var buffers=new DebrisBuffers{
                Positions=new UnsafeList<float4>(1024,Allocator.Persistent),
                Rotations=new UnsafeList<float4>(1024,Allocator.Persistent),
                Landings=new UnsafeList<DebrisLanding>(1024,Allocator.Persistent),
            };
            buffers.Positions.Resize(1024,NativeArrayOptions.UninitializedMemory);
            buffers.Rotations.Resize(1024,NativeArrayOptions.UninitializedMemory);
            state.EntityManager.SetComponentData(single,buffers);
        }

        public void OnDestroy(ref SystemState state){
            if(SystemAPI.TryGetSingletonRW<DebrisBuffers>(out RefRW<DebrisBuffers> buffers)){
                if(buffers.ValueRW.Positions.IsCreated){buffers.ValueRW.Positions.Dispose();}
                if(buffers.ValueRW.Rotations.IsCreated){buffers.ValueRW.Rotations.Dispose();}
                if(buffers.ValueRW.Landings.IsCreated){buffers.ValueRW.Landings.Dispose();}
            }
        }

        [BurstCompile]
        public unsafe void OnUpdate(ref SystemState state){
            DebrisFrame frame=SystemAPI.GetSingleton<DebrisFrame>();
            RefRW<DebrisBuffers> buffersRef=SystemAPI.GetSingletonRW<DebrisBuffers>();
            ref DebrisBuffers buffers=ref buffersRef.ValueRW;
            int count=query.CalculateEntityCount();
            buffers.InstanceCount=count;
            if(count==0){return;}
            if(buffers.Positions.Length<count){
                int capacity=math.max(count,buffers.Positions.Length*2);
                buffers.Positions.Resize(capacity,NativeArrayOptions.UninitializedMemory);
                buffers.Rotations.Resize(capacity,NativeArrayOptions.UninitializedMemory);
            }
            // 着地の列は、書き戻しを待つ分 + このフレームで増えうる分(最大 count)の容量を、先に用意する(並列に、大きさを変えずに足すため)。
            if(buffers.Landings.Capacity<buffers.Landings.Length+count){buffers.Landings.SetCapacity(buffers.Landings.Length+count);}
            var commands=new EntityCommandBuffer(Allocator.TempJob);
            var job=new DebrisMoveJob{
                Time=frame.Clock,Gravity=frame.Gravity,Positions=buffers.Positions.Ptr,Rotations=buffers.Rotations.Ptr,
                Commands=commands.AsParallelWriter(),Landings=buffers.Landings.AsParallelWriter(),
            };
            state.Dependency=job.ScheduleParallel(query,state.Dependency);
            state.Dependency.Complete();
            commands.Playback(state.EntityManager);
            commands.Dispose();
        }
    }

    /// <summary>
    /// 部品の表(<see cref="ComponentLookup{T}"/>)を、System の外へ出すための入れ物。ブロックの Entity を作った直後に、値を並列に入れるのに使う。
    /// </summary>
    [DisableAutoCreation]
    public sealed partial class DebrisAccessSystem:SystemBase{
        protected override void OnUpdate(){}
        public ComponentLookup<DebrisBlock> BlockLookup()=>GetComponentLookup<DebrisBlock>(false);
    }
}
