using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.PcgWfc.Dots;
using PcgWfc;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using PhysicsCollider=Unity.Physics.Collider;

namespace PcgWfc.Tests{
    /// <summary>動くブロックの軌道。どのブロックも近づかず、回し始める時刻も、式どおりに決まる。</summary>
    public sealed class DebrisTrajectoryTests{
        private const int Side=9;

        private sealed class Cut{
            public int3[] Cells;
            public float3[] Positions;
            public float3[] Velocities;
            public float[] SpinStart;
            public DebrisSettings Settings;
        }

        private static Cut Make(int seed=5){
            int n=Side*Side*Side;
            var cut=new Cut{Cells=new int3[n],Positions=new float3[n],Velocities=new float3[n],SpinStart=new float[n]};
            float3 offset=new float3(100,40,-30);
            int index=0;
            for(int z=0;z<Side;z++){for(int y=0;y<Side;y++){for(int x=0;x<Side;x++){
                cut.Cells[index]=new int3(x,y,z);
                cut.Positions[index]=offset+((float3)new int3(x,y,z)+0.5f)*DebrisPlanner.BlockSize;
                index++;
            }}}
            float3 center=offset+new float3(Side*0.25f,Side*0.5f,Side*0.25f);
            const float launchSpeed=18f,depth=20f;
            float k=launchSpeed/depth;
            cut.Settings=new DebrisSettings{
                ExpansionCenter=center-new float3(0,depth,0),K=k,Jitter=DebrisPlanner.MaxGuaranteedJitter(k)*0.8f,MaxSpin=3f,
                Gravity=new float3(0,-9.8f,0),DeathY=-100,MaxTime=12,Seed=(ulong)seed,
            };
            var cells=new NativeArray<int3>(cut.Cells,Allocator.TempJob);
            var positions=new NativeArray<float3>(cut.Positions,Allocator.TempJob);
            var velocities=new NativeArray<float3>(n,Allocator.TempJob);
            var axes=new NativeArray<float3>(n,Allocator.TempJob);
            var rates=new NativeArray<float>(n,Allocator.TempJob);
            var spin=new NativeArray<float>(n,Allocator.TempJob);
            var grid=new NativeArray<int>(n,Allocator.TempJob);
            try{
                new AssignVelocityJob{Cells=cells,Positions=positions,Settings=cut.Settings,Velocities=velocities,SpinAxes=axes,SpinRates=rates}.Schedule(n,64).Complete();
                for(int i=0;i<n;i++){grid[i]=-1;}
                for(int i=0;i<n;i++){int3 c=cut.Cells[i];grid[c.x+Side*(c.y+Side*c.z)]=i;}
                new SpinStartJob{Cells=cells,Velocities=velocities,Grid=grid,GridMin=new int3(0),GridSize=new int3(Side),SpinStart=spin}.Schedule(n,64).Complete();
                for(int i=0;i<n;i++){cut.Velocities[i]=velocities[i];cut.SpinStart[i]=spin[i];}
            }finally{cells.Dispose();positions.Dispose();velocities.Dispose();axes.Dispose();rates.Dispose();spin.Dispose();grid.Dispose();}
            return cut;
        }

        [Test]
        public void NoPairOfBlocksEverApproachesEachOther(){
            Cut cut=Make();
            int n=cut.Positions.Length;
            double minimumRatio=double.MaxValue;
            for(int i=0;i<n;i++){
                for(int j=i+1;j<n;j++){
                    float3 d0=cut.Positions[i]-cut.Positions[j],dv=cut.Velocities[i]-cut.Velocities[j];
                    // 距離が最小になる時刻は 0 で、距離は広がり続ける。
                    float min=DebrisPlanner.MinimumDistance(d0,dv,12f,out float at);
                    Assert.That(min,Is.GreaterThanOrEqualTo(math.length(d0)-1e-4f),"近づくペア: "+i+","+j);
                    Assert.That(at,Is.EqualTo(0f).Within(1e-4f),"最も近いのは打ち出しの時");
                    minimumRatio=Math.Min(minimumRatio,math.dot(d0,dv)/math.lengthsq(d0));
                }
            }
            Assert.That(minimumRatio,Is.GreaterThan(0.0),"どのペアも、距離が広がっていく(K/2 以上の割合で)");
        }

        [Test]
        public void RelativeMotionIsALineEvenWithGravity(){
            Cut cut=Make();
            int n=cut.Positions.Length;
            var rng=new System.Random(3);
            for(int sample=0;sample<400;sample++){
                int i=rng.Next(n),j=rng.Next(n);
                if(i==j){continue;}
                float t=(float)(rng.NextDouble()*6);
                float3 pi=DebrisPlanner.Position(cut.Positions[i],cut.Velocities[i],cut.Settings.Gravity,t);
                float3 pj=DebrisPlanner.Position(cut.Positions[j],cut.Velocities[j],cut.Settings.Gravity,t);
                float3 d0=cut.Positions[i]-cut.Positions[j],dv=cut.Velocities[i]-cut.Velocities[j];
                Assert.That(math.length(pi-pj-(d0+dv*t)),Is.LessThan(1e-3f),"相手から見た位置は、時間に比例して動く");
            }
        }

        [Test]
        public void VelocitiesDifferBetweenBlocksAndStayInsideTheJitterBound(){
            Cut cut=Make();
            int n=cut.Positions.Length;
            double sum=0;float max=0;int differ=0;
            for(int i=0;i<n;i++){
                float3 jitter=cut.Velocities[i]-cut.Settings.K*(cut.Positions[i]-cut.Settings.ExpansionCenter);
                float length=math.length(jitter);
                max=math.max(max,length);sum+=length;
                if(length>1e-4f){differ++;}
            }
            Assert.That(max,Is.LessThanOrEqualTo(cut.Settings.Jitter+1e-4f),"揺らぎは上限の中");
            Assert.That(differ,Is.GreaterThan(n*9/10),"ブロックごとに、揺らぎが違う(一様な速度ではない)");
            Assert.That(sum/n,Is.GreaterThan(cut.Settings.Jitter*0.2),"揺らぎが、ほぼ 0 ではない");
            Assert.That(cut.Settings.Jitter,Is.LessThanOrEqualTo(DebrisPlanner.MaxGuaranteedJitter(cut.Settings.K)+1e-6f));
        }

        [Test]
        public void SeparationTimeSolvesTheDiagonalDistance(){
            float3 d0=new float3(0.5f,0,0),dv=new float3(1f,0,0);
            float t=DebrisPlanner.SeparationTime(d0,dv);
            Assert.That(math.length(d0+dv*t),Is.EqualTo(DebrisPlanner.Diagonal).Within(1e-4f));
            Assert.That(DebrisPlanner.SeparationTime(new float3(DebrisPlanner.Diagonal,0,0),dv),Is.EqualTo(0f),"最初から対角以上なら、すぐ回してよい");
            Assert.That(float.IsPositiveInfinity(DebrisPlanner.SeparationTime(d0,float3.zero)),Is.True,"広がらないなら、回し始められない");
        }

        [Test]
        public void BlocksStayApartUntilTheyStartToSpinAndThenKeepTheDiagonal(){
            Cut cut=Make();
            // 隣(面・辺)のペアを、時間を細かく刻んで調べる。回す前は、向きがそろった立方体なので、重なりは「全軸で中心の差が 0.5 未満」。
            // 回し始めた後は、外接球が重ならない(距離が対角以上)。回し始める時刻は、どちらかが回り始める時刻。
            int n=cut.Positions.Length;
            int checkedPairs=0;
            for(int i=0;i<n;i++){
                for(int j=i+1;j<n;j++){
                    float3 d0=cut.Positions[i]-cut.Positions[j];
                    if(math.length(d0)>DebrisPlanner.Diagonal+1e-3f){continue;}
                    float3 dv=cut.Velocities[i]-cut.Velocities[j];
                    float firstSpin=math.min(cut.SpinStart[i],cut.SpinStart[j]);
                    for(float t=0;t<=8f;t+=0.02f){
                        float3 d=d0+dv*t;
                        if(t<firstSpin-1e-4f){
                            bool overlap=math.all(math.abs(d)<0.5f-1e-3f);
                            Assert.That(overlap,Is.False,"回す前に、立方体が重なった: "+i+","+j+" t="+t);
                        }else{
                            Assert.That(math.length(d),Is.GreaterThanOrEqualTo(DebrisPlanner.Diagonal-2e-3f),"回し始めた後に、外接球が重なった: "+i+","+j+" t="+t);
                        }
                    }
                    checkedPairs++;
                }
            }
            Assert.That(checkedPairs,Is.GreaterThan(1000));
        }

        [Test]
        public void TheSameCellsGiveTheSameVelocities(){
            Cut a=Make(5),b=Make(5),c=Make(6);
            for(int i=0;i<a.Velocities.Length;i++){Assert.That(a.Velocities[i],Is.EqualTo(b.Velocities[i]));}
            bool differs=false;
            for(int i=0;i<a.Velocities.Length;i++){if(!a.Velocities[i].Equals(c.Velocities[i])){differs=true;break;}}
            Assert.That(differs,Is.True,"鍵が違えば、揺らぎも違う");
        }
    }

    /// <summary>静的なチャンクと、Unity Physics の問い合わせ、書き戻し、System。</summary>
    public sealed class DebrisWorldTests{
        private GameObject host;
        private VoxelArena arena;
        private Material material;

        [SetUp]
        public void SetUp(){
            host=new GameObject("DebrisTestArena");
            arena=host.AddComponent<VoxelArena>();
            material=new Material(Shader.Find("Hidden/Internal-Colored"));
            Assert.That(VoxelArena.FindBalancedArena(new GenerationKey(1,20261122UL),4096,8,2,1024,out Vector3Int min,out double fraction),Is.True);
            arena.Material=material;arena.MinChunk=min;arena.ChunkCounts=new Vector3Int(2,2,2);
            arena.Generate();
            // 上に空きがある形にする(柱の上の 16 層を消す)。
            int3 counts=arena.CellCounts;
            for(int y=counts.y-16;y<counts.y;y++){for(int z=0;z<counts.z;z++){for(int x=0;x<counts.x;x++){arena.SetBlock(new int3(x,y,z),false);}}}
            arena.RebuildDirty(int.MaxValue);
            arena.RefreshPhysicsWorld();
        }

        [TearDown]
        public void TearDown(){
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(material);
        }

        /// <summary>上に十分な空きがあり、下にも十分な厚みのある柱(x、z)を、立方体の全部の柱から探す。</summary>
        private bool FindColumn(out int3 top){
            int3 counts=arena.CellCounts;
            for(int x=4;x<counts.x-4;x++){
                for(int z=4;z<counts.z-4;z++){
                    if(arena.TryFindTop(x,z,out top)&&top.y>=8&&top.y<counts.y-12){return true;}
                }
            }
            // 見つからないときは、柱の高さの分布を出す(原因を調べるため)。
            int min=int.MaxValue,max=-1,filled=0;
            for(int x=0;x<counts.x;x++){for(int z=0;z<counts.z;z++){
                if(arena.TryFindTop(x,z,out int3 c)){filled++;min=Math.Min(min,c.y);max=Math.Max(max,c.y);}
            }}
            Debug.Log("[DebrisTests] 柱 "+counts.x*counts.z+" 本のうち、埋まっているのは "+filled+" 本。いちばん上の高さは "+min+"〜"+max+"(立方体の高さ "+counts.y+")。静的ブロック "+arena.TotalBlocks);
            top=default;return false;
        }

        [Test]
        public void TheArenaHasStaticBlocksAndRemovingASphereRemovesThem(){
            Assert.That(arena.TotalBlocks,Is.GreaterThan(1000));
            Assert.That(arena.HasPhysicsWorld,Is.True);
            Assert.That(FindColumn(out int3 top),Is.True);
            long before=arena.TotalBlocks;
            var removed=new NativeList<int3>(64,Allocator.TempJob);
            try{
                int count=arena.RemoveSphere(arena.CellCenter(top),3f,removed,int.MaxValue);
                Assert.That(count,Is.GreaterThan(0));
                Assert.That(arena.TotalBlocks,Is.EqualTo(before-count));
                for(int i=0;i<removed.Length;i++){Assert.That(arena.IsSolid(removed[i]),Is.False);}
                // 戻すと元の数に戻る(消す・足すは、対になっている)。
                for(int i=0;i<removed.Length;i++){Assert.That(arena.SetBlock(removed[i],true),Is.True);}
                Assert.That(arena.TotalBlocks,Is.EqualTo(before));
            }finally{removed.Dispose();}
        }

        [Test]
        public void ABlockFallingOntoTheTopFaceHitsAtTheProbeRadiusAboveIt(){
            Assert.That(FindColumn(out int3 top),Is.True);
            float topFaceY=arena.CellCenter(top).y+(float)VoxelArena.BlockSize*0.5f;
            float3 start=arena.CellCenter(top);start.y=topFaceY+5f;
            var probe=Unity.Physics.SphereCollider.Create(new Unity.Physics.SphereGeometry{Center=float3.zero,Radius=0.2f});
            var positions=new NativeArray<float3>(1,Allocator.TempJob);
            var velocities=new NativeArray<float3>(1,Allocator.TempJob);
            var endTimes=new NativeArray<float>(1,Allocator.TempJob);
            var lands=new NativeArray<byte>(1,Allocator.TempJob);
            var hits=new NativeArray<float3>(1,Allocator.TempJob);
            var normals=new NativeArray<float3>(1,Allocator.TempJob);
            try{
                positions[0]=start;velocities[0]=float3.zero;
                var settings=new DebrisSettings{Gravity=new float3(0,-9.8f,0),DeathY=(float)arena.Origin.y-100f,MaxTime=12f};
                new LandingJob{
                    World=arena.PhysicsWorld.CollisionWorld,Probe=probe,Settings=settings,Step=0.05f,
                    Positions=positions,Velocities=velocities,EndTimes=endTimes,Lands=lands,HitPositions=hits,HitNormals=normals,
                }.Schedule(1,1).Complete();
                Assert.That(lands[0],Is.EqualTo((byte)1),"静的な塊に当たる");
                Assert.That(hits[0].y,Is.EqualTo(topFaceY+0.2f).Within(0.03f),"球の中心は、面から半径だけ上");
                Assert.That(normals[0].y,Is.GreaterThan(0.9f),"法線は上");
                float expectedTime=math.sqrt(2f*(5f-0.2f)/9.8f);
                Assert.That(endTimes[0],Is.EqualTo(expectedTime).Within(0.06f));
            }finally{
                positions.Dispose();velocities.Dispose();endTimes.Dispose();lands.Dispose();hits.Dispose();normals.Dispose();probe.Dispose();
            }
        }

        [Test]
        public void ABlockThatNeverHitsAnythingFallsIntoTheVoid(){
            float3 start=arena.CellCenter(new int3(arena.CellCounts.x/2,arena.CellCounts.y+40,arena.CellCounts.z/2));
            // 立方体の上、遠く離れた所から、斜めに外へ投げる(当たらない)。
            var probe=Unity.Physics.SphereCollider.Create(new Unity.Physics.SphereGeometry{Center=float3.zero,Radius=0.2f});
            var positions=new NativeArray<float3>(1,Allocator.TempJob);
            var velocities=new NativeArray<float3>(1,Allocator.TempJob);
            var endTimes=new NativeArray<float>(1,Allocator.TempJob);
            var lands=new NativeArray<byte>(1,Allocator.TempJob);
            var hits=new NativeArray<float3>(1,Allocator.TempJob);
            var normals=new NativeArray<float3>(1,Allocator.TempJob);
            try{
                positions[0]=start+new float3(400,0,0);velocities[0]=new float3(30,0,0);
                var settings=new DebrisSettings{Gravity=new float3(0,-9.8f,0),DeathY=(float)arena.Origin.y-100f,MaxTime=12f};
                new LandingJob{
                    World=arena.PhysicsWorld.CollisionWorld,Probe=probe,Settings=settings,Step=0.05f,
                    Positions=positions,Velocities=velocities,EndTimes=endTimes,Lands=lands,HitPositions=hits,HitNormals=normals,
                }.Schedule(1,1).Complete();
                Assert.That(lands[0],Is.EqualTo((byte)0),"何にも当たらない");
                Assert.That(endTimes[0],Is.GreaterThan(0f));
            }finally{
                positions.Dispose();velocities.Dispose();endTimes.Dispose();lands.Dispose();hits.Dispose();normals.Dispose();probe.Dispose();
            }
        }

        [Test]
        public void ALandingIsWrittenBackIntoTheFreeCellAboveTheFaceAndStacks(){
            Assert.That(FindColumn(out int3 top),Is.True);
            var demoHost=new GameObject("DebrisDemoHost");
            try{
                var demo=demoHost.AddComponent<DebrisDemo>();
                demo.Arena=arena;
                float topFaceY=arena.CellCenter(top).y+(float)VoxelArena.BlockSize*0.5f;
                var landing=new DebrisLanding{HitPosition=new float3(arena.CellCenter(top).x,topFaceY+0.2f,arena.CellCenter(top).z),HitNormal=new float3(0,1,0)};
                Assert.That(demo.TryFindFreeCell(landing,out int3 first),Is.True);
                Assert.That(first,Is.EqualTo(top+new int3(0,1,0)),"面のすぐ上の空いたセル");
                Assert.That(arena.SetBlock(first,true),Is.True);
                // 同じ場所にもう 1 つ着地すると、同じ高さの、支えのある隣の空いた場所へ、広がって置かれる(積み上がるのは、その後)。
                Assert.That(demo.TryFindFreeCell(landing,out int3 second),Is.True);
                Assert.That(second,Is.Not.EqualTo(first));
                Assert.That(arena.IsSolid(second),Is.False,"空いた場所");
                Assert.That(arena.IsSolid(second-new int3(0,1,0)),Is.True,"下に支えがある");
                Assert.That(second.y,Is.EqualTo(first.y),"同じ高さに広がる");
                // 周りが全部埋まっていれば、積み上がる(1 つ上へ)。
                int ring=DebrisDemo.MaxSearchRing;
                for(int dx=-ring;dx<=ring;dx++){for(int dz=-ring;dz<=ring;dz++){
                    var c=first+new int3(dx,0,dz);
                    if(arena.InRange(c)&&!arena.IsSolid(c)&&arena.IsSolid(c-new int3(0,1,0))){arena.SetBlock(c,true);}
                }}
                Assert.That(demo.TryFindFreeCell(landing,out int3 stacked),Is.True);
                Assert.That(stacked.y,Is.GreaterThan(first.y),"同じ高さが埋まったら、上に積み上がる");
            }finally{UnityEngine.Object.DestroyImmediate(demoHost);}
        }

        [Test]
        public void ALandingFindsASpotBeyondTheOldSearchRangeAndReportsWhyItFails(){
            Assert.That(FindColumn(out int3 top),Is.True);
            var demoHost=new GameObject("DebrisDemoHost");
            try{
                var demo=demoHost.AddComponent<DebrisDemo>();
                demo.Arena=arena;
                float topFaceY=arena.CellCenter(top).y+(float)VoxelArena.BlockSize*0.5f;
                var landing=new DebrisLanding{HitPosition=new float3(arena.CellCenter(top).x,topFaceY+0.2f,arena.CellCenter(top).z),HitNormal=new float3(0,1,0)};
                Assert.That(demo.TryFindFreeCell(landing,out int3 first),Is.True);
                // 前の探す範囲(横 3 セル)の中を、支えのある場所ごと全部埋める。
                for(int dx=-3;dx<=3;dx++){for(int dz=-3;dz<=3;dz++){
                    var c=first+new int3(dx,0,dz);
                    if(arena.InRange(c)&&!arena.IsSolid(c)&&arena.IsSolid(c-new int3(0,1,0))){arena.SetBlock(c,true);}
                }}
                Assert.That(demo.TryFindFreeCell(landing,out int3 far,out DropReason reason),Is.True,"範囲を広げたので、見つかる");
                Assert.That(reason,Is.EqualTo(DropReason.None));
                Assert.That(far.y,Is.EqualTo(first.y),"同じ高さに広がる");
                Assert.That(math.max(math.abs(far.x-first.x),math.abs(far.z-first.z)),Is.GreaterThanOrEqualTo(4),"前の範囲(3 セル)の外");
                Assert.That(arena.IsSolid(far),Is.False);
                // 立方体の外に着地した場合は、理由が「範囲の外」になる。
                var outside=new DebrisLanding{HitPosition=landing.HitPosition+new float3(0,1000,0),HitNormal=new float3(0,1,0)};
                Assert.That(demo.TryFindFreeCell(outside,out _,out DropReason outsideReason),Is.False);
                Assert.That(outsideReason,Is.EqualTo(DropReason.OutOfRange));
            }finally{UnityEngine.Object.DestroyImmediate(demoHost);}
        }

        private static void AddBlock(EntityManager em,DebrisBlock block){
            Entity e=em.CreateEntity(ComponentType.ReadWrite<DebrisBlock>());
            em.SetComponentData(e,block);
        }

        [Test]
        public void TheMoveSystemMovesBlocksByTheirFormulaAndRemovesFinishedOnes(){
            using var world=new World("DebrisTestWorld",WorldFlags.Game);
            using var sim=new DebrisSimulation(world);
            EntityManager em=sim.EntityManager;
            float3 gravity=new float3(0,-9.8f,0);
            sim.Gravity=gravity;
            AddBlock(em,new DebrisBlock{P0=new float3(1,2,3),V0=new float3(4,5,6),T0=0,SpinAxis=new float3(0,1,0),SpinRate=2f,SpinStart=1f,EndTime=10f,Lands=0});
            AddBlock(em,new DebrisBlock{P0=float3.zero,V0=new float3(1,0,0),T0=0,SpinAxis=new float3(0,1,0),SpinRate=0,EndTime=1f,Lands=1,HitPosition=new float3(7,8,9),HitNormal=new float3(0,1,0)});
            AddBlock(em,new DebrisBlock{P0=float3.zero,V0=new float3(1,0,0),T0=0,SpinAxis=new float3(0,1,0),SpinRate=0,EndTime=1f,Lands=0});
            sim.Clock=0.5f;
            sim.Update();
            Assert.That(sim.InstanceCount,Is.EqualTo(3));
            // 位置は、Entity の並びに依らないので、位置の集合で確かめる。
            float3 expected=DebrisPlanner.Position(new float3(1,2,3),new float3(4,5,6),gravity,0.5f);
            Unity.Collections.LowLevel.Unsafe.UnsafeList<float4> positions=sim.Positions;
            bool found=false;
            for(int i=0;i<sim.InstanceCount;i++){
                if(math.length(positions[i].xyz-expected)<1e-4f){found=true;}
            }
            Assert.That(found,Is.True,"位置は、打ち出した位置・初速・重力から決まる");
            Assert.That(sim.PendingLandings,Is.EqualTo(0),"まだ終わっていない");
            // 終わる時刻を過ぎると、Entity が消え、着地だけが記録に入る。
            sim.Clock=1.5f;
            sim.Update();
            Assert.That(sim.PendingLandings,Is.EqualTo(1));
            Assert.That(sim.TryTakeLanding(out DebrisLanding landing),Is.True);
            Assert.That(landing.HitPosition,Is.EqualTo(new float3(7,8,9)));
            Assert.That(sim.PendingLandings,Is.EqualTo(0),"取り出した分は、無くなる");
            Assert.That(sim.TryTakeLanding(out _),Is.False);
            sim.Clock=1.6f;
            sim.Update();
            Assert.That(sim.InstanceCount,Is.EqualTo(1),"終わったブロックの Entity は消えた");
        }

        [Test]
        public void TheMoveSystemRunsIndependentlyInEachWorldItIsPlacedIn(){
            // 管理されたフィールドを持たない ISystem なので、別々の World に置いても、互いに影響しない。
            using var worldA=new World("DebrisTestWorldA",WorldFlags.Game);
            using var worldB=new World("DebrisTestWorldB",WorldFlags.Game);
            using var a=new DebrisSimulation(worldA);
            using var b=new DebrisSimulation(worldB);
            for(int i=0;i<5;i++){AddBlock(a.EntityManager,new DebrisBlock{P0=new float3(i,0,0),EndTime=100f,SpinAxis=new float3(0,1,0)});}
            for(int i=0;i<2;i++){AddBlock(b.EntityManager,new DebrisBlock{P0=new float3(0,i,0),EndTime=100f,SpinAxis=new float3(0,1,0)});}
            a.Clock=1f;b.Clock=2f;
            a.Update();b.Update();
            Assert.That(a.InstanceCount,Is.EqualTo(5));
            Assert.That(b.InstanceCount,Is.EqualTo(2));
        }

        [Test]
        public void TheOutputBuffersGrowWithTheNumberOfBlocks(){
            using var world=new World("DebrisTestWorldGrow",WorldFlags.Game);
            using var sim=new DebrisSimulation(world);
            const int count=5000;       // 最初の容量(1024)を超える。
            for(int i=0;i<count;i++){AddBlock(sim.EntityManager,new DebrisBlock{P0=new float3(i,0,0),EndTime=100f,SpinAxis=new float3(0,1,0)});}
            sim.Update();
            Assert.That(sim.InstanceCount,Is.EqualTo(count));
            Assert.That(sim.Positions.Length,Is.GreaterThanOrEqualTo(count));
            Unity.Collections.LowLevel.Unsafe.UnsafeList<float4> positions=sim.Positions;
            float sum=0;
            for(int i=0;i<count;i++){sum+=positions[i].x;}
            Assert.That(sum,Is.EqualTo((count-1)*count*0.5f).Within(1f),"全部のブロックの位置が書かれている");
        }
    }
}
